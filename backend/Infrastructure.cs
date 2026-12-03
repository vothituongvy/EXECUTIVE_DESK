using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ExecutiveDesk.Api.Security;
using Microsoft.AspNetCore.SignalR;
using Microsoft.IdentityModel.Tokens;
using MongoDB.Driver;

namespace ExecutiveDesk.Api;

/// <summary>Truy cập tập trung các collection MongoDB.</summary>
public sealed class DeskDb(IMongoDatabase database)
{
    public IMongoCollection<DeskUser> Users => database.GetCollection<DeskUser>("users");
    public IMongoCollection<DeskOrganization> Organizations => database.GetCollection<DeskOrganization>("organizations");
    public IMongoCollection<DeskMembership> Memberships => database.GetCollection<DeskMembership>("organization_members");
    public IMongoCollection<DeskRole> Roles => database.GetCollection<DeskRole>("organization_roles");
    public IMongoCollection<DeskInvitation> Invitations => database.GetCollection<DeskInvitation>("invitations");
    public IMongoCollection<DeskAuditLog> Audits => database.GetCollection<DeskAuditLog>("audit_logs");
    public IMongoCollection<PlatformAdmin> PlatformAdmins => database.GetCollection<PlatformAdmin>("platform_admins");
    public IMongoCollection<PlatformAuditLog> PlatformAudits => database.GetCollection<PlatformAuditLog>("platform_audit_logs");
    public IMongoCollection<DeskDelegation> Delegations => database.GetCollection<DeskDelegation>("delegations");
    public IMongoCollection<DeskTask> Tasks => database.GetCollection<DeskTask>("tasks");
    public IMongoCollection<DeskProject> Projects => database.GetCollection<DeskProject>("projects");
    public IMongoCollection<DeskDocument> Documents => database.GetCollection<DeskDocument>("documents");
    public IMongoCollection<DeskMeeting> Meetings => database.GetCollection<DeskMeeting>("meetings");
    public IMongoCollection<GoogleCalendarCredential> GoogleCalendarCredentials => database.GetCollection<GoogleCalendarCredential>("google_calendar_credentials");
    public IMongoCollection<GoogleOAuthState> GoogleOAuthStates => database.GetCollection<GoogleOAuthState>("google_oauth_states");
    public IMongoCollection<DeskNotification> Notifications => database.GetCollection<DeskNotification>("notifications");
    public IMongoCollection<DeskApproval> Approvals => database.GetCollection<DeskApproval>("approvals");
    public IMongoCollection<PushToken> PushTokens => database.GetCollection<PushToken>("push_tokens");
    public IMongoCollection<DeskDepartment> Departments => database.GetCollection<DeskDepartment>("departments");
    public IMongoCollection<AppliedMigration> Migrations => database.GetCollection<AppliedMigration>("migrations");
    public IMongoCollection<PasswordReset> PasswordResets => database.GetCollection<PasswordReset>("password_resets");
    public IMongoCollection<DeskTaskComment> TaskComments => database.GetCollection<DeskTaskComment>("task_comments");
    public IMongoCollection<DeskDecision> Decisions => database.GetCollection<DeskDecision>("decisions");

