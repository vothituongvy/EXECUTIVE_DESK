using System.Collections.Concurrent;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text.Json;
using MongoDB.Driver;
using StackExchange.Redis;

namespace ExecutiveDesk.Api.Security;

/// <summary>Ngữ cảnh của người đang thao tác trong một tổ chức. Mọi endpoint nghiệp vụ làm việc với đối tượng này.</summary>
public sealed class MemberContext
{
    public required string UserId { get; init; }
    public required string OrganizationId { get; init; }
    public required string Department { get; init; }
    public required string Kind { get; init; }
    public required string[] RoleKeys { get; init; }
    public required string[] SupportsUserIds { get; init; }
    public required EffectivePermissions Permissions { get; init; }
    /// <summary>Quyền đến từ ủy quyền đang hiệu lực, kèm người cấp.</summary>
    public required DelegatedGrant[] Delegated { get; init; }
    /// <summary>Quyền chỉ đến từ role (dùng để kiểm tra "không vượt quyền" khi ủy quyền tiếp).</summary>
    public required EffectivePermissions RolePermissions { get; init; }

    public bool IsOwner => RoleKeys.Contains(Security.RoleKeys.Owner);
    public bool IsGuest => Kind == MemberKinds.Guest;

    /// <summary>Bản thân + lãnh đạo mà người này hỗ trợ.</summary>
    public string[] People => [UserId, .. SupportsUserIds];

    public DataScope Scope(string key) => Permissions.ScopeOf(key);
}

public sealed record DelegatedGrant(string GrantorUserId, string Permission);

/// <summary>Bộ đệm quyền: Redis nếu có cấu hình, ngược lại dùng bộ nhớ trong tiến trình.</summary>
public interface IPermissionCache
{
    Task<string?> GetAsync(string key);
    Task SetAsync(string key, string value, TimeSpan ttl);
    Task<long> GetVersionAsync(string organizationId);
    Task BumpVersionAsync(string organizationId);
}

public sealed class RedisPermissionCache(IConnectionMultiplexer redis) : IPermissionCache
{
    private IDatabase Db => redis.GetDatabase();
    public async Task<string?> GetAsync(string key) => await Db.StringGetAsync(key);
    public Task SetAsync(string key, string value, TimeSpan ttl) => Db.StringSetAsync(key, value, ttl);
    public async Task<long> GetVersionAsync(string organizationId) =>
        (long?)await Db.StringGetAsync($"ed:permver:{organizationId}") ?? 0;
    public Task BumpVersionAsync(string organizationId) => Db.StringIncrementAsync($"ed:permver:{organizationId}");
}

public sealed class MemoryPermissionCache : IPermissionCache
{
    private readonly ConcurrentDictionary<string, (string Value, DateTime Expires)> _items = new();
    private readonly ConcurrentDictionary<string, long> _versions = new();

    public Task<string?> GetAsync(string key) =>
        Task.FromResult(_items.TryGetValue(key, out var item) && item.Expires > DateTime.UtcNow ? item.Value : null);

    public Task SetAsync(string key, string value, TimeSpan ttl)
    {
        if (_items.Count > 10_000) _items.Clear();
        _items[key] = (value, DateTime.UtcNow.Add(ttl));
        return Task.CompletedTask;
    }

    public Task<long> GetVersionAsync(string organizationId) => Task.FromResult(_versions.GetValueOrDefault(organizationId));

    public Task BumpVersionAsync(string organizationId)
    {
        _versions.AddOrUpdate(organizationId, 1, (_, v) => v + 1);
        return Task.CompletedTask;
    }
}

public sealed class AccessControl(IMongoDatabase database, IPermissionCache cache)
{
    private static readonly TimeSpan CacheTtl = TimeSpan.FromSeconds(60);

    private sealed record CachedContext(
        string Department, string Kind, string[] RoleKeys, string[] SupportsUserIds,
        string[] RoleGrants, DelegatedGrant[] Delegated);

    private IMongoCollection<DeskMembership> Memberships => database.GetCollection<DeskMembership>("organization_members");
    private IMongoCollection<DeskRole> Roles => database.GetCollection<DeskRole>("organization_roles");
    private IMongoCollection<DeskDelegation> Delegations => database.GetCollection<DeskDelegation>("delegations");

    /// <summary>Lấy ngữ cảnh người dùng hiện tại; null nếu token không thuộc tổ chức hoặc membership không hoạt động.</summary>
    public async Task<MemberContext?> ForRequestAsync(ClaimsPrincipal principal, string organizationId)
    {
        var userId = principal.GetUserId();
        if (userId is null || principal.GetOrganizationId() != organizationId) return null;
        return await ForUserAsync(userId, organizationId);
    }

