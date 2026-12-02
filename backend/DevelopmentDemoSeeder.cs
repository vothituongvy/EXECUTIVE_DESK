using ExecutiveDesk.Api.Security;
using Microsoft.AspNetCore.Identity;
using MongoDB.Driver;

namespace ExecutiveDesk.Api;

/// <summary>
/// Nâng cấp role mặc định của các tổ chức đã tạo từ phiên bản cũ (chưa có Key, Owner dùng "*").
/// Chạy mỗi lần khởi động, an toàn khi chạy lặp lại.
/// </summary>
public static class DefaultRoleMigrator
{
    public static async Task UpgradeAsync(DeskDb db)
    {
        var legacy = await db.Roles.Find(x => x.Key == null && x.IsSystem).ToListAsync();
        foreach (var group in legacy.GroupBy(r => r.OrganizationId))
        {
            var defaults = DefaultRoles.Create(group.Key).ToDictionary(r => r.Name, StringComparer.OrdinalIgnoreCase);
            foreach (var role in group)
            {
                if (defaults.TryGetValue(role.Name, out var current))
                {
                    role.Key = current.Key;
                    role.Description = current.Description;
                    role.Permissions = current.Permissions;
                    role.Level = current.Level;
                }
                else
                {
                    // Role mặc định cũ đã bị gộp (VD: "Manager" trùng "Department Manager") → chuyển thành role tùy chỉnh.
                    role.IsSystem = false;
                    role.Permissions = PermissionCatalog.Normalize(role.Permissions);
                }
                await db.Roles.ReplaceOneAsync(x => x.Id == role.Id, role);
            }

            // Bổ sung role mặc định còn thiếu.
            var existingNames = (await db.Roles.Find(x => x.OrganizationId == group.Key).ToListAsync())
                .Select(r => r.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var missing = defaults.Values.Where(r => !existingNames.Contains(r.Name)).ToArray();
            if (missing.Length > 0) await db.Roles.InsertManyAsync(missing);
        }
    }
}

public static class DevelopmentDemoSeeder
{
    public const string Password = "DemoDesk2026!";
    private const string OrganizationName = "Executive Desk Demo";
    private const string OrganizationSlug = "executive-desk-demo";

    public sealed record Persona(string Email, string Name, string Department, string Position, string[] Roles, string Description,
        string Kind = MemberKinds.Member);

    /// <summary>Mỗi persona đại diện một kiểu người dùng để thử giao diện. Đăng nhập bằng cùng mật khẩu demo.</summary>
    public static readonly Persona[] Personas =
    [
        new("demo@executivedesk.local", "Demo Admin", "Ban điều hành", "Quản trị hệ thống nội bộ", [RoleKeys.Owner],
            "Chủ sở hữu: cấu hình tổ chức, thành viên, vai trò. Không xem dữ liệu nghiệp vụ."),
        new("minh.tran@example.test", "Minh Trần", "Ban điều hành", "Tổng giám đốc", [RoleKeys.Ceo],
            "CEO: giao việc, duyệt đề xuất, theo dõi toàn tổ chức."),
        new("mai.pham@example.test", "Mai Phạm", "Ban điều hành", "Trợ lý Tổng giám đốc", [RoleKeys.Assistant],
            "Trợ lý: quản lý lịch, tạo việc thay CEO, theo dõi cam kết."),
        new("bao.nguyen@example.test", "Bảo Nguyễn", "Ban điều hành", "Thư ký", [RoleKeys.Secretary],
            "Thư ký: đặt lịch họp toàn tổ chức, biên bản."),
        new("hoa.ly@example.test", "Hoa Lý", "Kinh doanh", "Phó Tổng giám đốc", [RoleKeys.Deputy],
            "Phó GĐ: đang được CEO ủy quyền duyệt thay trong 5 ngày."),
        new("linh.vo@example.test", "Linh Võ", "Kinh doanh", "Trưởng phòng Kinh doanh", [RoleKeys.DeptManager],
            "Trưởng phòng: giao việc, duyệt đề xuất trong phòng."),
        new("huy.le@example.test", "Huy Lê", "Kinh doanh", "Trưởng nhóm", [RoleKeys.TeamLeader],
            "Trưởng nhóm: phân công, theo dõi tiến độ."),
        new("khanh.do@example.test", "Khánh Đỗ", "Kinh doanh", "Nhân viên kinh doanh", [RoleKeys.Employee],
            "Nhân viên: nhận việc, cập nhật tiến độ, gửi đề xuất."),
        new("thao.bui@example.test", "Thảo Bùi", "Công nghệ", "Quản trị phòng Công nghệ", [RoleKeys.DeptAdmin, RoleKeys.Specialist],
            "Hai vai trò: quản trị thành viên phòng + chuyên viên."),
        new("an.hoang@example.test", "An Hoàng", "Công nghệ", "Chuyên viên", [RoleKeys.Specialist],
            "Chuyên viên: xử lý chuyên môn."),
        new("quynh.dang@example.test", "Quỳnh Đặng", "Tài chính", "Trưởng phòng Tài chính", [RoleKeys.DeptManager],
            "Trưởng phòng Tài chính."),
        new("tuan.pham@example.test", "Tuấn Phạm", "Kiểm soát", "Kiểm toán nội bộ", [RoleKeys.OrgAuditor],
            "Kiểm toán: chỉ đọc nhật ký và lịch sử phân quyền."),
        new("lan.partner@example.test", "Lan (Đối tác)", "", "Đối tác ABC", [RoleKeys.Guest],
            "Khách: chỉ thấy cuộc họp được mời.", MemberKinds.Guest)
    ];

