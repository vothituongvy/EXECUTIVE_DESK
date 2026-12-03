using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using ExecutiveDesk.Api.Security;
using MongoDB.Driver;
using static ExecutiveDesk.Api.Endpoints.Guards;

namespace ExecutiveDesk.Api;

public sealed class GoogleCalendarException(string message, int statusCode = StatusCodes.Status502BadGateway, Exception? inner = null)
    : Exception(message, inner)
{
    public int StatusCode { get; } = statusCode;
}

public sealed class GoogleCalendarService
{
    private const string TokenEndpoint = "https://oauth2.googleapis.com/token";
    private const string CalendarApi = "https://www.googleapis.com/calendar/v3/calendars/primary/events";
    private readonly DeskDb db;
    private readonly IHttpClientFactory httpFactory;
    private readonly string clientId;
    private readonly string clientSecret;
    private readonly string redirectUri;
    private readonly byte[]? encryptionKey;
    private readonly ILogger<GoogleCalendarService> logger;

    public GoogleCalendarService(
        IConfiguration configuration,
        DeskDb db,
        IHttpClientFactory httpFactory,
        ILogger<GoogleCalendarService> logger)
    {
        this.db = db;
        this.httpFactory = httpFactory;
        this.logger = logger;
        clientId = configuration["Google:ClientId"]?.Trim() ?? "";
        clientSecret = configuration["Google:ClientSecret"]?.Trim() ?? "";
        redirectUri = configuration["Google:RedirectUri"]?.Trim() ?? "";
        var keyText = configuration["Google:TokenEncryptionKey"]?.Trim();
        if (!string.IsNullOrWhiteSpace(keyText))
        {
            try
            {
                var decoded = Convert.FromBase64String(keyText);
                if (decoded.Length == 32) encryptionKey = decoded;
            }
            catch (FormatException)
            {
                // An invalid optional key disables the integration; the API remains usable.
            }
        }
    }

    public bool IsConfigured => clientId.Length > 0 && clientSecret.Length > 0 && redirectUri.Length > 0 && encryptionKey is not null;

    public async Task<bool> IsConnectedAsync(string userId, CancellationToken cancellationToken = default) =>
        await db.GoogleCalendarCredentials.Find(x => x.UserId == userId).FirstOrDefaultAsync(cancellationToken) is not null;

    public async Task<string> CreateAuthorizationUrlAsync(string userId, CancellationToken cancellationToken = default)
    {
        EnsureConfigured();
        var state = Base64Url(RandomNumberGenerator.GetBytes(32));
        await db.GoogleOAuthStates.InsertOneAsync(new GoogleOAuthState
        {
            StateHash = Hash(state),
            UserId = userId,
            ExpiresAt = DateTime.UtcNow.AddMinutes(10)
        }, cancellationToken: cancellationToken);

        var query = new Dictionary<string, string>
        {
            ["client_id"] = clientId,
            ["redirect_uri"] = redirectUri,
            ["response_type"] = "code",
            ["scope"] = "openid email https://www.googleapis.com/auth/calendar.events",
            ["access_type"] = "offline",
            ["prompt"] = "consent",
            ["include_granted_scopes"] = "true",
            ["state"] = state
        };
        return "https://accounts.google.com/o/oauth2/v2/auth?" +
            string.Join("&", query.Select(x => $"{Uri.EscapeDataString(x.Key)}={Uri.EscapeDataString(x.Value)}"));
    }

    public async Task<string> CompleteAuthorizationAsync(
        string? code,
        string? state,
        string? providerError,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(state) || state.Length > 200) return "invalid";
        var oauthState = await db.GoogleOAuthStates.FindOneAndDeleteAsync(
            x => x.StateHash == Hash(state) && x.ExpiresAt > DateTime.UtcNow,
            cancellationToken: cancellationToken);
        if (oauthState is null) return "invalid";
        if (!string.IsNullOrWhiteSpace(providerError)) return "denied";
        if (string.IsNullOrWhiteSpace(code)) return "error";