    public async Task EnsureIndexesAsync()
    {
        await Decisions.Indexes.CreateOneAsync(new CreateIndexModel<DeskDecision>(
            Builders<DeskDecision>.IndexKeys.Ascending(x => x.OrganizationId).Descending(x => x.UpdatedAt)));
        await TaskComments.Indexes.CreateOneAsync(new CreateIndexModel<DeskTaskComment>(
            Builders<DeskTaskComment>.IndexKeys.Ascending(x => x.OrganizationId).Ascending(x => x.TaskId).Ascending(x => x.CreatedAt)));
        await PasswordResets.Indexes.CreateOneAsync(new CreateIndexModel<PasswordReset>(
            Builders<PasswordReset>.IndexKeys.Ascending(x => x.TokenHash), new CreateIndexOptions { Unique = true }));
        await Departments.Indexes.CreateOneAsync(new CreateIndexModel<DeskDepartment>(
            Builders<DeskDepartment>.IndexKeys.Ascending(x => x.OrganizationId).Ascending(x => x.Name)));
        await PushTokens.Indexes.CreateOneAsync(new CreateIndexModel<PushToken>(
            Builders<PushToken>.IndexKeys.Ascending(x => x.Token), new CreateIndexOptions { Unique = true }));
        await PushTokens.Indexes.CreateOneAsync(new CreateIndexModel<PushToken>(
            Builders<PushToken>.IndexKeys.Ascending(x => x.UserId)));
        await Users.Indexes.CreateOneAsync(new CreateIndexModel<DeskUser>(
            Builders<DeskUser>.IndexKeys.Ascending(x => x.Email), new CreateIndexOptions { Unique = true }));
        await Memberships.Indexes.CreateOneAsync(new CreateIndexModel<DeskMembership>(
            Builders<DeskMembership>.IndexKeys.Ascending(x => x.OrganizationId).Ascending(x => x.UserId),
            new CreateIndexOptions { Unique = true }));
        await Roles.Indexes.CreateOneAsync(new CreateIndexModel<DeskRole>(
            Builders<DeskRole>.IndexKeys.Ascending(x => x.OrganizationId).Ascending(x => x.Name),
            new CreateIndexOptions { Unique = true }));
        await Invitations.Indexes.CreateOneAsync(new CreateIndexModel<DeskInvitation>(
            Builders<DeskInvitation>.IndexKeys.Ascending(x => x.TokenHash), new CreateIndexOptions { Unique = true }));
        await Audits.Indexes.CreateOneAsync(new CreateIndexModel<DeskAuditLog>(
            Builders<DeskAuditLog>.IndexKeys.Ascending(x => x.OrganizationId).Descending(x => x.CreatedAt)));
        await PlatformAdmins.Indexes.CreateOneAsync(new CreateIndexModel<PlatformAdmin>(
            Builders<PlatformAdmin>.IndexKeys.Ascending(x => x.Email), new CreateIndexOptions { Unique = true }));
        await PlatformAdmins.Indexes.CreateOneAsync(new CreateIndexModel<PlatformAdmin>(
            Builders<PlatformAdmin>.IndexKeys.Ascending(x => x.IsBootstrapAdmin),
            new CreateIndexOptions<PlatformAdmin>
            {
                Unique = true,
                PartialFilterExpression = Builders<PlatformAdmin>.Filter.Eq(x => x.IsBootstrapAdmin, true)
            }));
        await PlatformAudits.Indexes.CreateOneAsync(new CreateIndexModel<PlatformAuditLog>(
            Builders<PlatformAuditLog>.IndexKeys.Descending(x => x.CreatedAt)));
        await Delegations.Indexes.CreateOneAsync(new CreateIndexModel<DeskDelegation>(
            Builders<DeskDelegation>.IndexKeys.Ascending(x => x.OrganizationId).Ascending(x => x.DelegateUserId)));
        await Tasks.Indexes.CreateOneAsync(new CreateIndexModel<DeskTask>(
            Builders<DeskTask>.IndexKeys.Ascending(x => x.OrganizationId).Ascending(x => x.AssigneeId).Ascending(x => x.Status)));
        await Tasks.Indexes.CreateOneAsync(new CreateIndexModel<DeskTask>(
            Builders<DeskTask>.IndexKeys.Ascending(x => x.OrganizationId).Ascending(x => x.AssigneeIds).Ascending(x => x.Status)));
        await Tasks.Indexes.CreateOneAsync(new CreateIndexModel<DeskTask>(
            Builders<DeskTask>.IndexKeys.Ascending(x => x.OrganizationId).Ascending(x => x.Department)));
        await Tasks.Indexes.CreateOneAsync(new CreateIndexModel<DeskTask>(
            Builders<DeskTask>.IndexKeys.Ascending(x => x.OrganizationId).Ascending(x => x.ProjectId)));
        await Tasks.Indexes.CreateOneAsync(new CreateIndexModel<DeskTask>(
            Builders<DeskTask>.IndexKeys.Ascending(x => x.OrganizationId).Descending(x => x.CreatedAt)));
        await Projects.Indexes.CreateOneAsync(new CreateIndexModel<DeskProject>(
            Builders<DeskProject>.IndexKeys.Ascending(x => x.OrganizationId).Ascending(x => x.Department).Ascending(x => x.Archived)));
        await Documents.Indexes.CreateOneAsync(new CreateIndexModel<DeskDocument>(
            Builders<DeskDocument>.IndexKeys.Ascending(x => x.OrganizationId).Descending(x => x.CreatedAt)));
        await Meetings.Indexes.CreateOneAsync(new CreateIndexModel<DeskMeeting>(
            Builders<DeskMeeting>.IndexKeys.Ascending(x => x.OrganizationId).Ascending(x => x.StartsAt)));
        await GoogleOAuthStates.Indexes.CreateOneAsync(new CreateIndexModel<GoogleOAuthState>(
            Builders<GoogleOAuthState>.IndexKeys.Ascending(x => x.StateHash), new CreateIndexOptions { Unique = true }));
        await GoogleOAuthStates.Indexes.CreateOneAsync(new CreateIndexModel<GoogleOAuthState>(
            Builders<GoogleOAuthState>.IndexKeys.Ascending(x => x.ExpiresAt), new CreateIndexOptions { ExpireAfter = TimeSpan.Zero }));
        await Notifications.Indexes.CreateOneAsync(new CreateIndexModel<DeskNotification>(
            Builders<DeskNotification>.IndexKeys.Ascending(x => x.OrganizationId).Ascending(x => x.UserId)
                .Ascending(x => x.Category).Descending(x => x.CreatedAt)));
        await Notifications.Indexes.CreateOneAsync(new CreateIndexModel<DeskNotification>(
            Builders<DeskNotification>.IndexKeys.Ascending(x => x.ExpiresAt), new CreateIndexOptions { ExpireAfter = TimeSpan.Zero }));
        await Approvals.Indexes.CreateOneAsync(new CreateIndexModel<DeskApproval>(
            Builders<DeskApproval>.IndexKeys.Ascending(x => x.OrganizationId).Ascending(x => x.ApproverId).Ascending(x => x.Status)));
    }

