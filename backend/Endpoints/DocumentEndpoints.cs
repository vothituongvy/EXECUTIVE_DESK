using System.Security.Claims;
using System.Text.RegularExpressions;
using ExecutiveDesk.Api.Security;
using MongoDB.Driver;
using static ExecutiveDesk.Api.Endpoints.Guards;

namespace ExecutiveDesk.Api.Endpoints;

public static class DocumentEndpoints
{
    private const int MaxFileBytes = 8 * 1024 * 1024;
    private static readonly Dictionary<string, string> AllowedTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        [".pdf"] = "application/pdf",
        [".docx"] = "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
        [".xlsx"] = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
        [".pptx"] = "application/vnd.openxmlformats-officedocument.presentationml.presentation",
        [".txt"] = "text/plain",
        [".png"] = "image/png",
        [".jpg"] = "image/jpeg",
        [".jpeg"] = "image/jpeg"
    };

    public static void MapDocumentEndpoints(this WebApplication app)
    {
        var org = app.MapGroup("/api/organizations/{organizationId}").RequireAuthorization("TenantUser");

        org.MapGet("/documents", async (string organizationId, string? q, ClaimsPrincipal principal,
            AccessControl access, DeskDb db) =>
        {
            var ctx = await access.ForRequestAsync(principal, organizationId);
            if (ctx is null) return NotMember();
            var scope = ctx.Scope("documents.view");
            if (scope == DataScope.None) return Denied();

            var filter = DocumentVisibility(ctx, scope);
            if (!string.IsNullOrWhiteSpace(q))
            {
                var term = Regex.Escape(Trim(q, 100));
                filter &= Builders<DeskDocument>.Filter.Regex(x => x.Title, new MongoDB.Bson.BsonRegularExpression(term, "i"))
                    | Builders<DeskDocument>.Filter.Regex(x => x.FileName, new MongoDB.Bson.BsonRegularExpression(term, "i"));
            }
            var list = await db.Documents.Find(filter)
                .Project<DeskDocument>(Builders<DeskDocument>.Projection.Exclude(x => x.Content))
                .SortByDescending(x => x.CreatedAt).Limit(200).ToListAsync();
            var names = await db.NamesAsync(list.Select(x => x.UploadedBy));
            var taskIds = list.Where(x => x.TaskId is not null).Select(x => x.TaskId!).Distinct().ToArray();
            var meetingIds = list.Where(x => x.MeetingId is not null).Select(x => x.MeetingId!).Distinct().ToArray();
            var taskTitles = new Dictionary<string, string>();
            if (taskIds.Length > 0 && ctx.Scope("tasks.view") != DataScope.None)
            {
                var visibleTasks = await db.Tasks.Find(WorkEndpoints.TaskVisibility(ctx, ctx.Scope("tasks.view"))
                    & Builders<DeskTask>.Filter.In(x => x.Id, taskIds))
                    .Project(x => new { x.Id, x.Title }).ToListAsync();
                taskTitles = visibleTasks.ToDictionary(x => x.Id, x => x.Title);
            }
            var meetingTitles = new Dictionary<string, string>();
            if (meetingIds.Length > 0 && ctx.Scope("meetings.view") != DataScope.None)
            {
                var visibleMeetings = await db.Meetings.Find(WorkEndpoints.MeetingVisibility(ctx, ctx.Scope("meetings.view"))
                    & Builders<DeskMeeting>.Filter.In(x => x.Id, meetingIds))
                    .Project(x => new { x.Id, x.Title }).ToListAsync();
                meetingTitles = visibleMeetings.ToDictionary(x => x.Id, x => x.Title);
            }

            return Results.Ok(list.Select(document => new
            {
                document.Id, document.Title, document.FileName, document.ContentType, document.Size,
                document.TaskId, document.MeetingId, document.CreatedAt,
                uploadedByName = names.GetValueOrDefault(document.UploadedBy, ""),
                taskTitle = document.TaskId is not null ? taskTitles.GetValueOrDefault(document.TaskId) : null,
                meetingTitle = document.MeetingId is not null ? meetingTitles.GetValueOrDefault(document.MeetingId) : null,
                canDelete = Covers(ctx.Scope("documents.delete"), ctx, document.Department, DocumentPeople(document))
            }));
        });

        org.MapPost("/documents", async (string organizationId, HttpRequest request, ClaimsPrincipal principal,
            AccessControl access, DeskDb db, AuditWriter audit, CloudinaryStorage storage) =>
        {
            var ctx = await access.ForRequestAsync(principal, organizationId);
            if (ctx is null) return NotMember();
            if (ctx.Scope("documents.create") == DataScope.None) return Denied();
            if (request.ContentLength is > MaxFileBytes + 64 * 1024)
                return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);

            var form = await request.ReadFormAsync();
            var file = form.Files.GetFile("file");
            if (file is null || file.Length == 0) return Invalid("Chọn một tệp trước khi tải lên.");
            if (file.Length > MaxFileBytes) return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);

            var extension = Path.GetExtension(file.FileName);
            if (!AllowedTypes.TryGetValue(extension, out var contentType))
                return Invalid("Chỉ nhận tệp PDF, Word, Excel, PowerPoint, TXT, PNG hoặc JPG.");
            var fileName = Path.GetFileName(file.FileName.Replace('\\', '/')).Trim();
            if (fileName.Length is 0 or > 180 || fileName.Any(char.IsControl))
                return Invalid("Tên tệp không hợp lệ.");

            var taskId = Trim(form["taskId"], 64);
            var meetingId = Trim(form["meetingId"], 64);
            if (taskId.Length > 0 && meetingId.Length > 0)
                return Invalid("Mỗi tài liệu chỉ có thể gắn với một công việc hoặc một cuộc họp.");

            var department = ctx.Department;
            var sharedWith = new HashSet<string>(StringComparer.Ordinal);
            if (taskId.Length > 0)
            {
                var task = await db.Tasks.Find(WorkEndpoints.TaskVisibility(ctx, ctx.Scope("tasks.view"))
                    & Builders<DeskTask>.Filter.Eq(x => x.Id, taskId)).FirstOrDefaultAsync();
                if (task is null) return Denied("Bạn không có quyền gắn tài liệu vào công việc này.");
                department = task.Department;
                sharedWith.UnionWith([task.AssigneeId, task.CreatedBy, task.RequestedBy, .. task.WatcherIds]);
            }
            else if (meetingId.Length > 0)
            {
                var meeting = await db.Meetings.Find(WorkEndpoints.MeetingVisibility(ctx, ctx.Scope("meetings.view"))
                    & Builders<DeskMeeting>.Filter.Eq(x => x.Id, meetingId)).FirstOrDefaultAsync();
                if (meeting is null) return Denied("Bạn không có quyền gắn tài liệu vào cuộc họp này.");
                department = meeting.Department;
                sharedWith.UnionWith(meeting.AttendeeIds);
                sharedWith.Add(meeting.OrganizerId);
            }

            if (!Covers(ctx.Scope("documents.create"), ctx, department, [ctx.UserId, .. sharedWith]))
                return Denied("Bạn không có quyền tải tài liệu lên phạm vi này.");

            var title = Trim(form["title"], 150);
            if (title.Length == 0) title = Path.GetFileNameWithoutExtension(fileName);
            await using var memory = new MemoryStream((int)file.Length);
            await file.CopyToAsync(memory, request.HttpContext.RequestAborted);
            var document = new DeskDocument
            {
                OrganizationId = organizationId,
                Title = title,
                FileName = fileName,
                ContentType = contentType,
                Size = memory.Length,
                Department = department,
                UploadedBy = ctx.UserId,
                SharedWith = sharedWith.Where(x => !string.IsNullOrWhiteSpace(x)).Distinct().ToArray(),
                TaskId = taskId.Length > 0 ? taskId : null,
                MeetingId = meetingId.Length > 0 ? meetingId : null
            };
            if (storage.Enabled)
            {
                try
                {
                    var stored = await storage.UploadAsync(memory.ToArray(), fileName, contentType, organizationId,
                        request.HttpContext.RequestAborted);
                    document.CloudAssetId = stored.AssetId;
                    document.CloudPublicId = stored.PublicId;
                    document.CloudResourceType = stored.ResourceType;
                }
                catch (InvalidOperationException exception)
                {
                    return Results.Json(new { message = exception.Message }, statusCode: StatusCodes.Status502BadGateway);
                }
            }
            else
            {
                document.Content = memory.ToArray();
            }
            await db.Documents.InsertOneAsync(document, cancellationToken: request.HttpContext.RequestAborted);
            await audit.WriteAsync(organizationId, ctx.UserId, "document.uploaded", document.Id, document.Title);
            return Results.Created($"/api/organizations/{organizationId}/documents/{document.Id}", new
            {
                document.Id, document.Title, document.FileName, document.ContentType, document.Size, document.CreatedAt
            });
        });

        org.MapGet("/documents/{documentId}/download", async (string organizationId, string documentId,
            ClaimsPrincipal principal, AccessControl access, DeskDb db, CloudinaryStorage storage, HttpContext http) =>
        {
            var ctx = await access.ForRequestAsync(principal, organizationId);
            if (ctx is null) return NotMember();
            var scope = ctx.Scope("documents.view");
            if (scope == DataScope.None) return Denied();
            var document = await db.Documents.Find(DocumentVisibility(ctx, scope)
                & Builders<DeskDocument>.Filter.Eq(x => x.Id, documentId)).FirstOrDefaultAsync();
            if (document is null) return Results.NotFound();
            if (string.IsNullOrEmpty(document.CloudAssetId))
                return Results.File(document.Content, document.ContentType, document.FileName);
            if (!storage.Enabled)
                return Results.Json(new { message = "Kho lưu trữ Cloudinary chưa được cấu hình trên máy chủ." },
                    statusCode: StatusCodes.Status503ServiceUnavailable);
            try
            {
                var bytes = await storage.DownloadAsync(document.CloudAssetId, http.RequestAborted);
                return Results.File(bytes, document.ContentType, document.FileName);
            }
            catch (InvalidOperationException exception)
            {
                return Results.Json(new { message = exception.Message }, statusCode: StatusCodes.Status502BadGateway);
            }
        });

        org.MapDelete("/documents/{documentId}", async (string organizationId, string documentId,
            ClaimsPrincipal principal, AccessControl access, DeskDb db, AuditWriter audit, CloudinaryStorage storage) =>
        {
            var ctx = await access.ForRequestAsync(principal, organizationId);
            if (ctx is null) return NotMember();
            var scope = ctx.Scope("documents.view");
            if (scope == DataScope.None) return Denied();
            var filter = DocumentVisibility(ctx, scope)
                & Builders<DeskDocument>.Filter.Eq(x => x.Id, documentId);
            var document = await db.Documents.Find(filter).FirstOrDefaultAsync();
            if (document is null) return Results.NotFound();
            if (!Covers(ctx.Scope("documents.delete"), ctx, document.Department, DocumentPeople(document)))
                return Denied();
            await db.Documents.DeleteOneAsync(x => x.Id == document.Id);
            if (storage.Enabled && !string.IsNullOrEmpty(document.CloudPublicId))
            {
                try
                {
                    await storage.DeleteAsync(document.CloudPublicId, document.CloudResourceType ?? "raw", CancellationToken.None);
                }
                catch (Exception)
                {
                    // Tài liệu đã xóa khỏi hệ thống; tệp còn sót trên Cloudinary có thể dọn sau.
                }
            }
            await audit.WriteAsync(organizationId, ctx.UserId, "document.deleted", document.Id, document.Title);
            return Results.NoContent();
        });
    }

    private static FilterDefinition<DeskDocument> DocumentVisibility(MemberContext ctx, DataScope scope)
    {
        var f = Builders<DeskDocument>.Filter;
        var filter = f.Eq(x => x.OrganizationId, ctx.OrganizationId);
        string[] people = scope == DataScope.Own ? [ctx.UserId] : ctx.People;
        if (scope == DataScope.Organization) return filter;
        var involved = f.In(x => x.UploadedBy, people) | f.AnyIn(x => x.SharedWith, people);
        return scope == DataScope.Department
            ? filter & (f.Eq(x => x.Department, ctx.Department) | involved)
            : filter & involved;
    }

    private static IEnumerable<string> DocumentPeople(DeskDocument document) =>
        document.SharedWith.Append(document.UploadedBy).Where(x => !string.IsNullOrWhiteSpace(x));
}
