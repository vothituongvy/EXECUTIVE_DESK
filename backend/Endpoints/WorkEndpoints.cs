using System.Security.Claims;
using ExecutiveDesk.Api.Security;
using MongoDB.Driver;
using static ExecutiveDesk.Api.Endpoints.Guards;

namespace ExecutiveDesk.Api.Endpoints;

/// <summary>Phân hệ nghiệp vụ hằng ngày: Hôm nay, Công việc, Lịch họp, Phê duyệt.</summary>
public static class WorkEndpoints
{
    private static readonly string[] Priorities = ["low", "normal", "high", "urgent"];
    private static readonly string[] Recurrences = ["none", "daily", "weekly", "monthly"];

    public static void MapWorkEndpoints(this WebApplication app)
    {
        var org = app.MapGroup("/api/organizations/{organizationId}").RequireAuthorization("TenantUser");

        // ═════════════ HÔM NAY ═════════════
        org.MapGet("/home", async (string organizationId, DateTime? from, DateTime? to, ClaimsPrincipal principal,
            AccessControl access, DeskDb db) =>
        {
            var ctx = await access.ForRequestAsync(principal, organizationId);
            if (ctx is null) return NotMember();
            var now = DateTime.UtcNow;
            var dayStart = from?.ToUniversalTime() ?? now.Date;
            var dayEnd = to?.ToUniversalTime() ?? dayStart.AddDays(1);

            var t = Builders<DeskTask>.Filter;
            var open = t.Eq(x => x.OrganizationId, organizationId) & t.Ne(x => x.Status, TaskStatuses.Done);
            var mine = await db.Tasks.Find(open & AssigneeFilter(t, [ctx.UserId])).Limit(200).ToListAsync();
            var people = ctx.People;
            var followUps = await db.Tasks.Find(open
                    & (t.In(x => x.CreatedBy, people) | t.In(x => x.RequestedBy, people))
                    & !AssigneeFilter(t, people))
                .Limit(200).ToListAsync();

            var m = Builders<DeskMeeting>.Filter;
            var meetings = await db.Meetings.Find(m.Eq(x => x.OrganizationId, organizationId)
                    & m.Eq(x => x.Status, "scheduled")
                    & m.Lt(x => x.StartsAt, dayEnd) & m.Gt(x => x.EndsAt, dayStart)
                    & (m.In(x => x.OrganizerId, people) | m.AnyIn(x => x.AttendeeIds, people)))
                .SortBy(x => x.StartsAt).Limit(30).ToListAsync();

            var approvers = ApproverIdentities(ctx);
            var a = Builders<DeskApproval>.Filter;
            var inbox = await db.Approvals.Find(a.Eq(x => x.OrganizationId, organizationId)
                    & a.Eq(x => x.Status, ApprovalStatuses.Pending) & a.In(x => x.ApproverId, approvers))
                .SortBy(x => x.CreatedAt).Limit(50).ToListAsync();
            var myRequests = await db.Approvals.Find(a.Eq(x => x.OrganizationId, organizationId)
                    & a.Eq(x => x.RequesterId, ctx.UserId)
                    & a.In(x => x.Status, new[] { ApprovalStatuses.Pending, ApprovalStatuses.ChangesRequested }))
                .SortByDescending(x => x.CreatedAt).Limit(20).ToListAsync();

            var names = await db.NamesAsync(
                mine.SelectMany(TaskPeople).Concat(followUps.SelectMany(TaskPeople))
                    .Concat(meetings.Select(x => x.OrganizerId))
                    .Concat(inbox.Select(x => x.RequesterId)).Concat(inbox.Select(x => x.ApproverId))
                    .Concat(myRequests.Select(x => x.ApproverId)).Concat(ctx.SupportsUserIds));

            return Results.Ok(new
            {
                counts = new
                {
                    openTasks = mine.Count,
                    overdueTasks = mine.Count(x => x.DueAt < now),
                    dueToday = mine.Count(x => x.DueAt >= dayStart && x.DueAt < dayEnd),
                    meetingsToday = meetings.Count,
                    approvalsWaiting = inbox.Count,
                    followUps = followUps.Count,
                    overdueFollowUps = followUps.Count(x => x.DueAt < now)
                },
                myTasks = SortByUrgency(mine).Take(8).Select(x => TaskDto(x, ctx, names)),
                followUps = SortByUrgency(followUps).Take(6).Select(x => TaskDto(x, ctx, names)),
                meetings = meetings.Select(x => MeetingDto(x, ctx, names)),
                approvalsWaiting = inbox.Take(6).Select(x => ApprovalDto(x, ctx, names)),
                myRequests = myRequests.Take(5).Select(x => ApprovalDto(x, ctx, names)),
                supporting = ctx.SupportsUserIds.Select(id => new { id, name = names.GetValueOrDefault(id, "") })
            });
        });

        // ═════════════ CÔNG VIỆC ═════════════
        // view: mine (giao cho tôi) | assigned_by_me (tôi/lãnh đạo tôi hỗ trợ giao) | all (toàn bộ trong phạm vi quyền)
        org.MapGet("/tasks", async (string organizationId, string? view, string? status, string? q, string? projectId,
            DateTime? from, DateTime? to, string? dateField, ClaimsPrincipal principal,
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

            var t = Builders<DeskTask>.Filter;
            var filter = TaskVisibility(ctx, scope);
            if (view == "mine") filter &= AssigneeFilter(t, [ctx.UserId]);
            else if (view == "assigned_by_me") filter &= (t.In(x => x.CreatedBy, ctx.People) | t.In(x => x.RequestedBy, ctx.People)) & !AssigneeFilter(t, [ctx.UserId]);
            if (status == "open") filter &= t.Ne(x => x.Status, TaskStatuses.Done);
            else if (!string.IsNullOrEmpty(status) && TaskStatuses.All.Contains(status)) filter &= t.Eq(x => x.Status, status);
            if (!string.IsNullOrWhiteSpace(projectId)) filter &= t.Eq(x => x.ProjectId, projectId);
            if (dateField == "due")
            {
                if (from is not null) filter &= t.Gte(x => x.DueAt, from.Value.ToUniversalTime());
                if (to is not null) filter &= t.Lt(x => x.DueAt, to.Value.ToUniversalTime());
            }
            else
            {
                if (from is not null) filter &= t.Gte(x => x.CreatedAt, from.Value.ToUniversalTime());
                if (to is not null) filter &= t.Lt(x => x.CreatedAt, to.Value.ToUniversalTime());
            }
            if (!string.IsNullOrWhiteSpace(q))
                filter &= t.Regex(x => x.Title, new MongoDB.Bson.BsonRegularExpression(System.Text.RegularExpressions.Regex.Escape(q.Trim()), "i"));

            var list = await db.Tasks.Find(filter).SortByDescending(x => x.UpdatedAt)
                .Limit(string.IsNullOrWhiteSpace(projectId) ? 300 : 1000).ToListAsync();
            var names = await db.NamesAsync(list.SelectMany(TaskPeople));
            return Results.Ok(new
            {
                scope = Grant.ScopeName(scope),
                canAssignOthers = ctx.Scope("tasks.assign") > DataScope.Own,
                items = SortByUrgency(list).Select(x => TaskDto(x, ctx, names))
            });
        });

        org.MapPost("/tasks", async (string organizationId, CreateTaskRequest request, ClaimsPrincipal principal,
            AccessControl access, DeskDb db, AuditWriter audit, Notifier notifier) =>
        {
            var ctx = await access.ForRequestAsync(principal, organizationId);
            if (ctx is null) return NotMember();
            if (!ctx.Permissions.Has("tasks.create")) return Denied();
            var title = Trim(request.Title, 200);
            if (title.Length < 2) return Invalid("Tiêu đề công việc cần ít nhất 2 ký tự.");

            var assigneeIds = NormalizeAssignees(request.AssigneeIds, request.AssigneeId, ctx.UserId);
            if (assigneeIds.Length > 20) return Invalid("Mỗi công việc có thể có tối đa 20 người thực hiện.");
            var assignees = await db.Memberships.Find(x => x.OrganizationId == organizationId
                && assigneeIds.Contains(x.UserId) && x.Status == MemberStatuses.Active && x.Kind == MemberKinds.Member).ToListAsync();
            if (assignees.Count != assigneeIds.Length) return Invalid("Người thực hiện phải là thành viên nội bộ đang hoạt động.");
            var assigneeId = assigneeIds[0];
            var assignee = assignees.Single(x => x.UserId == assigneeId);
            DeskProject? project = null;
            if (!string.IsNullOrWhiteSpace(request.ProjectId))
            {
                project = await db.Projects.Find(x => x.OrganizationId == organizationId && x.Id == request.ProjectId && !x.Archived).FirstOrDefaultAsync();
                if (project is null) return Invalid("Dự án không tồn tại hoặc đã lưu trữ.");
                var projectPeople = ProjectEndpoints.PeopleOf(project).ToHashSet();
                if (!Covers(ctx.Scope("tasks.create"), ctx, project.Department, [project.CreatedBy]) && !projectPeople.Contains(ctx.UserId))
                    return Denied("Bạn không có quyền tạo việc trong dự án này.");
                if (assignees.Any(person => !string.IsNullOrEmpty(project.Department)
                    && project.Department != person.Department && !projectPeople.Contains(person.UserId)))
                    return Invalid("Người nhận việc phải thuộc phòng ban của dự án hoặc là thành viên dự án.");
            }
            // Quản lý / người tạo dự án được giao việc trong dự án cho thành viên dự án (kể cả khác phòng ban).
            var leadsProject = project is not null && (project.ManagerId == ctx.UserId || project.CreatedBy == ctx.UserId);
            if (assignees.Any(person => person.UserId != ctx.UserId
                && !(leadsProject && ProjectEndpoints.PeopleOf(project!).Contains(person.UserId))
                && !CoversMember(ctx.Scope("tasks.assign"), ctx, person)))
                return Denied("Bạn không có quyền giao việc cho người này.");

            var requestedBy = string.IsNullOrWhiteSpace(request.RequestedBy) ? ctx.UserId : request.RequestedBy;
            if (requestedBy != ctx.UserId && !ctx.SupportsUserIds.Contains(requestedBy))
                return Denied("Bạn chỉ tạo việc thay cho lãnh đạo mà mình hỗ trợ.");

            var watchers = (request.WatcherIds ?? []).Where(x => !string.IsNullOrWhiteSpace(x))
                .Except(assigneeIds).Distinct().Take(20).ToArray();
            if (watchers.Length > 0 && await db.Memberships.CountDocumentsAsync(x =>
                    x.OrganizationId == organizationId && watchers.Contains(x.UserId) && x.Status == MemberStatuses.Active) != watchers.Length)
                return Invalid("Người theo dõi phải là thành viên đang hoạt động.");

            var task = new DeskTask
            {
                OrganizationId = organizationId,
                Title = title,
                Description = Trim(request.Description, 4000),
                CreatedBy = ctx.UserId,
                RequestedBy = requestedBy,
                AssigneeId = assigneeId,
                AssigneeIds = assigneeIds,
                WatcherIds = watchers,
                Department = assignee.Department,
                ProjectId = project?.Id,
                Priority = Priorities.Contains(request.Priority) ? request.Priority! : "normal",
                DueAt = request.DueAt?.ToUniversalTime(),
                // Việc lặp lại cần có hạn chót để tính kỳ sau.
                Recurrence = request.DueAt is not null && Recurrences.Contains(request.Recurrence) ? request.Recurrence! : "none"
            };
            await db.Tasks.InsertOneAsync(task);
            await audit.WriteAsync(organizationId, ctx.UserId, "task.created", task.Id, task.Title);
            var names = await db.NamesAsync(TaskPeople(task));
            if (assigneeIds.Any(id => id != ctx.UserId))
                await notifier.ToUsersAsync(organizationId, assigneeIds.Concat(watchers), "task.assigned", TaskDto(task, ctx, names));
            return Results.Created($"/api/organizations/{organizationId}/tasks/{task.Id}", TaskDto(task, ctx, names));
        });

        org.MapPatch("/tasks/{taskId}", async (string organizationId, string taskId, UpdateTaskRequest request,
            ClaimsPrincipal principal, AccessControl access, DeskDb db, AuditWriter audit, Notifier notifier) =>
        {
            var ctx = await access.ForRequestAsync(principal, organizationId);
            if (ctx is null) return NotMember();
            var task = await db.Tasks.Find(TaskVisibility(ctx, ctx.Scope("tasks.view")) & Builders<DeskTask>.Filter.Eq(x => x.Id, taskId)).FirstOrDefaultAsync();
            if (task is null) return Results.NotFound(new { message = "Không tìm thấy công việc hoặc bạn không có quyền xem." });
            var caps = TaskCapabilities(task, ctx);
            var changes = new List<string>();
            var wasDone = task.Status == TaskStatuses.Done;

            if (request.Status is not null)
            {
                if (!TaskStatuses.All.Contains(request.Status)) return Invalid("Trạng thái không hợp lệ.");
                if (!caps.CanChangeStatus) return Denied("Chỉ người thực hiện hoặc người giao việc mới cập nhật được trạng thái.");
                task.Status = request.Status;
                task.CompletedAt = request.Status == TaskStatuses.Done ? DateTime.UtcNow : null;
                changes.Add($"status={request.Status}");
            }
            if (request.Title is not null || request.Description is not null || request.DueAt is not null
                || request.Priority is not null || request.ProjectId is not null || request.Recurrence is not null)
            {
                if (!caps.CanEdit) return Denied("Chỉ người giao việc hoặc quản lý mới sửa được nội dung, hạn và mức ưu tiên.");
                if (request.Title is not null)
                {
                    var title = Trim(request.Title, 200);
                    if (title.Length < 2) return Invalid("Tiêu đề quá ngắn.");
                    task.Title = title;
                }
                if (request.Description is not null) task.Description = Trim(request.Description, 4000);
                if (request.DueAt is not null) task.DueAt = request.DueAt.Value.ToUniversalTime();
                if (request.Priority is not null && Priorities.Contains(request.Priority)) task.Priority = request.Priority;
                if (request.Recurrence is not null && Recurrences.Contains(request.Recurrence))
                {
                    if (request.Recurrence != "none" && task.DueAt is null) return Invalid("Việc lặp lại cần có hạn chót.");
                    task.Recurrence = request.Recurrence;
                }
                if (request.ProjectId is not null)
                {
                    if (string.IsNullOrWhiteSpace(request.ProjectId))
                    {
                        task.ProjectId = null;
                    }
                    else
                    {
                        var project = await db.Projects.Find(x =>
                            x.OrganizationId == organizationId && x.Id == request.ProjectId && !x.Archived).FirstOrDefaultAsync();
                        if (project is null) return Invalid("Dự án không tồn tại hoặc đã lưu trữ.");
                        if (!Covers(ctx.Scope("tasks.update"), ctx, project.Department, [project.CreatedBy]))
                            return Denied("Bạn không có quyền chuyển công việc vào dự án này.");
                        var projectPeople = ProjectEndpoints.PeopleOf(project).ToHashSet();
                        var taskAssignees = TaskAssignees(task).ToArray();
                        var assignedMembers = await db.Memberships.Find(x => x.OrganizationId == organizationId
                            && taskAssignees.Contains(x.UserId) && x.Status == MemberStatuses.Active).ToListAsync();
                        if (!string.IsNullOrEmpty(project.Department) && assignedMembers.Any(person =>
                            person.Department != project.Department && !projectPeople.Contains(person.UserId)))
                            return Invalid("Người thực hiện phải thuộc phòng ban của dự án hoặc là thành viên dự án.");
                        task.ProjectId = project.Id;
                    }
                }
                changes.Add("details");
            }
            if (request.AssigneeId is not null || request.AssigneeIds is not null)
            {
                if (!caps.CanReassign) return Denied("Bạn không có quyền chuyển người thực hiện.");
                var nextAssigneeIds = NormalizeAssignees(request.AssigneeIds, request.AssigneeId,
                    request.AssigneeIds is null ? task.AssigneeId : ctx.UserId);
                if (nextAssigneeIds.Length > 20) return Invalid("Mỗi công việc có thể có tối đa 20 người thực hiện.");
                var nextAssignees = await db.Memberships.Find(x => x.OrganizationId == organizationId
                    && nextAssigneeIds.Contains(x.UserId) && x.Status == MemberStatuses.Active
                    && x.Kind == MemberKinds.Member).ToListAsync();
                if (nextAssignees.Count != nextAssigneeIds.Length) return Invalid("Người thực hiện không hợp lệ.");
                if (nextAssignees.Any(person => person.UserId != ctx.UserId
                    && !CoversMember(ctx.Scope("tasks.assign"), ctx, person)))
                    return Denied("Bạn không có quyền giao việc cho người này.");
                var leadProject = task.ProjectId is not null
                    ? await db.Projects.Find(x => x.OrganizationId == organizationId && x.Id == task.ProjectId).FirstOrDefaultAsync()
                    : null;
                if (leadProject is not null && nextAssignees.Any(person => !string.IsNullOrEmpty(leadProject.Department)
                    && leadProject.Department != person.Department
                    && !ProjectEndpoints.PeopleOf(leadProject).Contains(person.UserId)))
                    return Invalid("Người thực hiện phải thuộc phòng ban của dự án hoặc là thành viên dự án.");
                task.AssigneeIds = nextAssigneeIds;
                task.AssigneeId = nextAssigneeIds[0];
                task.Department = nextAssignees[0].Department;
                changes.Add("assignees");
            }
            if (changes.Count == 0) return Invalid("Không có thay đổi.");

            task.UpdatedAt = DateTime.UtcNow;
            await db.Tasks.ReplaceOneAsync(x => x.Id == task.Id, task);
            await audit.WriteAsync(organizationId, ctx.UserId, "task.updated", task.Id, string.Join(", ", changes));
            var names = await db.NamesAsync(TaskPeople(task));
            var dto = TaskDto(task, ctx, names);
            await notifier.ToUsersAsync(organizationId,
                TaskPeople(task).Where(x => x != ctx.UserId), "task.updated", new { task.Id, task.Title, task.Status, by = ctx.UserId });

            // Việc lặp lại vừa hoàn thành: tạo việc kỳ sau với cùng nội dung, checklist làm lại từ đầu.
            if (!wasDone && task.Status == TaskStatuses.Done && task.Recurrence != "none" && task.DueAt is { } due)
            {
                var nextDue = NextDue(due, task.Recurrence);
                while (nextDue < DateTime.UtcNow) nextDue = NextDue(nextDue, task.Recurrence);
                var next = new DeskTask
                {
                    OrganizationId = task.OrganizationId,
                    Title = task.Title,
                    Description = task.Description,
                    CreatedBy = task.CreatedBy,
                    RequestedBy = task.RequestedBy,
                    AssigneeId = task.AssigneeId,
                    AssigneeIds = TaskAssignees(task).ToArray(),
                    WatcherIds = task.WatcherIds,
                    Department = task.Department,
                    ProjectId = task.ProjectId,
                    Checklist = task.Checklist.Select(item => new DeskTaskChecklistItem { Title = item.Title }).ToList(),
                    Priority = task.Priority,
                    DueAt = nextDue,
                    Recurrence = task.Recurrence
                };
                await db.Tasks.InsertOneAsync(next);
                // Việc cũ đã xong thì không lặp nữa (tránh tạo trùng khi mở lại rồi hoàn thành lần nữa).
                await db.Tasks.UpdateOneAsync(x => x.Id == task.Id, Builders<DeskTask>.Update.Set(x => x.Recurrence, "none"));
                await audit.WriteAsync(organizationId, ctx.UserId, "task.recurred", next.Id, next.Title);
                if (TaskAssignees(next).Any(id => id != ctx.UserId))
                    await notifier.ToUsersAsync(organizationId, TaskAssignees(next), "task.assigned",
                        TaskDto(next, ctx, await db.NamesAsync(TaskPeople(next))));
            }
            return Results.Ok(dto);
        });

        org.MapPost("/tasks/{taskId}/checklist", async (string organizationId, string taskId, CreateChecklistItemRequest request,
            ClaimsPrincipal principal, AccessControl access, DeskDb db, AuditWriter audit) =>
        {
            var ctx = await access.ForRequestAsync(principal, organizationId);
            if (ctx is null) return NotMember();
            var task = await db.Tasks.Find(TaskVisibility(ctx, ctx.Scope("tasks.view"))
                & Builders<DeskTask>.Filter.Eq(x => x.Id, taskId)).FirstOrDefaultAsync();
            if (task is null) return Results.NotFound();
            if (!TaskCapabilities(task, ctx).CanEdit) return Denied("Bạn không có quyền sửa checklist công việc này.");
            var title = Trim(request.Title, 200);
            if (title.Length < 1) return Invalid("Tên mục checklist không được để trống.");
            if (task.Checklist.Count >= 30) return Invalid("Mỗi công việc có thể có tối đa 30 mục checklist.");
            var item = new DeskTaskChecklistItem { Title = title };
            task.Checklist.Add(item);
            task.UpdatedAt = DateTime.UtcNow;
            await db.Tasks.ReplaceOneAsync(x => x.Id == task.Id, task);
            await audit.WriteAsync(organizationId, ctx.UserId, "task.checklist_item_created", task.Id, title);
            var names = await db.NamesAsync(TaskPeople(task));
            return Results.Created($"/api/organizations/{organizationId}/tasks/{task.Id}/checklist/{item.Key}", TaskDto(task, ctx, names));
        });

        org.MapPatch("/tasks/{taskId}/checklist/{itemKey}", async (string organizationId, string taskId, string itemKey,
            UpdateChecklistItemRequest request, ClaimsPrincipal principal, AccessControl access, DeskDb db, AuditWriter audit) =>
        {
            var ctx = await access.ForRequestAsync(principal, organizationId);
            if (ctx is null) return NotMember();
            var task = await db.Tasks.Find(TaskVisibility(ctx, ctx.Scope("tasks.view"))
                & Builders<DeskTask>.Filter.Eq(x => x.Id, taskId)).FirstOrDefaultAsync();
            if (task is null) return Results.NotFound();
            var item = task.Checklist.FirstOrDefault(x => x.Key == itemKey);
            if (item is null) return Results.NotFound();
            if (!TaskCapabilities(task, ctx).CanChangeStatus) return Denied("Bạn không có quyền cập nhật checklist công việc này.");
            item.Done = request.Done;
            task.UpdatedAt = DateTime.UtcNow;
            await db.Tasks.ReplaceOneAsync(x => x.Id == task.Id, task);
            await audit.WriteAsync(organizationId, ctx.UserId, "task.checklist_item_updated", task.Id, item.Title);
            var names = await db.NamesAsync(TaskPeople(task));
            return Results.Ok(TaskDto(task, ctx, names));
        });

        org.MapDelete("/tasks/{taskId}/checklist/{itemKey}", async (string organizationId, string taskId, string itemKey,
            ClaimsPrincipal principal, AccessControl access, DeskDb db, AuditWriter audit) =>
        {
            var ctx = await access.ForRequestAsync(principal, organizationId);
            if (ctx is null) return NotMember();
            var task = await db.Tasks.Find(TaskVisibility(ctx, ctx.Scope("tasks.view"))
                & Builders<DeskTask>.Filter.Eq(x => x.Id, taskId)).FirstOrDefaultAsync();
            if (task is null) return Results.NotFound();
            var item = task.Checklist.FirstOrDefault(x => x.Key == itemKey);
            if (item is null) return Results.NotFound();
            if (!TaskCapabilities(task, ctx).CanEdit) return Denied("Bạn không có quyền sửa checklist công việc này.");
            task.Checklist.Remove(item);
            task.UpdatedAt = DateTime.UtcNow;
            await db.Tasks.ReplaceOneAsync(x => x.Id == task.Id, task);
            await audit.WriteAsync(organizationId, ctx.UserId, "task.checklist_item_deleted", task.Id, item.Title);
            return Results.NoContent();
        });

        org.MapDelete("/tasks/{taskId}", async (string organizationId, string taskId, ClaimsPrincipal principal,
            AccessControl access, DeskDb db, AuditWriter audit) =>
        {
            var ctx = await access.ForRequestAsync(principal, organizationId);
            if (ctx is null) return NotMember();
            var task = await db.Tasks.Find(TaskVisibility(ctx, ctx.Scope("tasks.view")) & Builders<DeskTask>.Filter.Eq(x => x.Id, taskId)).FirstOrDefaultAsync();
            if (task is null) return Results.NotFound();
            if (!TaskCapabilities(task, ctx).CanDelete) return Denied();
            await db.Tasks.DeleteOneAsync(x => x.Id == taskId);
            await audit.WriteAsync(organizationId, ctx.UserId, "task.deleted", taskId, task.Title);
            return Results.NoContent();
        });

        // ═════════════ LỊCH HỌP ═════════════
        org.MapGet("/meetings", async (string organizationId, DateTime? from, DateTime? to, ClaimsPrincipal principal,
            AccessControl access, DeskDb db) =>
        {
            var ctx = await access.ForRequestAsync(principal, organizationId);
            if (ctx is null) return NotMember();
            var scope = ctx.Scope("meetings.view");
            if (scope == DataScope.None) return Denied();
            var start = from?.ToUniversalTime() ?? DateTime.UtcNow.Date.AddDays(-1);
            var end = to?.ToUniversalTime() ?? start.AddDays(15);
            if (end - start > TimeSpan.FromDays(93)) return Invalid("Khoảng thời gian tối đa 3 tháng.");

            var m = Builders<DeskMeeting>.Filter;
            var list = await db.Meetings.Find(MeetingVisibility(ctx, scope) & m.Lt(x => x.StartsAt, end) & m.Gt(x => x.EndsAt, start))
                .SortBy(x => x.StartsAt).Limit(500).ToListAsync();
            var names = await db.NamesAsync(list.SelectMany(x => x.AttendeeIds.Append(x.OrganizerId)));
            return Results.Ok(new
            {
                scope = Grant.ScopeName(scope),
                canCreate = ctx.Permissions.Has("meetings.create"),
                items = list.Select(x => MeetingDto(x, ctx, names))
            });
        });

        org.MapPost("/meetings", async (string organizationId, CreateMeetingRequest request, ClaimsPrincipal principal,
            AccessControl access, DeskDb db, AuditWriter audit, Notifier notifier, GoogleCalendarService googleCalendar,
            CancellationToken cancellationToken) =>
        {
            var ctx = await access.ForRequestAsync(principal, organizationId);
            if (ctx is null) return NotMember();
            if (!ctx.Permissions.Has("meetings.create")) return Denied("Bạn chưa được cấp quyền tạo cuộc họp.");
            var title = Trim(request.Title, 200);
            var startsAt = request.StartsAt.ToUniversalTime();
            var endsAt = request.EndsAt.ToUniversalTime();
            if (title.Length < 2) return Invalid("Tên cuộc họp cần ít nhất 2 ký tự.");
            if (endsAt <= startsAt || endsAt - startsAt > TimeSpan.FromHours(12)) return Invalid("Thời gian họp không hợp lệ (tối đa 12 giờ).");

            var organizerId = string.IsNullOrWhiteSpace(request.OrganizerId) ? ctx.UserId : request.OrganizerId;
            if (organizerId != ctx.UserId && !ctx.SupportsUserIds.Contains(organizerId)
                && !ctx.Permissions.Has("meetings.create", DataScope.Organization))
                return Denied("Bạn chỉ đặt lịch thay cho lãnh đạo mà mình hỗ trợ.");

            var attendeeIds = (request.AttendeeIds ?? []).Append(organizerId).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct().Take(100).ToArray();
            var members = await db.Memberships.Find(x =>
                x.OrganizationId == organizationId && attendeeIds.Contains(x.UserId) && x.Status == MemberStatuses.Active).ToListAsync();
            if (members.Count != attendeeIds.Length) return Invalid("Có người tham dự không phải thành viên đang hoạt động.");
            var organizer = members.First(x => x.UserId == organizerId);
            (string EventId, string MeetUrl)? googleEvent = null;
            if (request.IsOnline)
            {
                var emails = await db.Users.Find(x => attendeeIds.Contains(x.Id))
                    .Project(x => x.Email).ToListAsync(cancellationToken);
                try
                {
                    googleEvent = await googleCalendar.CreateMeetingAsync(ctx.UserId, title, Trim(request.Agenda, 4000),
                        startsAt, endsAt, emails.Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
                        cancellationToken);
                }
                catch (GoogleCalendarException exception)
                {
                    return Results.Json(new { message = exception.Message }, statusCode: exception.StatusCode);
                }
            }

            // Cảnh báo trùng lịch (không chặn) để người đặt lịch quyết định.
            var m = Builders<DeskMeeting>.Filter;
            var overlapping = await db.Meetings.Find(m.Eq(x => x.OrganizationId, organizationId) & m.Eq(x => x.Status, "scheduled")
                    & m.Lt(x => x.StartsAt, endsAt) & m.Gt(x => x.EndsAt, startsAt) & m.AnyIn(x => x.AttendeeIds, attendeeIds))
                .ToListAsync();
            var busyIds = overlapping.SelectMany(x => x.AttendeeIds).Intersect(attendeeIds).Distinct().ToArray();

            var meeting = new DeskMeeting
            {
                OrganizationId = organizationId,
                Title = title,
                Agenda = Trim(request.Agenda, 4000),
                Location = request.IsOnline ? "Google Meet" : Trim(request.Location, 200),
                IsOnline = request.IsOnline,
                GoogleMeetUrl = googleEvent?.MeetUrl,
                GoogleCalendarEventId = googleEvent?.EventId,
                GoogleCalendarOwnerId = googleEvent is null ? null : ctx.UserId,
                OrganizerId = organizerId,
                CreatedBy = ctx.UserId,
                Department = organizer.Department,
                StartsAt = startsAt,
                EndsAt = endsAt,
                AttendeeIds = attendeeIds,
                Attendees = attendeeIds.Select(id => new DeskMeetingAttendee
                {
                    UserId = id,
                    Response = id == organizerId ? "accepted" : "pending"
                }).ToList()
            };
            await db.Meetings.InsertOneAsync(meeting);
            await audit.WriteAsync(organizationId, ctx.UserId, "meeting.created", meeting.Id, meeting.Title);
            var names = await db.NamesAsync(attendeeIds);
            await notifier.ToUsersAsync(organizationId, attendeeIds.Where(x => x != ctx.UserId), "meeting.invited",
                new { meeting.Id, meeting.Title, meeting.StartsAt, organizer = names.GetValueOrDefault(organizerId, "") });
            return Results.Created($"/api/organizations/{organizationId}/meetings/{meeting.Id}", new
            {
                meeting = MeetingDto(meeting, ctx, names),
                conflicts = busyIds.Select(id => names.GetValueOrDefault(id, id))
            });
        });

        org.MapPatch("/meetings/{meetingId}", async (string organizationId, string meetingId, UpdateMeetingRequest request,
            ClaimsPrincipal principal, AccessControl access, DeskDb db, AuditWriter audit, Notifier notifier,
            GoogleCalendarService googleCalendar, CancellationToken cancellationToken) =>
        {
            var ctx = await access.ForRequestAsync(principal, organizationId);
            if (ctx is null) return NotMember();
            var meeting = await FindMeetingAsync(db, ctx, meetingId);
            if (meeting is null) return Results.NotFound();
            if (!MeetingCanManage(meeting, ctx)) return Denied("Chỉ người tổ chức hoặc thư ký/trợ lý phụ trách mới sửa được cuộc họp.");

            if (request.Title is not null) meeting.Title = Trim(request.Title, 200);
            if (request.Agenda is not null) meeting.Agenda = Trim(request.Agenda, 4000);
            if (request.Location is not null) meeting.Location = Trim(request.Location, 200);
            if (request.Minutes is not null) meeting.Minutes = Trim(request.Minutes, 20000);
            if (request.StartsAt is not null) meeting.StartsAt = request.StartsAt.Value.ToUniversalTime();
            if (request.EndsAt is not null) meeting.EndsAt = request.EndsAt.Value.ToUniversalTime();
            if (meeting.EndsAt <= meeting.StartsAt) return Invalid("Thời gian họp không hợp lệ.");
            if (meeting.GoogleCalendarEventId is not null && meeting.GoogleCalendarOwnerId is not null
                && (request.Title is not null || request.Agenda is not null || request.StartsAt is not null || request.EndsAt is not null))
            {
                try
                {
                    await googleCalendar.UpdateMeetingAsync(meeting.GoogleCalendarOwnerId, meeting.GoogleCalendarEventId,
                        meeting.Title, meeting.Agenda, meeting.StartsAt, meeting.EndsAt, cancellationToken);
                }
                catch (GoogleCalendarException exception)
                {
                    return Results.Json(new { message = exception.Message }, statusCode: exception.StatusCode);
                }
            }

            await db.Meetings.ReplaceOneAsync(x => x.Id == meeting.Id, meeting);
            await audit.WriteAsync(organizationId, ctx.UserId, "meeting.updated", meeting.Id, meeting.Title);
            if (request.StartsAt is not null || request.EndsAt is not null)
                await notifier.ToUsersAsync(organizationId, meeting.AttendeeIds.Where(x => x != ctx.UserId), "meeting.updated",
                    new { meeting.Id, meeting.Title, meeting.StartsAt });
            var names = await db.NamesAsync(meeting.AttendeeIds);
            return Results.Ok(MeetingDto(meeting, ctx, names));
        });

        org.MapPost("/meetings/{meetingId}/respond", async (string organizationId, string meetingId, MeetingResponseRequest request,
            ClaimsPrincipal principal, AccessControl access, DeskDb db, Notifier notifier) =>
        {
            var ctx = await access.ForRequestAsync(principal, organizationId);
            if (ctx is null) return NotMember();
            if (request.Response is not ("accepted" or "declined")) return Invalid("Phản hồi không hợp lệ.");
            var meeting = await FindMeetingAsync(db, ctx, meetingId);
            var attendee = meeting?.Attendees.FirstOrDefault(x => x.UserId == ctx.UserId);
            if (meeting is null || attendee is null) return Results.NotFound(new { message = "Bạn không có trong danh sách mời." });
            attendee.Response = request.Response;
            await db.Meetings.ReplaceOneAsync(x => x.Id == meeting.Id, meeting);
            await notifier.ToUsersAsync(organizationId, [meeting.OrganizerId, meeting.CreatedBy], "meeting.response",
                new { meeting.Id, meeting.Title, userId = ctx.UserId, response = request.Response });
            return Results.NoContent();
        });

        org.MapPost("/meetings/{meetingId}/cancel", async (string organizationId, string meetingId, ClaimsPrincipal principal,
            AccessControl access, DeskDb db, AuditWriter audit, Notifier notifier, GoogleCalendarService googleCalendar,
            CancellationToken cancellationToken) =>
        {
            var ctx = await access.ForRequestAsync(principal, organizationId);
            if (ctx is null) return NotMember();
            var meeting = await FindMeetingAsync(db, ctx, meetingId);
            if (meeting is null) return Results.NotFound();
            if (!MeetingCanManage(meeting, ctx)) return Denied();
            if (meeting.GoogleCalendarEventId is not null && meeting.GoogleCalendarOwnerId is not null)
            {
                try
                {
                    await googleCalendar.DeleteCalendarEventAsync(meeting.GoogleCalendarOwnerId, meeting.GoogleCalendarEventId,
                        cancellationToken);
                }
                catch (GoogleCalendarException exception)
                {
                    return Results.Json(new { message = exception.Message }, statusCode: exception.StatusCode);
                }
            }
            meeting.Status = "cancelled";
            await db.Meetings.ReplaceOneAsync(x => x.Id == meeting.Id, meeting);
            await audit.WriteAsync(organizationId, ctx.UserId, "meeting.cancelled", meeting.Id, meeting.Title);
            await notifier.ToUsersAsync(organizationId, meeting.AttendeeIds.Where(x => x != ctx.UserId), "meeting.cancelled",
                new { meeting.Id, meeting.Title, meeting.StartsAt });
            return Results.NoContent();
        });

        // ═════════════ PHÊ DUYỆT ═════════════
        // box: inbox (chờ tôi duyệt, gồm duyệt thay theo ủy quyền) | outbox (tôi đề xuất) | all (trong phạm vi quyền xem)
        org.MapGet("/approvals", async (string organizationId, string? box, string? status, ClaimsPrincipal principal,
            AccessControl access, DeskDb db) =>
        {
            var ctx = await access.ForRequestAsync(principal, organizationId);
            if (ctx is null) return NotMember();
            var a = Builders<DeskApproval>.Filter;
            var filter = a.Eq(x => x.OrganizationId, organizationId);
            if (box == "outbox") filter &= a.Eq(x => x.RequesterId, ctx.UserId);
            else if (box == "all")
            {
                var scope = ctx.Scope("approvals.view");
                if (scope == DataScope.None) return Denied();
                filter = ApprovalVisibility(ctx, scope);
            }
            else filter &= a.In(x => x.ApproverId, ApproverIdentities(ctx));
            if (!string.IsNullOrEmpty(status)) filter &= a.Eq(x => x.Status, status);

            var list = await db.Approvals.Find(filter).SortByDescending(x => x.CreatedAt).Limit(300).ToListAsync();
            var names = await db.NamesAsync(list.SelectMany(x => new[] { x.RequesterId, x.ApproverId, x.DecidedBy }));
            return Results.Ok(new
            {
                canSeeAll = ctx.Scope("approvals.view") >= DataScope.Department,
                items = list.Select(x => ApprovalDto(x, ctx, names))
            });
        });

        org.MapPost("/approvals", async (string organizationId, CreateApprovalRequest request, ClaimsPrincipal principal,
            AccessControl access, DeskDb db, AuditWriter audit, Notifier notifier) =>
        {
            var ctx = await access.ForRequestAsync(principal, organizationId);
            if (ctx is null) return NotMember();
            if (!ctx.Permissions.Has("approvals.create")) return Denied();
            var title = Trim(request.Title, 200);
            if (title.Length < 2) return Invalid("Tiêu đề đề xuất cần ít nhất 2 ký tự.");
            if (string.IsNullOrWhiteSpace(request.ApproverId) || request.ApproverId == ctx.UserId)
                return Invalid("Hãy chọn người duyệt khác bạn.");
            if (request.Amount is < 0) return Invalid("Số tiền không hợp lệ.");

            var requester = await db.ActiveMemberAsync(organizationId, ctx.UserId);
            var approverCtx = await access.ForUserAsync(request.ApproverId, organizationId);
            if (requester is null || approverCtx is null || approverCtx.IsGuest) return Invalid("Người duyệt không hợp lệ.");
            var approverScope = approverCtx.Scope("approvals.approve");
            if (!Covers(approverScope, approverCtx, requester.Department, [ctx.UserId]))
                return Invalid("Người này không có thẩm quyền duyệt đề xuất của bạn. Hãy chọn trưởng phòng hoặc lãnh đạo phụ trách.");

            var approval = new DeskApproval
            {
                OrganizationId = organizationId,
                Title = title,
                Description = Trim(request.Description, 4000),
                Amount = request.Amount,
                RequesterId = ctx.UserId,
                ApproverId = request.ApproverId,
                Department = requester.Department,
                DueAt = request.DueAt?.ToUniversalTime(),
                History = [new DeskApprovalEvent { ActorId = ctx.UserId, Action = "submitted" }]
            };
            await db.Approvals.InsertOneAsync(approval);
            await audit.WriteAsync(organizationId, ctx.UserId, "approval.submitted", approval.Id, approval.Title);

            // Báo cho người duyệt và cả người đang được họ ủy quyền duyệt.
            var now = DateTime.UtcNow;
            var delegates = await db.Delegations.Find(x => x.OrganizationId == organizationId && x.GrantorUserId == approval.ApproverId
                    && x.RevokedAt == null && x.StartsAt <= now && x.EndsAt > now)
                .ToListAsync();
            var names = await db.NamesAsync([approval.RequesterId, approval.ApproverId]);
            await notifier.ToUsersAsync(organizationId,
                delegates.Where(d => d.Permissions.Any(p => p.StartsWith("approvals.approve"))).Select(d => d.DelegateUserId).Append(approval.ApproverId),
                "approval.requested", ApprovalDto(approval, ctx, names));
            return Results.Created($"/api/organizations/{organizationId}/approvals/{approval.Id}", ApprovalDto(approval, ctx, names));
        });

        org.MapPost("/approvals/{approvalId}/decision", async (string organizationId, string approvalId, ApprovalDecisionRequest request,
            ClaimsPrincipal principal, AccessControl access, DeskDb db, AuditWriter audit, Notifier notifier) =>
        {
            var ctx = await access.ForRequestAsync(principal, organizationId);
            if (ctx is null) return NotMember();
            var approval = await db.Approvals.Find(x => x.OrganizationId == organizationId && x.Id == approvalId).FirstOrDefaultAsync();
            if (approval is null) return Results.NotFound();
            if (approval.Status != ApprovalStatuses.Pending) return Results.Conflict(new { message = "Đề xuất này đã được xử lý." });

            var (allowed, onBehalfOf, reason) = CanDecide(approval, ctx, request.Decision);
            if (!allowed) return Denied(reason);
            var comment = Trim(request.Comment, 2000);
            if (request.Decision is "reject" or "request_changes" && comment.Length == 0)
                return Invalid("Vui lòng ghi lý do để người đề xuất biết cần làm gì.");

            approval.Status = request.Decision switch
            {
                "approve" => ApprovalStatuses.Approved,
                "reject" => ApprovalStatuses.Rejected,
                _ => ApprovalStatuses.ChangesRequested
            };
            approval.DecidedBy = ctx.UserId;
            approval.DecidedOnBehalfOf = onBehalfOf;
            approval.DecisionComment = comment;
            approval.DecidedAt = DateTime.UtcNow;
            approval.History.Add(new DeskApprovalEvent { ActorId = ctx.UserId, Action = request.Decision!, Comment = comment });

            // Cập nhật có điều kiện để tránh hai người duyệt cùng lúc.
            var result = await db.Approvals.ReplaceOneAsync(x => x.Id == approval.Id && x.Status == ApprovalStatuses.Pending, approval);
            if (result.ModifiedCount == 0) return Results.Conflict(new { message = "Đề xuất vừa được người khác xử lý." });

            await audit.WriteAsync(organizationId, ctx.UserId, $"approval.{request.Decision}", approval.Id,
                onBehalfOf is null ? approval.Title : $"{approval.Title} (duyệt thay)");
            var names = await db.NamesAsync([approval.RequesterId, approval.ApproverId, ctx.UserId]);
            var dto = ApprovalDto(approval, ctx, names);
            await notifier.ToUsersAsync(organizationId, new[] { approval.RequesterId, approval.ApproverId }.Where(x => x != ctx.UserId),
                "approval.decided", dto);
            return Results.Ok(dto);
        });

        org.MapPost("/approvals/{approvalId}/resubmit", async (string organizationId, string approvalId, ResubmitApprovalRequest request,
            ClaimsPrincipal principal, AccessControl access, DeskDb db, Notifier notifier) =>
        {
            var ctx = await access.ForRequestAsync(principal, organizationId);
            if (ctx is null) return NotMember();
            var approval = await db.Approvals.Find(x => x.OrganizationId == organizationId && x.Id == approvalId).FirstOrDefaultAsync();
            if (approval is null || approval.RequesterId != ctx.UserId) return Results.NotFound();
            if (approval.Status != ApprovalStatuses.ChangesRequested) return Results.Conflict(new { message = "Chỉ gửi lại được đề xuất đang chờ bổ sung." });
            if (request.Description is not null) approval.Description = Trim(request.Description, 4000);
            approval.Status = ApprovalStatuses.Pending;
            approval.DecidedAt = null;
            approval.DecidedBy = null;
            approval.DecidedOnBehalfOf = null;
            approval.History.Add(new DeskApprovalEvent { ActorId = ctx.UserId, Action = "resubmitted", Comment = Trim(request.Comment, 2000) });
            await db.Approvals.ReplaceOneAsync(x => x.Id == approval.Id, approval);
            var names = await db.NamesAsync([approval.RequesterId, approval.ApproverId]);
            await notifier.ToUsersAsync(organizationId, [approval.ApproverId], "approval.requested", ApprovalDto(approval, ctx, names));
            return Results.Ok(ApprovalDto(approval, ctx, names));
        });

        org.MapPost("/approvals/{approvalId}/withdraw", async (string organizationId, string approvalId, ClaimsPrincipal principal,
            AccessControl access, DeskDb db, AuditWriter audit) =>
        {
            var ctx = await access.ForRequestAsync(principal, organizationId);
            if (ctx is null) return NotMember();
            var approval = await db.Approvals.Find(x => x.OrganizationId == organizationId && x.Id == approvalId).FirstOrDefaultAsync();
            if (approval is null || approval.RequesterId != ctx.UserId) return Results.NotFound();
            if (approval.Status is not (ApprovalStatuses.Pending or ApprovalStatuses.ChangesRequested))
                return Results.Conflict(new { message = "Đề xuất đã được xử lý, không thể rút lại." });
            approval.Status = ApprovalStatuses.Withdrawn;
            approval.History.Add(new DeskApprovalEvent { ActorId = ctx.UserId, Action = "withdrawn" });
            await db.Approvals.ReplaceOneAsync(x => x.Id == approval.Id, approval);
            await audit.WriteAsync(organizationId, ctx.UserId, "approval.withdrawn", approval.Id, approval.Title);
            return Results.NoContent();
        });
    }

