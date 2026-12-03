using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ExecutiveDesk.Api.Security;
using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;
using MongoDB.Driver;

namespace ExecutiveDesk.Api;

/// <summary>Mã thiết bị (FCM registration token) của một trình duyệt đã bật thông báo đẩy.</summary>
public sealed class PushToken
{
    [BsonId] public string Id { get; set; } = ObjectId.GenerateNewId().ToString();
    public string UserId { get; set; } = "";
    public string Token { get; set; } = "";
    public string[] Categories { get; set; } = [];
    public string UserAgent { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

public sealed record PushMessage(string Title, string Body, string Link, string Tag);

public static class PushCategories
{
    public static readonly string[] All = ["tasks", "meetings", "approvals", "delegations"];

    public static string? FromEvent(string eventName) => eventName.Split('.')[0] switch
    {
        "task" => "tasks",
        "project" => "tasks",
        "meeting" => "meetings",
        "approval" => "approvals",
        "delegation" => "delegations",
        _ => null
    };

    /// <summary>Nội dung thông báo đẩy cho từng sự kiện realtime; null = không gửi đẩy.</summary>
    public static PushMessage? Describe(string eventName, object payload)
    {
        JsonElement json;
        try
        {
            json = JsonSerializer.SerializeToElement(payload, JsonSerializerOptions.Web);
        }
        catch (Exception)
        {
            return null;
        }

        string Get(string name) =>
            json.ValueKind == JsonValueKind.Object && json.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
                ? value.GetString() ?? ""
                : "";

        var title = Get("title");
        var id = Get("id");
        var tag = $"{eventName}:{id}";
        var fallback = "Mở Executive Desk để xem chi tiết.";
        string Body(string text) => string.IsNullOrWhiteSpace(text) ? fallback : text;

        return eventName switch
        {
            "task.assigned" => new PushMessage("Bạn có công việc mới", Body(title), "/", tag),
            "task.updated" => new PushMessage("Công việc vừa được cập nhật", Body(title), "/", tag),
            "project.added" => new PushMessage("Bạn được thêm vào dự án", Body(title), "/", tag),
            "task.commented" => new PushMessage($"Bình luận mới: {title}",
                Body(string.IsNullOrWhiteSpace(Get("by")) ? Get("excerpt") : $"{Get("by")}: {Get("excerpt")}"), "/", tag),
            "meeting.invited" => new PushMessage("Lời mời họp mới",
                Body(string.IsNullOrWhiteSpace(Get("organizer")) ? title : $"{title} · {Get("organizer")} mời bạn"), "/", tag),
            "meeting.updated" => new PushMessage("Cuộc họp đổi thời gian", Body(title), "/", tag),
            "meeting.response" => new PushMessage("Có phản hồi lời mời họp", Body(title), "/", tag),
            "meeting.cancelled" => new PushMessage("Cuộc họp đã bị hủy", Body(title), "/", tag),
            "approval.requested" => new PushMessage("Đề xuất mới chờ duyệt",
                Body(string.IsNullOrWhiteSpace(Get("requesterName")) ? title : $"{title} · {Get("requesterName")}"), "/", tag),
            "approval.decided" => new PushMessage("Đề xuất đã được xử lý", Body(title), "/", tag),
            "delegation.created" => new PushMessage("Bạn vừa được ủy quyền mới", fallback, "/", tag),
            _ => null
        };
    }
}

/// <summary>
/// Gửi thông báo đẩy qua Firebase Cloud Messaging (HTTP v1). Bật khi có biến Firebase__ServiceAccountJson.
/// Tự ký JWT bằng khóa service account để lấy access token, không cần thư viện Firebase Admin.
/// </summary>
public sealed class PushSender
{
    private const string Scope = "https://www.googleapis.com/auth/firebase.messaging";
    private readonly DeskDb db;
    private readonly IHttpClientFactory httpFactory;
    private readonly ILogger<PushSender> logger;
    private readonly ServiceAccount? account;
    private readonly SemaphoreSlim tokenLock = new(1, 1);
    private string? accessToken;
    private DateTime accessTokenExpiresAt;

    private sealed record ServiceAccount(string ProjectId, string ClientEmail, string PrivateKey, string TokenUri);

    public PushSender(DeskDb db, IHttpClientFactory httpFactory, IConfiguration configuration, ILogger<PushSender> logger)
    {
        this.db = db;
        this.httpFactory = httpFactory;
        this.logger = logger;

        var json = configuration["Firebase:ServiceAccountJson"];
        if (string.IsNullOrWhiteSpace(json)) return;
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            var tokenUri = root.TryGetProperty("token_uri", out var uri) && !string.IsNullOrWhiteSpace(uri.GetString())
                ? uri.GetString()!
                : "https://oauth2.googleapis.com/token";
            var parsed = new ServiceAccount(
                root.GetProperty("project_id").GetString() ?? "",
                root.GetProperty("client_email").GetString() ?? "",
                root.GetProperty("private_key").GetString() ?? "",
                tokenUri);
            using var rsa = RSA.Create();
            rsa.ImportFromPem(parsed.PrivateKey);
            if (string.IsNullOrWhiteSpace(parsed.ProjectId) || string.IsNullOrWhiteSpace(parsed.ClientEmail))
                throw new InvalidOperationException("Thiếu project_id hoặc client_email.");
            account = parsed;
            logger.LogInformation("Thông báo đẩy Firebase đã bật cho project {ProjectId}.", parsed.ProjectId);
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Firebase__ServiceAccountJson không hợp lệ; thông báo đẩy bị tắt.");
        }
    }

    public bool Enabled => account is not null;
    public string? ProjectId => account?.ProjectId;

    public async Task SendAsync(string[] userIds, string category, PushMessage message, CancellationToken cancellationToken = default)
    {
        if (account is null || userIds.Length == 0) return;
        var tokens = await db.PushTokens.Find(x => userIds.Contains(x.UserId) && x.Categories.Contains(category))
            .ToListAsync(cancellationToken);
        if (tokens.Count == 0) return;

        var bearer = await GetAccessTokenAsync(cancellationToken);
        var client = httpFactory.CreateClient("Fcm");
        var url = $"https://fcm.googleapis.com/v1/projects/{account.ProjectId}/messages:send";
        foreach (var token in tokens)
        {
            // Chỉ gửi "data" để service worker của web tự hiển thị và xử lý khi bấm vào thông báo.
            var body = new
            {
                message = new
                {
                    token = token.Token,
                    data = new Dictionary<string, string>
                    {
                        ["title"] = message.Title,
                        ["body"] = message.Body,
                        ["link"] = message.Link,
                        ["tag"] = message.Tag
                    },
                    webpush = new { headers = new Dictionary<string, string> { ["Urgency"] = "high", ["TTL"] = "86400" } }
                }
            };
            using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = JsonContent.Create(body) };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
            using var response = await client.SendAsync(request, cancellationToken);
            if (response.IsSuccessStatusCode) continue;

            var error = await response.Content.ReadAsStringAsync(cancellationToken);
            var tokenGone = response.StatusCode == HttpStatusCode.NotFound
                || error.Contains("UNREGISTERED", StringComparison.Ordinal)
                || (response.StatusCode == HttpStatusCode.BadRequest
                    && error.Contains("registration token", StringComparison.OrdinalIgnoreCase));
            if (tokenGone)
            {
                await db.PushTokens.DeleteOneAsync(x => x.Id == token.Id, cancellationToken);
                continue;
            }
            if (response.StatusCode == HttpStatusCode.Unauthorized) accessToken = null;
            logger.LogWarning("Gửi FCM thất bại ({Status}): {Error}", (int)response.StatusCode,
                error.Length > 500 ? error[..500] : error);
        }
    }

