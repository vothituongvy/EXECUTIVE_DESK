using System.Globalization;
using System.Security.Claims;
using System.Text;
using ExecutiveDesk.Api.Security;
using MongoDB.Driver;
using static ExecutiveDesk.Api.Endpoints.Guards;

namespace ExecutiveDesk.Api.Endpoints;

public sealed record AssistantChatRequest(string? Language, AssistantChatMessage?[]? Messages);
public sealed record AssistantChatMessage(string? Role, string? Content);

/// <summary>
/// Trợ lý nội bộ: chạy hoàn toàn trong API, không gửi dữ liệu ra dịch vụ AI bên ngoài.
/// Hiểu câu hỏi theo từ khóa (có dấu hoặc không dấu) và trả lời bằng dữ liệu người dùng được phép xem.
/// </summary>
public static class AssistantEndpoints
{
    private const int MaxMessages = 8;
    private const int MaxMessageLength = 4000;

    public static void MapAssistantEndpoints(this WebApplication app)
    {
        var org = app.MapGroup("/api/organizations/{organizationId}").RequireAuthorization("TenantUser");

        org.MapPost("/assistant/chat", async (string organizationId, AssistantChatRequest? request,
            ClaimsPrincipal principal, AccessControl access, DeskDb db, IConfiguration configuration) =>
        {
            var ctx = await access.ForRequestAsync(principal, organizationId);
            if (ctx is null) return NotMember();
            if (ctx.Scope("ai.view") == DataScope.None) return Denied();

            if (request?.Messages is null || request.Messages.Length == 0)
                return Invalid("Cần có câu hỏi trước khi gửi.");
            if (request.Messages.Length > MaxMessages)
                return Invalid("Lịch sử hội thoại quá dài. Hãy bắt đầu cuộc trò chuyện mới.");
            var last = request.Messages[^1];
            if (last is null || last.Role != "user" || string.IsNullOrWhiteSpace(last.Content)
                || last.Content.Length > MaxMessageLength)
                return Invalid("Tin nhắn cuối cùng phải là câu hỏi của bạn.");

            var assistant = new InternalAssistant(ctx, db, request.Language == "en", AssistantZone.Get(configuration));
            var answer = await assistant.AnswerAsync(last.Content.Trim());
            return Results.Ok(new { answer });
        }).RequireRateLimiting("assistant")
            .WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(64 * 1024));
    }
}

internal static class AssistantZone
{
    private static TimeZoneInfo? zone;

    public static TimeZoneInfo Get(IConfiguration configuration)
    {
        if (zone is not null) return zone;
        var id = configuration["Assistant:TimeZone"];
        if (string.IsNullOrWhiteSpace(id)) id = "Asia/Ho_Chi_Minh";
        try
        {
            zone = TimeZoneInfo.FindSystemTimeZoneById(id);
        }
        catch (Exception)
        {
            zone = TimeZoneInfo.CreateCustomTimeZone("UTC+07", TimeSpan.FromHours(7), "UTC+07", "UTC+07");
        }
        return zone;
    }
}

internal sealed class InternalAssistant(MemberContext ctx, DeskDb db, bool english, TimeZoneInfo zone)
{
    private const int ListLimit = 8;
    private string text = "";

    private string L(string vi, string en) => english ? en : vi;

    public async Task<string> AnswerAsync(string question)
    {
        text = " " + Normalize(question) + " ";

        if (Has("mat khau", "password") && !Has("doi", "change", "quen", "forgot", "cach", "how"))
            return L("Vì an toàn, đừng gửi mật khẩu vào khung chat. Để đổi mật khẩu, vào Cài đặt → Đổi mật khẩu.",
                "For safety, never send passwords in chat. To change yours, open Settings → Change password.");

        if (IsGreeting()) return Greeting();
        if (Has("tom tat", "tong quan", "hom nay co gi", "ngay lam viec", "summary", "overview", "my day", "bao cao nhanh"))
            return await SummaryAsync();
        if (Has("soan", "mau ", "template", "draft", "viet giup", "viet mot", "write"))
        {
            var template = Template();
            if (template is not null) return template;
        }

        var howTo = Has("cach", "lam sao", "lam the nao", "huong dan", "o dau", "nhu the nao", "how", "where", "guide");
        var guide = Guide();
        if (howTo && guide is not null) return guide;

        if (Has("rui ro", "nguy co", "risk", "can can thiep", "dang lo")) return await RisksAsync();
        if (Has("qua tai", "ai ranh", "ai dang ranh", "khoi luong", "workload", "phan bo", "nen giao cho ai", "giao cho ai"))
            return await WorkloadAsync();
        if (Has("tre han", "qua han", "overdue", " late ")) return await OverdueTasksAsync();
        if (Has("duyet", "de xuat", "to trinh", "approval", "approve")) return await ApprovalsAsync();
        if (Has(" hop ", "cuoc hop", "lich hop", "meeting", "lich lam viec", " lich ")) return await MeetingsAsync();
        if (Has("cong viec", " viec ", "nhiem vu", "can lam", "task", "todo", "deadline", "han chot"))
            return Has("hom nay", "today") ? await TasksDueTodayAsync() : await MyTasksAsync();

        return guide ?? Fallback();
    }

