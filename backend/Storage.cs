using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ExecutiveDesk.Api;

public sealed record StoredFile(string AssetId, string PublicId, string ResourceType);

/// <summary>
/// Lưu tài liệu/hình ảnh trên Cloudinary ở chế độ private (không có link công khai).
/// Bật khi có CLOUDINARY_CLOUD_NAME, CLOUDINARY_API_KEY, CLOUDINARY_API_SECRET.
/// Tải về luôn đi qua API (đã kiểm tra quyền) bằng lệnh /asset/download có chữ ký.
/// </summary>
public sealed class CloudinaryStorage
{
    private const string Delivery = "private";
    private readonly IHttpClientFactory httpFactory;
    private readonly ILogger<CloudinaryStorage> logger;
    private readonly string cloudName;
    private readonly string apiKey;
    private readonly string apiSecret;
    private readonly string rootFolder;

    public CloudinaryStorage(IConfiguration configuration, IHttpClientFactory httpFactory, ILogger<CloudinaryStorage> logger)
    {
        this.httpFactory = httpFactory;
        this.logger = logger;
        cloudName = (configuration["CLOUDINARY_CLOUD_NAME"] ?? configuration["Cloudinary:CloudName"] ?? "").Trim();
        apiKey = (configuration["CLOUDINARY_API_KEY"] ?? configuration["Cloudinary:ApiKey"] ?? "").Trim();
        apiSecret = (configuration["CLOUDINARY_API_SECRET"] ?? configuration["Cloudinary:ApiSecret"] ?? "").Trim();
        rootFolder = (configuration["Cloudinary:Folder"] ?? "executive-desk").Trim().Trim('/');
        if (Enabled) logger.LogInformation("Lưu tài liệu trên Cloudinary (cloud {CloudName}).", cloudName);
        else logger.LogInformation("Chưa cấu hình Cloudinary; tài liệu được lưu trong MongoDB.");
    }

    public bool Enabled => cloudName.Length > 0 && apiKey.Length > 0 && apiSecret.Length > 0;

    public async Task<StoredFile> UploadAsync(byte[] content, string fileName, string contentType, string organizationId,
        CancellationToken cancellationToken)
    {
        var resourceType = contentType.StartsWith("image/", StringComparison.Ordinal) ? "image" : "raw";
        // Tệp raw giữ phần mở rộng trong public_id; tên ngẫu nhiên để không đoán được.
        var publicId = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant()
            + (resourceType == "raw" ? Path.GetExtension(fileName).ToLowerInvariant() : "");
        var parameters = new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            ["folder"] = $"{rootFolder}/{organizationId}",
            ["public_id"] = publicId,
            ["timestamp"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(),
            ["type"] = Delivery
        };

        using var form = new MultipartFormDataContent();
        foreach (var (key, value) in parameters) form.Add(new StringContent(value), key);
        form.Add(new StringContent(apiKey), "api_key");
        form.Add(new StringContent(Sign(parameters)), "signature");
        var file = new ByteArrayContent(content);
        file.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        form.Add(file, "file", fileName);

        using var response = await httpFactory.CreateClient("Cloudinary").PostAsync(
            $"https://api.cloudinary.com/v1_1/{cloudName}/{resourceType}/upload", form, cancellationToken);
        var text = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            logger.LogWarning("Cloudinary upload thất bại ({Status}): {Body}", (int)response.StatusCode, Shorten(text));
            throw new InvalidOperationException("Không tải được tệp lên kho lưu trữ. Vui lòng thử lại.");
        }

        using var json = JsonDocument.Parse(text);
        var root = json.RootElement;
        return new StoredFile(
            root.GetProperty("asset_id").GetString() ?? throw new InvalidOperationException("Cloudinary không trả về asset_id."),
            root.GetProperty("public_id").GetString() ?? "",
            root.TryGetProperty("resource_type", out var type) ? type.GetString() ?? resourceType : resourceType);
    }

    public async Task<byte[]> DownloadAsync(string assetId, CancellationToken cancellationToken)
    {
        var parameters = new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            ["asset_id"] = assetId,
            ["timestamp"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString()
        };
        var query = string.Join("&", parameters.Select(x => $"{x.Key}={Uri.EscapeDataString(x.Value)}"))
            + $"&api_key={Uri.EscapeDataString(apiKey)}&signature={Sign(parameters)}";
        using var response = await httpFactory.CreateClient("Cloudinary").GetAsync(
            $"https://api.cloudinary.com/v1_1/{cloudName}/asset/download?{query}", cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            var text = await response.Content.ReadAsStringAsync(cancellationToken);
            logger.LogWarning("Cloudinary download thất bại ({Status}): {Body}", (int)response.StatusCode, Shorten(text));
            throw new InvalidOperationException("Không tải được tệp từ kho lưu trữ.");
        }
        return await response.Content.ReadAsByteArrayAsync(cancellationToken);
    }

    public async Task DeleteAsync(string publicId, string resourceType, CancellationToken cancellationToken)
    {
        var parameters = new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            ["public_id"] = publicId,
            ["timestamp"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(),
            ["type"] = Delivery
        };
        var body = new Dictionary<string, string>(parameters)
        {
            ["api_key"] = apiKey,
            ["signature"] = Sign(parameters)
        };
        using var response = await httpFactory.CreateClient("Cloudinary").PostAsync(
            $"https://api.cloudinary.com/v1_1/{cloudName}/{resourceType}/destroy", new FormUrlEncodedContent(body), cancellationToken);
        if (!response.IsSuccessStatusCode)
            logger.LogWarning("Cloudinary destroy thất bại ({Status}) cho {PublicId}.", (int)response.StatusCode, publicId);
    }

    /// <summary>Chữ ký Cloudinary: SHA-1 của các tham số sắp xếp theo tên ("a=1&b=2") nối với API secret.</summary>
    private string Sign(SortedDictionary<string, string> parameters)
    {
        var payload = string.Join("&", parameters.Select(x => $"{x.Key}={x.Value}")) + apiSecret;
        return Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(payload))).ToLowerInvariant();
    }

    private static string Shorten(string text) => text.Length > 400 ? text[..400] : text;
}
