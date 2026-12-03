using System.Security.Cryptography;
using System.Text;
using MongoDB.Driver;

namespace ExecutiveDesk.Api.Endpoints;

/// <summary>
/// Việc định kỳ gọi từ cron-job.org. Bảo vệ bằng header "X-Job-Secret" phải khớp biến Jobs__Secret.
/// </summary>
public static class JobEndpoints
{
    public static void MapJobEndpoints(this WebApplication app)
    {
        // Mỗi sáng: gửi thông báo đẩy "hôm nay có X việc đến hạn, Y việc trễ, Z cuộc họp" cho từng người.
        app.MapPost("/api/jobs/daily-reminders", async (HttpRequest request, IConfiguration configuration, DeskDb db,
            PushSender push, ILoggerFactory loggers) =>
        {
            var secret = configuration["Jobs:Secret"];
            var supplied = request.Headers["X-Job-Secret"].ToString();
            if (string.IsNullOrWhiteSpace(secret)
                || !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(supplied)))
                return Results.NotFound();
            if (!push.Enabled)
                return Results.Ok(new { sent = 0, message = "Thông báo đẩy Firebase chưa được cấu hình." });

            var zone = AssistantZone.Get(configuration);
            var localToday = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, zone).Date;
            var dayStart = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(localToday, DateTimeKind.Unspecified), zone);
            var dayEnd = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(localToday.AddDays(1), DateTimeKind.Unspecified), zone);
            var now = DateTime.UtcNow;

            var activeOrganizations = await db.Organizations.Find(x => x.Status == "active").Project(x => x.Id).ToListAsync();
            var members = await db.Memberships.Find(x => activeOrganizations.Contains(x.OrganizationId)
                    && x.Status == MemberStatuses.Active && x.Kind != MemberKinds.Guest)
                .Project(x => new { x.OrganizationId, x.UserId }).ToListAsync();
            var memberKeys = members.Select(x => (x.OrganizationId, x.UserId)).ToHashSet();

            var tasks = await db.Tasks.Find(x => activeOrganizations.Contains(x.OrganizationId)
                    && x.Status != TaskStatuses.Done && x.DueAt != null && x.DueAt < dayEnd)
                .Project(x => new { x.OrganizationId, x.AssigneeId, x.AssigneeIds, x.DueAt }).ToListAsync();
            var meetings = await db.Meetings.Find(x => activeOrganizations.Contains(x.OrganizationId)
                    && x.Status != "cancelled" && x.StartsAt >= dayStart && x.StartsAt < dayEnd)
                .Project(x => new { x.OrganizationId, x.AttendeeIds, x.OrganizerId }).ToListAsync();

            var counts = new Dictionary<string, (int Due, int Overdue, int Meetings)>();
            void Add(string organizationId, string userId, int due, int overdue, int meeting)
            {
                if (string.IsNullOrEmpty(userId) || !memberKeys.Contains((organizationId, userId))) return;
                var current = counts.GetValueOrDefault(userId);
                counts[userId] = (current.Due + due, current.Overdue + overdue, current.Meetings + meeting);
            }
            foreach (var task in tasks)
            {
                var overdue = task.DueAt < now && task.DueAt < dayStart;
                var assignees = task.AssigneeIds is { Length: > 0 } ? task.AssigneeIds : [task.AssigneeId];
                foreach (var assigneeId in assignees.Distinct())
                    Add(task.OrganizationId, assigneeId, overdue ? 0 : 1, overdue ? 1 : 0, 0);
            }
            foreach (var meeting in meetings)
                foreach (var userId in meeting.AttendeeIds.Append(meeting.OrganizerId).Distinct())
                    Add(meeting.OrganizationId, userId, 0, 0, 1);

            var sent = 0;
            var logger = loggers.CreateLogger("ExecutiveDesk.Jobs");
            foreach (var (userId, count) in counts)
            {
                var parts = new List<string>();
                if (count.Due > 0) parts.Add($"{count.Due} việc đến hạn hôm nay");
                if (count.Overdue > 0) parts.Add($"{count.Overdue} việc trễ hạn");
                if (count.Meetings > 0) parts.Add($"{count.Meetings} cuộc họp");
                if (parts.Count == 0) continue;
                try
                {
                    await push.SendAsync([userId], "tasks", new PushMessage(
                        "Kế hoạch hôm nay", string.Join(" · ", parts), "/", $"daily:{localToday:yyyyMMdd}"));
                    sent++;
                }
                catch (Exception exception)
                {
                    logger.LogWarning(exception, "Không gửi được nhắc việc cho {UserId}.", userId);
                }
            }
            return Results.Ok(new { sent, date = localToday.ToString("yyyy-MM-dd") });
        }).AllowAnonymous();
    }
}