    // ── Dữ liệu ──

    private async Task<string> SummaryAsync()
    {
        var sb = new StringBuilder(L("Tóm tắt ngày làm việc của bạn:", "Your workday summary:")).Append('\n');
        var (start, end) = Day(0);
        var now = DateTime.UtcNow;

        if (ctx.Scope("tasks.view") != DataScope.None)
        {
            var open = await OpenTasksAsync();
            var overdue = open.Where(x => x.DueAt < now).ToList();
            var today = open.Where(x => x.DueAt >= now && x.DueAt < end).ToList();
            sb.Append(L($"• Công việc đang mở: {open.Count} (trễ hạn: {overdue.Count}, đến hạn hôm nay: {today.Count})",
                $"• Open tasks: {open.Count} (overdue: {overdue.Count}, due today: {today.Count})")).Append('\n');
            foreach (var task in overdue.Concat(today).Take(3)) sb.Append("   – ").Append(TaskLine(task)).Append('\n');
        }
        if (ctx.Scope("meetings.view") != DataScope.None)
        {
            var meetings = await MeetingsBetweenAsync(start, end);
            sb.Append(L($"• Cuộc họp hôm nay: {meetings.Count}", $"• Meetings today: {meetings.Count}")).Append('\n');
            foreach (var meeting in meetings.Take(3)) sb.Append("   – ").Append(MeetingLine(meeting)).Append('\n');
        }
        if (ctx.Scope("approvals.view") != DataScope.None)
        {
            var waiting = await ApprovalsWaitingForMeAsync();
            sb.Append(L($"• Đề xuất chờ bạn duyệt: {waiting.Count}", $"• Approvals waiting for you: {waiting.Count}")).Append('\n');
            foreach (var approval in waiting.Take(3)) sb.Append("   – ").Append(ApprovalLine(approval)).Append('\n');
        }
        return sb.ToString().TrimEnd();
    }

    private async Task<string> MyTasksAsync()
    {
        if (ctx.Scope("tasks.view") == DataScope.None) return NoPermission();
        var open = await OpenTasksAsync();
        if (open.Count == 0) return L("Bạn không có công việc nào đang mở. 🎉", "You have no open tasks. 🎉");
        return FormatList(L($"Bạn có {open.Count} công việc đang mở (sắp xếp theo hạn):", $"You have {open.Count} open tasks (by due date):"),
            open.Select(TaskLine), open.Count);
    }

    private async Task<string> TasksDueTodayAsync()
    {
        if (ctx.Scope("tasks.view") == DataScope.None) return NoPermission();
        var (start, end) = Day(0);
        var due = (await OpenTasksAsync()).Where(x => x.DueAt >= start && x.DueAt < end).ToList();
        if (due.Count == 0) return L("Hôm nay bạn không có công việc nào đến hạn.", "Nothing is due today.");
        return FormatList(L($"Có {due.Count} công việc đến hạn hôm nay:", $"{due.Count} tasks are due today:"), due.Select(TaskLine), due.Count);
    }

    private async Task<string> OverdueTasksAsync()
    {
        if (ctx.Scope("tasks.view") == DataScope.None) return NoPermission();
        var now = DateTime.UtcNow;
        var overdue = (await OpenTasksAsync()).Where(x => x.DueAt < now).ToList();
        if (overdue.Count == 0) return L("Bạn không có công việc nào trễ hạn. 👍", "You have no overdue tasks. 👍");
        return FormatList(L($"Có {overdue.Count} công việc trễ hạn:", $"{overdue.Count} tasks are overdue:"), overdue.Select(TaskLine), overdue.Count)
            + "\n" + L("Gợi ý: cập nhật trạng thái hoặc trao đổi lại hạn chót với người giao việc.",
                "Tip: update their status or agree on a new deadline with whoever assigned them.");
    }

