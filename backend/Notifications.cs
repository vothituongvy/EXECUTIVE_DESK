using System.Security.Cryptography;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using ExecutiveDesk.Api.Security;
using MongoDB.Driver;
using static ExecutiveDesk.Api.Endpoints.Guards;

namespace ExecutiveDesk.Api;

public static class NotificationStorage
{
    public static string MeetingInviteId(string organizationId, string userId, string meetingId) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{organizationId}:{userId}:meeting.invited:{meetingId}")));

    public static Task UpsertMeetingInviteAsync(DeskDb db, DeskNotification notification, CancellationToken cancellationToken = default)
    {
        var update = Builders<DeskNotification>.Update
            .SetOnInsert(x => x.OrganizationId, notification.OrganizationId)
            .SetOnInsert(x => x.UserId, notification.UserId)
            .SetOnInsert(x => x.Category, notification.Category)
            .SetOnInsert(x => x.EventName, notification.EventName)
            .SetOnInsert(x => x.TargetId, notification.TargetId)
            .SetOnInsert(x => x.PayloadJson, notification.PayloadJson)
            .SetOnInsert(x => x.CreatedAt, notification.CreatedAt)
            .SetOnInsert(x => x.ExpiresAt, notification.ExpiresAt);
        return db.Notifications.UpdateOneAsync(
            x => x.Id == notification.Id,
            update,
            new UpdateOptions { IsUpsert = true },
            cancellationToken);
    }
}

public sealed record ReadNotificationsRequest(string[]? Categories);

public static class NotificationEndpoints
{
    private static readonly TimeSpan Retention = TimeSpan.FromDays(90);

    public static void MapNotificationEndpoints(this WebApplication app)
    {
        var organization = app.MapGroup("/api/organizations/{organizationId}").RequireAuthorization("TenantUser");

        organization.MapGet("/notifications", async (
            string organizationId,
            string[]? categories,
            ClaimsPrincipal principal,
            AccessControl access,
            DeskDb db,
            CancellationToken cancellationToken) =>
        {
            var context = await access.ForRequestAsync(principal, organizationId);
            if (context is null) return NotMember();
            var selectedCategories = SelectCategories(categories);
            if (selectedCategories.Length == 0) return Results.Ok(new { items = Array.Empty<object>(), unread = 0 });

            if (selectedCategories.Contains("meetings"))
                await BackfillMeetingInvitesAsync(db, organizationId, context.UserId, cancellationToken);

            var filter = Builders<DeskNotification>.Filter.Eq(x => x.OrganizationId, organizationId)
                & Builders<DeskNotification>.Filter.Eq(x => x.UserId, context.UserId)
                & Builders<DeskNotification>.Filter.In(x => x.Category, selectedCategories);
            var notifications = await db.Notifications.Find(filter)
                .SortByDescending(x => x.CreatedAt).Limit(50).ToListAsync(cancellationToken);
            var unread = await db.Notifications.CountDocumentsAsync(
                filter & Builders<DeskNotification>.Filter.Eq(x => x.ReadAt, null),
                cancellationToken: cancellationToken);

            return Results.Ok(new
            {
                items = notifications.Select(x => new
                {
                    x.Id,
                    x.EventName,
                    payload = JsonSerializer.Deserialize<JsonElement>(x.PayloadJson),
                    x.CreatedAt,
                    x.ReadAt
                }),
                unread
            });
        });

        organization.MapPost("/notifications/read", async (
            string organizationId,
            ReadNotificationsRequest request,
            ClaimsPrincipal principal,
            AccessControl access,
            DeskDb db,
            CancellationToken cancellationToken) =>
        {
            var context = await access.ForRequestAsync(principal, organizationId);
            if (context is null) return NotMember();
            var selectedCategories = SelectCategories(request.Categories);
            if (selectedCategories.Length == 0) return Results.NoContent();

            var filter = Builders<DeskNotification>.Filter.Eq(x => x.OrganizationId, organizationId)
                & Builders<DeskNotification>.Filter.Eq(x => x.UserId, context.UserId)
                & Builders<DeskNotification>.Filter.In(x => x.Category, selectedCategories)
                & Builders<DeskNotification>.Filter.Eq(x => x.ReadAt, null);
            await db.Notifications.UpdateManyAsync(filter,
                Builders<DeskNotification>.Update.Set(x => x.ReadAt, DateTime.UtcNow),
                cancellationToken: cancellationToken);
            return Results.NoContent();
        });

        organization.MapPost("/notifications/{notificationId}/read", async (
            string organizationId,
            string notificationId,
            ClaimsPrincipal principal,
            AccessControl access,
            DeskDb db,
            CancellationToken cancellationToken) =>
        {
            var context = await access.ForRequestAsync(principal, organizationId);
            if (context is null) return NotMember();
            var filter = Builders<DeskNotification>.Filter.Eq(x => x.Id, notificationId)
                & Builders<DeskNotification>.Filter.Eq(x => x.OrganizationId, organizationId)
                & Builders<DeskNotification>.Filter.Eq(x => x.UserId, context.UserId);
            var result = await db.Notifications.UpdateOneAsync(filter,
                Builders<DeskNotification>.Update.Set(x => x.ReadAt, DateTime.UtcNow),
                cancellationToken: cancellationToken);
            return result.MatchedCount == 0 ? Results.NotFound() : Results.NoContent();
        });
    }

