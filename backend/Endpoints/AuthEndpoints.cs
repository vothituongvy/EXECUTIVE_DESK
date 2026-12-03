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
            if (await TwoFactorGate.CheckUserAsync(db, user, request.TwoFactorCode) is { } challenge) return challenge;

            return await IssueSessionAsync(db, jwt, user, request.OrganizationId, remember: request.Remember == true);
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
                if (await TwoFactorGate.CheckAdminAsync(db, platformAdmin, request.TwoFactorCode) is { } adminChallenge)
                    return adminChallenge;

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
            if (await TwoFactorGate.CheckUserAsync(db, user, request.TwoFactorCode) is { } challenge) return challenge;

            return await IssueSessionAsync(db, jwt, user, request.OrganizationId, webLogin: true, remember: request.Remember == true);
        }).AllowAnonymous().RequireRateLimiting("auth");

        app.MapPost("/api/auth/change-password", async (ChangePasswordRequest request, ClaimsPrincipal principal,
            DeskDb db, PasswordHasher<DeskUser> hasher, SessionGuard sessions) =>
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
                Builders<DeskUser>.Update
                    .Set(x => x.PasswordHash, hasher.HashPassword(user, request.NewPassword))
                    .Set(x => x.MustChangePassword, false));
            if (updated.MatchedCount == 0)
                return Results.Conflict(new { message = "Mật khẩu đã thay đổi. Hãy thử lại." });
            // Đăng xuất mọi phiên đang mở (kể cả phiên hiện tại) để kẻ gian không dùng tiếp token cũ.
            await sessions.RevokeUserSessionsAsync(user.Id);

            return Results.Ok(new { message = "Mật khẩu đã được cập nhật. Vui lòng đăng nhập lại.", signedOut = true });
        }).RequireAuthorization("TenantUser").RequireRateLimiting("auth");

        // Quên mật khẩu: gửi liên kết đặt lại qua email. Luôn trả cùng một thông báo để không lộ email nào tồn tại.
        app.MapPost("/api/auth/forgot-password", async (ForgotPasswordRequest request, DeskDb db, EmailSender email,
            IConfiguration configuration) =>
        {
            if (!email.Enabled)
                return Results.Json(new { message = "Hệ thống chưa cấu hình gửi email. Hãy nhờ quản trị viên tổ chức đặt lại mật khẩu cho bạn." },
                    statusCode: StatusCodes.Status503ServiceUnavailable);
            var address = request.Email?.Trim().ToLowerInvariant();
            const string reply = "Nếu email có trong hệ thống, liên kết đặt lại mật khẩu đã được gửi. Hãy kiểm tra hộp thư (cả mục Spam).";
            if (string.IsNullOrWhiteSpace(address) || address.Length > 254) return Results.Ok(new { message = reply });

            var user = await db.Users.Find(x => x.Email == address).FirstOrDefaultAsync();
            if (user is null) return Results.Ok(new { message = reply });

            var token = Tokens.NewToken();
            await db.PasswordResets.InsertOneAsync(new PasswordReset
            {
                UserId = user.Id,
                TokenHash = Tokens.Hash(token),
                ExpiresAt = DateTime.UtcNow.AddMinutes(30)
            });
            var link = $"{AppLinks.WebUrl(configuration)}/?reset={Uri.EscapeDataString(token)}";
            await email.SendAsync(user.Email, user.DisplayName, "Đặt lại mật khẩu Executive Desk",
                EmailSender.Layout("Đặt lại mật khẩu",
                    $"<p>Chào {System.Net.WebUtility.HtmlEncode(user.DisplayName)},</p><p>Có yêu cầu đặt lại mật khẩu cho tài khoản Executive Desk của bạn. Liên kết có hiệu lực trong 30 phút.</p><p>Nếu bạn không yêu cầu, hãy bỏ qua email này.</p>",
                    "Đặt mật khẩu mới", link));
            return Results.Ok(new { message = reply });
        }).AllowAnonymous().RequireRateLimiting("auth");

        app.MapPost("/api/auth/reset-password", async (ResetPasswordRequest request, DeskDb db,
            PasswordHasher<DeskUser> hasher, SessionGuard sessions) =>
        {
            if (string.IsNullOrWhiteSpace(request.Token) || string.IsNullOrWhiteSpace(request.NewPassword))
                return Results.BadRequest(new { message = "Thiếu mã đặt lại hoặc mật khẩu mới." });
            if (request.NewPassword.Length is < 12 or > 256)
                return Results.BadRequest(new { message = "Mật khẩu mới cần từ 12 đến 256 ký tự." });
            var hash = Tokens.Hash(request.Token.Trim());
            var reset = await db.PasswordResets.Find(x => x.TokenHash == hash).FirstOrDefaultAsync();
            if (reset is null || reset.UsedAt is not null || reset.ExpiresAt <= DateTime.UtcNow)
                return Results.BadRequest(new { message = "Liên kết đặt lại mật khẩu không hợp lệ hoặc đã hết hạn. Hãy yêu cầu lại." });
            var claimed = await db.PasswordResets.UpdateOneAsync(x => x.Id == reset.Id && x.UsedAt == null,
                Builders<PasswordReset>.Update.Set(x => x.UsedAt, DateTime.UtcNow));
            if (claimed.ModifiedCount == 0)
                return Results.BadRequest(new { message = "Liên kết đặt lại mật khẩu đã được dùng." });

            var user = await db.Users.Find(x => x.Id == reset.UserId).FirstOrDefaultAsync();
            if (user is null) return Results.BadRequest(new { message = "Tài khoản không còn tồn tại." });
            await db.Users.UpdateOneAsync(x => x.Id == user.Id, Builders<DeskUser>.Update
                .Set(x => x.PasswordHash, hasher.HashPassword(user, request.NewPassword))
                .Set(x => x.MustChangePassword, false));
            await sessions.RevokeUserSessionsAsync(user.Id);
            return Results.Ok(new { message = "Đã đặt mật khẩu mới. Hãy đăng nhập bằng mật khẩu mới." });
        }).AllowAnonymous().RequireRateLimiting("auth");

        app.MapPost("/api/auth/switch-organization", async (SwitchOrganizationRequest request, ClaimsPrincipal principal, DeskDb db, JwtOptions jwt) =>
        {
            var userId = principal.GetUserId();
            if (userId is null || string.IsNullOrWhiteSpace(request.OrganizationId)) return Results.BadRequest();
            var user = await db.Users.Find(x => x.Id == userId).FirstOrDefaultAsync();
            if (user is null) return Results.Unauthorized();
            return await IssueSessionAsync(db, jwt, user, request.OrganizationId, strict: true,
                remember: principal.HasClaim(SessionGuard.RememberClaim, "1"));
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
                avatarUrl = user.AvatarUrl,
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

        // Hồ sơ cá nhân: mỗi người tự đổi tên hiển thị và ảnh đại diện.
        app.MapPatch("/api/me/profile", async (UpdateProfileRequest request, ClaimsPrincipal principal, DeskDb db) =>
        {
            var userId = principal.GetUserId();
            if (userId is null) return Results.Unauthorized();
            var update = new List<UpdateDefinition<DeskUser>>();
            string? name = null;
            if (request.DisplayName is not null)
            {
                name = request.DisplayName.Trim();
                if (name.Length is < 2 or > 100 || name.Any(char.IsControl))
                    return Results.BadRequest(new { message = "Tên hiển thị cần từ 2 đến 100 ký tự." });
                update.Add(Builders<DeskUser>.Update.Set(x => x.DisplayName, name));
            }
            if (request.Avatar is not null)
            {
                var avatar = request.Avatar.Trim();
                if (avatar.Length == 0)
                {
                    update.Add(Builders<DeskUser>.Update.Set(x => x.AvatarUrl, null));
                }
                else
                {
                    var allowed = avatar.StartsWith("data:image/jpeg;base64,", StringComparison.Ordinal)
                        || avatar.StartsWith("data:image/png;base64,", StringComparison.Ordinal)
                        || avatar.StartsWith("data:image/webp;base64,", StringComparison.Ordinal);
                    if (!allowed || avatar.Length > 200_000)
                        return Results.BadRequest(new { message = "Ảnh đại diện phải là JPG, PNG hoặc WebP và nhỏ hơn 150 KB." });
                    try
                    {
                        Convert.FromBase64String(avatar[(avatar.IndexOf(',') + 1)..]);
                    }
                    catch (FormatException)
                    {
                        return Results.BadRequest(new { message = "Ảnh đại diện không hợp lệ." });
                    }
                    update.Add(Builders<DeskUser>.Update.Set(x => x.AvatarUrl, avatar));
                }
            }
            if (update.Count == 0) return Results.BadRequest(new { message = "Không có thay đổi." });
            await db.Users.UpdateOneAsync(x => x.Id == userId, Builders<DeskUser>.Update.Combine(update));
            var user = await db.Users.Find(x => x.Id == userId).FirstOrDefaultAsync();
            return Results.Ok(new { name = user?.DisplayName, avatarUrl = user?.AvatarUrl });
        }).RequireAuthorization("TenantUser").WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(256 * 1024));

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
        string? organizationId, bool strict = false, bool webLogin = false, bool remember = false)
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
            TokenFactory.Create(user, chosen, jwt, remember),
            "Bearer",
            (int)(remember ? jwt.RememberLifetime : jwt.Lifetime).TotalSeconds,
            new SessionUser(user.Id, user.DisplayName, user.Email),
            chosen,
            organizations,
            user.MustChangePassword,
            remember);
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
        OrgSummary[] Organizations,
        bool MustChangePassword = false,
        bool Remember = false);
    public sealed record WebLoginResult(string AccountType, object Session);
}