    private async Task<string> MeetingsAsync()
    {
        if (ctx.Scope("meetings.view") == DataScope.None) return NoPermission();
        DateTime start, end;
        string title;
        if (Has("ngay mai", "tomorrow"))
        {
            (start, end) = Day(1);
            title = L("ngày mai", "tomorrow");
        }
        else if (Has("hom nay", "today"))
        {
            (start, end) = Day(0);
            start = DateTime.UtcNow;
            title = L("còn lại hôm nay", "left today");
        }
        else
        {
            start = DateTime.UtcNow;
            end = Day(7).End;
            title = L("trong 7 ngày tới", "in the next 7 days");
        }
        var meetings = await MeetingsBetweenAsync(start, end);
        if (meetings.Count == 0) return L($"Bạn không có cuộc họp nào {title}.", $"You have no meetings {title}.");
        return FormatList(L($"Bạn có {meetings.Count} cuộc họp {title}:", $"You have {meetings.Count} meetings {title}:"),
            meetings.Select(MeetingLine), meetings.Count);
    }

    private async Task<string> ApprovalsAsync()
    {
        if (ctx.Scope("approvals.view") == DataScope.None) return NoPermission();
        var waiting = await ApprovalsWaitingForMeAsync();
        var mine = await db.Approvals.Find(WorkEndpoints.ApprovalVisibility(ctx, ctx.Scope("approvals.view"))
                & Builders<DeskApproval>.Filter.Eq(x => x.RequesterId, ctx.UserId)
                & Builders<DeskApproval>.Filter.Eq(x => x.Status, ApprovalStatuses.Pending))
            .SortByDescending(x => x.CreatedAt).Limit(50).ToListAsync();

        var sb = new StringBuilder();
        sb.Append(waiting.Count == 0
            ? L("Không có đề xuất nào chờ bạn duyệt.", "No approvals are waiting for you.")
            : FormatList(L($"Có {waiting.Count} đề xuất chờ bạn duyệt:", $"{waiting.Count} approvals are waiting for you:"),
                waiting.Select(ApprovalLine), waiting.Count));
        if (mine.Count > 0)
            sb.Append("\n\n").Append(FormatList(L($"Đề xuất của bạn đang chờ xử lý ({mine.Count}):", $"Your pending requests ({mine.Count}):"),
                mine.Select(ApprovalLine), mine.Count));
        return sb.ToString();
    }

    private async Task<string> RisksAsync()
    {
        if (ctx.Scope("tasks.view") == DataScope.None) return NoPermission();
        var report = await DecisionAnalytics.RisksAsync(db, ctx);
        var header = L($"Trong phạm vi bạn xem: {report.OpenTasks} việc mở, {report.Overdue} trễ hạn, {report.DueSoon} đến hạn trong 48 giờ, {report.Blocked} bị chặn. Rủi ro cao: {report.HighRisk} việc.",
            $"In your scope: {report.OpenTasks} open, {report.Overdue} overdue, {report.DueSoon} due within 48h, {report.Blocked} blocked. High risk: {report.HighRisk}.");
        if (report.Tasks.Length == 0) return header + "\n" + L("Chưa thấy việc nào có nguy cơ đáng kể. 👍", "No significant risks found. 👍");
        var lines = report.Tasks.Take(6).Select(x => $"[{x.Level}] {x.Title} — {x.AssigneeName}: {string.Join("; ", x.Reasons)}");
        return FormatList(header + "\n" + L("Cần chú ý trước:", "Look at these first:"), lines, report.Tasks.Length)
            + "\n" + L("Xem đầy đủ ở mục Hỗ trợ quyết định → Rủi ro & ưu tiên.", "See Decision support → Risks & priorities for details.");
    }

