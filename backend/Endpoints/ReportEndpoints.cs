using System.Security.Claims;
using ExecutiveDesk.Api.Security;
using MongoDB.Driver;
using static ExecutiveDesk.Api.Endpoints.Guards;

namespace ExecutiveDesk.Api.Endpoints;

public static class ReportEndpoints
{
    public static void MapReportEndpoints(this WebApplication app)
    {
        var org = app.MapGroup("/api/organizations/{organizationId}").RequireAuthorization("TenantUser");

        org.MapGet("/reports", async (string organizationId, DateTime? from, DateTime? to, string? department,
            ClaimsPrincipal principal, AccessControl access, DeskDb db) =>
        {
            var ctx = await access.ForRequestAsync(principal, organizationId);
            if (ctx is null) return NotMember();
            var reportScope = ctx.Scope("reports.view");
            var taskScope = ctx.Scope("tasks.view");
            if (reportScope == DataScope.None || taskScope == DataScope.None) return Denied();
            var scope = (DataScope)Math.Min((int)reportScope, (int)taskScope);

            var start = from?.ToUniversalTime() ?? DateTime.UtcNow.Date.AddDays(-29);
            var end = to?.ToUniversalTime() ?? DateTime.UtcNow.Date.AddDays(1);
            if (start >= end) return Invalid("Ngày bắt đầu phải trước ngày kết thúc.");
            if ((end - start).TotalDays > 366) return Invalid("Khoảng thời gian báo cáo tối đa là 366 ngày.");
            var selectedDepartment = Trim(department, 80);

            var f = Builders<DeskTask>.Filter;
            var filter = WorkEndpoints.TaskVisibility(ctx, scope)
                & f.Gte(x => x.CreatedAt, start) & f.Lt(x => x.CreatedAt, end);
            if (selectedDepartment.Length > 0) filter &= f.Eq(x => x.Department, selectedDepartment);

            var byStatus = await db.Tasks.Aggregate().Match(filter)
                .Group(x => x.Status, g => new StatusCount { Status = g.Key, Count = g.Count() }).ToListAsync();
            var overdue = await db.Tasks.CountDocumentsAsync(filter & f.Ne(x => x.Status, TaskStatuses.Done)
                & f.Lt(x => x.DueAt, DateTime.UtcNow));
            var workload = await db.Tasks.Aggregate().Match(filter)
                .Group(x => new { x.AssigneeId, x.Department },
                    g => new WorkloadCount { AssigneeId = g.Key.AssigneeId, Department = g.Key.Department, Total = g.Count() })
                .ToListAsync();
            var projectProgress = await db.Tasks.Aggregate().Match(filter & f.Ne(x => x.ProjectId, null))
                .Group(x => x.ProjectId,
                    g => new ProjectCount
                    {
                        ProjectId = g.Key!,
                        Total = g.Count(),
                        Completed = g.Count(x => x.Status == TaskStatuses.Done)
                    })
                .ToListAsync();

            var names = await db.NamesAsync(workload.Select(x => x.AssigneeId));
            var projectIds = projectProgress.Select(x => x.ProjectId).Where(x => !string.IsNullOrEmpty(x)).Distinct().ToArray();
            var projectNames = new Dictionary<string, string>();
            if (projectIds.Length > 0)
            {
                var projects = await db.Projects.Find(x =>
                        x.OrganizationId == organizationId && projectIds.Contains(x.Id))
                    .Project(x => new { x.Id, x.Name }).ToListAsync();
                projectNames = projects.ToDictionary(x => x.Id, x => x.Name);
            }

            return Results.Ok(new
            {
                from = start,
                to = end,
                department = selectedDepartment,
                totalTasks = byStatus.Sum(x => x.Count),
                overdueTasks = overdue,
                statuses = byStatus.OrderBy(x => Array.IndexOf(TaskStatuses.All, x.Status))
                    .Select(x => new { x.Status, x.Count }),
                workload = workload.OrderByDescending(x => x.Total).Select(x => new
                {
                    x.AssigneeId,
                    name = names.GetValueOrDefault(x.AssigneeId, ""),
                    x.Department,
                    x.Total
                }),
                projects = projectProgress
                    .Where(x => !string.IsNullOrEmpty(x.ProjectId) && projectNames.ContainsKey(x.ProjectId))
                    .Select(x => new { id = x.ProjectId, name = projectNames[x.ProjectId], x.Total, x.Completed })
                    .OrderBy(x => x.name)
            });
        });
    }

    private sealed class StatusCount
    {
        public string Status { get; set; } = "";
        public int Count { get; set; }
    }

    private sealed class WorkloadCount
    {
        public string AssigneeId { get; set; } = "";
        public string Department { get; set; } = "";
        public int Total { get; set; }
    }

    private sealed class ProjectCount
    {
        public string ProjectId { get; set; } = "";
        public int Total { get; set; }
        public int Completed { get; set; }
    }
}