    private async Task<string> GetAccessTokenAsync(CancellationToken cancellationToken)
    {
        if (accessToken is not null && DateTime.UtcNow < accessTokenExpiresAt) return accessToken;
        await tokenLock.WaitAsync(cancellationToken);
        try
        {
            if (accessToken is not null && DateTime.UtcNow < accessTokenExpiresAt) return accessToken;
            var serviceAccount = account!;
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var header = Base64Url(JsonSerializer.SerializeToUtf8Bytes(new { alg = "RS256", typ = "JWT" }));
            var claims = Base64Url(JsonSerializer.SerializeToUtf8Bytes(new
            {
                iss = serviceAccount.ClientEmail,
                scope = Scope,
                aud = serviceAccount.TokenUri,
                iat = now,
                exp = now + 3600
            }));
            var unsigned = $"{header}.{claims}";
            using var rsa = RSA.Create();
            rsa.ImportFromPem(serviceAccount.PrivateKey);
            var signature = Base64Url(rsa.SignData(Encoding.ASCII.GetBytes(unsigned), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));

            var client = httpFactory.CreateClient("Fcm");
            using var response = await client.PostAsync(serviceAccount.TokenUri, new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "urn:ietf:params:oauth:grant-type:jwt-bearer",
                ["assertion"] = $"{unsigned}.{signature}"
            }), cancellationToken);
            var text = await response.Content.ReadAsStringAsync(cancellationToken);
            if (!response.IsSuccessStatusCode)
                throw new InvalidOperationException($"Không lấy được access token Google ({(int)response.StatusCode}): {text}");

