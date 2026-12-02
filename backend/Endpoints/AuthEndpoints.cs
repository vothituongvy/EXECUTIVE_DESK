using System.Security.Claims;
using System.Text;
using ExecutiveDesk.Api.Security;
using Microsoft.AspNetCore.Identity;
using MongoDB.Driver;

namespace ExecutiveDesk.Api.Endpoints;

public static class AuthEndpoints
{
    public static void MapAuthEndpoints(this WebApplication app)
    {
        // Đăng nhập: không bắt người dùng nhập mã tổ chức.
        // Trả token cho tổ chức dùng gần nhất (hoặc tổ chức được chọn) + danh sách tổ chức để chuyển đổi.
        app.MapPost("/api/auth/login", async (LoginRequest request, DeskDb db, PasswordHasher<DeskUser> hasher, JwtOptions jwt) =>
        {
            if (string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrWhiteSpace(request.Password))
                return Results.BadRequest(new { message = "Vui lòng nhập email và mật khẩu." });

            var email = request.Email.Trim().ToLowerInvariant();
            if (await db.PlatformAdmins.Find(x => x.Email == email).AnyAsync())
                return Results.Json(new { message = "Email hoặc mật khẩu không đúng." }, statusCode: 401);
            var user = await db.Users.Find(x => x.Email == email).FirstOrDefaultAsync();
            if (user is null || string.IsNullOrEmpty(user.PasswordHash)
                || hasher.VerifyHashedPassword(user, user.PasswordHash, request.Password) == PasswordVerificationResult.Failed)
                return Results.Json(new { message = "Email hoặc mật khẩu không đúng." }, statusCode: 401);

            return await IssueSessionAsync(db, jwt, user, request.OrganizationId);
        }).AllowAnonymous().RequireRateLimiting("auth");

        // Web tự định tuyến đến không gian phù hợp sau khi kiểm tra email/mật khẩu.
        app.MapPost("/api/auth/web-login", async (LoginRequest request, DeskDb db,
            PasswordHasher<DeskUser> userHasher, PasswordHasher<PlatformAdmin> adminHasher, JwtOptions jwt) =>
        {
            if (string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrWhiteSpace(request.Password))
                return Results.BadRequest(new { message = "Vui lòng nhập email và mật khẩu." });

            var email = request.Email.Trim().ToLowerInvariant();
            var platformAdmin = await db.PlatformAdmins.Find(x => x.Email == email).FirstOrDefaultAsync();
            if (platformAdmin is not null)
            {
                if (platformAdmin.Status != "active" || string.IsNullOrEmpty(platformAdmin.PasswordHash)
                    || adminHasher.VerifyHashedPassword(platformAdmin, platformAdmin.PasswordHash, request.Password) == PasswordVerificationResult.Failed)
                    return Results.Json(new { message = "Email hoặc mật khẩu không đúng." }, statusCode: 401);

                var platformSession = new
                {
                    accessToken = PlatformTokenFactory.Create(platformAdmin, jwt),
                    tokenType = "Bearer",
                    expiresIn = (int)jwt.Lifetime.TotalSeconds,
                    administrator = new
                    {
                        id = platformAdmin.Id,
                        email = platformAdmin.Email,
                        displayName = platformAdmin.DisplayName,
                        status = platformAdmin.Status,
                        createdAt = platformAdmin.CreatedAt
                    }
                };
                return Results.Ok(new WebLoginResult("platform", platformSession));
            }

            var user = await db.Users.Find(x => x.Email == email).FirstOrDefaultAsync();
            if (user is null || string.IsNullOrEmpty(user.PasswordHash)
                || userHasher.VerifyHashedPassword(user, user.PasswordHash, request.Password) == PasswordVerificationResult.Failed)
                return Results.Json(new { message = "Email hoặc mật khẩu không đúng." }, statusCode: 401);

            return await IssueSessionAsync(db, jwt, user, request.OrganizationId, webLogin: true);
        }).AllowAnonymous().RequireRateLimiting("auth");

        app.MapPost("/api/auth/change-password", async (ChangePasswordRequest request, ClaimsPrincipal principal,
            DeskDb db, PasswordHasher<DeskUser> hasher) =>
        {
            var userId = principal.GetUserId();
            if (userId is null) return Results.Unauthorized();
            if (string.IsNullOrWhiteSpace(request.CurrentPassword) || request.CurrentPassword.Length > 256
                || string.IsNullOrWhiteSpace(request.NewPassword))
                return Results.BadRequest(new { message = "Vui lòng nhập mật khẩu hiện tại và mật khẩu mới." });
            if (request.NewPassword.Length is < 12 or > 256)
                return Results.BadRequest(new { message = "Mật khẩu mới cần từ 12 đến 256 ký tự." });
            if (request.CurrentPassword == request.NewPassword)
                return Results.BadRequest(new { message = "Mật khẩu mới phải khác mật khẩu hiện tại." });

            var user = await db.Users.Find(x => x.Id == userId).FirstOrDefaultAsync();
            if (user is null || string.IsNullOrEmpty(user.PasswordHash)) return Results.Unauthorized();
            if (hasher.VerifyHashedPassword(user, user.PasswordHash, request.CurrentPassword) == PasswordVerificationResult.Failed)
                return Results.BadRequest(new { message = "Mật khẩu hiện tại không đúng." });

            var updated = await db.Users.UpdateOneAsync(
                x => x.Id == userId && x.PasswordHash == user.PasswordHash,
                Builders<DeskUser>.Update.Set(x => x.PasswordHash, hasher.HashPassword(user, request.NewPassword)));
            if (updated.MatchedCount == 0)
                return Results.Conflict(new { message = "Mật khẩu đã thay đổi. Hãy thử lại." });

            return Results.Ok(new { message = "Mật khẩu đã được cập nhật." });
        }).RequireAuthorization("TenantUser").RequireRateLimiting("auth");

        app.MapPost("/api/auth/switch-organization", async (SwitchOrganizationRequest request, ClaimsPrincipal principal, DeskDb db, JwtOptions jwt) =>
        {
            var userId = principal.GetUserId();
            if (userId is null || string.IsNullOrWhiteSpace(request.OrganizationId)) return Results.BadRequest();
            var user = await db.Users.Find(x => x.Id == userId).FirstOrDefaultAsync();
            if (user is null) return Results.Unauthorized();
            return await IssueSessionAsync(db, jwt, user, request.OrganizationId, strict: true);
        }).RequireAuthorization("TenantUser");

        app.MapGet("/api/organizations", async (ClaimsPrincipal principal, DeskDb db) =>
        {
            var userId = principal.GetUserId();
            if (userId is null) return Results.Unauthorized();
            return Results.Ok(await OrganizationsOfAsync(db, userId));
        }).RequireAuthorization("TenantUser");

        // Hồ sơ người dùng trong tổ chức hiện tại: quyền hiệu lực, role, ủy quyền đang nhận.
        app.MapGet("/api/me", async (ClaimsPrincipal principal, DeskDb db, AccessControl access) =>
        {
            var userId = principal.GetUserId();
            var organizationId = principal.GetOrganizationId();
            if (userId is null || organizationId is null) return Results.Unauthorized();
            var ctx = await access.ForUserAsync(userId, organizationId);
            if (ctx is null) return Results.Json(new { message = "Bạn không còn là thành viên hoạt động của tổ chức này." }, statusCode: 403);

            var user = await db.Users.Find(x => x.Id == userId).FirstOrDefaultAsync();
            var organization = await db.Organizations.Find(x => x.Id == organizationId).FirstOrDefaultAsync();
            var membership = await db.ActiveMemberAsync(organizationId, userId);
            if (user is null || organization is null || membership is null) return Results.Unauthorized();
            var roles = await db.Roles.Find(x => x.OrganizationId == organizationId && membership.RoleIds.Contains(x.Id)).ToListAsync();
            var names = await db.NamesAsync(ctx.SupportsUserIds.Concat(ctx.Delegated.Select(d => d.GrantorUserId)));

            return Results.Ok(new
            {
                id = user.Id,
                name = user.DisplayName,
                email = user.Email,
                organizationId,
                organizationName = organization.Name,
                department = membership.Department,
                position = membership.Position,
                kind = membership.Kind,
                roles = roles.Select(r => new { r.Id, r.Key, r.Name, r.Level }),
                isOwner = ctx.IsOwner,
                permissions = ctx.Permissions.ToList(),
                supports = ctx.SupportsUserIds.Select(id => new { id, name = names.GetValueOrDefault(id, "") }),
                delegatedToMe = ctx.Delegated
                    .GroupBy(d => d.GrantorUserId)
                    .Select(g => new { grantorId = g.Key, grantorName = names.GetValueOrDefault(g.Key, ""), permissions = g.Select(x => x.Permission) })
            });
        }).RequireAuthorization("TenantUser");

        // Chấp nhận lời mời: người mới đặt mật khẩu; người đã có tài khoản xác nhận bằng mật khẩu hiện tại.
        app.MapPost("/api/auth/invitations/accept", async (AcceptInvitationRequest request, DeskDb db,
            PasswordHasher<DeskUser> hasher, JwtOptions jwt, AuditWriter audit, AccessControl access) =>
        {
            if (string.IsNullOrWhiteSpace(request.Token) || string.IsNullOrWhiteSpace(request.Password))
                return Results.BadRequest(new { message = "Thiếu mã mời hoặc mật khẩu." });
            var hash = Tokens.Hash(request.Token.Trim());
            var invitation = await db.Invitations.Find(x => x.TokenHash == hash).FirstOrDefaultAsync();
            if (invitation is null || invitation.AcceptedAt is not null || invitation.RevokedAt is not null
                || invitation.ExpiresAt <= DateTime.UtcNow)
                return Results.BadRequest(new { message = "Lời mời không hợp lệ hoặc đã hết hạn." });
            if (await db.PlatformAdmins.Find(x => x.Email == invitation.Email.ToLowerInvariant()).AnyAsync())
                return Results.Conflict(new { message = "Email này dành cho quản trị viên nền tảng, không thể tham gia tổ chức bằng cùng tài khoản." });

            var user = await db.Users.Find(x => x.Email == invitation.Email).FirstOrDefaultAsync();
            if (user is null)
            {
                if (request.Password.Length is < 12 or > 256)
                    return Results.BadRequest(new { message = "Mật khẩu cần tối thiểu 12 ký tự." });
                user = new DeskUser
                {
                    Email = invitation.Email,
                    DisplayName = string.IsNullOrWhiteSpace(request.DisplayName) ? invitation.DisplayName : request.DisplayName.Trim()
                };
                user.PasswordHash = hasher.HashPassword(user, request.Password);
                await db.Users.InsertOneAsync(user);
            }
            else if (hasher.VerifyHashedPassword(user, user.PasswordHash, request.Password) == PasswordVerificationResult.Failed)
            {
                return Results.Json(new { message = "Email này đã có tài khoản. Hãy nhập đúng mật khẩu hiện tại để tham gia tổ chức." }, statusCode: 401);
            }

            var existing = await db.Memberships.Find(x => x.OrganizationId == invitation.OrganizationId && x.UserId == user.Id).FirstOrDefaultAsync();
            if (existing is null)
            {
                await db.Memberships.InsertOneAsync(new DeskMembership
                {
                    OrganizationId = invitation.OrganizationId,
                    UserId = user.Id,
                    Department = invitation.Department,
                    Position = invitation.Position,
                    Kind = invitation.Kind,
                    RoleIds = invitation.RoleIds
                });
            }
            await db.Invitations.UpdateOneAsync(x => x.Id == invitation.Id,
                Builders<DeskInvitation>.Update.Set(x => x.AcceptedAt, DateTime.UtcNow));
            await audit.WriteAsync(invitation.OrganizationId, user.Id, "invitation.accepted", invitation.Id, invitation.Email);
            await access.InvalidateAsync(invitation.OrganizationId);
            return await IssueSessionAsync(db, jwt, user, invitation.OrganizationId, strict: true);
        }).AllowAnonymous().RequireRateLimiting("auth");

        app.MapPost("/api/auth/bootstrap", async (BootstrapRequest request, DeskDb db, PasswordHasher<DeskUser> hasher,
            IConfiguration configuration, AuditWriter audit) =>
        {
            var bootstrapToken = configuration["Bootstrap:Token"];
            if (string.IsNullOrWhiteSpace(bootstrapToken)
                || !System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(
                    Encoding.UTF8.GetBytes(bootstrapToken), Encoding.UTF8.GetBytes(request.BootstrapToken ?? "")))
                return Results.NotFound();
            if (await db.Users.CountDocumentsAsync(FilterDefinition<DeskUser>.Empty) > 0) return Results.NotFound();

            var emailInput = request.Email?.Trim();
            if (string.IsNullOrWhiteSpace(emailInput) || !System.Net.Mail.MailAddress.TryCreate(emailInput, out _)
                || string.IsNullOrWhiteSpace(request.Password) || request.Password.Length is < 12 or > 256
                || string.IsNullOrWhiteSpace(request.DisplayName) || request.DisplayName.Trim().Length > 100
                || string.IsNullOrWhiteSpace(request.OrganizationName) || request.OrganizationName.Trim().Length > 120)
                return Results.BadRequest(new { message = "Email hợp lệ, mật khẩu ≥ 12 ký tự, họ tên và tên tổ chức là bắt buộc." });
            var normalizedEmail = emailInput!.ToLowerInvariant();
            if (await db.PlatformAdmins.Find(x => x.Email == normalizedEmail).AnyAsync())
                return Results.Conflict(new { message = "Email này đã được dùng cho quản trị viên nền tảng." });

            var organization = new DeskOrganization
            {
                Name = request.OrganizationName.Trim(),
                Slug = Slugs.Create(request.OrganizationName),
                CreatedAt = DateTime.UtcNow
            };
            await db.Organizations.InsertOneAsync(organization);
            var user = new DeskUser { Email = normalizedEmail, DisplayName = request.DisplayName.Trim() };
            user.PasswordHash = hasher.HashPassword(user, request.Password);
            await db.Users.InsertOneAsync(user);

            var roles = DefaultRoles.Create(organization.Id);
            await db.Roles.InsertManyAsync(roles);
            await db.Memberships.InsertOneAsync(new DeskMembership
            {
                OrganizationId = organization.Id,
                UserId = user.Id,
                Department = "Ban điều hành",
                RoleIds = [roles.Single(r => r.Key == RoleKeys.Owner).Id]
            });
            await audit.WriteAsync(organization.Id, user.Id, "organization.bootstrap", organization.Id);
            return Results.Created($"/api/organizations/{organization.Id}", new { organization.Id, organization.Name });
        }).AllowAnonymous().RequireRateLimiting("auth");

        // Chỉ Development: danh sách tài khoản demo để thử giao diện theo từng vai trò.
        app.MapGet("/api/demo/accounts", (IWebHostEnvironment env, IConfiguration configuration) =>
            env.IsDevelopment() && configuration.GetValue("Demo:Enabled", true)
                ? Results.Ok(new { password = DevelopmentDemoSeeder.Password, accounts = DevelopmentDemoSeeder.Personas })
                : Results.NotFound()).AllowAnonymous();
    }