        try
        {
            EnsureConfigured();
            using var token = await PostTokenAsync(new Dictionary<string, string>
            {
                ["code"] = code,
                ["client_id"] = clientId,
                ["client_secret"] = clientSecret,
                ["redirect_uri"] = redirectUri,
                ["grant_type"] = "authorization_code"
            }, cancellationToken);

            var grantedScopes = (GetString(token.RootElement, "scope") ?? "")
                .Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (!grantedScopes.Any(x => x is "https://www.googleapis.com/auth/calendar.events" or "https://www.googleapis.com/auth/calendar"))
            {
                await db.GoogleCalendarCredentials.DeleteOneAsync(x => x.UserId == oauthState.UserId, cancellationToken);
                return "scope";
            }

            var refreshToken = GetString(token.RootElement, "refresh_token");
            if (string.IsNullOrWhiteSpace(refreshToken))
            {
                var existing = await db.GoogleCalendarCredentials.Find(x => x.UserId == oauthState.UserId)
                    .FirstOrDefaultAsync(cancellationToken);
                refreshToken = existing is null ? null : Decrypt(existing.RefreshTokenEncrypted);
            }
            if (string.IsNullOrWhiteSpace(refreshToken)) return "error";

            var credential = new GoogleCalendarCredential
            {
                UserId = oauthState.UserId,
                RefreshTokenEncrypted = Encrypt(refreshToken),
                ConnectedAt = DateTime.UtcNow
            };
            await db.GoogleCalendarCredentials.ReplaceOneAsync(
                x => x.UserId == oauthState.UserId,
                credential,
                new ReplaceOptions { IsUpsert = true },
                cancellationToken);
            return "connected";
        }
        catch (GoogleCalendarException exception)
        {
            logger.LogWarning(exception, "Google Calendar authorization failed for user {UserId}.", oauthState.UserId);
            return "error";
        }
    }

    public async Task<(string EventId, string MeetUrl)> CreateMeetingAsync(
        string userId,
        string title,
        string agenda,
        DateTime startsAt,
        DateTime endsAt,
        string[] attendeeEmails,
        CancellationToken cancellationToken = default)
    {
        var accessToken = await GetAccessTokenAsync(userId, cancellationToken);
        var payload = new GoogleEventPayload(
            title,
            agenda,
            new GoogleEventDateTime(startsAt.ToUniversalTime().ToString("O"), "UTC"),
            new GoogleEventDateTime(endsAt.ToUniversalTime().ToString("O"), "UTC"),
            attendeeEmails.Select(email => new GoogleAttendee(email)).ToArray(),
            new GoogleConferenceData(new GoogleConferenceRequest(
                Guid.NewGuid().ToString("N"),
                new GoogleConferenceSolutionKey("hangoutsMeet"))));

        using var created = await SendCalendarRequestAsync(HttpMethod.Post, $"{CalendarApi}?conferenceDataVersion=1&sendUpdates=all",
            accessToken, payload, cancellationToken);
        var eventId = GetString(created.RootElement, "id");
        var meetUrl = GetString(created.RootElement, "hangoutLink");
        if (string.IsNullOrWhiteSpace(eventId))
            throw new GoogleCalendarException("Google Calendar không trả về mã sự kiện.");

        for (var attempt = 0; string.IsNullOrWhiteSpace(meetUrl) && attempt < 5; attempt++)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(500), cancellationToken);
            using var refreshed = await SendCalendarRequestAsync(HttpMethod.Get, $"{CalendarApi}/{Uri.EscapeDataString(eventId)}",
                accessToken, null, cancellationToken);
            meetUrl = GetString(refreshed.RootElement, "hangoutLink");
        }

        if (!string.IsNullOrWhiteSpace(meetUrl)
            && (!Uri.TryCreate(meetUrl, UriKind.Absolute, out var meetUri)
                || meetUri.Scheme != Uri.UriSchemeHttps
                || !string.Equals(meetUri.Host, "meet.google.com", StringComparison.OrdinalIgnoreCase)))
            meetUrl = null;

        if (string.IsNullOrWhiteSpace(meetUrl))
        {
            await DeleteCalendarEventAsync(userId, eventId, cancellationToken);
            throw new GoogleCalendarException("Google chưa tạo được liên kết Meet. Hãy thử lại hoặc kết nối lại tài khoản Google.");
        }
        return (eventId, meetUrl);
    }

    public async Task UpdateMeetingAsync(
        string userId,
        string eventId,
        string title,
        string agenda,
        DateTime startsAt,
        DateTime endsAt,
        CancellationToken cancellationToken = default)
    {
        var accessToken = await GetAccessTokenAsync(userId, cancellationToken);
        var payload = new GoogleEventUpdate(
            title,
            agenda,
            new GoogleEventDateTime(startsAt.ToUniversalTime().ToString("O"), "UTC"),
            new GoogleEventDateTime(endsAt.ToUniversalTime().ToString("O"), "UTC"));
        using var _ = await SendCalendarRequestAsync(HttpMethod.Patch,
            $"{CalendarApi}/{Uri.EscapeDataString(eventId)}?sendUpdates=all", accessToken, payload, cancellationToken);
    }

    public async Task DeleteCalendarEventAsync(string userId, string eventId, CancellationToken cancellationToken = default)
    {
        var accessToken = await GetAccessTokenAsync(userId, cancellationToken);
        using var _ = await SendCalendarRequestAsync(HttpMethod.Delete,
            $"{CalendarApi}/{Uri.EscapeDataString(eventId)}?sendUpdates=all", accessToken, null, cancellationToken, allowNoContent: true);
    }

    private async Task<string> GetAccessTokenAsync(string userId, CancellationToken cancellationToken)
    {
        EnsureConfigured();
        var credential = await db.GoogleCalendarCredentials.Find(x => x.UserId == userId).FirstOrDefaultAsync(cancellationToken);
        if (credential is null)
            throw new GoogleCalendarException("Hãy kết nối tài khoản Google trước khi đặt họp trực tuyến.", StatusCodes.Status409Conflict);

        using var token = await PostTokenAsync(new Dictionary<string, string>
        {
            ["client_id"] = clientId,
            ["client_secret"] = clientSecret,
            ["refresh_token"] = Decrypt(credential.RefreshTokenEncrypted),
            ["grant_type"] = "refresh_token"
        }, cancellationToken);

        return GetString(token.RootElement, "access_token")
            ?? throw new GoogleCalendarException("Google không cấp access token. Hãy kết nối lại tài khoản Google.");
    }

    private async Task<JsonDocument> PostTokenAsync(Dictionary<string, string> form, CancellationToken cancellationToken)
    {
        using var client = httpFactory.CreateClient("GoogleCalendar");
        using var request = new HttpRequestMessage(HttpMethod.Post, TokenEndpoint)
        {
            Content = new FormUrlEncodedContent(form)
        };
        using var response = await SendAsync(client, request, cancellationToken);
        var text = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
            throw new GoogleCalendarException("Ủy quyền Google thất bại. Kiểm tra cấu hình OAuth và kết nối lại tài khoản.");
        return ParseJson(text);
    }

    private async Task<JsonDocument> SendCalendarRequestAsync(
        HttpMethod method,
        string url,
        string accessToken,
        object? payload,
        CancellationToken cancellationToken,
        bool allowNoContent = false)
    {
        using var client = httpFactory.CreateClient("GoogleCalendar");
        using var request = new HttpRequestMessage(method, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        if (payload is not null) request.Content = JsonContent.Create(payload);

        using var response = await SendAsync(client, request, cancellationToken);
        if (allowNoContent && response.StatusCode == HttpStatusCode.NoContent)
            return JsonDocument.Parse("{}");
        var text = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            logger.LogWarning("Google Calendar {Method} trả lỗi {Status}: {Body}", method, (int)response.StatusCode,
                text.Length > 800 ? text[..800] : text);
            throw new GoogleCalendarException(DescribeCalendarError((int)response.StatusCode, text));
        }
        return ParseJson(text);
    }

    /// <summary>Đổi lỗi của Google Calendar API thành hướng dẫn cụ thể cho người dùng.</summary>
    private static string DescribeCalendarError(int status, string body)
    {
        string reason = "", message = "";
        try
        {
            using var json = JsonDocument.Parse(body);
            if (json.RootElement.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.Object)
            {
                message = GetString(error, "message") ?? "";
                if (error.TryGetProperty("errors", out var errors) && errors.ValueKind == JsonValueKind.Array && errors.GetArrayLength() > 0)
                    reason = GetString(errors[0], "reason") ?? "";
                if (reason.Length == 0) reason = GetString(error, "status") ?? "";
            }
        }
        catch (JsonException)
        {
            // Phản hồi không phải JSON: dùng thông báo chung bên dưới.
        }

        if (reason is "accessNotConfigured" or "SERVICE_DISABLED" || message.Contains("has not been used", StringComparison.OrdinalIgnoreCase)
            || message.Contains("is disabled", StringComparison.OrdinalIgnoreCase))
            return "Google Calendar API chưa được bật trong project Google Cloud chứa OAuth Client. Vào APIs & Services → Library → Google Calendar API → Enable (đúng project), chờ vài phút rồi thử lại.";
        if (reason is "insufficientPermissions" or "ACCESS_TOKEN_SCOPE_INSUFFICIENT" || message.Contains("insufficient", StringComparison.OrdinalIgnoreCase))
            return "Tài khoản Google chưa cấp quyền quản lý lịch. Hãy bấm Kết nối Google Calendar lại và tick ô cho phép xem/sửa sự kiện lịch.";
        if (status == 401)
            return "Phiên kết nối Google đã hết hạn. Hãy bấm Kết nối Google Calendar lại.";
        if (reason is "invalid" or "badRequest" && message.Length > 0)
            return $"Google Calendar từ chối dữ liệu cuộc họp: {message}";
        if (reason is "rateLimitExceeded" or "userRateLimitExceeded" or "quotaExceeded")
            return "Google Calendar đang giới hạn số yêu cầu. Hãy thử lại sau ít phút.";
        return $"Google Calendar không thể hoàn tất yêu cầu ({status}{(message.Length > 0 ? $": {message}" : "")}).";
    }

    private static async Task<HttpResponseMessage> SendAsync(HttpClient client, HttpRequestMessage request, CancellationToken cancellationToken)
    {
        try
        {
            return await client.SendAsync(request, cancellationToken);
        }
        catch (HttpRequestException exception)
        {
            throw new GoogleCalendarException("Không thể kết nối Google Calendar. Hãy thử lại sau.", StatusCodes.Status502BadGateway, exception);
        }
        catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            throw new GoogleCalendarException("Google Calendar phản hồi quá chậm. Hãy thử lại sau.", StatusCodes.Status504GatewayTimeout, exception);
        }
    }

    private static JsonDocument ParseJson(string text)
    {
        try
        {
            return JsonDocument.Parse(text);
        }
        catch (JsonException exception)
        {
            throw new GoogleCalendarException("Google trả về phản hồi không hợp lệ. Hãy thử lại sau.", StatusCodes.Status502BadGateway, exception);
        }
    }

    private string Encrypt(string plaintext)
    {
        var nonce = RandomNumberGenerator.GetBytes(12);
        var plaintextBytes = Encoding.UTF8.GetBytes(plaintext);
        var ciphertext = new byte[plaintextBytes.Length];
        var tag = new byte[16];
        using var aes = new AesGcm(GetEncryptionKey(), tag.Length);
        aes.Encrypt(nonce, plaintextBytes, ciphertext, tag);
        return Convert.ToBase64String([.. nonce, .. tag, .. ciphertext]);
    }

    private string Decrypt(string encrypted)
    {
        byte[] data;
        try
        {
            data = Convert.FromBase64String(encrypted);
        }
        catch (FormatException exception)
        {
            throw new GoogleCalendarException("Thông tin Google đã lưu không hợp lệ. Hãy kết nối lại tài khoản Google.", inner: exception);
        }
        if (data.Length < 28) throw new GoogleCalendarException("Thông tin Google đã lưu không hợp lệ. Hãy kết nối lại tài khoản Google.");
        var plaintext = new byte[data.Length - 28];
        using var aes = new AesGcm(GetEncryptionKey(), 16);
        try
        {
            aes.Decrypt(data.AsSpan(0, 12), data.AsSpan(28), data.AsSpan(12, 16), plaintext);
        }
        catch (CryptographicException exception)
        {
            throw new GoogleCalendarException("Không thể giải mã thông tin Google đã lưu. Hãy kết nối lại tài khoản Google.", inner: exception);
        }
        return Encoding.UTF8.GetString(plaintext);
    }

    private byte[] GetEncryptionKey() => encryptionKey
        ?? throw new GoogleCalendarException("Google Calendar chưa được cấu hình khóa mã hóa. Hãy báo quản trị viên.",
            StatusCodes.Status503ServiceUnavailable);

    private void EnsureConfigured()
    {
        if (!IsConfigured)
            throw new GoogleCalendarException(
                "Google Calendar chưa được cấu hình. Hãy báo quản trị viên thiết lập tích hợp.",
                StatusCodes.Status503ServiceUnavailable);
    }

    private static string? GetString(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    private static string Base64Url(byte[] value) => Convert.ToBase64String(value).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private sealed record GoogleEventDateTime(string DateTime, string TimeZone);
    private sealed record GoogleAttendee(string Email);
    private sealed record GoogleConferenceData(GoogleConferenceRequest CreateRequest);
    private sealed record GoogleConferenceRequest(string RequestId, GoogleConferenceSolutionKey ConferenceSolutionKey);
    private sealed record GoogleConferenceSolutionKey(string Type);
    private sealed record GoogleEventPayload(
        string Summary,
        string Description,
        GoogleEventDateTime Start,
        GoogleEventDateTime End,
        GoogleAttendee[] Attendees,
        GoogleConferenceData ConferenceData);
    private sealed record GoogleEventUpdate(string Summary, string Description, GoogleEventDateTime Start, GoogleEventDateTime End);
}