    private static string[] SelectCategories(string[]? categories) =>
        (categories ?? PushCategories.All)
        .Where(PushCategories.All.Contains)
        .Distinct(StringComparer.Ordinal)
        .ToArray();

    private static async Task BackfillMeetingInvitesAsync(
        DeskDb db,
        string organizationId,
        string userId,
        CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var meetingFilter = Builders<DeskMeeting>.Filter.Eq(x => x.OrganizationId, organizationId)
            & Builders<DeskMeeting>.Filter.Eq(x => x.Status, "scheduled")
            & Builders<DeskMeeting>.Filter.Ne(x => x.CreatedBy, userId)
            & Builders<DeskMeeting>.Filter.Gte(x => x.CreatedAt, now.Subtract(Retention))
            & Builders<DeskMeeting>.Filter.ElemMatch(x => x.Attendees, attendee => attendee.UserId == userId);
        var meetings = await db.Meetings.Find(meetingFilter)
            .SortByDescending(x => x.CreatedAt).Limit(50).ToListAsync(cancellationToken);
        if (meetings.Count == 0) return;

        var expectedIds = meetings.Select(x => NotificationStorage.MeetingInviteId(organizationId, userId, x.Id)).ToArray();
        var existingIds = await db.Notifications.Find(x => expectedIds.Contains(x.Id))
            .Project(x => x.Id).ToListAsync(cancellationToken);
        var existing = existingIds.ToHashSet(StringComparer.Ordinal);
        var missing = meetings.Where(x => !existing.Contains(NotificationStorage.MeetingInviteId(organizationId, userId, x.Id))).ToArray();
        if (missing.Length == 0) return;

        var organizerNames = await db.NamesAsync(missing.Select(x => x.OrganizerId));
        foreach (var meeting in missing)
        {
            var createdAt = meeting.CreatedAt;
            await NotificationStorage.UpsertMeetingInviteAsync(db, new DeskNotification
            {
                Id = NotificationStorage.MeetingInviteId(organizationId, userId, meeting.Id),
                OrganizationId = organizationId,
                UserId = userId,
                Category = "meetings",
                EventName = "meeting.invited",
                TargetId = meeting.Id,
                PayloadJson = JsonSerializer.Serialize(new
                {
                    id = meeting.Id,
                    title = meeting.Title,
                    organizer = organizerNames.GetValueOrDefault(meeting.OrganizerId, "")
                }, JsonSerializerOptions.Web),
                CreatedAt = createdAt,
                ExpiresAt = createdAt.Add(Retention)
            }, cancellationToken);
        }
    }
}
