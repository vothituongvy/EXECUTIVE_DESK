using System.Security.Claims;
using ExecutiveDesk.Api.Security;
using Microsoft.AspNetCore.Identity;
using MongoDB.Driver;

namespace ExecutiveDesk.Api.Endpoints;

public sealed record TwoFactorCodeRequest(string? Code);
public sealed record TwoFactorDisableRequest(string? Password, string? Code);

/// <summary>
/// Bật/tắt xác thực 2 lớp (TOTP) cho người dùng tổ chức (/api/me/two-factor) và quản trị nền tảng
/// (/api/platform/me/two-factor). Bật: tạo khóa → quét/nhập vào app → xác nhận bằng mã 6 số.
/// </summary>
public static class TwoFactorEndpoints
{
    private const string Issuer = "Executive Desk";

    public static void MapTwoFactorEndpoints(this WebApplication app)
    {
        // ── Người dùng tổ chức ──
        var me = app.MapGroup("/api/me/two-factor").RequireAuthorization("TenantUser");

        me.MapGet("", async (ClaimsPrincipal principal, DeskDb db) =>
        {
            var user = await UserAsync(principal, db);
            return user is null ? Results.Unauthorized() : Results.Ok(new { enabled = user.TotpEnabled });
        });

        me.MapPost("/setup", async (ClaimsPrincipal principal, DeskDb db) =>
        {
            var user = await UserAsync(principal, db);
            if (user is null) return Results.Unauthorized();
            if (user.TotpEnabled) return Results.Conflict(new { message = "Xác thực 2 lớp đang bật." });
            var secret = Totp.NewSecret();
            await db.Users.UpdateOneAsync(x => x.Id == user.Id, Builders<DeskUser>.Update.Set(x => x.TotpPendingSecret, secret));
            return Results.Ok(new { secret = Group(secret), uri = Totp.SetupUri(Issuer, user.Email, secret) });
        }).RequireRateLimiting("auth");

        me.MapPost("/enable", async (TwoFactorCodeRequest request, ClaimsPrincipal principal, DeskDb db) =>
        {
            var user = await UserAsync(principal, db);
            if (user is null) return Results.Unauthorized();
            if (string.IsNullOrEmpty(user.TotpPendingSecret)) return Results.BadRequest(new { message = "Hãy bấm Bắt đầu thiết lập trước." });
            var step = Totp.Verify(user.TotpPendingSecret, request.Code);
            if (step is null) return Results.BadRequest(new { message = "Mã không đúng. Kiểm tra giờ trên điện thoại và nhập mã mới nhất." });
            await db.Users.UpdateOneAsync(x => x.Id == user.Id, Builders<DeskUser>.Update
                .Set(x => x.TotpSecret, user.TotpPendingSecret)
                .Set(x => x.TotpPendingSecret, null)
                .Set(x => x.TotpEnabled, true)
                .Set(x => x.TotpLastStep, step.Value));
            return Results.Ok(new { enabled = true, message = "Đã bật xác thực 2 lớp." });
        }).RequireRateLimiting("auth");

        me.MapPost("/disable", async (TwoFactorDisableRequest request, ClaimsPrincipal principal, DeskDb db,
            PasswordHasher<DeskUser> hasher) =>
        {
            var user = await UserAsync(principal, db);
            if (user is null) return Results.Unauthorized();
            if (!user.TotpEnabled || string.IsNullOrEmpty(user.TotpSecret)) return Results.Ok(new { enabled = false });
            if (string.IsNullOrEmpty(request.Password)
                || hasher.VerifyHashedPassword(user, user.PasswordHash, request.Password) == PasswordVerificationResult.Failed)
                return Results.BadRequest(new { message = "Mật khẩu không đúng." });
            if (Totp.Verify(user.TotpSecret, request.Code, user.TotpLastStep) is null)
                return Results.BadRequest(new { message = "Mã xác thực không đúng." });
            await db.Users.UpdateOneAsync(x => x.Id == user.Id, Builders<DeskUser>.Update
                .Set(x => x.TotpEnabled, false)
                .Set(x => x.TotpSecret, null)
                .Set(x => x.TotpPendingSecret, null));
            return Results.Ok(new { enabled = false, message = "Đã tắt xác thực 2 lớp." });
        }).RequireRateLimiting("auth");

        // ── Quản trị viên nền tảng ──
        var platform = app.MapGroup("/api/platform/me/two-factor").RequireAuthorization("PlatformAdmin");

        platform.MapGet("", async (ClaimsPrincipal principal, DeskDb db) =>
        {
            var admin = await AdminAsync(principal, db);
            return admin is null ? Results.Unauthorized() : Results.Ok(new { enabled = admin.TotpEnabled });
        });

        platform.MapPost("/setup", async (ClaimsPrincipal principal, DeskDb db) =>
        {
            var admin = await AdminAsync(principal, db);
            if (admin is null) return Results.Unauthorized();
            if (admin.TotpEnabled) return Results.Conflict(new { message = "Xác thực 2 lớp đang bật." });
            var secret = Totp.NewSecret();
            await db.PlatformAdmins.UpdateOneAsync(x => x.Id == admin.Id, Builders<PlatformAdmin>.Update.Set(x => x.TotpPendingSecret, secret));
            return Results.Ok(new { secret = Group(secret), uri = Totp.SetupUri($"{Issuer} Admin", admin.Email, secret) });
        }).RequireRateLimiting("auth");

        platform.MapPost("/enable", async (TwoFactorCodeRequest request, ClaimsPrincipal principal, DeskDb db) =>
        {
            var admin = await AdminAsync(principal, db);
            if (admin is null) return Results.Unauthorized();
            if (string.IsNullOrEmpty(admin.TotpPendingSecret)) return Results.BadRequest(new { message = "Hãy bấm Bắt đầu thiết lập trước." });
            var step = Totp.Verify(admin.TotpPendingSecret, request.Code);
            if (step is null) return Results.BadRequest(new { message = "Mã không đúng. Kiểm tra giờ trên điện thoại và nhập mã mới nhất." });
            await db.PlatformAdmins.UpdateOneAsync(x => x.Id == admin.Id, Builders<PlatformAdmin>.Update
                .Set(x => x.TotpSecret, admin.TotpPendingSecret)
                .Set(x => x.TotpPendingSecret, null)
                .Set(x => x.TotpEnabled, true)
                .Set(x => x.TotpLastStep, step.Value));
            return Results.Ok(new { enabled = true, message = "Đã bật xác thực 2 lớp." });
        }).RequireRateLimiting("auth");

        platform.MapPost("/disable", async (TwoFactorDisableRequest request, ClaimsPrincipal principal, DeskDb db,
            PasswordHasher<PlatformAdmin> hasher) =>
        {
            var admin = await AdminAsync(principal, db);
            if (admin is null) return Results.Unauthorized();
            if (!admin.TotpEnabled || string.IsNullOrEmpty(admin.TotpSecret)) return Results.Ok(new { enabled = false });
            if (string.IsNullOrEmpty(request.Password)
                || hasher.VerifyHashedPassword(admin, admin.PasswordHash, request.Password) == PasswordVerificationResult.Failed)
                return Results.BadRequest(new { message = "Mật khẩu không đúng." });
            if (Totp.Verify(admin.TotpSecret, request.Code, admin.TotpLastStep) is null)
                return Results.BadRequest(new { message = "Mã xác thực không đúng." });
            await db.PlatformAdmins.UpdateOneAsync(x => x.Id == admin.Id, Builders<PlatformAdmin>.Update
                .Set(x => x.TotpEnabled, false)
                .Set(x => x.TotpSecret, null)
                .Set(x => x.TotpPendingSecret, null));
            return Results.Ok(new { enabled = false, message = "Đã tắt xác thực 2 lớp." });
        }).RequireRateLimiting("auth");
    }

    private static async Task<DeskUser?> UserAsync(ClaimsPrincipal principal, DeskDb db)
    {
        var id = principal.GetUserId();
        return id is null ? null : await db.Users.Find(x => x.Id == id).FirstOrDefaultAsync();
    }

    private static async Task<PlatformAdmin?> AdminAsync(ClaimsPrincipal principal, DeskDb db)
    {
        var id = principal.GetUserId();
        return id is null ? null : await db.PlatformAdmins.Find(x => x.Id == id && x.Status == "active").FirstOrDefaultAsync();
    }

    /// <summary>Chia khóa thành nhóm 4 ký tự cho dễ nhập tay.</summary>
    private static string Group(string secret) =>
        string.Join(' ', Enumerable.Range(0, (secret.Length + 3) / 4).Select(i => secret.Substring(i * 4, Math.Min(4, secret.Length - i * 4))));
}
