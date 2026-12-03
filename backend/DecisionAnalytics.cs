using ExecutiveDesk.Api.Endpoints;
using ExecutiveDesk.Api.Security;
using MongoDB.Driver;
using static ExecutiveDesk.Api.Endpoints.Guards;

namespace ExecutiveDesk.Api;

public sealed record WorkloadItem(
    string UserId, string Name, string Department, string Position,
    int Open, int Overdue, int DueSoon, int HighPriority, int Blocked,
    int Completed90, double? OnTimeRate, double Load, int Suitability, string Level, string[] Reasons);

public sealed record RiskItem(
    string TaskId, string Title, string AssigneeId, string AssigneeName, string Department,
    DateTime? DueAt, string Status, string Priority, int Score, string Level, string[] Reasons);

public sealed record ProjectRisk(string ProjectId, string Name, int Open, int Overdue, int DueSoon, int Blocked, int Score);

public sealed record RiskReport(
    int OpenTasks, int Overdue, int DueSoon, int Blocked, int HighRisk,
    RiskItem[] Tasks, ProjectRisk[] Projects, WorkloadItem[] Workload);

/// <summary>
/// Phân tích hỗ trợ quyết định từ dữ liệu thật (không dùng AI bên ngoài). Mọi con số đều trong phạm vi
/// người dùng được phép xem; mỗi gợi ý kèm lý do để người quyết định tự kiểm chứng.
/// </summary>
public static class DecisionAnalytics
{
    public const int OverloadThreshold = 10;
    public const int BusyThreshold = 5;

    /// <summary>Khối lượng công việc và điểm phù hợp để nhận việc mới của những người mình được giao việc.</summary>
    public static async Task<WorkloadItem[]> AssigneesAsync(DeskDb db, MemberContext ctx, string? department)
    {
        var scope = ctx.Scope("tasks.assign");
        var members = await db.Memberships.Find(x => x.OrganizationId == ctx.OrganizationId
            && x.Status == MemberStatuses.Active && x.Kind != MemberKinds.Guest).ToListAsync();
        var candidates = members
            .Where(m => m.UserId == ctx.UserId || (scope != DataScope.None && CoversMember(scope, ctx, m)))
            .Where(m => string.IsNullOrWhiteSpace(department) || m.Department == department)
            .ToList();
        if (candidates.Count == 0) return [];
        var ids = candidates.Select(m => m.UserId).ToArray();

        var now = DateTime.UtcNow;
        var since = now.AddDays(-90);
        var open = await db.Tasks.Find(x => x.OrganizationId == ctx.OrganizationId
                && (ids.Contains(x.AssigneeId) || x.AssigneeIds.Any(id => ids.Contains(id)))
                && x.Status != TaskStatuses.Done)
            .Project(x => new { x.AssigneeId, x.AssigneeIds, x.DueAt, x.Priority, x.Status }).ToListAsync();
        var done = await db.Tasks.Find(x => x.OrganizationId == ctx.OrganizationId
                && (ids.Contains(x.AssigneeId) || x.AssigneeIds.Any(id => ids.Contains(id)))
                && x.Status == TaskStatuses.Done && x.CompletedAt >= since)
            .Project(x => new { x.AssigneeId, x.AssigneeIds, x.DueAt, x.CompletedAt }).ToListAsync();
        var names = await db.NamesAsync(ids);

        var result = new List<WorkloadItem>();
        foreach (var member in candidates)
        {
            var mine = open.Where(x => (x.AssigneeIds is { Length: > 0 } ? x.AssigneeIds : [x.AssigneeId]).Contains(member.UserId)).ToList();
            var completed = done.Where(x => (x.AssigneeIds is { Length: > 0 } ? x.AssigneeIds : [x.AssigneeId]).Contains(member.UserId)).ToList();
            var openCount = mine.Count;
            var overdue = mine.Count(x => x.DueAt < now);
            var dueSoon = mine.Count(x => x.DueAt >= now && x.DueAt < now.AddDays(7));
            var high = mine.Count(x => x.Priority is "high" or "urgent");
            var blocked = mine.Count(x => x.Status == TaskStatuses.Blocked);
            var withDue = completed.Where(x => x.DueAt is not null && x.CompletedAt is not null).ToList();
            double? onTime = withDue.Count >= 3 ? (double)withDue.Count(x => x.CompletedAt <= x.DueAt) / withDue.Count : null;
            var load = Load(openCount, overdue, dueSoon, high, blocked);
            var suitability = Suitability(load, onTime);

            var reasons = new List<string> { $"Đang có {openCount} việc mở" };
            if (overdue > 0) reasons.Add($"{overdue} việc trễ hạn");
            if (dueSoon > 0) reasons.Add($"{dueSoon} việc đến hạn trong 7 ngày");
            if (high > 0) reasons.Add($"{high} việc ưu tiên cao");
            if (blocked > 0) reasons.Add($"{blocked} việc đang bị chặn");
            reasons.Add(onTime is { } rate
                ? $"Đúng hạn {Math.Round(rate * 100)}% ({withDue.Count} việc xong trong 90 ngày)"
                : "Chưa đủ dữ liệu đúng hạn (dưới 3 việc xong trong 90 ngày)");

            result.Add(new WorkloadItem(member.UserId, names.GetValueOrDefault(member.UserId, ""), member.Department,
                member.Position, openCount, overdue, dueSoon, high, blocked, completed.Count, onTime,
                Math.Round(load, 1), suitability, LoadLevel(openCount, overdue), reasons.ToArray()));
        }
        return result.OrderByDescending(x => x.Suitability).ThenBy(x => x.Open).ToArray();
    }

