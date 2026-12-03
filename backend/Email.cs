using System.Net;
using System.Net.Http.Json;
using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace ExecutiveDesk.Api;

public static class AppLinks
{
    /// <summary>Địa chỉ web người dùng mở: App:WebUrl, nếu trống thì domain đầu tiên trong Cors:Origins.</summary>
    public static string WebUrl(IConfiguration configuration)
    {
        var url = configuration["App:WebUrl"];
        if (string.IsNullOrWhiteSpace(url)) url = configuration["Cors:Origins:0"];
        if (string.IsNullOrWhiteSpace(url)) url = "http://localhost:3000";
        return url.Trim().TrimEnd('/');
    }
}

/// <summary>Yêu cầu đặt lại mật khẩu qua email (chỉ lưu bản băm của mã).</summary>
public sealed class PasswordReset
{
    [BsonId] public string Id { get; set; } = ObjectId.GenerateNewId().ToString();
    public string UserId { get; set; } = "";
    public string TokenHash { get; set; } = "";
    public DateTime ExpiresAt { get; set; }
    public DateTime? UsedAt { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>
/// Gửi email từ Gmail của tổ chức thông qua Google Apps Script (HTTPS). Render gói Free chặn cổng SMTP
/// nên không gửi thẳng qua smtp.gmail.com được. Bật khi có Email__AppsScriptUrl và Email__AppsScriptSecret.
/// Hạn mức Gmail thường khoảng 100 email/ngày.
/// </summary>
public sealed class EmailSender(IConfiguration configuration, IHttpClientFactory httpFactory, ILogger<EmailSender> logger)
{
    private readonly string scriptUrl = configuration["Email:AppsScriptUrl"]?.Trim() ?? "";
    private readonly string secret = configuration["Email:AppsScriptSecret"]?.Trim() ?? "";
    private readonly string fromName = configuration["Email:FromName"]?.Trim() is { Length: > 0 } name ? name : "Executive Desk";

    public bool Enabled => scriptUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase) && secret.Length > 0;

    public async Task<bool> SendAsync(string to, string toName, string subject, string html, CancellationToken cancellationToken = default)
    {
        if (!Enabled) return false;
        try
        {
            // Apps Script trả 302 sang script.googleusercontent.com; HttpClient tự đi theo để đọc kết quả JSON.
            using var response = await httpFactory.CreateClient("Email").PostAsync(scriptUrl, JsonContent.Create(new
            {
                secret,
                to,
                toName,
                subject,
                html,
                text = PlainText(html),
                fromName
            }), cancellationToken);
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            if (response.IsSuccessStatusCode && body.Contains("\"ok\":true", StringComparison.Ordinal)) return true;
            logger.LogWarning("Gửi email qua Apps Script thất bại ({Status}): {Body}", (int)response.StatusCode,
                body.Length > 300 ? body[..300] : body);
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException)
        {
            logger.LogWarning(exception, "Không kết nối được Google Apps Script để gửi email.");
        }
        return false;
    }

    private static string PlainText(string html)
    {
        var text = System.Text.RegularExpressions.Regex.Replace(html, "<(br|/p|/div|/h2|/li)[^>]*>", "\n", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        text = System.Text.RegularExpressions.Regex.Replace(text, "<[^>]+>", "");
        return WebUtility.HtmlDecode(text).Trim();
    }

    /// <summary>Khung email đơn giản; nội dung truyền vào phải đã được mã hóa HTML.</summary>
    public static string Layout(string title, string bodyHtml, string buttonText, string buttonUrl) => $"""
        <div style="font-family:Arial,Helvetica,sans-serif;max-width:560px;margin:0 auto;padding:24px;color:#1f2937">
          <h2 style="margin:0 0 16px;font-size:20px">{WebUtility.HtmlEncode(title)}</h2>
          <div style="font-size:14px;line-height:1.6">{bodyHtml}</div>
          <p style="margin:24px 0"><a href="{WebUtility.HtmlEncode(buttonUrl)}" style="background:#1e3a5f;color:#fff;padding:12px 20px;border-radius:8px;text-decoration:none;display:inline-block">{WebUtility.HtmlEncode(buttonText)}</a></p>
          <p style="font-size:12px;color:#6b7280">Nếu nút không bấm được, mở liên kết: {WebUtility.HtmlEncode(buttonUrl)}</p>
          <p style="font-size:12px;color:#6b7280">Executive Desk</p>
        </div>
        """;
}
