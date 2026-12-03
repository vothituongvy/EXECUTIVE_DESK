using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using ExecutiveDesk.Api.Security;
using Microsoft.AspNetCore.Identity;
using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;
using MongoDB.Driver;

namespace ExecutiveDesk.Api.Endpoints;

public static class PlatformAdminEndpoints
{
    private const string ActiveStatus = "active";
    private const string SuspendedStatus = "suspended";

    public static void MapPlatformAdminEndpoints(this WebApplication app)
    {
        app.MapPost("/api/platform/auth/bootstrap", async (PlatformBootstrapRequest request, DeskDb db,
            PasswordHasher<PlatformAdmin> hasher, JwtOptions jwt, IConfiguration configuration) =>
        {
            var bootstrapToken = configuration["PlatformAdmin:BootstrapToken"];
            if (string.IsNullOrWhiteSpace(bootstrapToken) || !SecretMatches(bootstrapToken, request.BootstrapToken))
                return Results.NotFound();
            if (await db.PlatformAdmins.CountDocumentsAsync(FilterDefinition<PlatformAdmin>.Empty) > 0)
                return Results.NotFound();

            var email = request.Email?.Trim().ToLowerInvariant();
            var name = request.DisplayName?.Trim();
            if (!IsValidEmail(email) || string.IsNullOrWhiteSpace(name) || name.Length > 100
                || string.IsNullOrWhiteSpace(request.Password) || request.Password.Length is < 12 or > 256)
                return Results.BadRequest(new { message = "Nhập email hợp lệ, họ tên tối đa 100 ký tự và mật khẩu từ 12 đến 256 ký tự." });
            if (await db.Users.Find(x => x.Email == email).AnyAsync())
                return Results.Conflict(new { message = "Email này đã được dùng cho tài khoản tổ chức." });

            var admin = new PlatformAdmin { Email = email!, DisplayName = name, IsBootstrapAdmin = true };
            admin.PasswordHash = hasher.HashPassword(admin, request.Password);
            try
            {
                await db.PlatformAdmins.InsertOneAsync(admin);
            }
            catch (MongoWriteException exception) when (exception.WriteError?.Category == ServerErrorCategory.DuplicateKey)
            {
                return Results.Conflict(new { message = "Quản trị viên nền tảng đầu tiên đã được khởi tạo." });
            }

            await WriteAuditAsync(db, admin, "platform_admin.bootstrap", admin.Id, "Initial platform administrator created.");
            return Results.Ok(CreateSession(admin, jwt));
        }).AllowAnonymous().RequireRateLimiting("auth");

        app.MapPost("/api/platform/auth/login", async (PlatformLoginRequest request, DeskDb db,
            PasswordHasher<PlatformAdmin> hasher, JwtOptions jwt) =>
        {
            if (string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrWhiteSpace(request.Password))
                return Results.BadRequest(new { message = "Vui lòng nhập email và mật khẩu." });

            var email = request.Email.Trim().ToLowerInvariant();
            var admin = await db.PlatformAdmins.Find(x => x.Email == email && x.Status == ActiveStatus).FirstOrDefaultAsync();
            if (admin is null || string.IsNullOrEmpty(admin.PasswordHash)
                || hasher.VerifyHashedPassword(admin, admin.PasswordHash, request.Password) == PasswordVerificationResult.Failed)
                return Results.Json(new { message = "Email hoặc mật khẩu không đúng." }, statusCode: 401);
            if (await TwoFactorGate.CheckAdminAsync(db, admin, request.TwoFactorCode) is { } challenge) return challenge;

            return Results.Ok(CreateSession(admin, jwt));
        }).AllowAnonymous().RequireRateLimiting("auth");

        var platform = app.MapGroup("/api/platform").RequireAuthorization("PlatformAdmin");

        platform.MapGet("/overview", async (ClaimsPrincipal principal, DeskDb db) =>
        {
            if (await ActiveAdminAsync(principal, db) is null) return Results.Forbid();

            var totalOrganizationsTask = db.Organizations.CountDocumentsAsync(FilterDefinition<DeskOrganization>.Empty);
            var suspendedOrganizationsTask = db.Organizations.CountDocumentsAsync(x => x.Status == SuspendedStatus);
            var totalMembersTask = db.Memberships.CountDocumentsAsync(FilterDefinition<DeskMembership>.Empty);
            var suspendedMembersTask = db.Memberships.CountDocumentsAsync(x => x.Status == MemberStatuses.Suspended);
            var totalAdministratorsTask = db.PlatformAdmins.CountDocumentsAsync(FilterDefinition<PlatformAdmin>.Empty);
            var suspendedAdministratorsTask = db.PlatformAdmins.CountDocumentsAsync(x => x.Status == SuspendedStatus);
            var since = DateTime.UtcNow.AddDays(-30);
            var newOrganizationsTask = db.Organizations.CountDocumentsAsync(x => x.CreatedAt.HasValue && x.CreatedAt.Value >= since);
            var newMembersTask = db.Memberships.CountDocumentsAsync(x => x.JoinedAt >= since);
            var newAdministratorsTask = db.PlatformAdmins.CountDocumentsAsync(x => x.CreatedAt >= since);

            await Task.WhenAll(totalOrganizationsTask, suspendedOrganizationsTask, totalMembersTask,
                suspendedMembersTask, totalAdministratorsTask, suspendedAdministratorsTask,
                newOrganizationsTask, newMembersTask, newAdministratorsTask);

            var totalOrganizations = totalOrganizationsTask.Result;
            var suspendedOrganizations = suspendedOrganizationsTask.Result;
            var totalMembers = totalMembersTask.Result;
            var suspendedMembers = suspendedMembersTask.Result;
            var totalAdministrators = totalAdministratorsTask.Result;
            var suspendedAdministrators = suspendedAdministratorsTask.Result;

            return Results.Ok(new
            {
                organizations = new
                {
                    total = totalOrganizations,
                    active = totalOrganizations - suspendedOrganizations,
                    suspended = suspendedOrganizations,
                    createdLast30Days = newOrganizationsTask.Result
                },
                members = new
                {
                    total = totalMembers,
                    active = totalMembers - suspendedMembers,
                    suspended = suspendedMembers,
                    joinedLast30Days = newMembersTask.Result
                },
                administrators = new
                {
                    total = totalAdministrators,
                    active = totalAdministrators - suspendedAdministrators,
                    suspended = suspendedAdministrators,
                    createdLast30Days = newAdministratorsTask.Result
                }
            });
        });

        platform.MapGet("/me", async (ClaimsPrincipal principal, DeskDb db) =>
        {
            var admin = await ActiveAdminAsync(principal, db);
            return admin is null ? Results.Forbid() : Results.Ok(AdminSummary(admin));
        });

        platform.MapPost("/auth/change-password", async (PlatformChangePasswordRequest request,
            ClaimsPrincipal principal, DeskDb db, PasswordHasher<PlatformAdmin> hasher, SessionGuard sessions) =>
        {
            var admin = await ActiveAdminAsync(principal, db);
            if (admin is null) return Results.Forbid();
            if (string.IsNullOrWhiteSpace(request.CurrentPassword) || request.CurrentPassword.Length > 256
                || string.IsNullOrWhiteSpace(request.NewPassword))
                return Results.BadRequest(new { message = "Vui lòng nhập mật khẩu hiện tại và mật khẩu mới." });
            if (request.NewPassword.Length is < 12 or > 256)
                return Results.BadRequest(new { message = "Mật khẩu mới cần từ 12 đến 256 ký tự." });
            if (request.CurrentPassword == request.NewPassword)
                return Results.BadRequest(new { message = "Mật khẩu mới phải khác mật khẩu hiện tại." });
            if (hasher.VerifyHashedPassword(admin, admin.PasswordHash, request.CurrentPassword) == PasswordVerificationResult.Failed)
                return Results.BadRequest(new { message = "Mật khẩu hiện tại không đúng." });

            var updated = await db.PlatformAdmins.UpdateOneAsync(
                x => x.Id == admin.Id && x.Status == ActiveStatus && x.PasswordHash == admin.PasswordHash,
                Builders<PlatformAdmin>.Update.Set(x => x.PasswordHash, hasher.HashPassword(admin, request.NewPassword)));
            if (updated.MatchedCount == 0)
                return Results.Conflict(new { message = "Tài khoản đã thay đổi. Hãy thử lại." });
            await WriteAuditAsync(db, admin, "platform_admin.password_changed", admin.Id, "");
            await sessions.RevokeAdminSessionsAsync(admin.Id);
            return Results.Ok(new { message = "Mật khẩu đã được cập nhật. Vui lòng đăng nhập lại.", signedOut = true });
        }).RequireRateLimiting("auth");

        platform.MapGet("/organizations", async (string? q, string? status, ClaimsPrincipal principal, DeskDb db) =>
        {
            if (await ActiveAdminAsync(principal, db) is null) return Results.Forbid();
            if (status is not null && status is not (ActiveStatus or SuspendedStatus))
                return Results.BadRequest(new { message = "Trạng thái phải là active hoặc suspended." });

            var filterBuilder = Builders<DeskOrganization>.Filter;
            var filter = filterBuilder.Empty;
            if (!string.IsNullOrWhiteSpace(q))
            {
                var pattern = new BsonRegularExpression(Regex.Escape(q.Trim()[..Math.Min(q.Trim().Length, 100)]), "i");
                filter &= filterBuilder.Or(filterBuilder.Regex(x => x.Name, pattern), filterBuilder.Regex(x => x.Slug, pattern));
            }
            if (status is not null) filter &= filterBuilder.Eq(x => x.Status, status);

            var organizations = await db.Organizations.Find(filter)
                .SortBy(x => x.Name)
                .Limit(300)
                .ToListAsync();
            if (organizations.Count == 0) return Results.Ok(new { organizations = Array.Empty<object>() });

            var organizationIds = organizations.Select(x => x.Id).ToArray();
            var stats = await db.Memberships.Aggregate()
                .Match(x => organizationIds.Contains(x.OrganizationId))
                .Group(x => x.OrganizationId, group => new OrganizationMembershipStats
                {
                    Id = group.Key,
                    ActiveMembers = group.Sum(x => x.Status == MemberStatuses.Active ? 1 : 0),
                    SuspendedMembers = group.Sum(x => x.Status == MemberStatuses.Suspended ? 1 : 0)
                })
                .ToListAsync();
            var statsByOrganization = stats.ToDictionary(x => x.Id);

            var ownerRoles = await db.Roles.Find(x =>
                organizationIds.Contains(x.OrganizationId) && x.Key == RoleKeys.Owner).ToListAsync();
            var ownerRoleIds = ownerRoles.Select(x => x.Id).ToArray();
            var ownerMemberships = ownerRoleIds.Length == 0
                ? []
                : await db.Memberships.Find(x =>
                    organizationIds.Contains(x.OrganizationId) && x.Status == MemberStatuses.Active
                    && x.RoleIds.Any(id => ownerRoleIds.Contains(id))).ToListAsync();
            var ownersByOrganization = ownerMemberships
                .GroupBy(x => x.OrganizationId)
                .ToDictionary(x => x.Key, x => x.Select(member => member.UserId).Distinct().ToArray());
            var ownerUserIds = ownersByOrganization.Values.SelectMany(x => x).Distinct().ToArray();
            var ownerUsers = ownerUserIds.Length == 0
                ? []
                : await db.Users.Find(x => ownerUserIds.Contains(x.Id))
                    .Project(x => new { x.Id, x.DisplayName, x.Email }).ToListAsync();
            var usersById = ownerUsers.ToDictionary(x => x.Id);

            return Results.Ok(new
            {
                organizations = organizations.Select(organization =>
                {
                    var owner = ownersByOrganization.GetValueOrDefault(organization.Id, [])
                        .Select(id => usersById.GetValueOrDefault(id))
                        .FirstOrDefault(user => user is not null);
                    var organizationStats = statsByOrganization.GetValueOrDefault(organization.Id);
                    return new
                    {
                        id = organization.Id,
                        name = organization.Name,
                        slug = organization.Slug,
                        status = organization.Status,
                        createdAt = organization.CreatedAt,
                        activeMembers = organizationStats?.ActiveMembers ?? 0,
                        suspendedMembers = organizationStats?.SuspendedMembers ?? 0,
                        owner = owner is null ? null : new { name = owner.DisplayName, email = owner.Email }
                    };
                })
            });
        });

        platform.MapPatch("/organizations/{organizationId}/status", async (string organizationId,
            PlatformStatusRequest request, ClaimsPrincipal principal, DeskDb db, Notifier notifier) =>
        {
            var actor = await ActiveAdminAsync(principal, db);
            if (actor is null) return Results.Forbid();
            if (request.Status is not (ActiveStatus or SuspendedStatus)
                || string.IsNullOrWhiteSpace(request.Reason) || request.Reason.Trim().Length > 500)
                return Results.BadRequest(new { message = "Trạng thái không hợp lệ; lý do bắt buộc và tối đa 500 ký tự." });

            var organization = await db.Organizations.Find(x => x.Id == organizationId).FirstOrDefaultAsync();
            if (organization is null) return Results.NotFound(new { message = "Không tìm thấy tổ chức." });
            if (organization.Status == request.Status) return Results.Ok(new { organizationId, status = organization.Status });

            await db.Organizations.UpdateOneAsync(x => x.Id == organizationId,
                Builders<DeskOrganization>.Update.Set(x => x.Status, request.Status));
            await WriteAuditAsync(db, actor, $"organization.{request.Status}", organizationId, request.Reason.Trim());
            if (request.Status == SuspendedStatus)
                await notifier.ToOrganizationAsync(organizationId, "organization.suspended", new { });

            return Results.Ok(new { organizationId, status = request.Status });
        });

        platform.MapPost("/organizations", async (PlatformOrganizationCreateRequest request, ClaimsPrincipal principal,
            DeskDb db, PasswordHasher<DeskUser> hasher, AuditWriter audit) =>
        {
            var actor = await ActiveAdminAsync(principal, db);
            if (actor is null) return Results.Forbid();

            var organizationName = request.Name?.Trim();
            var email = request.OwnerEmail?.Trim().ToLowerInvariant();
            if (string.IsNullOrWhiteSpace(organizationName) || organizationName.Length > 120 || !IsValidEmail(email))
                return Results.BadRequest(new { message = "Nhập tên tổ chức (tối đa 120 ký tự) và email chủ sở hữu hợp lệ." });
            if (await db.PlatformAdmins.Find(x => x.Email == email).AnyAsync())
                return Results.Conflict(new { message = "Email này đang dùng cho quản trị viên nền tảng; hãy dùng email khác cho chủ sở hữu tổ chức." });

            // Email đã có tài khoản tổ chức: thêm người đó làm Owner, giữ nguyên mật khẩu hiện tại.
            var owner = await db.Users.Find(x => x.Email == email).FirstOrDefaultAsync();
            var createdOwner = false;
            if (owner is null)
            {
                var ownerName = request.OwnerName?.Trim();
                if (string.IsNullOrWhiteSpace(ownerName) || ownerName.Length > 100
                    || string.IsNullOrWhiteSpace(request.OwnerPassword) || request.OwnerPassword.Length is < 12 or > 256)
                    return Results.BadRequest(new { message = "Chủ sở hữu mới cần họ tên (tối đa 100 ký tự) và mật khẩu tạm thời từ 12 đến 256 ký tự." });
                owner = new DeskUser { Email = email!, DisplayName = ownerName };
                owner.PasswordHash = hasher.HashPassword(owner, request.OwnerPassword);
                createdOwner = true;
            }

            var baseSlug = Slugs.Create(organizationName);
            if (string.IsNullOrEmpty(baseSlug)) baseSlug = "to-chuc";
            if (baseSlug.Length > 60) baseSlug = baseSlug[..60].Trim('-');
            var slug = baseSlug;
            for (var suffix = 2; await db.Organizations.Find(x => x.Slug == slug).AnyAsync(); suffix++)
                slug = $"{baseSlug}-{suffix}";

            if (createdOwner)
            {
                try
                {
                    await db.Users.InsertOneAsync(owner);
                }
                catch (MongoWriteException exception) when (exception.WriteError?.Category == ServerErrorCategory.DuplicateKey)
                {
                    return Results.Conflict(new { message = "Email chủ sở hữu vừa được tạo ở nơi khác. Hãy thử lại." });
                }
            }

            var organization = new DeskOrganization { Name = organizationName, Slug = slug, CreatedAt = DateTime.UtcNow };
            await db.Organizations.InsertOneAsync(organization);
            var roles = DefaultRoles.Create(organization.Id);
            await db.Roles.InsertManyAsync(roles);
            await db.Memberships.InsertOneAsync(new DeskMembership
            {
                OrganizationId = organization.Id,
                UserId = owner.Id,
                Department = "Ban điều hành",
                RoleIds = [roles.Single(r => r.Key == RoleKeys.Owner).Id]
            });

            await audit.WriteAsync(organization.Id, owner.Id, "organization.bootstrap", organization.Id);
            await WriteAuditAsync(db, actor, "organization.created", organization.Id,
                $"{organization.Name} · Owner: {owner.Email}{(createdOwner ? " (tài khoản mới)" : " (tài khoản có sẵn)")}");
            return Results.Created($"/api/platform/organizations/{organization.Id}", new
            {
                id = organization.Id,
                name = organization.Name,
                slug = organization.Slug,
                owner = new { name = owner.DisplayName, email = owner.Email },
                ownerCreated = createdOwner
            });
        });

        platform.MapGet("/administrators", async (ClaimsPrincipal principal, DeskDb db) =>
        {
            if (await ActiveAdminAsync(principal, db) is null) return Results.Forbid();
            var administrators = await db.PlatformAdmins.Find(FilterDefinition<PlatformAdmin>.Empty)
                .SortBy(x => x.CreatedAt)
                .ToListAsync();
            return Results.Ok(administrators.Select(AdminSummary));
        });

        platform.MapPost("/administrators", async (PlatformAdminCreateRequest request, ClaimsPrincipal principal,
            DeskDb db, PasswordHasher<PlatformAdmin> hasher) =>
        {
            var actor = await ActiveAdminAsync(principal, db);
            if (actor is null) return Results.Forbid();

            var email = request.Email?.Trim().ToLowerInvariant();
            var name = request.DisplayName?.Trim();
            if (!IsValidEmail(email) || string.IsNullOrWhiteSpace(name) || name.Length > 100
                || string.IsNullOrWhiteSpace(request.Password) || request.Password.Length is < 12 or > 256)
                return Results.BadRequest(new { message = "Nhập email hợp lệ, họ tên tối đa 100 ký tự và mật khẩu từ 12 đến 256 ký tự." });
            if (await db.Users.Find(x => x.Email == email).AnyAsync())
                return Results.Conflict(new { message = "Email này đã được dùng cho tài khoản tổ chức." });
            if (await db.PlatformAdmins.Find(x => x.Email == email).AnyAsync())
                return Results.Conflict(new { message = "Email này đã được dùng cho quản trị viên nền tảng." });

            var admin = new PlatformAdmin { Email = email!, DisplayName = name };
            admin.PasswordHash = hasher.HashPassword(admin, request.Password);
            try
            {
                await db.PlatformAdmins.InsertOneAsync(admin);
            }
            catch (MongoWriteException exception) when (exception.WriteError?.Category == ServerErrorCategory.DuplicateKey)
            {
                return Results.Conflict(new { message = "Email này đã được dùng cho quản trị viên nền tảng." });
            }

            await WriteAuditAsync(db, actor, "platform_admin.created", admin.Id, admin.Email);
            return Results.Created($"/api/platform/administrators/{admin.Id}", AdminSummary(admin));
        });

        platform.MapPatch("/administrators/{administratorId}/status", async (string administratorId,
            PlatformStatusRequest request, ClaimsPrincipal principal, DeskDb db) =>
        {
            var actor = await ActiveAdminAsync(principal, db);
            if (actor is null) return Results.Forbid();
            if (request.Status is not (ActiveStatus or SuspendedStatus)
                || string.IsNullOrWhiteSpace(request.Reason) || request.Reason.Trim().Length > 500)
                return Results.BadRequest(new { message = "Trạng thái không hợp lệ; lý do bắt buộc và tối đa 500 ký tự." });
            if (actor.Id == administratorId && request.Status == SuspendedStatus)
                return Results.Conflict(new { message = "Bạn không thể tự vô hiệu hóa tài khoản đang sử dụng." });

            var target = await db.PlatformAdmins.Find(x => x.Id == administratorId).FirstOrDefaultAsync();
            if (target is null) return Results.NotFound(new { message = "Không tìm thấy quản trị viên." });
            if (target.Status == request.Status) return Results.Ok(AdminSummary(target));
            if (request.Status == SuspendedStatus
                && await db.PlatformAdmins.CountDocumentsAsync(x => x.Status == ActiveStatus) <= 1)
                return Results.Conflict(new { message = "Không thể vô hiệu hóa quản trị viên hoạt động cuối cùng." });

            await db.PlatformAdmins.UpdateOneAsync(x => x.Id == administratorId,
                Builders<PlatformAdmin>.Update.Set(x => x.Status, request.Status));
            await WriteAuditAsync(db, actor, $"platform_admin.{request.Status}", administratorId, request.Reason.Trim());
            target.Status = request.Status!;
            return Results.Ok(AdminSummary(target));
        });

        platform.MapGet("/audit", async (int? limit, ClaimsPrincipal principal, DeskDb db) =>
        {
            if (await ActiveAdminAsync(principal, db) is null) return Results.Forbid();
            var entries = await db.PlatformAudits.Find(FilterDefinition<PlatformAuditLog>.Empty)
                .SortByDescending(x => x.CreatedAt)
                .Limit(Math.Clamp(limit ?? 200, 1, 200))
                .ToListAsync();
            var organizationIds = entries.Where(x => x.Action.StartsWith("organization.", StringComparison.Ordinal))
                .Select(x => x.TargetId).Distinct().ToArray();
            var administratorIds = entries.Where(x => x.Action.StartsWith("platform_admin.", StringComparison.Ordinal))
                .Select(x => x.TargetId).Distinct().ToArray();
            var organizations = organizationIds.Length == 0
                ? []
                : await db.Organizations.Find(x => organizationIds.Contains(x.Id))
                    .Project(x => new { x.Id, x.Name }).ToListAsync();
            var administrators = administratorIds.Length == 0
                ? []
                : await db.PlatformAdmins.Find(x => administratorIds.Contains(x.Id))
                    .Project(x => new { x.Id, x.DisplayName, x.Email }).ToListAsync();
            var organizationNames = organizations.ToDictionary(x => x.Id, x => x.Name);
            var administratorNames = administrators.ToDictionary(x => x.Id, x => $"{x.DisplayName} ({x.Email})");
            return Results.Ok(entries.Select(x => new
            {
                id = x.Id,
                actorEmail = x.ActorEmail,
                action = x.Action,
                targetName = x.Action.StartsWith("organization.", StringComparison.Ordinal)
                    ? organizationNames.GetValueOrDefault(x.TargetId, x.TargetId)
                    : administratorNames.GetValueOrDefault(x.TargetId, x.TargetId),
                details = x.Details,
                createdAt = x.CreatedAt
            }));
        });
    }