    /// <summary>Tải công việc: việc trễ và việc gấp nặng hơn việc thường.</summary>
    public static double Load(int open, int overdue, int dueSoon, int high, int blocked) =>
        open + overdue * 2 + dueSoon + high + blocked * 0.5;

    /// <summary>Điểm phù hợp 0–100: càng rảnh và càng đúng hạn càng cao.</summary>
    public static int Suitability(double load, double? onTimeRate)
    {
        var score = 100 - load * 4 + (onTimeRate is { } rate ? (rate - 0.7) * 20 : 0);
        return (int)Math.Round(Math.Clamp(score, 0, 100));
    }

    public static string LoadLevel(int open, int overdue) =>
        open >= OverloadThreshold || overdue >= 3 ? "Quá tải" : open >= BusyThreshold || overdue > 0 ? "Bận" : "Rảnh";

    /// <summary>Việc có nguy cơ trễ, dự án đáng lo và bảng khối lượng trong phạm vi được xem.</summary>
    public static async Task<RiskReport> RisksAsync(DeskDb db, MemberContext ctx)
    {
        var scope = ctx.Scope("tasks.view");
        var tasks = await db.Tasks.Find(WorkEndpoints.TaskVisibility(ctx, scope)
                & Builders<DeskTask>.Filter.Ne(x => x.Status, TaskStatuses.Done))
            .Limit(1000).ToListAsync();
        var now = DateTime.UtcNow;
        var openByAssignee = tasks.SelectMany(x => WorkEndpoints.TaskAssignees(x).Distinct().Select(id => (id, x)))
            .GroupBy(x => x.id).ToDictionary(g => g.Key, g => g.Count());
        var names = await db.NamesAsync(tasks.SelectMany(WorkEndpoints.TaskAssignees));

        var items = new List<RiskItem>();
        foreach (var task in tasks)
        {
            var (score, reasons) = ScoreTask(task, now, openByAssignee.GetValueOrDefault(task.AssigneeId));
            if (score < 20) continue;
            items.Add(new RiskItem(task.Id, task.Title, task.AssigneeId, names.GetValueOrDefault(task.AssigneeId, ""),
                task.Department, task.DueAt, task.Status, task.Priority, score, RiskLevel(score), reasons));
        }

        var projectIds = tasks.Where(x => x.ProjectId is not null).Select(x => x.ProjectId!).Distinct().ToArray();
        var projectNames = projectIds.Length == 0
            ? new Dictionary<string, string>()
            : (await db.Projects.Find(x => projectIds.Contains(x.Id)).Project(x => new { x.Id, x.Name }).ToListAsync())
                .ToDictionary(x => x.Id, x => x.Name);
        var projects = tasks.Where(x => x.ProjectId is not null && projectNames.ContainsKey(x.ProjectId))
            .GroupBy(x => x.ProjectId!)
            .Select(g =>
            {
                var overdue = g.Count(x => x.DueAt < now);
                var dueSoon = g.Count(x => x.DueAt >= now && x.DueAt < now.AddDays(3));
                var blocked = g.Count(x => x.Status == TaskStatuses.Blocked);
                var score = (int)Math.Round(Math.Min(100, (overdue * 3 + blocked * 2 + dueSoon) * 100.0 / Math.Max(3, g.Count() * 3)));
                return new ProjectRisk(g.Key, projectNames[g.Key], g.Count(), overdue, dueSoon, blocked, score);
            })
            .Where(x => x.Overdue + x.Blocked + x.DueSoon > 0)
            .OrderByDescending(x => x.Score).Take(10).ToArray();

        var workload = tasks.SelectMany(task => WorkEndpoints.TaskAssignees(task).Distinct().Select(id => (id, task)))
            .GroupBy(x => x.id)
            .Select(g =>
            {
                var open = g.Count();
                var overdue = g.Count(x => x.task.DueAt < now);
                var dueSoon = g.Count(x => x.task.DueAt >= now && x.task.DueAt < now.AddDays(7));
                var high = g.Count(x => x.task.Priority is "high" or "urgent");
                var blocked = g.Count(x => x.task.Status == TaskStatuses.Blocked);
                var load = Load(open, overdue, dueSoon, high, blocked);
                var level = LoadLevel(open, overdue);
                var reasons = new List<string> { $"{open} việc mở" };
                if (overdue > 0) reasons.Add($"{overdue} trễ hạn");
                if (dueSoon > 0) reasons.Add($"{dueSoon} đến hạn trong 7 ngày");
                return new WorkloadItem(g.Key, names.GetValueOrDefault(g.Key, ""), g.First().task.Department, "",
                    open, overdue, dueSoon, high, blocked, 0, null, Math.Round(load, 1), Suitability(load, null), level, reasons.ToArray());
            })
            .OrderByDescending(x => x.Load).Take(20).ToArray();

        return new RiskReport(
            tasks.Count,
            tasks.Count(x => x.DueAt < now),
            tasks.Count(x => x.DueAt >= now && x.DueAt < now.AddDays(2)),
            tasks.Count(x => x.Status == TaskStatuses.Blocked),
            items.Count(x => x.Level == "Cao"),
            items.OrderByDescending(x => x.Score).ThenBy(x => x.DueAt ?? DateTime.MaxValue).Take(30).ToArray(),
            projects,
            workload);
    }

