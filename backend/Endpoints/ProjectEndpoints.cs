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

        org.MapGet("/projects", async (string organizationId, bool? archived, DateTime? from, DateTime? to,
            string? dateField, ClaimsPrincipal principal,
            AccessControl access, DeskDb db) =>
        {
            var ctx = await access.ForRequestAsync(principal, organizationId);
            if (ctx is null) return NotMember();
            var scope = ctx.Scope("tasks.view");
            if (scope == DataScope.None) return Denied();
            if (from is not null && to is not null && from.Value >= to.Value)
                return Invalid("Ngày bắt đầu phải trước ngày kết thúc.");
            if (dateField is not null && dateField is not ("created" or "due"))
                return Invalid("Trường ngày lọc không hợp lệ.");

            var (filter, visibleProjectIds) = await VisibleProjectFilterAsync(db, ctx, scope, archived ?? false);
            var projectFilter = Builders<DeskProject>.Filter;
            if (dateField == "due")
            {
                if (from is not null) filter &= projectFilter.Gte(x => x.DueAt, from.Value.ToUniversalTime());
                if (to is not null) filter &= projectFilter.Lt(x => x.DueAt, to.Value.ToUniversalTime());
            }
            else
            {
                if (from is not null) filter &= projectFilter.Gte(x => x.CreatedAt, from.Value.ToUniversalTime());
                if (to is not null) filter &= projectFilter.Lt(x => x.CreatedAt, to.Value.ToUniversalTime());
            }
            var projects = await db.Projects.Find(filter).SortByDescending(x => x.UpdatedAt).Limit(500).ToListAsync();
            if (projects.Count == 0) return Results.Ok(Array.Empty<object>());

            var tasks = await db.Tasks.Find(WorkEndpoints.TaskVisibility(ctx, scope)
                    & Builders<DeskTask>.Filter.In(x => x.ProjectId, projects.Select(x => x.Id)))
                .Limit(5000).ToListAsync();
            var counts = tasks.GroupBy(x => x.ProjectId).ToDictionary(
                x => x.Key!,
                x => (total: x.Count(), done: x.Count(task => task.Status == TaskStatuses.Done)));

            var names = await db.NamesAsync(projects.SelectMany(PeopleOf));
            return Results.Ok(projects.Select(project => ProjectDto(project, ctx, counts.GetValueOrDefault(project.Id), names)));
        });

        org.MapPost("/projects", async (string organizationId, CreateProjectRequest request, ClaimsPrincipal principal,
            AccessControl access, DeskDb db, AuditWriter audit, Notifier notifier) =>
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

            var (team, teamError) = await TeamAsync(db, organizationId, request.ManagerId, request.MemberIds);
            if (teamError is not null) return Invalid(teamError);

            var project = new DeskProject
            {
                OrganizationId = organizationId,
                Name = name,
                Description = Trim(request.Description, 2000),
                Department = department,
                CreatedBy = ctx.UserId,
                DueAt = request.DueAt?.ToUniversalTime(),
                ManagerId = team.ManagerId,
                MemberIds = team.MemberIds
            };
            await db.Projects.InsertOneAsync(project);
            await audit.WriteAsync(organizationId, ctx.UserId, "project.created", project.Id, project.Name);
            await notifier.ToUsersAsync(organizationId, PeopleOf(project).Where(x => x != ctx.UserId), "project.added",
                new { id = project.Id, title = project.Name });
            var names = await db.NamesAsync(PeopleOf(project));
            return Results.Created($"/api/organizations/{organizationId}/projects/{project.Id}", ProjectDto(project, ctx, (0, 0), names));
        });

        org.MapPatch("/projects/{projectId}", async (string organizationId, string projectId, UpdateProjectRequest request,
            ClaimsPrincipal principal, AccessControl access, DeskDb db, AuditWriter audit, Notifier notifier) =>
        {
            var ctx = await access.ForRequestAsync(principal, organizationId);
            if (ctx is null) return NotMember();
            var project = await FindVisibleProjectAsync(db, ctx, projectId);
            if (project is null) return Results.NotFound();

            var canEdit = CanEdit(project, ctx);
            var canArchive = CanArchive(project, ctx);
            if ((request.Name is not null || request.Description is not null || request.Department is not null || request.DueAt is not null
                    || request.ManagerId is not null || request.MemberIds is not null)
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
            var previousPeople = PeopleOf(project).ToHashSet();
            if (request.ManagerId is not null || request.MemberIds is not null)
            {
                var (team, teamError) = await TeamAsync(db, organizationId,
                    request.ManagerId ?? project.ManagerId, request.MemberIds ?? project.MemberIds);
                if (teamError is not null) return Invalid(teamError);
                project.ManagerId = team.ManagerId;
                project.MemberIds = team.MemberIds;
            }
            project.UpdatedAt = DateTime.UtcNow;
            await db.Projects.ReplaceOneAsync(x => x.Id == project.Id, project);
            await audit.WriteAsync(organizationId, ctx.UserId, "project.updated", project.Id, project.Name);
            var added = PeopleOf(project).Where(x => !previousPeople.Contains(x) && x != ctx.UserId).ToArray();
            if (added.Length > 0)
                await notifier.ToUsersAsync(organizationId, added, "project.added", new { id = project.Id, title = project.Name });
            var names = await db.NamesAsync(PeopleOf(project));
            return Results.Ok(ProjectDto(project, ctx, (0, 0), names));
        });

        // Xóa dự án: công việc trong dự án được giữ lại (chỉ bỏ liên kết với dự án).
        org.MapDelete("/projects/{projectId}", async (string organizationId, string projectId, ClaimsPrincipal principal,
            AccessControl access, DeskDb db, AuditWriter audit) =>
        {
            var ctx = await access.ForRequestAsync(principal, organizationId);
            if (ctx is null) return NotMember();
            var project = await FindVisibleProjectAsync(db, ctx, projectId);
            if (project is null) return Results.NotFound(new { message = "Không tìm thấy dự án." });
            if (!CanArchive(project, ctx)) return Denied("Bạn không có quyền xóa dự án này.");
            var detached = await db.Tasks.UpdateManyAsync(x => x.OrganizationId == organizationId && x.ProjectId == project.Id,
                Builders<DeskTask>.Update.Set(x => x.ProjectId, null));
            await db.Projects.DeleteOneAsync(x => x.Id == project.Id);
            await audit.WriteAsync(organizationId, ctx.UserId, "project.deleted", project.Id,
                $"{project.Name} ({detached.ModifiedCount} công việc được giữ lại)");
            return Results.NoContent();
        });
    }

    private static object ProjectDto(DeskProject project, MemberContext ctx, (int total, int done) counts,
        Dictionary<string, string> names) => new
    {
        project.Id,
        project.Name,
        project.Description,
        project.Department,
        project.DueAt,
        project.Archived,
        project.CreatedAt,
        project.UpdatedAt,
        project.ManagerId,
        managerName = project.ManagerId is null ? null : names.GetValueOrDefault(project.ManagerId),
        memberIds = project.MemberIds,
        members = project.MemberIds.Select(id => new { id, name = names.GetValueOrDefault(id, "") }),
        taskCount = counts.total,
        completedCount = counts.done,
        canEdit = CanEdit(project, ctx),
        canArchive = CanArchive(project, ctx)
    };

    /// <summary>Người tạo, quản lý dự án hoặc người có quyền sửa việc trong phạm vi đều sửa được dự án.</summary>
    private static bool CanEdit(DeskProject project, MemberContext ctx) =>
        project.CreatedBy == ctx.UserId || project.ManagerId == ctx.UserId
        || Covers(ctx.Scope("tasks.update"), ctx, project.Department, [project.CreatedBy]);

    private static bool CanArchive(DeskProject project, MemberContext ctx) =>
        project.CreatedBy == ctx.UserId || project.ManagerId == ctx.UserId
        || Covers(ctx.Scope("tasks.delete"), ctx, project.Department, [project.CreatedBy]);

    internal static IEnumerable<string> PeopleOf(DeskProject project) =>
        project.MemberIds.Append(project.ManagerId ?? "").Where(x => !string.IsNullOrEmpty(x)).Distinct();

    private sealed record Team(string? ManagerId, string[] MemberIds);

    /// <summary>Kiểm tra quản lý và thành viên dự án đều là thành viên nội bộ đang hoạt động.</summary>
    private static async Task<(Team Team, string? Error)> TeamAsync(DeskDb db, string organizationId, string? managerId, string[]? memberIds)
    {
        var manager = string.IsNullOrWhiteSpace(managerId) ? null : managerId.Trim();
        var members = (memberIds ?? []).Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x.Trim()).Distinct().Take(50).ToArray();
        var all = members.Append(manager ?? "").Where(x => x.Length > 0).Distinct().ToArray();
        if (all.Length > 0)
        {
            var valid = await db.Memberships.CountDocumentsAsync(x => x.OrganizationId == organizationId && all.Contains(x.UserId)
                && x.Status == MemberStatuses.Active && x.Kind == MemberKinds.Member);
            if (valid != all.Length) return (new Team(null, []), "Quản lý và thành viên dự án phải là thành viên nội bộ đang hoạt động.");
        }
        return (new Team(manager, members), null);
    }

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
        var ownedByMe = (scope == DataScope.Own
            ? projectFilter.Eq(x => x.CreatedBy, ctx.UserId)
            : projectFilter.In(x => x.CreatedBy, ctx.People))
            | projectFilter.AnyIn(x => x.MemberIds, ctx.People)
            | projectFilter.In(x => x.ManagerId, ctx.People);
        if (scope == DataScope.Department)
            filter &= projectFilter.Eq(x => x.Department, ctx.Department) | ownedByMe
                | projectFilter.In(x => x.Id, linkedProjectIds);
        else
            filter &= ownedByMe | projectFilter.In(x => x.Id, linkedProjectIds);
        return (filter, linkedProjectIds);
    }
}