    private async Task<string> WorkloadAsync()
    {
        var people = await DecisionAnalytics.AssigneesAsync(db, ctx, null);
        if (people.Length <= 1)
            return L("Bạn chỉ giao việc được cho chính mình nên không có gợi ý phân bổ. Trưởng phòng/quản lý sẽ thấy khối lượng của cả nhóm.",
                "You can only assign tasks to yourself, so there is no allocation advice.");
        var lines = people.Take(8).Select(x => $"{x.Name} ({x.Level}, phù hợp {x.Suitability}/100): {string.Join("; ", x.Reasons)}");
        return FormatList(L("Gợi ý nhận việc mới (người phù hợp nhất ở trên):", "Best candidates for new work (top first):"), lines, people.Length)
            + "\n" + L("Khi tạo việc, mục \"Gợi ý người nhận\" sẽ hiện ngay danh sách này.", "The task form shows these suggestions too.");
    }

    private async Task<List<DeskTask>> OpenTasksAsync()
    {
        var f = Builders<DeskTask>.Filter;
        var tasks = await db.Tasks.Find(WorkEndpoints.TaskVisibility(ctx, ctx.Scope("tasks.view"))
                & WorkEndpoints.AssigneeFilter(f, [ctx.UserId])
                & f.Ne(x => x.Status, TaskStatuses.Done))
            .Limit(200).ToListAsync();
        return tasks.OrderBy(x => x.DueAt ?? DateTime.MaxValue).ToList();
    }

    private Task<List<DeskMeeting>> MeetingsBetweenAsync(DateTime start, DateTime end)
    {
        var f = Builders<DeskMeeting>.Filter;
        return db.Meetings.Find(WorkEndpoints.MeetingVisibility(ctx, ctx.Scope("meetings.view"))
                & (f.AnyEq(x => x.AttendeeIds, ctx.UserId) | f.Eq(x => x.OrganizerId, ctx.UserId))
                & f.Ne(x => x.Status, "cancelled")
                & f.Gte(x => x.StartsAt, start) & f.Lt(x => x.StartsAt, end))
            .SortBy(x => x.StartsAt).Limit(50).ToListAsync();
    }

    private Task<List<DeskApproval>> ApprovalsWaitingForMeAsync()
    {
        var f = Builders<DeskApproval>.Filter;
        return db.Approvals.Find(WorkEndpoints.ApprovalVisibility(ctx, ctx.Scope("approvals.view"))
                & f.Eq(x => x.ApproverId, ctx.UserId)
                & f.Eq(x => x.Status, ApprovalStatuses.Pending))
            .SortBy(x => x.DueAt).Limit(50).ToListAsync();
    }

    // ── Mẫu văn bản ──

    private string? Template()
    {
        if (Has("bien ban", "minutes"))
            return L("""
                Mẫu biên bản họp (điền vào chỗ […]):

                BIÊN BẢN HỌP
                • Chủ đề: […]
                • Thời gian: […] — Địa điểm: […]
                • Chủ trì: […] — Thư ký: […]
                • Thành phần: […]

                1. Nội dung thảo luận
                   – […]
                2. Kết luận
                   – […]
                3. Phân công thực hiện
                   – […] — Người phụ trách: […] — Hạn: […]

                Mẹo: mở cuộc họp trong Lịch họp và dán vào phần Biên bản; tạo việc ở mục 3 trong Công việc để theo dõi.
                """, """
                Meeting minutes template (fill in […]):

                MEETING MINUTES
                • Topic: […]
                • Time: […] — Place: […]
                • Chair: […] — Secretary: […]
                • Attendees: […]

                1. Discussion
                   – […]
                2. Conclusions
                   – […]
                3. Action items
                   – […] — Owner: […] — Due: […]

                Tip: paste this into the meeting's Minutes, and create the action items in Tasks to track them.
                """);
        if (Has("to trinh", "de xuat", "approval", "request"))
            return L("""
                Mẫu tờ trình / đề xuất (điền vào chỗ […]):

                Kính gửi: […]
                Về việc: […]

                1. Lý do / hiện trạng: […]
                2. Nội dung đề xuất: […]
                3. Kinh phí dự kiến: […] đ (chi tiết đính kèm nếu có)
                4. Thời gian thực hiện: […]
                5. Hiệu quả mong đợi: […]

                Kính trình […] xem xét, phê duyệt.
                Người đề xuất: […]

                Mẹo: tạo đề xuất trong mục Phê duyệt, dán nội dung này vào phần mô tả và đính kèm tài liệu liên quan.
                """, """
                Approval request template (fill in […]):

                To: […]
                Subject: […]

                1. Background: […]
                2. Proposal: […]
                3. Estimated cost: […] (attach details if any)
                4. Timeline: […]
                5. Expected benefit: […]

                Submitted for your review and approval.
                Requested by: […]

                Tip: create the request under Approvals, paste this into the description and attach supporting documents.
                """);
        if (Has("thong bao", "announcement", "notice"))
            return L("""
                Mẫu thông báo nội bộ (điền vào chỗ […]):

                THÔNG BÁO
                V/v: […]

                Kính gửi: Toàn thể nhân viên / Phòng […]
                Ban […] thông báo:
                1. […]
                2. Thời gian áp dụng: từ […]
                3. Đầu mối liên hệ: […] — […]

                Đề nghị các phòng ban phổ biến và thực hiện.
                […], ngày […]
                """, """
                Internal announcement template (fill in […]):

                ANNOUNCEMENT
                Re: […]

                To: All staff / […] department
                1. […]
                2. Effective from: […]
                3. Contact: […] — […]

                Please share with your teams and follow accordingly.
                […], […]
                """);
        if (Has("email", " thu ", "mail"))
            return L("""
                Mẫu email công việc (điền vào chỗ […]):

                Tiêu đề: [Việc cần làm/Thông tin] — […]

                Chào anh/chị […],

                Em/Tôi gửi anh/chị về việc […].
                • Nội dung chính: […]
                • Việc cần anh/chị hỗ trợ: […]
                • Thời hạn mong muốn: […]

                Tài liệu liên quan: […]
                Nếu cần trao đổi thêm, anh/chị phản hồi giúp em/tôi.

                Trân trọng,
                […] — […]
                """, """
                Work email template (fill in […]):

                Subject: [Action needed/FYI] — […]

                Hi […],

                I'm writing about […].
                • Key points: […]
                • What I need from you: […]
                • Requested by: […]

                Related documents: […]
                Let me know if you'd like to discuss.

                Best regards,
                […] — […]
                """);
        return L("Tôi có mẫu soạn sẵn cho: biên bản họp, email công việc, tờ trình/đề xuất, thông báo nội bộ. Ví dụ: \"Soạn biên bản họp\".",
            "I have ready-made templates for: meeting minutes, work emails, approval requests and internal announcements. For example: \"Draft meeting minutes\".");
    }