    public async Task<MemberContext?> ForUserAsync(string userId, string organizationId)
    {
        var organization = await database.GetCollection<DeskOrganization>("organizations")
            .Find(x => x.Id == organizationId)
            .Project(x => new { x.Id, x.Status })
            .FirstOrDefaultAsync();
        if (organization is null || organization.Status == "suspended") return null;

        var version = await cache.GetVersionAsync(organizationId);
        var cacheKey = $"ed:perm:{organizationId}:{version}:{userId}";
        CachedContext? cached = null;
        var json = await cache.GetAsync(cacheKey);
        if (json is not null) cached = JsonSerializer.Deserialize<CachedContext>(json);

        if (cached is null)
        {
            cached = await LoadAsync(userId, organizationId);
            if (cached is null) return null;
            await cache.SetAsync(cacheKey, JsonSerializer.Serialize(cached), CacheTtl);
        }

        var all = cached.RoleGrants.Concat(cached.Delegated.Select(d => d.Permission));
        return new MemberContext
        {
            UserId = userId,
            OrganizationId = organizationId,
            Department = cached.Department,
            Kind = cached.Kind,
            RoleKeys = cached.RoleKeys,
            SupportsUserIds = cached.SupportsUserIds,
            Permissions = new EffectivePermissions(all),
            RolePermissions = new EffectivePermissions(cached.RoleGrants),
            Delegated = cached.Delegated
        };
    }

    /// <summary>Gọi sau khi đổi role, membership hoặc ủy quyền để mọi người trong tổ chức nhận quyền mới.</summary>
    public Task InvalidateAsync(string organizationId) => cache.BumpVersionAsync(organizationId);

    private async Task<CachedContext?> LoadAsync(string userId, string organizationId)
    {
        var membership = await Memberships.Find(x =>
            x.UserId == userId && x.OrganizationId == organizationId && x.Status == MemberStatuses.Active)
            .FirstOrDefaultAsync();
        if (membership is null) return null;

        var roleGrants = await RoleGrantsAsync(membership);
        var roleKeys = await Roles.Find(x => x.OrganizationId == organizationId && membership.RoleIds.Contains(x.Id))
            .Project(x => x.Key).ToListAsync();

        // Ủy quyền đang hiệu lực. Mỗi quyền được ủy quyền bị giới hạn bởi quyền hiện tại (theo role) của người cấp:
        // nếu người cấp bị thu hồi quyền hoặc bị khóa, quyền ủy quyền cũng mất theo.
        var now = DateTime.UtcNow;
        var delegations = await Delegations.Find(x =>
                x.OrganizationId == organizationId && x.DelegateUserId == userId
                && x.RevokedAt == null && x.StartsAt <= now && x.EndsAt > now)
            .ToListAsync();
        var delegated = new List<DelegatedGrant>();
        foreach (var group in delegations.GroupBy(x => x.GrantorUserId))
        {
            var grantor = await Memberships.Find(x =>
                x.UserId == group.Key && x.OrganizationId == organizationId && x.Status == MemberStatuses.Active)
                .FirstOrDefaultAsync();
            if (grantor is null) continue;
            var grantorPermissions = new EffectivePermissions(await RoleGrantsAsync(grantor));
            foreach (var permission in group.SelectMany(x => x.Permissions).Distinct())
            {
                if (Grant.TryParse(permission, out var grant) && PermissionCatalog.IsDelegatable(grant)
                    && grantorPermissions.Covers(grant))
                    delegated.Add(new DelegatedGrant(group.Key, grant.ToString()));
            }
        }

        return new CachedContext(
            membership.Department, membership.Kind,
            roleKeys.Where(k => k is not null).Select(k => k!).ToArray(),
            membership.SupportsUserIds, roleGrants, delegated.ToArray());
    }

    private async Task<string[]> RoleGrantsAsync(DeskMembership membership)
    {
        var roles = await Roles.Find(x =>
            x.OrganizationId == membership.OrganizationId && membership.RoleIds.Contains(x.Id)).ToListAsync();
        var grants = roles.SelectMany(x => x.Permissions);
        if (membership.Kind != MemberKinds.Guest) grants = grants.Concat(PermissionCatalog.MemberBaseline);
        return grants.Distinct().ToArray();
    }
}

public static class ClaimsPrincipalExtensions
{
    public static string? GetUserId(this ClaimsPrincipal principal) =>
        principal.FindFirstValue(JwtRegisteredClaimNames.Sub) ?? principal.FindFirstValue(ClaimTypes.NameIdentifier);

    public static string? GetOrganizationId(this ClaimsPrincipal principal) => principal.FindFirstValue("org");
}
