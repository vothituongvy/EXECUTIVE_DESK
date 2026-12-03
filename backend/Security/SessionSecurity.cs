using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Caching.Memory;
using MongoDB.Driver;

namespace ExecutiveDesk.Api.Security;

/// <summary>
/// Thu hồi phiên: mỗi tài khoản có TokenVersion, ghi vào JWT (claim "tv"). Đổi/đặt lại mật khẩu
/// sẽ tăng TokenVersion, khiến mọi token cũ bị từ chối. Kết quả được cache ngắn để không truy vấn DB mỗi request.
/// </summary>
public sealed class SessionGuard(DeskDb db, IMemoryCache cache)
{
    public const string VersionClaim = "tv";
    public const string RememberClaim = "rm";
    private static readonly TimeSpan CacheTime = TimeSpan.FromSeconds(60);

    public async Task<bool> IsCurrentAsync(ClaimsPrincipal principal)
    {
        var id = principal.GetUserId();
        if (string.IsNullOrEmpty(id)) return false;
        var platform = principal.HasClaim(PlatformTokenFactory.ClaimType, "true");
        var claimed = int.TryParse(principal.FindFirstValue(VersionClaim), out var v) ? v : 0;
        var key = CacheKey(platform, id);
        if (!cache.TryGetValue(key, out int current))
        {
            if (platform)
            {
                var admin = await db.PlatformAdmins.Find(x => x.Id == id).Project(x => new { x.TokenVersion }).FirstOrDefaultAsync();
                if (admin is null) return false;
                current = admin.TokenVersion;
            }
            else
            {
                var user = await db.Users.Find(x => x.Id == id).Project(x => new { x.TokenVersion }).FirstOrDefaultAsync();
                if (user is null) return false;
                current = user.TokenVersion;
            }
            cache.Set(key, current, CacheTime);
        }
        return claimed == current;
    }

    /// <summary>Tăng TokenVersion của người dùng tổ chức: đăng xuất mọi phiên đang mở.</summary>
    public async Task RevokeUserSessionsAsync(string userId)
    {
        await db.Users.UpdateOneAsync(x => x.Id == userId, MongoDB.Driver.Builders<DeskUser>.Update.Inc(x => x.TokenVersion, 1));
        cache.Remove(CacheKey(false, userId));
    }

    public async Task RevokeAdminSessionsAsync(string adminId)
    {
        await db.PlatformAdmins.UpdateOneAsync(x => x.Id == adminId, MongoDB.Driver.Builders<PlatformAdmin>.Update.Inc(x => x.TokenVersion, 1));
        cache.Remove(CacheKey(true, adminId));
    }

    private static string CacheKey(bool platform, string id) => $"tv:{(platform ? "p" : "u")}:{id}";
}

/// <summary>Mã một lần theo thời gian (TOTP, RFC 6238) — tương thích Google Authenticator, Microsoft Authenticator.</summary>
public static class Totp
{
    private const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
    private const int StepSeconds = 30;

    public static string NewSecret() => Base32Encode(RandomNumberGenerator.GetBytes(20));

    public static string SetupUri(string issuer, string account, string secret) =>
        $"otpauth://totp/{Uri.EscapeDataString(issuer)}:{Uri.EscapeDataString(account)}?secret={secret}&issuer={Uri.EscapeDataString(issuer)}&digits=6&period={StepSeconds}";