    public sealed record OrgSummary(string Id, string Name, string Slug, string Department);

    private static async Task<OrgSummary[]> OrganizationsOfAsync(DeskDb db, string userId)
    {
        var memberships = await db.Memberships.Find(x => x.UserId == userId && x.Status == MemberStatuses.Active).ToListAsync();
        var ids = memberships.Select(x => x.OrganizationId).ToArray();
        var organizations = await db.Organizations.Find(x => ids.Contains(x.Id) && x.Status != "suspended").ToListAsync();
        return organizations
            .Select(o => new OrgSummary(o.Id, o.Name, o.Slug, memberships.First(m => m.OrganizationId == o.Id).Department))
            .OrderBy(o => o.Name)
            .ToArray();
    }

    private static async Task<IResult> IssueSessionAsync(DeskDb db, JwtOptions jwt, DeskUser user,
        string? organizationId, bool strict = false, bool webLogin = false)
    {
        var organizations = await OrganizationsOfAsync(db, user.Id);
        if (organizations.Length == 0)
            return Results.Json(new { message = "Tài khoản chưa thuộc tổ chức nào đang hoạt động. Hãy liên hệ quản trị viên." }, statusCode: 403);

        var ids = organizations.Select(o => o.Id).ToArray();
        string chosen;
        if (!string.IsNullOrWhiteSpace(organizationId) && ids.Contains(organizationId)) chosen = organizationId;
        else if (strict) return Results.Json(new { message = "Bạn không phải thành viên của tổ chức này." }, statusCode: 403);
        else if (user.LastOrganizationId is not null && ids.Contains(user.LastOrganizationId)) chosen = user.LastOrganizationId;
        else chosen = ids[0];

        if (user.LastOrganizationId != chosen)
            await db.Users.UpdateOneAsync(x => x.Id == user.Id, Builders<DeskUser>.Update.Set(x => x.LastOrganizationId, chosen));

        var session = new OrganizationSession(
            TokenFactory.Create(user, chosen, jwt),
            "Bearer",
            (int)jwt.Lifetime.TotalSeconds,
            new SessionUser(user.Id, user.DisplayName, user.Email),
            chosen,
            organizations);
        if (webLogin) return Results.Ok(new WebLoginResult("organization", session));
        return Results.Ok(session);
    }

    public sealed record SessionUser(string Id, string Name, string Email);
    public sealed record OrganizationSession(
        string AccessToken,
        string TokenType,
        int ExpiresIn,
        SessionUser User,
        string OrganizationId,
        OrgSummary[] Organizations);
    public sealed record WebLoginResult(string AccountType, object Session);
}