            using var document = JsonDocument.Parse(text);
            var token = document.RootElement.GetProperty("access_token").GetString()
                ?? throw new InvalidOperationException("Google không trả về access_token.");
            var expiresIn = document.RootElement.TryGetProperty("expires_in", out var expires) ? expires.GetInt32() : 3600;
            accessToken = token;
            accessTokenExpiresAt = DateTime.UtcNow.AddSeconds(Math.Max(60, expiresIn - 300));
            return token;
        }
        finally
        {
            tokenLock.Release();
        }
    }

    private static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}

public static class PushEndpoints
{
    public sealed record PushTokenRequest(string? Token, string[]? Categories);

    public static void MapPushEndpoints(this WebApplication app)
    {
        // Cấu hình công khai để web lấy mã thiết bị (đều là giá trị public của Firebase Web App).
        app.MapGet("/api/push/config", (IConfiguration configuration, PushSender push) =>
        {
            var apiKey = configuration["Firebase:WebApiKey"];
            var appId = configuration["Firebase:WebAppId"];
            var senderId = configuration["Firebase:MessagingSenderId"];
            var vapidKey = configuration["Firebase:VapidKey"];
            var enabled = push.Enabled && !string.IsNullOrWhiteSpace(apiKey) && !string.IsNullOrWhiteSpace(appId)
                && !string.IsNullOrWhiteSpace(senderId) && !string.IsNullOrWhiteSpace(vapidKey);
            return Results.Ok(enabled
                ? new { enabled, apiKey, appId, messagingSenderId = senderId, projectId = push.ProjectId, vapidKey }
                : new { enabled, apiKey = (string?)null, appId = (string?)null, messagingSenderId = (string?)null, projectId = (string?)null, vapidKey = (string?)null });
        }).AllowAnonymous();

        app.MapPost("/api/me/push-tokens", async (PushTokenRequest request, ClaimsPrincipal principal, HttpContext http, DeskDb db) =>
        {
            var userId = principal.GetUserId();
            if (string.IsNullOrEmpty(userId)) return Results.Unauthorized();
            var token = request.Token?.Trim();
            if (string.IsNullOrWhiteSpace(token) || token.Length > 4096)
                return Results.BadRequest(new { message = "Mã thiết bị không hợp lệ." });
            var categories = (request.Categories ?? PushCategories.All)
                .Where(x => PushCategories.All.Contains(x)).Distinct().ToArray();
            var userAgent = http.Request.Headers.UserAgent.ToString();
            if (userAgent.Length > 300) userAgent = userAgent[..300];

            await db.PushTokens.UpdateOneAsync(x => x.Token == token,
                Builders<PushToken>.Update
                    .Set(x => x.UserId, userId)
                    .Set(x => x.Categories, categories)
                    .Set(x => x.UserAgent, userAgent)
                    .Set(x => x.UpdatedAt, DateTime.UtcNow)
                    .SetOnInsert(x => x.Id, ObjectId.GenerateNewId().ToString())
                    .SetOnInsert(x => x.CreatedAt, DateTime.UtcNow),
                new UpdateOptions { IsUpsert = true });
            return Results.NoContent();
        }).RequireAuthorization("TenantUser");

        app.MapPost("/api/me/push-tokens/remove", async (PushTokenRequest request, ClaimsPrincipal principal, DeskDb db) =>
        {
            var userId = principal.GetUserId();
            if (string.IsNullOrEmpty(userId)) return Results.Unauthorized();
            var token = request.Token?.Trim();
            if (!string.IsNullOrWhiteSpace(token))
                await db.PushTokens.DeleteOneAsync(x => x.Token == token && x.UserId == userId);
            return Results.NoContent();
        }).RequireAuthorization("TenantUser");
    }
}