    public static async Task SeedAsync(DeskDb db, PasswordHasher<DeskUser> hasher)
    {
        var organization = await db.Organizations.Find(x => x.Slug == OrganizationSlug).FirstOrDefaultAsync();
        if (organization is null)
        {
            organization = new DeskOrganization { Name = OrganizationName, Slug = OrganizationSlug, CreatedAt = DateTime.UtcNow };
            await db.Organizations.InsertOneAsync(organization);
        }
        var orgId = organization.Id;

        var existingNames = (await db.Roles.Find(x => x.OrganizationId == orgId).ToListAsync())
            .Select(x => x.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var missingRoles = DefaultRoles.Create(orgId).Where(x => !existingNames.Contains(x.Name)).ToArray();
        if (missingRoles.Length > 0) await db.Roles.InsertManyAsync(missingRoles);
        var roleByKey = (await db.Roles.Find(x => x.OrganizationId == orgId && x.Key != null).ToListAsync())
            .ToDictionary(x => x.Key!);

        var users = new Dictionary<string, DeskUser>();
        foreach (var persona in Personas)
            users[persona.Email] = await EnsureUserAsync(db, hasher, persona.Email, persona.Name);

        foreach (var persona in Personas)
        {
            var supports = persona.Email is "mai.pham@example.test" or "bao.nguyen@example.test"
                ? new[] { users["minh.tran@example.test"].Id }
                : Array.Empty<string>();
            await EnsureMembershipAsync(db, orgId, users[persona.Email].Id, persona,
                persona.Roles.Select(k => roleByKey[k].Id).ToArray(), supports);
        }

        string U(string email) => users[email].Id;
        var now = DateTime.UtcNow;

        var ceoId = U("minh.tran@example.test");
        if (await db.Delegations.CountDocumentsAsync(x => x.OrganizationId == orgId && x.GrantorUserId == ceoId) == 0)
        {
            await db.Delegations.InsertOneAsync(new DeskDelegation
            {
                OrganizationId = orgId,
                GrantorUserId = U("minh.tran@example.test"),
                DelegateUserId = U("hoa.ly@example.test"),
                Permissions = ["approvals.approve", "approvals.reject"],
                Reason = "CEO đi công tác nước ngoài",
                StartsAt = now.AddHours(-2),
                EndsAt = now.AddDays(5)
            });
        }

        if (await db.Tasks.CountDocumentsAsync(x => x.OrganizationId == orgId) == 0)
        {
            DeskTask NewTask(string title, string assignee, string requestedBy, string createdBy, string dept, double dueInDays,
                string priority = "normal", string status = TaskStatuses.Todo) => new()
            {
                OrganizationId = orgId, Title = title, AssigneeId = U(assignee), RequestedBy = U(requestedBy), CreatedBy = U(createdBy),
                Department = dept, DueAt = now.AddDays(dueInDays), Priority = priority, Status = status,
                CreatedAt = now.AddDays(-3), UpdatedAt = now.AddHours(-dueInDays * 3 - 4)
            };
            await db.Tasks.InsertManyAsync(
            [
                NewTask("Chuẩn bị báo cáo doanh thu quý IV", "linh.vo@example.test", "minh.tran@example.test", "mai.pham@example.test", "Kinh doanh", 2, "high", TaskStatuses.InProgress),
                NewTask("Rà soát hợp đồng đối tác ABC", "quynh.dang@example.test", "minh.tran@example.test", "mai.pham@example.test", "Tài chính", -1, "urgent"),
                NewTask("Đề xuất kế hoạch tuyển dụng 2027", "huy.le@example.test", "linh.vo@example.test", "linh.vo@example.test", "Kinh doanh", 5),
                NewTask("Gọi lại 5 khách hàng tiềm năng", "khanh.do@example.test", "huy.le@example.test", "huy.le@example.test", "Kinh doanh", 0.3, "high"),
                NewTask("Cập nhật CRM tuần này", "khanh.do@example.test", "huy.le@example.test", "huy.le@example.test", "Kinh doanh", 3),
                NewTask("Nâng cấp máy chủ email", "an.hoang@example.test", "thao.bui@example.test", "thao.bui@example.test", "Công nghệ", 4, "normal", TaskStatuses.Blocked),
                NewTask("Tổng hợp chỉ đạo sau họp giao ban", "mai.pham@example.test", "minh.tran@example.test", "minh.tran@example.test", "Ban điều hành", 0.5, "high")
            ]);
        }

        if (await db.Meetings.CountDocumentsAsync(x => x.OrganizationId == orgId) == 0)
        {
            DeskMeeting Meeting(string title, string organizer, double startInHours, double hours, string location, params string[] attendees)
            {
                var ids = attendees.Select(U).Append(U(organizer)).Distinct().ToArray();
                return new DeskMeeting
                {
                    OrganizationId = orgId, Title = title, OrganizerId = U(organizer), CreatedBy = U("bao.nguyen@example.test"),
                    Department = Personas.First(p => p.Email == organizer).Department, Location = location,
                    StartsAt = now.Date.AddHours(startInHours), EndsAt = now.Date.AddHours(startInHours + hours),
                    AttendeeIds = ids,
                    Attendees = ids.Select(id => new DeskMeetingAttendee { UserId = id, Response = id == U(organizer) ? "accepted" : "pending" }).ToList()
                };
            }
            // Giờ tính theo UTC: 2h UTC = 9h sáng giờ Việt Nam.
            await db.Meetings.InsertManyAsync(
            [
                Meeting("Họp giao ban điều hành", "minh.tran@example.test", 1, 1, "Phòng họp tầng 5",
                    "mai.pham@example.test", "hoa.ly@example.test", "linh.vo@example.test", "quynh.dang@example.test"),
                Meeting("Gặp đối tác ABC", "minh.tran@example.test", 7, 1.5, "Văn phòng ABC",
                    "mai.pham@example.test", "lan.partner@example.test"),
                Meeting("Review pipeline Kinh doanh", "linh.vo@example.test", 3, 1, "Online",
                    "huy.le@example.test", "khanh.do@example.test"),
                Meeting("Kế hoạch hạ tầng 2027", "thao.bui@example.test", 26, 2, "Phòng Công nghệ", "an.hoang@example.test")
            ]);
        }

        if (await db.Approvals.CountDocumentsAsync(x => x.OrganizationId == orgId) == 0)
        {
            DeskApproval Approval(string title, string requester, string approver, string dept, decimal? amount, string description) => new()
            {
                OrganizationId = orgId, Title = title, RequesterId = U(requester), ApproverId = U(approver), Department = dept,
                Amount = amount, Description = description, CreatedAt = now.AddHours(-6),
                History = [new DeskApprovalEvent { ActorId = U(requester), Action = "submitted", At = now.AddHours(-6) }]
            };
            await db.Approvals.InsertManyAsync(
            [
                Approval("Ngân sách hội nghị khách hàng", "linh.vo@example.test", "minh.tran@example.test", "Kinh doanh", 180_000_000m,
                    "Tổ chức hội nghị khách hàng thường niên tại Đà Nẵng, 120 khách mời."),
                Approval("Tạm ứng công tác Hà Nội", "khanh.do@example.test", "linh.vo@example.test", "Kinh doanh", 8_500_000m,
                    "Gặp 3 khách hàng tại Hà Nội, 2 ngày."),
                Approval("Mua bản quyền phần mềm thiết kế", "an.hoang@example.test", "minh.tran@example.test", "Công nghệ", 45_000_000m,
                    "Gia hạn 10 bản quyền cho năm 2027.")
            ]);
        }

        if (await db.Audits.CountDocumentsAsync(x => x.OrganizationId == orgId) == 0)
            await db.Audits.InsertOneAsync(new DeskAuditLog
            {
                OrganizationId = orgId, ActorId = U("demo@executivedesk.local"), Action = "organization.bootstrap", TargetId = orgId,
                CreatedAt = now.AddDays(-1)
            });
    }

    private static async Task<DeskUser> EnsureUserAsync(DeskDb db, PasswordHasher<DeskUser> hasher, string email, string name)
    {
        var user = await db.Users.Find(x => x.Email == email).FirstOrDefaultAsync();
        if (user is null)
        {
            user = new DeskUser { Email = email, DisplayName = name };
            user.PasswordHash = hasher.HashPassword(user, Password);
            await db.Users.InsertOneAsync(user);
            return user;
        }
        if (user.DisplayName != name || string.IsNullOrEmpty(user.PasswordHash)
            || hasher.VerifyHashedPassword(user, user.PasswordHash, Password) == PasswordVerificationResult.Failed)
        {
            user.DisplayName = name;
            user.PasswordHash = hasher.HashPassword(user, Password);
            await db.Users.ReplaceOneAsync(x => x.Id == user.Id, user);
        }
        return user;
    }

    private static async Task EnsureMembershipAsync(DeskDb db, string orgId, string userId, Persona persona, string[] roleIds, string[] supports)
    {
        var existing = await db.Memberships.Find(x => x.OrganizationId == orgId && x.UserId == userId).FirstOrDefaultAsync();
        var membership = existing ?? new DeskMembership { OrganizationId = orgId, UserId = userId };
        membership.Department = persona.Department;
        membership.Position = persona.Position;
        membership.Kind = persona.Kind;
        membership.Status = MemberStatuses.Active;
        membership.RoleIds = roleIds;
        membership.SupportsUserIds = supports;
        if (existing is null) await db.Memberships.InsertOneAsync(membership);
        else await db.Memberships.ReplaceOneAsync(x => x.Id == membership.Id, membership);
    }
}
