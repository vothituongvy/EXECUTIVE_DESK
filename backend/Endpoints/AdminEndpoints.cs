using System.Security.Claims;
using System.Net;
using System.Security.Cryptography;
using ExecutiveDesk.Api.Security;
using Microsoft.AspNetCore.Identity;
using MongoDB.Driver;
using static ExecutiveDesk.Api.Endpoints.Guards;

namespace ExecutiveDesk.Api.Endpoints;

/// <summary>Quản trị tổ chức: thành viên, lời mời, vai trò, ủy quyền, nhật ký.</summary>
public static class AdminEndpoints
{
    public static void MapAdminEndpoints(this WebApplication app)
    {
        var org = app.MapGroup("/api/organizations/{organizationId}").RequireAuthorization("TenantUser");

        // ───── Tổng quan quản trị ─────
        org.MapGet("/overview", async (string organizationId, ClaimsPrincipal principal, AccessControl access, DeskDb db) =>
        {
            var ctx = await access.ForRequestAsync(principal, organizationId);
            if (ctx is null) return NotMember();
            var scope = ctx.Scope("members.view");
            if (scope < DataScope.Department) return Denied();

            var members = await db.Memberships.Find(x => x.OrganizationId == organizationId).ToListAsync();
            if (scope == DataScope.Department) members = members.Where(m => m.Department == ctx.Department).ToList();
            var now = DateTime.UtcNow;
            var pendingInvites = await db.Invitations.CountDocumentsAsync(x =>
                x.OrganizationId == organizationId && x.AcceptedAt == null && x.RevokedAt == null && x.ExpiresAt > now);
            var activeDelegations = await db.Delegations.CountDocumentsAsync(x =>
                x.OrganizationId == organizationId && x.RevokedAt == null && x.StartsAt <= now && x.EndsAt > now);
            var roleCount = await db.Roles.CountDocumentsAsync(x => x.OrganizationId == organizationId);
            var membersWithoutRole = members.Count(m => m.Status == MemberStatuses.Active && m.RoleIds.Length == 0);

            return Results.Ok(new
            {
                scope = Grant.ScopeName(scope),
                memberCount = members.Count(m => m.Status == MemberStatuses.Active),
                suspendedCount = members.Count(m => m.Status == MemberStatuses.Suspended),
                guestCount = members.Count(m => m.Kind == MemberKinds.Guest),
                membersWithoutRole,
                pendingInvites,
                roleCount,
                activeDelegations,
                departments = members.GroupBy(m => string.IsNullOrEmpty(m.Department) ? "Chưa phân phòng ban" : m.Department)
                    .Select(g => new { name = g.Key, count = g.Count() }).OrderByDescending(x => x.count)
            });
        });

        // ───── Danh bạ: mọi thành viên (không phải khách) cần để chọn người giao việc / mời họp / người duyệt ─────
        org.MapGet("/directory", async (string organizationId, ClaimsPrincipal principal, AccessControl access, DeskDb db) =>
        {
            var ctx = await access.ForRequestAsync(principal, organizationId);
            if (ctx is null) return NotMember();
            if (ctx.IsGuest) return Denied("Khách không xem được danh bạ nội bộ.");

            var members = await db.Memberships.Find(x => x.OrganizationId == organizationId && x.Status == MemberStatuses.Active).ToListAsync();
            var names = await db.NamesAsync(members.Select(m => m.UserId));
            var avatars = await db.AvatarsAsync(members.Select(m => m.UserId));
            var roles = await db.Roles.Find(x => x.OrganizationId == organizationId).ToListAsync();
            var approverRoleIds = roles
                .Where(r => new EffectivePermissions(r.Permissions).Has("approvals.approve"))
                .Select(r => r.Id).ToHashSet();

            return Results.Ok(members
                .Where(m => m.Kind == MemberKinds.Member)
                .Select(m => new
                {
                    id = m.UserId,
                    name = names.GetValueOrDefault(m.UserId, ""),
                    avatarUrl = avatars.GetValueOrDefault(m.UserId),
                    department = m.Department,
                    position = m.Position,
                    canApprove = m.RoleIds.Any(approverRoleIds.Contains)
                })
                .OrderBy(x => x.name));
        });

        // ───── Thành viên ─────
        org.MapGet("/members", async (string organizationId, ClaimsPrincipal principal, AccessControl access, DeskDb db) =>
        {
            var ctx = await access.ForRequestAsync(principal, organizationId);
            if (ctx is null) return NotMember();
            var scope = ctx.Scope("members.view");
            if (scope < DataScope.Department) return Denied();

            var members = await db.Memberships.Find(x => x.OrganizationId == organizationId).ToListAsync();
            members = members.Where(m => CoversMember(scope, ctx, m)).ToList();
            var memberUserIds = members.Select(m => m.UserId).ToArray();
            var users = await db.Users.Find(x => memberUserIds.Contains(x.Id)).ToListAsync();
            var roles = (await db.Roles.Find(x => x.OrganizationId == organizationId).ToListAsync()).ToDictionary(r => r.Id);
            var names = users.ToDictionary(u => u.Id, u => u.DisplayName);

            return Results.Ok(members.Select(m =>
            {
                var user = users.FirstOrDefault(u => u.Id == m.UserId);
                return new
                {
                    id = m.UserId,
                    name = user?.DisplayName ?? "(không rõ)",
                    email = user?.Email ?? "",
                    avatarUrl = user?.AvatarUrl,
                    department = m.Department,
                    position = m.Position,
                    kind = m.Kind,
                    status = m.Status,
                    roleIds = m.RoleIds,
                    roles = m.RoleIds.Where(roles.ContainsKey).Select(id => roles[id].Name),
                    isOwner = m.RoleIds.Any(id => roles.TryGetValue(id, out var r) && r.Key == RoleKeys.Owner),
                    supports = m.SupportsUserIds.Select(id => new { id, name = names.GetValueOrDefault(id, "") }),
                    joinedAt = m.JoinedAt
                };
            }).OrderBy(x => x.name));
        });

        org.MapPatch("/members/{userId}", async (string organizationId, string userId, UpdateMemberRequest request,
            ClaimsPrincipal principal, AccessControl access, DeskDb db, AuditWriter audit, Notifier notifier) =>
        {
            var ctx = await access.ForRequestAsync(principal, organizationId);
            if (ctx is null) return NotMember();
            var target = await db.Memberships.Find(x => x.OrganizationId == organizationId && x.UserId == userId).FirstOrDefaultAsync();
            if (target is null) return Results.NotFound(new { message = "Không tìm thấy thành viên." });
            if (!CoversMember(ctx.Scope("members.update"), ctx, target)) return Denied();

            var ownerRole = await db.Roles.Find(x => x.OrganizationId == organizationId && x.Key == RoleKeys.Owner).FirstOrDefaultAsync();
            var targetIsOwner = ownerRole is not null && target.RoleIds.Contains(ownerRole.Id);
            if (targetIsOwner && !ctx.IsOwner) return Denied("Chỉ chủ sở hữu mới chỉnh sửa được chủ sở hữu khác.");

            var changes = new List<string>();
            if (request.Department is not null)
            {
                var department = Trim(request.Department, 80);
                // Quản trị cấp phòng ban không được chuyển người sang phòng ban khác.
                if (ctx.Scope("members.update") < DataScope.Organization && department != ctx.Department)
                    return Denied("Bạn chỉ quản lý được thành viên trong phòng ban của mình.");
                target.Department = department;
                changes.Add($"department={department}");
            }
            if (request.Position is not null) { target.Position = Trim(request.Position, 80); changes.Add("position"); }
            if (request.Status is not null)
            {
                if (request.Status is not (MemberStatuses.Active or MemberStatuses.Suspended)) return Invalid("Trạng thái không hợp lệ.");
                if (userId == ctx.UserId) return Invalid("Bạn không thể tự khóa tài khoản của mình.");
                if (targetIsOwner && request.Status == MemberStatuses.Suspended)
                    return Results.Conflict(new { message = "Không thể khóa chủ sở hữu. Hãy chuyển quyền sở hữu trước." });
                target.Status = request.Status;
                changes.Add($"status={request.Status}");
            }
            if (request.SupportsUserIds is not null)
            {
                var ids = request.SupportsUserIds.Where(x => !string.IsNullOrWhiteSpace(x) && x != userId).Distinct().Take(10).ToArray();
                var count = await db.Memberships.CountDocumentsAsync(x =>
                    x.OrganizationId == organizationId && ids.Contains(x.UserId) && x.Status == MemberStatuses.Active);
                if (count != ids.Length) return Invalid("Người được hỗ trợ phải là thành viên đang hoạt động.");
                target.SupportsUserIds = ids;
                changes.Add("supports");
            }

            await db.Memberships.ReplaceOneAsync(x => x.Id == target.Id, target);
            await access.InvalidateAsync(organizationId);
            await audit.WriteAsync(organizationId, ctx.UserId, "member.updated", userId, string.Join(", ", changes));
            await notifier.ToUsersAsync(organizationId, [userId], "permissions.changed", new { });
            return Results.Ok(new { userId, target.Department, target.Position, target.Status, target.SupportsUserIds });
        });

        org.MapPut("/members/{userId}/roles", async (string organizationId, string userId, AssignRolesRequest request,
            ClaimsPrincipal principal, AccessControl access, DeskDb db, AuditWriter audit, Notifier notifier) =>
        {
            var ctx = await access.ForRequestAsync(principal, organizationId);
            if (ctx is null) return NotMember();
            if (!ctx.Permissions.Has("members.manage", DataScope.Organization)) return Denied();
            var target = await db.Memberships.Find(x => x.OrganizationId == organizationId && x.UserId == userId).FirstOrDefaultAsync();
            if (target is null) return Results.NotFound(new { message = "Không tìm thấy thành viên." });
            if (request.RoleIds is null || request.RoleIds.Length > 20 || request.RoleIds.Any(string.IsNullOrWhiteSpace))
                return Invalid("Chọn tối đa 20 vai trò.");

            var requested = request.RoleIds.Distinct().ToArray();
            var selected = await db.Roles.Find(x => x.OrganizationId == organizationId && requested.Contains(x.Id)).ToListAsync();
            if (selected.Count != requested.Length) return Invalid("Có vai trò không thuộc tổ chức này.");

            var ownerRole = await db.Roles.Find(x => x.OrganizationId == organizationId && x.Key == RoleKeys.Owner).FirstOrDefaultAsync();
            var ownerId = ownerRole?.Id ?? "";
            var targetIsOwner = target.RoleIds.Contains(ownerId);
            var grantsOwner = requested.Contains(ownerId);

            // Chủ sở hữu được gán mọi vai trò. Người khác chỉ gán được vai trò mà bản thân "bao" được (theo phạm vi),
            // không động vào chủ sở hữu, và không tự nâng quyền cho chính mình.
            if (!ctx.IsOwner)
            {
                if (targetIsOwner || grantsOwner) return Denied("Chỉ chủ sở hữu mới gán hoặc gỡ vai trò Organization Owner.");
                if (userId == ctx.UserId) return Denied("Bạn không thể tự thay đổi vai trò của mình.");
                var unsafeRole = selected.FirstOrDefault(r => !target.RoleIds.Contains(r.Id) && !ctx.RolePermissions.CoversAll(r.Permissions));
                if (unsafeRole is not null)
                    return Denied($"Vai trò “{unsafeRole.Name}” có quyền vượt quá quyền của bạn.");
            }
            if (targetIsOwner && !grantsOwner)
            {
                var owners = await db.Memberships.CountDocumentsAsync(x =>
                    x.OrganizationId == organizationId && x.Status == MemberStatuses.Active && x.RoleIds.Contains(ownerId));
                if (owners <= 1) return Results.Conflict(new { message = "Tổ chức phải luôn có ít nhất một chủ sở hữu." });
            }

            target.RoleIds = requested;
            await db.Memberships.ReplaceOneAsync(x => x.Id == target.Id, target);
            await access.InvalidateAsync(organizationId);
            await audit.WriteAsync(organizationId, ctx.UserId, "member.roles.updated", userId, string.Join(", ", selected.Select(r => r.Name)));
            await notifier.ToUsersAsync(organizationId, [userId], "permissions.changed", new { });
            return Results.Ok(new { userId, roleIds = requested });
        });

        // ───── Lời mời ─────
        org.MapGet("/invitations", async (string organizationId, ClaimsPrincipal principal, AccessControl access, DeskDb db) =>
        {
            var ctx = await access.ForRequestAsync(principal, organizationId);
            if (ctx is null) return NotMember();
            var scope = ctx.Scope("members.create");
            if (scope < DataScope.Department) return Denied();
            var list = await db.Invitations.Find(x => x.OrganizationId == organizationId && x.AcceptedAt == null && x.RevokedAt == null)
                .SortByDescending(x => x.CreatedAt).Limit(100).ToListAsync();
            if (scope == DataScope.Department) list = list.Where(i => i.Department == ctx.Department).ToList();
            return Results.Ok(list.Select(i => new
            {
                i.Id, i.Email, i.DisplayName, i.Department, i.Position, i.Kind, i.ExpiresAt,
                expired = i.ExpiresAt <= DateTime.UtcNow
            }));
        });

        org.MapPost("/invitations", async (string organizationId, CreateInvitationRequest request, ClaimsPrincipal principal,
            AccessControl access, DeskDb db, AuditWriter audit, IConfiguration configuration, EmailSender mailer) =>
        {
            var ctx = await access.ForRequestAsync(principal, organizationId);
            if (ctx is null) return NotMember();
            var scope = ctx.Scope("members.create");
            if (scope < DataScope.Department) return Denied();

            var email = request.Email?.Trim().ToLowerInvariant();
            if (string.IsNullOrWhiteSpace(email) || !System.Net.Mail.MailAddress.TryCreate(email, out _) || email.Length > 254)
                return Invalid("Email không hợp lệ.");
            var department = Trim(request.Department, 80);
            if (scope == DataScope.Department && department != ctx.Department)
                return Denied("Bạn chỉ mời được thành viên vào phòng ban của mình.");
            var kind = request.Kind == MemberKinds.Guest ? MemberKinds.Guest : MemberKinds.Member;

            var roleIds = (request.RoleIds ?? []).Distinct().ToArray();
            var roles = await db.Roles.Find(x => x.OrganizationId == organizationId && roleIds.Contains(x.Id)).ToListAsync();
            if (roles.Count != roleIds.Length) return Invalid("Có vai trò không thuộc tổ chức này.");
            if (roles.Any(r => r.Key == RoleKeys.Owner)) return Invalid("Không mời trực tiếp làm chủ sở hữu. Hãy gán sau khi người đó tham gia.");
            if (!ctx.IsOwner && roles.Any(r => !ctx.RolePermissions.CoversAll(r.Permissions)))
                return Denied("Có vai trò vượt quá quyền của bạn.");

            var existingUser = await db.Users.Find(x => x.Email == email).FirstOrDefaultAsync();
            if (existingUser is not null && await db.Memberships.Find(x => x.OrganizationId == organizationId && x.UserId == existingUser.Id).AnyAsync())
                return Results.Conflict(new { message = "Người này đã là thành viên của tổ chức." });

            var token = Tokens.NewToken();
            var invitation = new DeskInvitation
            {
                OrganizationId = organizationId,
                Email = email,
                DisplayName = Trim(request.DisplayName, 100),
                Department = department,
                Position = Trim(request.Position, 80),
                Kind = kind,
                RoleIds = roleIds,
                TokenHash = Tokens.Hash(token),
                InvitedBy = ctx.UserId,
                ExpiresAt = DateTime.UtcNow.AddDays(7)
            };
            await db.Invitations.InsertOneAsync(invitation);
            await audit.WriteAsync(organizationId, ctx.UserId, "invitation.created", invitation.Id, email);

            // Có cấu hình gửi email (Gmail qua Apps Script) thì gửi email mời; luôn trả đường dẫn để người mời có thể gửi thủ công.
            var inviteUrl = $"{AppLinks.WebUrl(configuration)}/?invite={Uri.EscapeDataString(token)}";
            var emailSent = false;
            if (mailer.Enabled)
            {
                var organizationName = await db.Organizations.Find(x => x.Id == organizationId)
                    .Project(x => x.Name).FirstOrDefaultAsync() ?? "tổ chức";
                var inviterName = (await db.NamesAsync([ctx.UserId])).GetValueOrDefault(ctx.UserId, "");
                emailSent = await mailer.SendAsync(email, invitation.DisplayName, $"Lời mời tham gia {organizationName} trên Executive Desk",
                    EmailSender.Layout($"Lời mời tham gia {organizationName}",
                        $"<p>Chào {WebUtility.HtmlEncode(string.IsNullOrWhiteSpace(invitation.DisplayName) ? email : invitation.DisplayName)},</p>" +
                        $"<p>{WebUtility.HtmlEncode(inviterName)} mời bạn tham gia <b>{WebUtility.HtmlEncode(organizationName)}</b> trên Executive Desk. Lời mời có hiệu lực 7 ngày.</p>" +
                        (existingUser is null
                            ? "<p>Bấm nút bên dưới và đặt mật khẩu (tối thiểu 12 ký tự) để bắt đầu.</p>"
                            : "<p>Bạn đã có tài khoản: bấm nút bên dưới và nhập mật khẩu hiện tại để tham gia.</p>"),
                        "Tham gia ngay", inviteUrl));
            }
            return Results.Created($"/api/organizations/{organizationId}/invitations/{invitation.Id}", new
            {
                invitation.Id,
                invitation.Email,
                invitation.ExpiresAt,
                existingAccount = existingUser is not null,
                inviteUrl,
                emailSent
            });
        });

        org.MapDelete("/invitations/{invitationId}", async (string organizationId, string invitationId, ClaimsPrincipal principal,
            AccessControl access, DeskDb db, AuditWriter audit) =>
        {
            var ctx = await access.ForRequestAsync(principal, organizationId);
            if (ctx is null) return NotMember();
            var invitation = await db.Invitations.Find(x => x.OrganizationId == organizationId && x.Id == invitationId).FirstOrDefaultAsync();
            if (invitation is null) return Results.NotFound();
            if (!Covers(ctx.Scope("members.create"), ctx, invitation.Department, []) || ctx.Scope("members.create") < DataScope.Department)
                return Denied();
            await db.Invitations.UpdateOneAsync(x => x.Id == invitationId, Builders<DeskInvitation>.Update.Set(x => x.RevokedAt, DateTime.UtcNow));
            await audit.WriteAsync(organizationId, ctx.UserId, "invitation.revoked", invitationId, invitation.Email);
            return Results.NoContent();
        });

        // ───── Vai trò ─────
        org.MapGet("/permission-catalog", () => Results.Ok(new
        {
            adminModules = PermissionCatalog.AdminModules,
            businessModules = PermissionCatalog.BusinessModules,
            actions = PermissionCatalog.Actions,
            scopes = new[] { "own", "assigned", "department", "organization" }
        }));

        org.MapGet("/roles", async (string organizationId, ClaimsPrincipal principal, AccessControl access, DeskDb db) =>
        {
            var ctx = await access.ForRequestAsync(principal, organizationId);
            if (ctx is null) return NotMember();
            // Ai quản lý thành viên cũng cần xem danh sách vai trò để mời/gán.
            if (!ctx.Permissions.Has("roles.view", DataScope.Organization) && ctx.Scope("members.create") < DataScope.Department)
                return Denied();
            var roles = await db.Roles.Find(x => x.OrganizationId == organizationId).ToListAsync();
            var counts = (await db.Memberships.Find(x => x.OrganizationId == organizationId && x.Status == MemberStatuses.Active).ToListAsync())
                .SelectMany(m => m.RoleIds).GroupBy(x => x).ToDictionary(g => g.Key, g => g.Count());
            return Results.Ok(roles
                .OrderBy(r => r.Level switch { "organization" => 0, "department" => 1, _ => 2 })
                .Select(r => new
                {
                    r.Id, r.Key, r.Name, r.Description, r.Permissions, r.IsSystem, r.Level,
                    memberCount = counts.GetValueOrDefault(r.Id),
                    assignableByMe = ctx.IsOwner || (r.Key != RoleKeys.Owner && ctx.RolePermissions.CoversAll(r.Permissions))
                }));
        });

        org.MapPost("/roles", async (string organizationId, CreateRoleRequest request, ClaimsPrincipal principal,
            AccessControl access, DeskDb db, AuditWriter audit) =>
        {
            var ctx = await access.ForRequestAsync(principal, organizationId);
            if (ctx is null) return NotMember();
            if (!ctx.Permissions.Has("roles.manage", DataScope.Organization)) return Denied();
            var (error, name, permissions) = ValidateRole(request);
            if (error is not null) return Invalid(error);
            if (!ctx.IsOwner && !ctx.RolePermissions.CoversAll(permissions)) return Denied("Vai trò có quyền vượt quá quyền của bạn.");
            if (await db.Roles.Find(x => x.OrganizationId == organizationId && x.Name == name).AnyAsync())
                return Results.Conflict(new { message = "Đã có vai trò cùng tên." });

            var role = new DeskRole
            {
                OrganizationId = organizationId,
                Name = name,
                Description = Trim(request.Description, 500),
                Permissions = permissions,
                Level = permissions.Any(p => PermissionCatalog.AdminModules.Contains(p.TrimStart('!').Split('.')[0])) ? "organization" : "business"
            };
            await db.Roles.InsertOneAsync(role);
            await audit.WriteAsync(organizationId, ctx.UserId, "role.created", role.Id, role.Name);
            return Results.Created($"/api/organizations/{organizationId}/roles/{role.Id}", role);
        });

        org.MapPut("/roles/{roleId}", async (string organizationId, string roleId, CreateRoleRequest request,
            ClaimsPrincipal principal, AccessControl access, DeskDb db, AuditWriter audit, Notifier notifier) =>
        {
            var ctx = await access.ForRequestAsync(principal, organizationId);
            if (ctx is null) return NotMember();
            if (!ctx.Permissions.Has("roles.manage", DataScope.Organization)) return Denied();
            var role = await db.Roles.Find(x => x.OrganizationId == organizationId && x.Id == roleId).FirstOrDefaultAsync();
            if (role is null) return Results.NotFound(new { message = "Không tìm thấy vai trò." });
            if (role.Key == RoleKeys.Owner) return Results.Conflict(new { message = "Không chỉnh sửa vai trò chủ sở hữu." });

            var (error, name, permissions) = ValidateRole(request);
            if (error is not null) return Invalid(error);
            if (!ctx.IsOwner && (!ctx.RolePermissions.CoversAll(permissions) || !ctx.RolePermissions.CoversAll(role.Permissions)))
                return Denied("Bạn chỉ chỉnh được vai trò nằm trong phạm vi quyền của mình.");
            if (await db.Roles.Find(x => x.OrganizationId == organizationId && x.Id != roleId && x.Name == name).AnyAsync())
                return Results.Conflict(new { message = "Đã có vai trò cùng tên." });

            role.Name = role.IsSystem ? role.Name : name; // Giữ tên role mặc định để không gây nhầm lẫn.
            role.Description = Trim(request.Description, 500);
            role.Permissions = permissions;
            await db.Roles.ReplaceOneAsync(x => x.Id == roleId, role);
            await access.InvalidateAsync(organizationId);
            await audit.WriteAsync(organizationId, ctx.UserId, "role.updated", role.Id, role.Name);
            await notifier.ToOrganizationAsync(organizationId, "permissions.changed", new { });
            return Results.Ok(role);
        });

        org.MapDelete("/roles/{roleId}", async (string organizationId, string roleId, ClaimsPrincipal principal,
            AccessControl access, DeskDb db, AuditWriter audit) =>
        {
            var ctx = await access.ForRequestAsync(principal, organizationId);
            if (ctx is null) return NotMember();
            if (!ctx.Permissions.Has("roles.manage", DataScope.Organization)) return Denied();
            var role = await db.Roles.Find(x => x.OrganizationId == organizationId && x.Id == roleId).FirstOrDefaultAsync();
            if (role is null) return Results.NotFound();
            if (role.IsSystem) return Results.Conflict(new { message = "Không xóa được vai trò mặc định." });
            if (await db.Memberships.Find(x => x.OrganizationId == organizationId && x.RoleIds.Contains(roleId)).AnyAsync())
                return Results.Conflict(new { message = "Hãy gỡ vai trò này khỏi mọi thành viên trước khi xóa." });
            await db.Roles.DeleteOneAsync(x => x.Id == roleId);
            await audit.WriteAsync(organizationId, ctx.UserId, "role.deleted", roleId, role.Name);
            return Results.NoContent();
        });

        // ───── Đặt lại mật khẩu thành viên (quản trị viên tổ chức) ─────
        org.MapPost("/members/{userId}/reset-password", async (string organizationId, string userId, ClaimsPrincipal principal,
            AccessControl access, DeskDb db, AuditWriter audit, PasswordHasher<DeskUser> hasher, SessionGuard sessions,
            EmailSender mailer, IConfiguration configuration) =>
        {
            var ctx = await access.ForRequestAsync(principal, organizationId);
            if (ctx is null) return NotMember();
            if (!ctx.Permissions.Has("members.manage", DataScope.Organization))
                return Denied("Chỉ chủ sở hữu hoặc quản trị viên tổ chức mới đặt lại được mật khẩu.");
            if (userId == ctx.UserId) return Invalid("Hãy đổi mật khẩu của chính bạn trong Cài đặt.");

            var membership = await db.Memberships.Find(x => x.OrganizationId == organizationId && x.UserId == userId).FirstOrDefaultAsync();
            if (membership is null) return Results.NotFound(new { message = "Không tìm thấy thành viên." });
            var ownerRole = await db.Roles.Find(x => x.OrganizationId == organizationId && x.Key == RoleKeys.Owner).FirstOrDefaultAsync();
            if (ownerRole is not null && membership.RoleIds.Contains(ownerRole.Id) && !ctx.IsOwner)
                return Denied("Chỉ chủ sở hữu mới đặt lại được mật khẩu của chủ sở hữu khác.");
            // Tài khoản dùng chung nhiều tổ chức: không để quản trị viên của một tổ chức chiếm quyền tài khoản ở tổ chức khác.
            if (await db.Memberships.Find(x => x.UserId == userId && x.OrganizationId != organizationId).AnyAsync())
                return Results.Conflict(new { message = "Người này còn thuộc tổ chức khác nên không đặt lại mật khẩu từ đây được. Hãy hướng dẫn họ dùng \"Quên mật khẩu\" ở màn hình đăng nhập." });

            var user = await db.Users.Find(x => x.Id == userId).FirstOrDefaultAsync();
            if (user is null) return Results.NotFound(new { message = "Không tìm thấy tài khoản." });
            var temporary = TemporaryPassword();
            await db.Users.UpdateOneAsync(x => x.Id == userId, Builders<DeskUser>.Update
                .Set(x => x.PasswordHash, hasher.HashPassword(user, temporary))
                .Set(x => x.MustChangePassword, true)
                // Thường đặt lại vì mất quyền truy cập (kể cả mất điện thoại): tắt 2 lớp để người dùng bật lại.
                .Set(x => x.TotpEnabled, false)
                .Set(x => x.TotpSecret, null)
                .Set(x => x.TotpPendingSecret, null));
            await sessions.RevokeUserSessionsAsync(userId);
            await audit.WriteAsync(organizationId, ctx.UserId, "member.password_reset", userId, user.Email);

            var emailed = mailer.Enabled && await mailer.SendAsync(user.Email, user.DisplayName, "Mật khẩu tạm Executive Desk",
                EmailSender.Layout("Mật khẩu của bạn đã được đặt lại",
                    $"<p>Chào {WebUtility.HtmlEncode(user.DisplayName)},</p><p>Quản trị viên đã đặt lại mật khẩu Executive Desk của bạn.</p>" +
                    $"<p>Mật khẩu tạm: <b style=\"font-family:monospace;font-size:16px\">{WebUtility.HtmlEncode(temporary)}</b></p>" +
                    "<p>Khi đăng nhập, bạn sẽ được yêu cầu đặt mật khẩu mới.</p>",
                    "Đăng nhập", AppLinks.WebUrl(configuration)));
            return Results.Ok(new { temporaryPassword = temporary, emailed });
        });

        // ───── Nhật ký ─────
        org.MapGet("/audit-logs", async (string organizationId, ClaimsPrincipal principal, AccessControl access, DeskDb db) =>
        {
            var ctx = await access.ForRequestAsync(principal, organizationId);
            if (ctx is null) return NotMember();
            if (!ctx.Permissions.Has("audit.view", DataScope.Organization)) return Denied();
            var logs = await db.Audits.Find(x => x.OrganizationId == organizationId).SortByDescending(x => x.CreatedAt).Limit(200).ToListAsync();
            var names = await db.NamesAsync(logs.Select(l => l.ActorId).Concat(logs.Select(l => l.TargetId)));
            return Results.Ok(logs.Select(l => new
            {
                l.Id, l.Action, l.ActorId, l.TargetId, l.Details, l.CreatedAt,
                actorName = names.GetValueOrDefault(l.ActorId, "Hệ thống"),
                targetName = names.GetValueOrDefault(l.TargetId, "")
            }));
        });

        // ───── Ủy quyền tạm thời ─────
        org.MapGet("/delegations", async (string organizationId, ClaimsPrincipal principal, AccessControl access, DeskDb db) =>
        {
            var ctx = await access.ForRequestAsync(principal, organizationId);
            if (ctx is null) return NotMember();
            var seeAll = ctx.Permissions.Has("delegations.view", DataScope.Organization);
            var filter = Builders<DeskDelegation>.Filter.Eq(x => x.OrganizationId, organizationId);
            if (!seeAll)
                filter &= Builders<DeskDelegation>.Filter.Or(
                    Builders<DeskDelegation>.Filter.Eq(x => x.GrantorUserId, ctx.UserId),
                    Builders<DeskDelegation>.Filter.Eq(x => x.DelegateUserId, ctx.UserId));
            var list = await db.Delegations.Find(filter).SortByDescending(x => x.CreatedAt).Limit(200).ToListAsync();
            var names = await db.NamesAsync(list.Select(d => d.GrantorUserId).Concat(list.Select(d => d.DelegateUserId)));
            var now = DateTime.UtcNow;
            return Results.Ok(list.Select(d => new
            {
                d.Id, d.GrantorUserId, d.DelegateUserId, d.Permissions, d.Reason, d.StartsAt, d.EndsAt, d.RevokedAt,
                grantorName = names.GetValueOrDefault(d.GrantorUserId, ""),
                delegateName = names.GetValueOrDefault(d.DelegateUserId, ""),
                status = d.RevokedAt is not null ? "revoked" : d.EndsAt <= now ? "expired" : d.StartsAt > now ? "scheduled" : "active",
                direction = d.GrantorUserId == ctx.UserId ? "given" : d.DelegateUserId == ctx.UserId ? "received" : "other",
                canRevoke = d.RevokedAt is null && d.EndsAt > now
                    && (d.GrantorUserId == ctx.UserId || ctx.Permissions.Has("delegations.manage", DataScope.Organization))
            }));
        });

        // Những quyền tôi có thể ủy quyền: chỉ quyền nghiệp vụ, chỉ quyền đến từ role (không ủy quyền lại quyền được ủy quyền).
        org.MapGet("/delegations/options", async (string organizationId, ClaimsPrincipal principal, AccessControl access) =>
        {
            var ctx = await access.ForRequestAsync(principal, organizationId);
            if (ctx is null) return NotMember();
            if (ctx.IsGuest) return Results.Ok(Array.Empty<string>());
            return Results.Ok(ctx.RolePermissions.ToList()
                .Where(p => Grant.TryParse(p, out var g) && PermissionCatalog.IsDelegatable(g)
                    && !PermissionCatalog.MemberBaseline.Contains(p)));
        });

        org.MapPost("/delegations", async (string organizationId, CreateDelegationRequest request, ClaimsPrincipal principal,
            AccessControl access, DeskDb db, AuditWriter audit, Notifier notifier) =>
        {
            var ctx = await access.ForRequestAsync(principal, organizationId);
            if (ctx is null) return NotMember();
            if (ctx.IsGuest) return Denied();

            var startsAt = request.StartsAt.ToUniversalTime();
            var endsAt = request.EndsAt.ToUniversalTime();
            if (string.IsNullOrWhiteSpace(request.DelegateUserId) || request.Permissions is null || request.Permissions.Length == 0)
                return Invalid("Chọn người nhận và ít nhất một quyền.");
            if (request.DelegateUserId == ctx.UserId) return Invalid("Không thể tự ủy quyền cho chính mình.");
            if (endsAt <= DateTime.UtcNow || endsAt <= startsAt || endsAt - startsAt > TimeSpan.FromDays(30)
                || startsAt > DateTime.UtcNow.AddDays(60))
                return Invalid("Thời hạn ủy quyền không hợp lệ (tối đa 30 ngày).");

            var grants = new List<Grant>();
            foreach (var raw in request.Permissions)
            {
                if (!Grant.TryParse(raw, out var grant) || !PermissionCatalog.IsDelegatable(grant))
                    return Invalid($"Quyền “{raw}” không được phép ủy quyền.");
                if (!ctx.RolePermissions.Covers(grant)) return Denied($"Bạn không có quyền “{raw}” để ủy quyền.");
                grants.Add(grant);
            }

            var target = await db.ActiveMemberAsync(organizationId, request.DelegateUserId);
            if (target is null || target.Kind == MemberKinds.Guest)
                return Results.NotFound(new { message = "Người nhận phải là thành viên nội bộ đang hoạt động." });

            var delegation = new DeskDelegation
            {
                OrganizationId = organizationId,
                GrantorUserId = ctx.UserId,
                DelegateUserId = request.DelegateUserId,
                Permissions = grants.Select(g => g.ToString()).Distinct().ToArray(),
                Reason = Trim(request.Reason, 300),
                StartsAt = startsAt,
                EndsAt = endsAt
            };
            await db.Delegations.InsertOneAsync(delegation);
            await access.InvalidateAsync(organizationId);
            await audit.WriteAsync(organizationId, ctx.UserId, "delegation.created", delegation.Id, string.Join(", ", delegation.Permissions));
            await notifier.ToUsersAsync(organizationId, [request.DelegateUserId], "delegation.created",
                new { delegation.Id, delegation.Permissions, delegation.StartsAt, delegation.EndsAt });
            return Results.Created($"/api/organizations/{organizationId}/delegations/{delegation.Id}", new { delegation.Id });
        });

        org.MapDelete("/delegations/{delegationId}", async (string organizationId, string delegationId, ClaimsPrincipal principal,
            AccessControl access, DeskDb db, AuditWriter audit, Notifier notifier) =>
        {
            var ctx = await access.ForRequestAsync(principal, organizationId);
            if (ctx is null) return NotMember();
            var delegation = await db.Delegations.Find(x => x.OrganizationId == organizationId && x.Id == delegationId).FirstOrDefaultAsync();
            if (delegation is null) return Results.NotFound();
            if (delegation.GrantorUserId != ctx.UserId && !ctx.Permissions.Has("delegations.manage", DataScope.Organization))
                return Denied("Chỉ người cấp hoặc quản trị viên mới thu hồi được ủy quyền.");
            if (delegation.RevokedAt is not null) return Results.NoContent();

            await db.Delegations.UpdateOneAsync(x => x.Id == delegationId, Builders<DeskDelegation>.Update
                .Set(x => x.RevokedAt, DateTime.UtcNow).Set(x => x.RevokedBy, ctx.UserId));
            await access.InvalidateAsync(organizationId);
            await audit.WriteAsync(organizationId, ctx.UserId, "delegation.revoked", delegationId);
            await notifier.ToUsersAsync(organizationId, [delegation.DelegateUserId], "permissions.changed", new { });
            return Results.NoContent();
        });
    }

    private static (string? Error, string Name, string[] Permissions) ValidateRole(CreateRoleRequest request)
    {
        var name = Trim(request.Name, 80);
        if (name.Length < 2) return ("Tên vai trò cần 2–80 ký tự.", name, []);
        if ((request.Description?.Length ?? 0) > 500) return ("Mô tả tối đa 500 ký tự.", name, []);
        var raw = request.Permissions ?? [];
        var invalid = raw.FirstOrDefault(p => !PermissionCatalog.AllowsCustomRole(p));
        if (invalid is not null) return ($"Quyền “{invalid}” không hợp lệ.", name, []);
        var permissions = PermissionCatalog.Normalize(raw);
        if (permissions.Length is 0 or > 150) return ("Vai trò cần từ 1 đến 150 quyền.", name, []);
        return (null, name, permissions);
    }

    private const string PasswordAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnpqrstuvwxyz23456789";

    /// <summary>Mật khẩu tạm 14 ký tự, bỏ các ký tự dễ nhầm (0/O, 1/l/I).</summary>
    private static string TemporaryPassword() =>
        string.Concat(Enumerable.Range(0, 14).Select(_ => PasswordAlphabet[RandomNumberGenerator.GetInt32(PasswordAlphabet.Length)]));
}
