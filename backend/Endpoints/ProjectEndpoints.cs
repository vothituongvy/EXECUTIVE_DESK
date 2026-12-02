using System.Security.Claims;
using ExecutiveDesk.Api.Security;
using MongoDB.Driver;
using static ExecutiveDesk.Api.Endpoints.Guards;

namespace ExecutiveDesk.Api.Endpoints;

public static class ProjectEndpoints
{
    public static void MapProjectEndpoints(this WebApplication app)
    {
        var org = app.MapGroup("/api/organizations/{organizationId}").RequireAuthorization("TenantUser");

        org.MapGet("/projects", async (string organizationId, bool? archived, ClaimsPrincipal principal,
            AccessControl access, DeskDb db) =>
        {
            var ctx = await access.ForRequestAsync(principal, organizationId);
            if (ctx is null) return NotMember();
            var scope = ctx.Scope("tasks.view");
            if (scope == DataScope.None) return Denied();

            var (filter, visibleProjectIds) = await VisibleProjectFilterAsync(db, ctx, scope, archived ?? false);
            var projects = await db.Projects.Find(filter).SortByDescending(x => x.UpdatedAt).Limit(500).ToListAsync();
            if (projects.Count == 0) return Results.Ok(Array.Empty<object>());

            var tasks = await db.Tasks.Find(WorkEndpoints.TaskVisibility(ctx, scope)
                    & Builders<DeskTask>.Filter.In(x => x.ProjectId, projects.Select(x => x.Id)))
                .Limit(5000).ToListAsync();
            var counts = tasks.GroupBy(x => x.ProjectId).ToDictionary(
                x => x.Key!,
                x => (total: x.Count(), done: x.Count(task => task.Status == TaskStatuses.Done)));

            return Results.Ok(projects.Select(project => ProjectDto(project, ctx, counts.GetValueOrDefault(project.Id))));
        });

        org.MapPost("/projects", async (string organizationId, CreateProjectRequest request, ClaimsPrincipal principal,
            AccessControl access, DeskDb db, AuditWriter audit) =>
        {
            var ctx = await access.ForRequestAsync(principal, organizationId);
            if (ctx is null) return NotMember();
            var scope = ctx.Scope("tasks.create");
            if (scope == DataScope.None) return Denied();

            var name = Trim(request.Name, 120);
            if (name.Length < 2) return Invalid("Tên dự án cần ít nhất 2 ký tự.");
            var department = Trim(request.Department, 80);
            if (scope == DataScope.Department && department != ctx.Department)
                return Denied("Bạn chỉ có thể tạo dự án cho phòng ban của mình.");
            if (scope < DataScope.Department) department = ctx.Department;

            var project = new DeskProject
            {
                OrganizationId = organizationId,
                Name = name,
                Description = Trim(request.Description, 2000),
                Department = department,
                CreatedBy = ctx.UserId,
                DueAt = request.DueAt?.ToUniversalTime()
            };
            await db.Projects.InsertOneAsync(project);
            await audit.WriteAsync(organizationId, ctx.UserId, "project.created", project.Id, project.Name);
            return Results.Created($"/api/organizations/{organizationId}/projects/{project.Id}", ProjectDto(project, ctx, (0, 0)));
        });

        org.MapPatch("/projects/{projectId}", async (string organizationId, string projectId, UpdateProjectRequest request,
            ClaimsPrincipal principal, AccessControl access, DeskDb db, AuditWriter audit) =>
        {
            var ctx = await access.ForRequestAsync(principal, organizationId);
            if (ctx is null) return NotMember();
            var project = await FindVisibleProjectAsync(db, ctx, projectId);
            if (project is null) return Results.NotFound();

            var canEdit = project.CreatedBy == ctx.UserId
                || Covers(ctx.Scope("tasks.update"), ctx, project.Department, [project.CreatedBy]);
            var canArchive = project.CreatedBy == ctx.UserId
                || Covers(ctx.Scope("tasks.delete"), ctx, project.Department, [project.CreatedBy]);
            if ((request.Name is not null || request.Description is not null || request.Department is not null || request.DueAt is not null)
                && !canEdit) return Denied("Bạn không có quyền sửa dự án này.");
            if (request.Archived is not null && !canArchive) return Denied("Bạn không có quyền lưu trữ dự án này.");

            if (request.Name is not null)
            {
                var name = Trim(request.Name, 120);
                if (name.Length < 2) return Invalid("Tên dự án cần ít nhất 2 ký tự.");
                project.Name = name;
            }
            if (request.Description is not null) project.Description = Trim(request.Description, 2000);
            if (request.Department is not null)
            {
                var department = Trim(request.Department, 80);
                if (!Covers(ctx.Scope("tasks.update"), ctx, department, [project.CreatedBy]))
                    return Denied("Bạn không có quyền chuyển dự án sang phòng ban này.");
                project.Department = department;
            }
            if (request.DueAt is not null) project.DueAt = request.DueAt.Value.ToUniversalTime();
            if (request.Archived is not null) project.Archived = request.Archived.Value;
            project.UpdatedAt = DateTime.UtcNow;
            await db.Projects.ReplaceOneAsync(x => x.Id == project.Id, project);
            await audit.WriteAsync(organizationId, ctx.UserId, "project.updated", project.Id, project.Name);
            return Results.Ok(ProjectDto(project, ctx, (0, 0)));
        });
    }