    /// <summary>Chấm điểm rủi ro trễ hạn của một việc (0–100) kèm lý do.</summary>
    public static (int Score, string[] Reasons) ScoreTask(DeskTask task, DateTime now, int assigneeOpen)
    {
        var score = 0;
        var reasons = new List<string>();
        if (task.DueAt is { } due)
        {
            var hours = (due - now).TotalHours;
            if (hours < 0)
            {
                var days = (int)Math.Ceiling(-hours / 24);
                score += 60 + Math.Min(days * 2, 20);
                reasons.Add($"Đã trễ {days} ngày");
            }
            else if (hours <= 48)
            {
                if (task.Status == TaskStatuses.Todo)
                {
                    score += 35;
                    reasons.Add($"Còn {Math.Max(1, (int)Math.Round(hours))} giờ mà chưa bắt đầu");
                }
                else
                {
                    score += 15;
                    reasons.Add($"Sắp đến hạn (còn {Math.Max(1, (int)Math.Round(hours))} giờ)");
                }
            }
            if (hours <= 72 && task.Checklist.Count >= 2)
            {
                var doneItems = task.Checklist.Count(x => x.Done);
                if (doneItems * 2 < task.Checklist.Count)
                {
                    score += 15;
                    reasons.Add($"Checklist mới xong {doneItems}/{task.Checklist.Count}");
                }
            }
        }
        if (task.Status == TaskStatuses.Blocked)
        {
            score += 30;
            reasons.Add("Đang bị chặn");
        }
        var idleDays = (now - task.UpdatedAt).TotalDays;
        if (idleDays >= 7 && !(task.DueAt < now))
        {
            score += 10;
            reasons.Add($"Không cập nhật {(int)idleDays} ngày");
        }
        if (assigneeOpen >= OverloadThreshold)
        {
            score += 10;
            reasons.Add($"Người làm đang có {assigneeOpen} việc mở");
        }
        if (task.Priority == "urgent") { score += 15; reasons.Add("Ưu tiên khẩn cấp"); }
        else if (task.Priority == "high") { score += 10; reasons.Add("Ưu tiên cao"); }
        return (Math.Min(score, 100), reasons.ToArray());
    }

    public static string RiskLevel(int score) => score >= 60 ? "Cao" : score >= 30 ? "Trung bình" : "Thấp";
}