    // ── Hướng dẫn sử dụng ──

    private string? Guide()
    {
        if (Has("giao viec", "tao viec", "tao cong viec", "assign", "create task", "checklist"))
            return L("Giao việc: vào Công việc → bấm Tạo công việc → nhập tiêu đề, người thực hiện, hạn chót, mức ưu tiên (có thể thêm người theo dõi và checklist) → Lưu. Người được giao nhận thông báo ngay.",
                "Assign work: open Tasks → Create task → enter the title, assignee, due date and priority (add watchers or a checklist if needed) → Save. The assignee is notified immediately.");
        if (Has("kanban", "du an", "project"))
            return L("Dự án: vào Dự án → tạo dự án mới → mở dự án để xem bảng Kanban gồm các cột Cần làm / Đang làm / Bị chặn / Hoàn thành. Kéo thẻ giữa các cột để cập nhật trạng thái công việc.",
                "Projects: open Projects → create a project → open it to see the Kanban board (To do / In progress / Blocked / Done). Drag cards between columns to update task status.");
        if (Has("uy quyen", "delegat"))
            return L("Ủy quyền: vào Ủy quyền → chọn người nhận, các quyền cần giao và thời gian hiệu lực. Hết hạn thì quyền tự thu hồi; bạn cũng có thể thu hồi sớm.",
                "Delegation: open Delegations → choose the person, the permissions and the validity period. Access ends automatically when it expires, or you can revoke it earlier.");
        if (Has("phan quyen", "vai tro", "cap quyen", "role", "permission", "moi thanh vien", "them thanh vien", "invite"))
            return L("Phân quyền: Owner/Admin vào Quản trị → Thành viên để mời người mới và gán vai trò; tab Vai trò để chỉnh quyền và phạm vi (của tôi / phòng ban / toàn tổ chức).",
                "Permissions: an Owner/Admin opens Admin → Members to invite people and assign roles; the Roles tab adjusts permissions and scope (own / department / organization).");
        if (Has("de xuat", "to trinh", "duyet", "approval"))
            return L("Phê duyệt: vào Phê duyệt → Tạo đề xuất → nhập nội dung, số tiền (nếu có), người duyệt và hạn. Người duyệt có thể Duyệt, Từ chối hoặc Yêu cầu chỉnh sửa; bạn có thể rút lại khi đề xuất còn chờ.",
                "Approvals: open Approvals → Create request → enter the details, amount (if any), approver and due date. The approver can approve, reject or request changes; you can withdraw while it is pending.");
        if (Has("bao cao", "xuat bao cao", "xuat file", "excel", "csv", "pdf", "report", "export"))
            return L("Báo cáo: vào Báo cáo → chọn khoảng thời gian và phòng ban → xem tiến độ, việc trễ hạn và khối lượng công việc. Bấm Xuất CSV để mở bằng Excel, hoặc In để lưu thành PDF.",
                "Reports: open Reports → pick a date range and department → review progress, overdue work and workload. Use Export CSV for Excel, or Print to save as PDF.");
        if (Has("tai lieu", "tep", "file", "upload", "document"))
            return L("Tài liệu: vào Tài liệu → Tải lên → chọn tệp PDF, Word, Excel, PowerPoint, TXT, PNG hoặc JPG (tối đa 8 MB), có thể gắn vào một công việc hoặc cuộc họp. Ô tìm kiếm tìm theo tiêu đề và tên tệp.",
                "Documents: open Documents → Upload → pick a PDF, Word, Excel, PowerPoint, TXT, PNG or JPG file (max 8 MB), optionally linked to a task or meeting. Search matches titles and file names.");
        if (Has("bien ban", "minutes", "tao cuoc hop", "dat lich", "moi hop", "schedule"))
            return L("Lịch họp: vào Lịch họp → Tạo cuộc họp → nhập tiêu đề, thời gian, địa điểm, người tham dự. Người được mời nhận thông báo và phản hồi tham dự; sau họp, mở cuộc họp để ghi biên bản.",
                "Meetings: open Meetings → Create meeting → enter the title, time, place and attendees. Invitees are notified and can respond; after the meeting, open it to record minutes.");
        if (Has("thong bao", "notification", "notify"))
            return L("Thông báo: vào Cài đặt → chọn loại thông báo muốn nhận, và bấm Bật thông báo trong thẻ Thông báo trên trình duyệt để nhận cả khi đã đóng tab.",
                "Notifications: open Settings → choose which notifications you want, and click Turn on notifications under Browser notifications to receive them even with the tab closed.");
        if (Has("mat khau", "password"))
            return L("Đổi mật khẩu: vào Cài đặt → Đổi mật khẩu → nhập mật khẩu hiện tại và mật khẩu mới (tối thiểu 12 ký tự). Quên mật khẩu thì liên hệ quản trị viên tổ chức.",
                "Change password: open Settings → Change password → enter your current and new password (at least 12 characters). If you forgot it, contact your organization admin.");
        if (Has("ngon ngu", "tieng anh", "language", "english"))
            return L("Ngôn ngữ: vào Cài đặt → Ngôn ngữ hiển thị → chọn Tiếng Việt hoặc English.",
                "Language: open Settings → Display language → choose Tiếng Việt or English.");
        return null;
    }