public static class GoogleCalendarEndpoints
{
    public static void MapGoogleCalendarEndpoints(this WebApplication app)
    {
        var organization = app.MapGroup("/api/organizations/{organizationId}").RequireAuthorization("TenantUser");

        organization.MapGet("/google-calendar/status", async (
            string organizationId,
            ClaimsPrincipal principal,
            AccessControl access,
            GoogleCalendarService googleCalendar,
            CancellationToken cancellationToken) =>
        {
            var context = await access.ForRequestAsync(principal, organizationId);
            if (context is null) return NotMember();
            if (!context.Permissions.Has("meetings.create")) return Denied();
            return Results.Ok(new
            {
                configured = googleCalendar.IsConfigured,
                connected = await googleCalendar.IsConnectedAsync(context.UserId, cancellationToken)
            });
        });

        organization.MapPost("/google-calendar/connect", async (
            string organizationId,
            ClaimsPrincipal principal,
            AccessControl access,
            GoogleCalendarService googleCalendar,
            CancellationToken cancellationToken) =>
        {
            var context = await access.ForRequestAsync(principal, organizationId);
            if (context is null) return NotMember();
            if (!context.Permissions.Has("meetings.create")) return Denied();
            try
            {
                return Results.Ok(new { url = await googleCalendar.CreateAuthorizationUrlAsync(context.UserId, cancellationToken) });
            }
            catch (GoogleCalendarException exception)
            {
                return Results.Json(new { message = exception.Message }, statusCode: exception.StatusCode);
            }
        });

        app.MapGet("/api/integrations/google-calendar/callback", async (
            string? code,
            string? state,
            string? error,
            IConfiguration configuration,
            GoogleCalendarService googleCalendar,
            CancellationToken cancellationToken) =>
        {
            var result = await googleCalendar.CompleteAuthorizationAsync(code, state, error, cancellationToken);
            return Results.Redirect($"{AppLinks.WebUrl(configuration)}/?googleCalendar={Uri.EscapeDataString(result)}");
        });
    }
}