    // ───────────── Quy tắc công việc ─────────────

    private static DateTime NextDue(DateTime due, string recurrence) => recurrence switch
    {
        "daily" => due.AddDays(1),
        "weekly" => due.AddDays(7),
        "monthly" => due.AddMonths(1),
        _ => due.AddDays(1)
    };

    internal static IEnumerable<string> TaskAssignees(DeskTask task) =>
        task.AssigneeIds is { Length: > 0 } ? task.AssigneeIds : [task.AssigneeId];

    internal static FilterDefinition<DeskTask> AssigneeFilter(FilterDefinitionBuilder<DeskTask> filter, IEnumerable<string> userIds)
    {
        var ids = userIds.Distinct().ToArray();
        return filter.In(x => x.AssigneeId, ids) | filter.AnyIn(x => x.AssigneeIds, ids);
    }

    private static string[] NormalizeAssignees(string[]? assigneeIds, string? assigneeId, string fallbackId)
    {
        var ids = (assigneeIds is { Length: > 0 } ? assigneeIds : [assigneeId ?? fallbackId])
            .Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x.Trim()).Distinct().ToArray();
        return ids.Length > 0 ? ids : [fallbackId];
    }

    internal static IEnumerable<string> TaskPeople(DeskTask task) =>
        TaskAssignees(task).Concat([task.CreatedBy, task.RequestedBy]).Concat(task.WatcherIds)
            .Where(x => !string.IsNullOrEmpty(x)).Distinct();

    public static FilterDefinition<DeskTask> TaskVisibility(MemberContext ctx, DataScope scope)
    {
        var f = Builders<DeskTask>.Filter;
        var people = ctx.People;
        var involved = AssigneeFilter(f, people) | f.In(x => x.CreatedBy, people)
            | f.In(x => x.RequestedBy, people) | f.AnyIn(x => x.WatcherIds, people);
        var inOrg = f.Eq(x => x.OrganizationId, ctx.OrganizationId);
        return scope switch
        {
            DataScope.Organization => inOrg,
            DataScope.Department => inOrg & (f.Eq(x => x.Department, ctx.Department) | involved),
            DataScope.Assigned => inOrg & involved,
            DataScope.Own => inOrg & (AssigneeFilter(f, [ctx.UserId]) | f.Eq(x => x.CreatedBy, ctx.UserId)),
            _ => inOrg & f.Eq(x => x.Id, "__none__")
        };
    }

    private sealed record TaskCaps(bool CanChangeStatus, bool CanEdit, bool CanReassign, bool CanDelete);

    private static TaskCaps TaskCapabilities(DeskTask task, MemberContext ctx)
    {
        var people = TaskPeople(task).ToArray();
        var isOwnerSide = ctx.People.Contains(task.CreatedBy) || ctx.People.Contains(task.RequestedBy);
        var isAssignee = TaskAssignees(task).Any(ctx.People.Contains);
        var managerUpdate = ctx.Scope("tasks.update") >= DataScope.Department && Covers(ctx.Scope("tasks.update"), ctx, task.Department, people);
        var canEdit = isOwnerSide || managerUpdate;
        return new TaskCaps(
            CanChangeStatus: isAssignee || canEdit,
            CanEdit: canEdit,
            CanReassign: canEdit && ctx.Scope("tasks.assign") > DataScope.Own,
            CanDelete: task.CreatedBy == ctx.UserId || ctx.People.Contains(task.RequestedBy)
                || Covers(ctx.Scope("tasks.delete"), ctx, task.Department, people));
    }

    private static IEnumerable<DeskTask> SortByUrgency(IEnumerable<DeskTask> tasks) =>
        tasks.OrderBy(x => x.Status == TaskStatuses.Done ? 1 : 0)
            .ThenBy(x => x.DueAt ?? DateTime.MaxValue)
            .ThenByDescending(x => Array.IndexOf(Priorities, x.Priority));

    private static object TaskDto(DeskTask task, MemberContext ctx, Dictionary<string, string> names)
    {
        var caps = TaskCapabilities(task, ctx);
        return new
        {
            task.Id, task.Title, task.Description, task.Status, task.Priority, task.DueAt, task.Department,
            task.ProjectId, checklist = task.Checklist, task.Recurrence,
            task.AssigneeId, task.CreatedBy, task.RequestedBy, task.CreatedAt, task.UpdatedAt, task.CompletedAt,
            assigneeName = string.Join(", ", TaskAssignees(task).Select(id => names.GetValueOrDefault(id, ""))),
            assigneeIds = TaskAssignees(task),
            assignees = TaskAssignees(task).Select(id => new { id, name = names.GetValueOrDefault(id, "") }),
            requestedByName = names.GetValueOrDefault(task.RequestedBy, ""),
            createdByName = names.GetValueOrDefault(task.CreatedBy, ""),
            overdue = task.Status != TaskStatuses.Done && task.DueAt < DateTime.UtcNow,
            canChangeStatus = caps.CanChangeStatus,
            canEdit = caps.CanEdit,
            canReassign = caps.CanReassign,
            canDelete = caps.CanDelete
        };
    }

    // ───────────── Quy tắc lịch họp ─────────────

    public static FilterDefinition<DeskMeeting> MeetingVisibility(MemberContext ctx, DataScope scope)
    {
        var f = Builders<DeskMeeting>.Filter;
        var people = ctx.People;
        var involved = f.In(x => x.OrganizerId, people) | f.In(x => x.CreatedBy, people) | f.AnyIn(x => x.AttendeeIds, people);
        var inOrg = f.Eq(x => x.OrganizationId, ctx.OrganizationId);
        return scope switch
        {
            DataScope.Organization => inOrg,
            DataScope.Department => inOrg & (f.Eq(x => x.Department, ctx.Department) | involved),
            DataScope.Assigned => inOrg & involved,
            DataScope.Own => inOrg & (f.Eq(x => x.OrganizerId, ctx.UserId) | f.AnyEq(x => x.AttendeeIds, ctx.UserId)),
            _ => inOrg & f.Eq(x => x.Id, "__none__")
        };
    }

    private static async Task<DeskMeeting?> FindMeetingAsync(DeskDb db, MemberContext ctx, string meetingId) =>
        await db.Meetings.Find(MeetingVisibility(ctx, ctx.Scope("meetings.view")) & Builders<DeskMeeting>.Filter.Eq(x => x.Id, meetingId))
            .FirstOrDefaultAsync();

    private static bool MeetingCanManage(DeskMeeting meeting, MemberContext ctx) =>
        ctx.People.Contains(meeting.OrganizerId) || meeting.CreatedBy == ctx.UserId
        || (ctx.Scope("meetings.update") >= DataScope.Department
            && Covers(ctx.Scope("meetings.update"), ctx, meeting.Department, meeting.AttendeeIds.Append(meeting.OrganizerId)));

    private static object MeetingDto(DeskMeeting meeting, MemberContext ctx, Dictionary<string, string> names) => new
    {
        meeting.Id, meeting.Title, meeting.Agenda, meeting.Location, meeting.StartsAt, meeting.EndsAt, meeting.Status, meeting.Minutes,
        meeting.IsOnline, meeting.GoogleMeetUrl,
        meeting.OrganizerId,
        organizerName = names.GetValueOrDefault(meeting.OrganizerId, ""),
        attendees = meeting.Attendees.Select(a => new { a.UserId, a.Response, name = names.GetValueOrDefault(a.UserId, "") }),
        myResponse = meeting.Attendees.FirstOrDefault(a => a.UserId == ctx.UserId)?.Response,
        canManage = MeetingCanManage(meeting, ctx)
    };

    // ───────────── Quy tắc phê duyệt ─────────────

    /// <summary>Tôi + những người đã ủy quyền cho tôi quyền duyệt.</summary>
    private static string[] ApproverIdentities(MemberContext ctx) =>
        ctx.Delegated
            .Where(d => d.Permission.StartsWith("approvals.approve") || d.Permission.StartsWith("approvals.reject"))
            .Select(d => d.GrantorUserId)
            .Append(ctx.UserId)
            .Distinct()
            .ToArray();

    public static FilterDefinition<DeskApproval> ApprovalVisibility(MemberContext ctx, DataScope scope)
    {
        var f = Builders<DeskApproval>.Filter;
        var people = ctx.People.Concat(ApproverIdentities(ctx)).Distinct().ToArray();
        var involved = f.In(x => x.RequesterId, people) | f.In(x => x.ApproverId, people);
        var inOrg = f.Eq(x => x.OrganizationId, ctx.OrganizationId);
        return scope switch
        {
            DataScope.Organization => inOrg,
            DataScope.Department => inOrg & (f.Eq(x => x.Department, ctx.Department) | involved),
            DataScope.Assigned => inOrg & involved,
            DataScope.Own => inOrg & (f.Eq(x => x.RequesterId, ctx.UserId) | f.Eq(x => x.ApproverId, ctx.UserId)),
            _ => inOrg & f.Eq(x => x.Id, "__none__")
        };
    }

    internal static (bool Allowed, string? OnBehalfOf, string Reason) CanDecide(DeskApproval approval, MemberContext ctx, string? decision)
    {
        if (decision is not ("approve" or "reject" or "request_changes")) return (false, null, "Quyết định không hợp lệ.");
        if (approval.RequesterId == ctx.UserId) return (false, null, "Không thể tự duyệt đề xuất của chính mình.");
        var key = decision == "reject" ? "approvals.reject" : "approvals.approve";
        var scope = ctx.Scope(key);
        if (decision == "reject" && scope == DataScope.None) scope = ctx.Scope("approvals.approve");
        if (!Covers(scope, ctx, approval.Department, [approval.RequesterId, approval.ApproverId]))
            return (false, null, "Đề xuất này nằm ngoài thẩm quyền duyệt của bạn.");

        if (approval.ApproverId == ctx.UserId) return (true, null, "");
        var delegated = ctx.Delegated.Any(d => d.GrantorUserId == approval.ApproverId
            && (d.Permission.StartsWith("approvals.approve") || d.Permission.StartsWith(key)));
        return delegated
            ? (true, approval.ApproverId, "")
            : (false, null, "Bạn không phải người duyệt được chỉ định và chưa được ủy quyền duyệt thay.");
    }

    private static object ApprovalDto(DeskApproval approval, MemberContext ctx, Dictionary<string, string> names)
    {
        var canDecide = approval.Status == ApprovalStatuses.Pending && CanDecide(approval, ctx, "approve").Allowed;
        return new
        {
            approval.Id, approval.Title, approval.Description, approval.Amount, approval.Status, approval.Department,
            approval.RequesterId, approval.ApproverId, approval.DueAt, approval.CreatedAt, approval.DecidedAt, approval.DecisionComment,
            requesterName = names.GetValueOrDefault(approval.RequesterId, ""),
            approverName = names.GetValueOrDefault(approval.ApproverId, ""),
            decidedByName = approval.DecidedBy is null ? null : names.GetValueOrDefault(approval.DecidedBy, ""),
            onBehalf = approval.DecidedOnBehalfOf is not null,
            isDelegatedToMe = canDecide && approval.ApproverId != ctx.UserId,
            canDecide,
            canWithdraw = approval.RequesterId == ctx.UserId && approval.Status is ApprovalStatuses.Pending or ApprovalStatuses.ChangesRequested,
            canResubmit = approval.RequesterId == ctx.UserId && approval.Status == ApprovalStatuses.ChangesRequested,
            history = approval.History.Select(h => new { h.Action, h.Comment, h.At, actorName = names.GetValueOrDefault(h.ActorId, "") })
        };
    }
}
