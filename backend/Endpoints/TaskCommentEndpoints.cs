using System.Security.Claims;
using ExecutiveDesk.Api.Security;
using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;
using MongoDB.Driver;
using static ExecutiveDesk.Api.Endpoints.Guards;

namespace ExecutiveDesk.Api
{
    public sealed class DeskTaskComment
    {
        [BsonId] public string Id { get; set; } = ObjectId.GenerateNewId().ToString();
        public string OrganizationId { get; set; } = "";
        public string TaskId { get; set; } = "";
        public string AuthorId { get; set; } = "";
        public string Body { get; set; } = "";
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }
}

namespace ExecutiveDesk.Api.Endpoints
{
    public sealed record TaskCommentRequest(string? Body);

    /// <summary>Bình luận trong công việc: ai xem được việc thì đọc và bình luận được; chỉ tác giả xóa được bình luận của mình.</summary>
    public static class TaskCommentEndpoints
    {
        private const int MaxBody = 2000;

        public static void MapTaskCommentEndpoints(this WebApplication app)
        {
            var org = app.MapGroup("/api/organizations/{organizationId}").RequireAuthorization("TenantUser");

            org.MapGet("/tasks/{taskId}/comments", async (string organizationId, string taskId, ClaimsPrincipal principal,
                AccessControl access, DeskDb db) =>
            {
                var ctx = await access.ForRequestAsync(principal, organizationId);
                if (ctx is null) return NotMember();
                var task = await VisibleTaskAsync(db, ctx, taskId);
                if (task is null) return Results.NotFound(new { message = "Không tìm thấy công việc hoặc bạn không có quyền xem." });

                var comments = await db.TaskComments.Find(x => x.OrganizationId == organizationId && x.TaskId == taskId)
                    .SortBy(x => x.CreatedAt).Limit(300).ToListAsync();
                var names = await db.NamesAsync(comments.Select(x => x.AuthorId));
                return Results.Ok(comments.Select(c => new
                {
                    c.Id, c.Body, c.AuthorId, c.CreatedAt,
                    authorName = names.GetValueOrDefault(c.AuthorId, ""),
                    canDelete = c.AuthorId == ctx.UserId
                }));
            });

            org.MapPost("/tasks/{taskId}/comments", async (string organizationId, string taskId, TaskCommentRequest request,
                ClaimsPrincipal principal, AccessControl access, DeskDb db, Notifier notifier) =>
            {
                var ctx = await access.ForRequestAsync(principal, organizationId);
                if (ctx is null) return NotMember();
                var body = Trim(request.Body, MaxBody);
                if (body.Length == 0) return Invalid("Nhập nội dung bình luận.");
                var task = await VisibleTaskAsync(db, ctx, taskId);
                if (task is null) return Results.NotFound(new { message = "Không tìm thấy công việc hoặc bạn không có quyền xem." });

                var comment = new DeskTaskComment { OrganizationId = organizationId, TaskId = taskId, AuthorId = ctx.UserId, Body = body };
                await db.TaskComments.InsertOneAsync(comment);
                var authorName = (await db.NamesAsync([ctx.UserId])).GetValueOrDefault(ctx.UserId, "");
                await notifier.ToUsersAsync(organizationId, WorkEndpoints.TaskPeople(task).Where(x => x != ctx.UserId), "task.commented",
                    new { id = task.Id, title = task.Title, by = authorName, excerpt = body.Length > 120 ? body[..120] + "…" : body });
                return Results.Created($"/api/organizations/{organizationId}/tasks/{taskId}/comments/{comment.Id}", new
                {
                    comment.Id, comment.Body, comment.AuthorId, comment.CreatedAt, authorName, canDelete = true
                });
            });

            org.MapDelete("/tasks/{taskId}/comments/{commentId}", async (string organizationId, string taskId, string commentId,
                ClaimsPrincipal principal, AccessControl access, DeskDb db) =>
            {
                var ctx = await access.ForRequestAsync(principal, organizationId);
                if (ctx is null) return NotMember();
                var result = await db.TaskComments.DeleteOneAsync(x =>
                    x.Id == commentId && x.TaskId == taskId && x.OrganizationId == organizationId && x.AuthorId == ctx.UserId);
                return result.DeletedCount == 0
                    ? Results.NotFound(new { message = "Không tìm thấy bình luận hoặc bạn không phải tác giả." })
                    : Results.NoContent();
            });
        }

        private static Task<DeskTask?> VisibleTaskAsync(DeskDb db, MemberContext ctx, string taskId) =>
            db.Tasks.Find(WorkEndpoints.TaskVisibility(ctx, ctx.Scope("tasks.view")) & Builders<DeskTask>.Filter.Eq(x => x.Id, taskId))
                .FirstOrDefaultAsync()!;
    }
}