    /// <summary>Tên hiển thị theo id (dùng để trả dữ liệu có tên thay vì id thô).</summary>
    public async Task<Dictionary<string, string>> NamesAsync(IEnumerable<string?> userIds)
    {
        var ids = userIds.Where(x => !string.IsNullOrEmpty(x)).Select(x => x!).Distinct().ToArray();
        if (ids.Length == 0) return [];
        var users = await Users.Find(x => ids.Contains(x.Id)).Project(x => new { x.Id, x.DisplayName }).ToListAsync();
        return users.ToDictionary(x => x.Id, x => x.DisplayName);
    }

    public async Task<Dictionary<string, string>> AvatarsAsync(IEnumerable<string?> userIds)
    {
        var ids = userIds.Where(x => !string.IsNullOrEmpty(x)).Select(x => x!).Distinct().ToArray();
        if (ids.Length == 0) return [];
        var users = await Users.Find(x => ids.Contains(x.Id) && x.AvatarUrl != null)
            .Project(x => new { x.Id, x.AvatarUrl }).ToListAsync();
        return users.Where(x => !string.IsNullOrEmpty(x.AvatarUrl)).ToDictionary(x => x.Id, x => x.AvatarUrl!);
    }

    public async Task<DeskMembership?> ActiveMemberAsync(string organizationId, string userId) =>
        await Memberships.Find(x => x.OrganizationId == organizationId && x.UserId == userId && x.Status == MemberStatuses.Active)
            .FirstOrDefaultAsync();
}

public sealed class JwtOptions
{
    public required SymmetricSecurityKey Key { get; init; }
    public TimeSpan Lifetime { get; init; } = TimeSpan.FromHours(8);
    /// <summary>Thời hạn phiên khi chọn "Ghi nhớ đăng nhập".</summary>
    public TimeSpan RememberLifetime { get; init; } = TimeSpan.FromDays(14);
}

public static class TokenFactory
{
    public const string Issuer = "executive-desk";
    public const string Audience = "executive-desk-client";

    public static string Create(DeskUser user, string organizationId, JwtOptions options, bool remember = false)
    {
        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, user.Id),
            new(JwtRegisteredClaimNames.Email, user.Email),
            new(JwtRegisteredClaimNames.Name, user.DisplayName),
            new("org", organizationId),
            new(SessionGuard.VersionClaim, user.TokenVersion.ToString())
        };
        if (remember) claims.Add(new Claim(SessionGuard.RememberClaim, "1"));
        var token = new JwtSecurityToken(
            issuer: Issuer,
            audience: Audience,
            claims: claims,
            expires: DateTime.UtcNow.Add(remember ? options.RememberLifetime : options.Lifetime),
            signingCredentials: new SigningCredentials(options.Key, SecurityAlgorithms.HmacSha256));
        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}

public static class PlatformTokenFactory
{
    public const string Audience = "executive-desk-platform-admin";
    public const string ClaimType = "platform_admin";

    public static string Create(PlatformAdmin admin, JwtOptions options)
    {
        var claims = new[]
        {
            new Claim(JwtRegisteredClaimNames.Sub, admin.Id),
            new Claim(JwtRegisteredClaimNames.Email, admin.Email),
            new Claim(JwtRegisteredClaimNames.Name, admin.DisplayName),
            new Claim(ClaimType, "true"),
            new Claim(SessionGuard.VersionClaim, admin.TokenVersion.ToString())
        };
        var token = new JwtSecurityToken(
            issuer: TokenFactory.Issuer,
            audience: Audience,
            claims: claims,
            expires: DateTime.UtcNow.Add(options.Lifetime),
            signingCredentials: new SigningCredentials(options.Key, SecurityAlgorithms.HmacSha256));
        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}

public sealed class AuditWriter(DeskDb db)
{
    public Task WriteAsync(string organizationId, string actorId, string action, string targetId, string details = "") =>
        db.Audits.InsertOneAsync(new DeskAuditLog
        {
            OrganizationId = organizationId,
            ActorId = actorId,
            Action = action,
            TargetId = targetId,
            Details = details.Length > 500 ? details[..500] : details
        });
}

public static class Slugs
{
    public static string Create(string value)
    {
        var slug = string.Concat(value.Trim().ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : '-'));
        while (slug.Contains("--", StringComparison.Ordinal)) slug = slug.Replace("--", "-", StringComparison.Ordinal);
        return slug.Trim('-');
    }
}