    private static async Task<PlatformAdmin?> ActiveAdminAsync(ClaimsPrincipal principal, DeskDb db)
    {
        var id = principal.GetUserId();
        return id is null
            ? null
            : await db.PlatformAdmins.Find(x => x.Id == id && x.Status == ActiveStatus).FirstOrDefaultAsync();
    }

    private static object AdminSummary(PlatformAdmin admin) => new
    {
        id = admin.Id,
        email = admin.Email,
        displayName = admin.DisplayName,
        status = admin.Status,
        createdAt = admin.CreatedAt
    };

    private static object CreateSession(PlatformAdmin admin, JwtOptions jwt) => new
    {
        accessToken = PlatformTokenFactory.Create(admin, jwt),
        tokenType = "Bearer",
        expiresIn = (int)jwt.Lifetime.TotalSeconds,
        administrator = AdminSummary(admin)
    };

    private static Task WriteAuditAsync(DeskDb db, PlatformAdmin actor, string action, string targetId, string details) =>
        db.PlatformAudits.InsertOneAsync(new PlatformAuditLog
        {
            ActorId = actor.Id,
            ActorEmail = actor.Email,
            Action = action,
            TargetId = targetId,
            Details = details.Length > 500 ? details[..500] : details
        });

    private static bool IsValidEmail(string? email) =>
        !string.IsNullOrWhiteSpace(email)
        && email.Length <= 254
        && System.Net.Mail.MailAddress.TryCreate(email, out var address)
        && string.Equals(address.Address, email, StringComparison.OrdinalIgnoreCase);

    private static bool SecretMatches(string expected, string? supplied)
    {
        var expectedBytes = Encoding.UTF8.GetBytes(expected);
        var suppliedBytes = Encoding.UTF8.GetBytes(supplied ?? "");
        return expectedBytes.Length == suppliedBytes.Length
            && CryptographicOperations.FixedTimeEquals(expectedBytes, suppliedBytes);
    }

    private sealed class OrganizationMembershipStats
    {
        [BsonId] public string Id { get; set; } = "";
        public int ActiveMembers { get; set; }
        public int SuspendedMembers { get; set; }
    }

    public sealed record PlatformBootstrapRequest(string? BootstrapToken, string? Email, string? DisplayName, string? Password);
    public sealed record PlatformLoginRequest(string? Email, string? Password, string? TwoFactorCode = null);
    public sealed record PlatformAdminCreateRequest(string? Email, string? DisplayName, string? Password);
    public sealed record PlatformChangePasswordRequest(string? CurrentPassword, string? NewPassword);
    public sealed record PlatformStatusRequest(string? Status, string? Reason);
    public sealed record PlatformOrganizationCreateRequest(string? Name, string? OwnerEmail, string? OwnerName, string? OwnerPassword);
}