    /// <summary>
    /// Kiểm tra mã (cho phép lệch ±1 bước = ±30 giây). Trả về bước thời gian đã khớp để chống dùng lại mã,
    /// hoặc null nếu sai. <paramref name="lastUsedStep"/> là bước đã dùng lần trước.
    /// </summary>
    public static long? Verify(string secret, string? code, long lastUsedStep = 0)
    {
        if (string.IsNullOrWhiteSpace(code)) return null;
        var digits = new string(code.Where(char.IsDigit).ToArray());
        if (digits.Length != 6) return null;
        byte[] key;
        try
        {
            key = Base32Decode(secret);
        }
        catch (FormatException)
        {
            return null;
        }
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds() / StepSeconds;
        for (var offset = -1; offset <= 1; offset++)
        {
            var step = now + offset;
            if (step <= lastUsedStep) continue;
            if (CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Code(key, step)), Encoding.ASCII.GetBytes(digits)))
                return step;
        }
        return null;
    }

    public static string Code(byte[] key, long step)
    {
        var counter = BitConverter.GetBytes(step);
        if (BitConverter.IsLittleEndian) Array.Reverse(counter);
        var hash = HMACSHA1.HashData(key, counter);
        var offset = hash[^1] & 0x0F;
        var binary = ((hash[offset] & 0x7F) << 24) | (hash[offset + 1] << 16) | (hash[offset + 2] << 8) | hash[offset + 3];
        return (binary % 1_000_000).ToString("D6");
    }

    public static string Base32Encode(byte[] data)
    {
        var sb = new StringBuilder();
        int buffer = 0, bits = 0;
        foreach (var b in data)
        {
            buffer = (buffer << 8) | b;
            bits += 8;
            while (bits >= 5)
            {
                sb.Append(Alphabet[(buffer >> (bits - 5)) & 31]);
                bits -= 5;
            }
        }
        if (bits > 0) sb.Append(Alphabet[(buffer << (5 - bits)) & 31]);
        return sb.ToString();
    }

    public static byte[] Base32Decode(string text)
    {
        var clean = text.Replace(" ", "").Replace("-", "").TrimEnd('=').ToUpperInvariant();
        var output = new List<byte>();
        int buffer = 0, bits = 0;
        foreach (var c in clean)
        {
            var value = Alphabet.IndexOf(c);
            if (value < 0) throw new FormatException("Khóa không hợp lệ.");
            buffer = (buffer << 5) | value;
            bits += 5;
            if (bits >= 8)
            {
                output.Add((byte)((buffer >> (bits - 8)) & 0xFF));
                bits -= 8;
            }
        }
        return output.ToArray();
    }
}

/// <summary>Bước kiểm tra mã 2 lớp khi đăng nhập. Trả về null nếu không cần hoặc mã đúng.</summary>
public static class TwoFactorGate
{
    private static IResult Ask(string message) =>
        Results.Json(new { message, requiresTwoFactor = true }, statusCode: StatusCodes.Status401Unauthorized);

    public static async Task<IResult?> CheckUserAsync(DeskDb db, DeskUser user, string? code)
    {
        if (!user.TotpEnabled || string.IsNullOrEmpty(user.TotpSecret)) return null;
        if (string.IsNullOrWhiteSpace(code)) return Ask("Nhập mã xác thực 2 lớp từ ứng dụng Authenticator.");
        var step = Totp.Verify(user.TotpSecret, code, user.TotpLastStep);
        if (step is null) return Ask("Mã xác thực 2 lớp không đúng hoặc đã hết hạn.");
        var updated = await db.Users.UpdateOneAsync(x => x.Id == user.Id && x.TotpLastStep < step.Value,
            Builders<DeskUser>.Update.Set(x => x.TotpLastStep, step.Value));
        return updated.ModifiedCount == 0 ? Ask("Mã xác thực 2 lớp đã được dùng. Hãy chờ mã mới.") : null;
    }

    public static async Task<IResult?> CheckAdminAsync(DeskDb db, PlatformAdmin admin, string? code)
    {
        if (!admin.TotpEnabled || string.IsNullOrEmpty(admin.TotpSecret)) return null;
        if (string.IsNullOrWhiteSpace(code)) return Ask("Nhập mã xác thực 2 lớp từ ứng dụng Authenticator.");
        var step = Totp.Verify(admin.TotpSecret, code, admin.TotpLastStep);
        if (step is null) return Ask("Mã xác thực 2 lớp không đúng hoặc đã hết hạn.");
        var updated = await db.PlatformAdmins.UpdateOneAsync(x => x.Id == admin.Id && x.TotpLastStep < step.Value,
            Builders<PlatformAdmin>.Update.Set(x => x.TotpLastStep, step.Value));
        return updated.ModifiedCount == 0 ? Ask("Mã xác thực 2 lớp đã được dùng. Hãy chờ mã mới.") : null;
    }
}