    private static object ProjectDto(DeskProject project, MemberContext ctx, (int total, int done) counts) => new
    {
        project.Id,
        project.Name,
        project.Description,
        project.Department,
        project.DueAt,
        project.Archived,
        project.CreatedAt,
        project.UpdatedAt,
        taskCount = counts.total,
        completedCount = counts.done,
        canEdit = project.CreatedBy == ctx.UserId
            || Covers(ctx.Scope("tasks.update"), ctx, project.Department, [project.CreatedBy]),
        canArchive = project.CreatedBy == ctx.UserId
            || Covers(ctx.Scope("tasks.delete"), ctx, project.Department, [project.CreatedBy])
    };

    private static async Task<DeskProject?> FindVisibleProjectAsync(DeskDb db, MemberContext ctx, string projectId)
    {
        var scope = ctx.Scope("tasks.view");
        if (scope == DataScope.None) return null;
        var (filter, _) = await VisibleProjectFilterAsync(db, ctx, scope, archived: null);
        return await db.Projects.Find(filter & Builders<DeskProject>.Filter.Eq(x => x.Id, projectId)).FirstOrDefaultAsync();
    }

    private static async Task<(FilterDefinition<DeskProject> Filter, string[] ProjectIds)> VisibleProjectFilterAsync(
        DeskDb db, MemberContext ctx, DataScope scope, bool? archived)
    {
        var projectFilter = Builders<DeskProject>.Filter;
        var filter = projectFilter.Eq(x => x.OrganizationId, ctx.OrganizationId);
        if (archived is not null) filter &= projectFilter.Eq(x => x.Archived, archived.Value);

        var taskFilter = WorkEndpoints.TaskVisibility(ctx, scope)
            & Builders<DeskTask>.Filter.Ne(x => x.ProjectId, null);
        var linkedProjectIds = (await db.Tasks.Distinct(x => x.ProjectId, taskFilter).ToListAsync())
            .Where(x => !string.IsNullOrEmpty(x)).Select(x => x!).ToArray();

        if (scope == DataScope.Organization) return (filter, linkedProjectIds);
        var ownedByMe = scope == DataScope.Own
            ? projectFilter.Eq(x => x.CreatedBy, ctx.UserId)
            : projectFilter.In(x => x.CreatedBy, ctx.People);
        if (scope == DataScope.Department)
            filter &= projectFilter.Eq(x => x.Department, ctx.Department) | ownedByMe
                | projectFilter.In(x => x.Id, linkedProjectIds);
        else
            filter &= ownedByMe | projectFilter.In(x => x.Id, linkedProjectIds);
        return (filter, linkedProjectIds);
    }
}