public static class Tokens
{
    public static string NewToken() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
        .Replace('+', '-').Replace('/', '_').TrimEnd('=');

    public static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}

// ───────────── Realtime (SignalR, Redis backplane khi có cấu hình) ─────────────

public sealed class OrganizationHub(AccessControl access) : Hub
{
    public override async Task OnConnectedAsync()
    {
        var organizationId = Context.User?.GetOrganizationId();
        var userId = Context.User?.GetUserId();
        if (string.IsNullOrEmpty(organizationId) || string.IsNullOrEmpty(userId)
            || await access.ForUserAsync(userId, organizationId) is null)
        {
            Context.Abort();
            return;
        }
        await Groups.AddToGroupAsync(Context.ConnectionId, Notifier.OrgGroup(organizationId));
        await Groups.AddToGroupAsync(Context.ConnectionId, Notifier.UserGroup(organizationId, userId));
        await base.OnConnectedAsync();
    }
}

/// <summary>Gửi thông báo thời gian thực tới đúng người. Không gửi dữ liệu nghiệp vụ cho cả tổ chức.</summary>
public sealed class Notifier(DeskDb db, IHubContext<OrganizationHub> hub, PushSender push, ILogger<Notifier> logger)
{
    public static string OrgGroup(string organizationId) => $"org:{organizationId}";
    public static string UserGroup(string organizationId, string userId) => $"user:{organizationId}:{userId}";

    public async Task ToUsersAsync(string organizationId, IEnumerable<string> userIds, string eventName, object payload)
    {
        var ids = userIds.Where(x => !string.IsNullOrEmpty(x)).Distinct().ToArray();
        if (ids.Length == 0) return;
        var notificationCategory = PushCategories.FromEvent(eventName);
        if (notificationCategory is not null)
        {
            var payloadJson = JsonSerializer.Serialize(payload, JsonSerializerOptions.Web);
            var targetId = ReadTargetId(payloadJson);
            var notifications = ids.Select(userId => new DeskNotification
            {
                Id = eventName == "meeting.invited" && targetId.Length > 0
                    ? NotificationStorage.MeetingInviteId(organizationId, userId, targetId)
                    : Guid.NewGuid().ToString("N"),
                OrganizationId = organizationId,
                UserId = userId,
                Category = notificationCategory,
                EventName = eventName,
                TargetId = targetId,
                PayloadJson = payloadJson,
                CreatedAt = DateTime.UtcNow,
                ExpiresAt = DateTime.UtcNow.AddDays(90)
            }).ToArray();
            if (eventName == "meeting.invited" && targetId.Length > 0)
            {
                foreach (var notification in notifications)
                    await NotificationStorage.UpsertMeetingInviteAsync(db, notification);
            }
            else
            {
                await db.Notifications.InsertManyAsync(notifications);
            }
        }
        if (push.Enabled && PushCategories.FromEvent(eventName) is { } category
            && PushCategories.Describe(eventName, payload) is { } message)
        {
            // Gửi đẩy ở nền để không làm chậm request; lỗi FCM chỉ ghi log.
            _ = Task.Run(async () =>
            {
                try
                {
                    await push.SendAsync(ids, category, message);
                }
                catch (Exception exception)
                {
                    logger.LogWarning(exception, "Không gửi được thông báo đẩy cho sự kiện {Event}.", eventName);
                }
            });
        }
        var groups = ids.Select(id => UserGroup(organizationId, id)).ToArray();
        await hub.Clients.Groups(groups).SendAsync(eventName, payload);
    }

    private static string ReadTargetId(string payloadJson)
    {
        using var payload = JsonDocument.Parse(payloadJson);
        return payload.RootElement.ValueKind == JsonValueKind.Object
            && payload.RootElement.TryGetProperty("id", out var id)
            && id.ValueKind == JsonValueKind.String
                ? id.GetString() ?? ""
                : "";
    }

    /// <summary>Chỉ dùng cho tín hiệu không chứa dữ liệu nhạy cảm (VD: "quyền đã thay đổi, hãy tải lại").</summary>
    public Task ToOrganizationAsync(string organizationId, string eventName, object payload) =>
        hub.Clients.Group(OrgGroup(organizationId)).SendAsync(eventName, payload);
}
