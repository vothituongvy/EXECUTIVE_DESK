using System.Globalization;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using ExecutiveDesk.Api.Security;
using MongoDB.Driver;
using static ExecutiveDesk.Api.Endpoints.Guards;

namespace ExecutiveDesk.Api.Endpoints;

/// <summary>Xuất lịch họp (.ics) và sao lưu dữ liệu tổ chức (JSON).</summary>
public static class ExportEndpoints
{
    public static void MapExportEndpoints(this WebApplication app)
    {
        var org = app.MapGroup("/api/organizations/{organizationId}").RequireAuthorization("TenantUser");

        // Lịch họp của tôi (được mời hoặc chủ trì) từ hôm qua đến N ngày tới, định dạng iCalendar.
        org.MapGet("/meetings/export.ics", async (string organizationId, int? days, ClaimsPrincipal principal,
            AccessControl access, DeskDb db) =>
        {
            var ctx = await access.ForRequestAsync(principal, organizationId);
            if (ctx is null) return NotMember();
            var scope = ctx.Scope("meetings.view");
            if (scope == DataScope.None) return Denied();

            var from = DateTime.UtcNow.AddDays(-1);
            var to = DateTime.UtcNow.AddDays(Math.Clamp(days ?? 90, 1, 365));
            var f = Builders<DeskMeeting>.Filter;
            var meetings = await db.Meetings.Find(WorkEndpoints.MeetingVisibility(ctx, scope)
                    & (f.AnyEq(x => x.AttendeeIds, ctx.UserId) | f.Eq(x => x.OrganizerId, ctx.UserId))
                    & f.Ne(x => x.Status, "cancelled")
                    & f.Gte(x => x.StartsAt, from) & f.Lt(x => x.StartsAt, to))
                .SortBy(x => x.StartsAt).Limit(500).ToListAsync();

            var stamp = Utc(DateTime.UtcNow);
            var ics = new StringBuilder();
            Line(ics, "BEGIN:VCALENDAR");
            Line(ics, "VERSION:2.0");
            Line(ics, "PRODID:-//Executive Desk//Meetings//VI");
            Line(ics, "CALSCALE:GREGORIAN");
            Line(ics, "METHOD:PUBLISH");
            Line(ics, "X-WR-CALNAME:Executive Desk");
            foreach (var meeting in meetings)
            {
                Line(ics, "BEGIN:VEVENT");
                Line(ics, $"UID:{meeting.Id}@executive-desk");
                Line(ics, $"DTSTAMP:{stamp}");
                Line(ics, $"DTSTART:{Utc(meeting.StartsAt)}");
                Line(ics, $"DTEND:{Utc(meeting.EndsAt > meeting.StartsAt ? meeting.EndsAt : meeting.StartsAt.AddHours(1))}");
                Line(ics, $"SUMMARY:{Escape(meeting.Title)}");
                if (!string.IsNullOrWhiteSpace(meeting.GoogleMeetUrl))
                {
                    Line(ics, $"LOCATION:{Escape(meeting.GoogleMeetUrl)}");
                    Line(ics, $"URL:{Escape(meeting.GoogleMeetUrl)}");
                }
                else if (!string.IsNullOrWhiteSpace(meeting.Location)) Line(ics, $"LOCATION:{Escape(meeting.Location)}");
                if (!string.IsNullOrWhiteSpace(meeting.Agenda)) Line(ics, $"DESCRIPTION:{Escape(meeting.Agenda)}");
                Line(ics, "END:VEVENT");
            }
            Line(ics, "END:VCALENDAR");
            return Results.File(Encoding.UTF8.GetBytes(ics.ToString()), "text/calendar; charset=utf-8", "lich-hop-executive-desk.ics");
        });

        // Sao lưu toàn bộ dữ liệu nghiệp vụ của tổ chức. Chỉ chủ sở hữu; không kèm mật khẩu, khóa 2 lớp hay nội dung tệp.
        org.MapGet("/export/backup", async (string organizationId, ClaimsPrincipal principal, AccessControl access,
            DeskDb db, AuditWriter audit) =>
        {
            var ctx = await access.ForRequestAsync(principal, organizationId);
            if (ctx is null) return NotMember();
            if (!ctx.IsOwner) return Denied("Chỉ chủ sở hữu tổ chức mới tải được bản sao lưu.");

            var organization = await db.Organizations.Find(x => x.Id == organizationId).FirstOrDefaultAsync();
            var memberships = await db.Memberships.Find(x => x.OrganizationId == organizationId).ToListAsync();
            var userIds = memberships.Select(x => x.UserId).ToArray();
            var users = await db.Users.Find(x => userIds.Contains(x.Id))
                .Project(x => new { x.Id, x.Email, x.DisplayName, x.CreatedAt }).ToListAsync();
            var documents = await db.Documents.Find(x => x.OrganizationId == organizationId)
                .Project(x => new
                {
                    x.Id, x.Title, x.FileName, x.ContentType, x.Size, x.Department, x.UploadedBy, x.SharedWith,
                    x.TaskId, x.MeetingId, x.CreatedAt, storedOnCloudinary = x.CloudAssetId != null
                }).ToListAsync();

            var backup = new
            {
                format = "executive-desk-backup",
                version = 1,
                exportedAt = DateTime.UtcNow,
                exportedBy = ctx.UserId,
                organization,
                users,
                memberships,
                departments = await db.Departments.Find(x => x.OrganizationId == organizationId).ToListAsync(),
                roles = await db.Roles.Find(x => x.OrganizationId == organizationId).ToListAsync(),
                projects = await db.Projects.Find(x => x.OrganizationId == organizationId).ToListAsync(),
                tasks = await db.Tasks.Find(x => x.OrganizationId == organizationId).ToListAsync(),
                taskComments = await db.TaskComments.Find(x => x.OrganizationId == organizationId).ToListAsync(),
                meetings = await db.Meetings.Find(x => x.OrganizationId == organizationId).ToListAsync(),
                approvals = await db.Approvals.Find(x => x.OrganizationId == organizationId).ToListAsync(),
                delegations = await db.Delegations.Find(x => x.OrganizationId == organizationId).ToListAsync(),
                documents,
                auditLogs = await db.Audits.Find(x => x.OrganizationId == organizationId)
                    .SortByDescending(x => x.CreatedAt).Limit(5000).ToListAsync()
            };
            await audit.WriteAsync(organizationId, ctx.UserId, "organization.exported", organizationId, "backup");
            var json = JsonSerializer.SerializeToUtf8Bytes(backup, new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true });
            var name = $"executive-desk-{organization?.Slug ?? organizationId}-{DateTime.UtcNow:yyyyMMdd-HHmm}.json";
            return Results.File(json, "application/json", name);
        });
    }

    private static string Utc(DateTime value) =>
        DateTime.SpecifyKind(value, DateTimeKind.Utc).ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);

    private static string Escape(string value) =>
        value.Replace("\\", "\\\\").Replace(";", "\\;").Replace(",", "\\,").Replace("\r\n", "\\n").Replace("\n", "\\n").Replace("\r", "");

    /// <summary>Dòng iCalendar kết thúc bằng CRLF và gập ở ~70 ký tự (dòng tiếp theo bắt đầu bằng dấu cách).</summary>
    private static void Line(StringBuilder sb, string text)
    {
        const int width = 70;
        for (var i = 0; i < text.Length; i += width)
        {
            if (i > 0) sb.Append(' ');
            sb.Append(text, i, Math.Min(width, text.Length - i)).Append("\r\n");
        }
        if (text.Length == 0) sb.Append("\r\n");
    }
}