    // ── Trình bày ──

    private bool IsGreeting()
    {
        var trimmed = text.Trim();
        return trimmed.Length <= 20 && Has("xin chao", "chao", "hello", " hi ", " hey ", "alo");
    }

    private string Greeting() => L(
        "Xin chào! Tôi là trợ lý nội bộ của Executive Desk. Bạn có thể hỏi:\n" + Menu(),
        "Hello! I'm the Executive Desk internal assistant. You can ask:\n" + Menu());

    private string Fallback() => L(
        "Xin lỗi, tôi chỉ hỗ trợ công việc nội bộ và cách sử dụng Executive Desk. Bạn có thể hỏi:\n" + Menu(),
        "Sorry, I only support internal work and using Executive Desk. You can ask:\n" + Menu());

    private string Menu() => L(
        "• \"Tóm tắt hôm nay\"\n• \"Việc của tôi\" / \"Việc trễ hạn\" / \"Việc đến hạn hôm nay\"\n• \"Lịch họp tuần này\" / \"Họp ngày mai\"\n• \"Đề xuất chờ duyệt\"\n• \"Rủi ro trễ hạn\" / \"Ai đang quá tải?\"\n• \"Cách giao việc\", \"Cách xuất báo cáo\", \"Cách phân quyền\"…\n• \"Soạn biên bản họp\", \"Mẫu email\", \"Mẫu tờ trình\"",
        "• \"Summary\"\n• \"My tasks\" / \"Overdue tasks\" / \"Tasks due today\"\n• \"Meetings this week\" / \"Meetings tomorrow\"\n• \"Pending approvals\"\n• \"How to assign a task\", \"How to export a report\", \"How to set permissions\"…\n• \"Draft meeting minutes\", \"Email template\", \"Approval request template\"");

    private string NoPermission() => L("Vai trò của bạn không có quyền xem dữ liệu này.", "Your role cannot view this data.");

    private string FormatList(string header, IEnumerable<string> lines, int total)
    {
        var sb = new StringBuilder(header);
        foreach (var line in lines.Take(ListLimit)) sb.Append("\n• ").Append(line);
        if (total > ListLimit) sb.Append('\n').Append(L($"… và {total - ListLimit} mục khác. Mở trang tương ứng để xem đầy đủ.",
            $"… and {total - ListLimit} more. Open the related page to see everything."));
        return sb.ToString();
    }

    private string TaskLine(DeskTask task)
    {
        var due = task.DueAt is { } at ? L($" — hạn {Local(at)}", $" — due {Local(at)}") : "";
        var flag = task.Priority is "high" or "urgent" ? L(" [ưu tiên cao]", " [high priority]") : "";
        var status = task.Status switch
        {
            TaskStatuses.InProgress => L(" (đang làm)", " (in progress)"),
            TaskStatuses.Blocked => L(" (bị chặn)", " (blocked)"),
            _ => ""
        };
        return $"{task.Title}{flag}{status}{due}";
    }

    private string MeetingLine(DeskMeeting meeting)
    {
        var place = string.IsNullOrWhiteSpace(meeting.Location) ? "" : $" @ {meeting.Location}";
        return $"{Local(meeting.StartsAt)}–{TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(meeting.EndsAt, DateTimeKind.Utc), zone):HH:mm} {meeting.Title}{place}";
    }

    private string ApprovalLine(DeskApproval approval)
    {
        var amount = approval.Amount is { } value ? $" — {value.ToString("#,0", CultureInfo.InvariantCulture)} đ" : "";
        var due = approval.DueAt is { } at ? L($" (hạn {Local(at)})", $" (due {Local(at)})") : "";
        return $"{approval.Title}{amount}{due}";
    }

    private string Local(DateTime utc) =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), zone).ToString("dd/MM HH:mm", CultureInfo.InvariantCulture);

    /// <summary>Khoảng [đầu ngày, cuối ngày) theo giờ địa phương, trả về UTC. offset = số ngày từ hôm nay.</summary>
    private (DateTime Start, DateTime End) Day(int offset)
    {
        var localToday = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, zone).Date.AddDays(offset);
        var start = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(localToday, DateTimeKind.Unspecified), zone);
        var end = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(localToday.AddDays(1), DateTimeKind.Unspecified), zone);
        return (start, end);
    }

    private bool Has(params string[] keys) => keys.Any(key => text.Contains(key, StringComparison.Ordinal));

    private const string Accented = "àáạảãâầấậẩẫăằắặẳẵÀÁẠẢÃÂẦẤẬẨẪĂẰẮẶẲẴèéẹẻẽêềếệểễÈÉẸẺẼÊỀẾỆỂỄìíịỉĩÌÍỊỈĨòóọỏõôồốộổỗơờớợởỡÒÓỌỎÕÔỒỐỘỔỖƠỜỚỢỞỠùúụủũưừứựửữÙÚỤỦŨƯỪỨỰỬỮỳýỵỷỹỲÝỴỶỸđĐ";
    private const string Plain = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaeeeeeeeeeeeeeeeeeeeeeeiiiiiiiiiioooooooooooooooooooooooooooooooooouuuuuuuuuuuuuuuuuuuuuuyyyyyyyyyydd";

    /// <summary>Chữ thường, bỏ dấu tiếng Việt (bảng tự định nghĩa, không cần ICU), gom khoảng trắng.</summary>
    private static string Normalize(string value)
    {
        var sb = new StringBuilder(value.Length);
        foreach (var raw in value)
        {
            var index = Accented.IndexOf(raw);
            var c = index >= 0 ? Plain[index] : char.ToLowerInvariant(raw);
            if (c is >= '\u0300' and <= '\u036F') continue; // dấu tổ hợp rời
            sb.Append(char.IsLetterOrDigit(c) ? c : ' ');
        }
        return string.Join(' ', sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }
}
