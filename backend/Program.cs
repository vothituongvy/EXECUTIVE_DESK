using System.Security.Claims;
using System.Text;
using System.Threading.RateLimiting;
using ExecutiveDesk.Api;
using ExecutiveDesk.Api.Endpoints;
using ExecutiveDesk.Api.Security;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Cors.Infrastructure;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.IdentityModel.Tokens;
using MongoDB.Driver;
using StackExchange.Redis;

var builder = WebApplication.CreateBuilder(args);
builder.Services.Configure<FormOptions>(options => options.MultipartBodyLengthLimit = 8 * 1024 * 1024 + 64 * 1024);

// ── Cấu hình bắt buộc ──
var mongoConnection = builder.Configuration["Mongo:ConnectionString"] ?? "mongodb://localhost:27017";
var databaseName = builder.Configuration["Mongo:Database"] ?? "executive_desk";
var signingKey = builder.Configuration["Jwt:SigningKey"];
if (string.IsNullOrWhiteSpace(signingKey) || Encoding.UTF8.GetByteCount(signingKey) < 32)
{
    if (!builder.Environment.IsDevelopment())
        throw new InvalidOperationException("Set Jwt:SigningKey to a secret of at least 32 bytes.");
    signingKey = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(48));
    Console.Error.WriteLine("WARNING: Using an ephemeral development JWT key. Set Jwt__SigningKey for persistent tokens.");
}
if (builder.Configuration.GetValue<bool>("Demo:Enabled") && !builder.Environment.IsDevelopment())
    throw new InvalidOperationException("Demo seeding can only be enabled in the Development environment.");

var jwt = new JwtOptions
{
    Key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(signingKey)),
    Lifetime = TimeSpan.FromHours(builder.Configuration.GetValue("Jwt:LifetimeHours", 8)),
    RememberLifetime = TimeSpan.FromDays(builder.Configuration.GetValue("Jwt:RememberDays", 14))
};

// ── Dịch vụ ──
builder.Services.AddSingleton(new MongoClient(mongoConnection).GetDatabase(databaseName));
builder.Services.AddSingleton<DeskDb>();
builder.Services.AddMemoryCache();
builder.Services.AddSingleton<SessionGuard>();
builder.Services.AddSingleton(jwt);
builder.Services.AddSingleton<PasswordHasher<DeskUser>>();
builder.Services.AddSingleton<PasswordHasher<PlatformAdmin>>();
builder.Services.AddSingleton<AccessControl>();
builder.Services.AddSingleton<AuditWriter>();
builder.Services.AddSingleton<PushSender>();
builder.Services.AddSingleton<CloudinaryStorage>();
builder.Services.AddSingleton<EmailSender>();
builder.Services.AddSingleton<Notifier>();
builder.Services.AddHttpClient("Fcm", client => client.Timeout = TimeSpan.FromSeconds(15));
builder.Services.AddHttpClient("Cloudinary", client => client.Timeout = TimeSpan.FromSeconds(60));
builder.Services.AddHttpClient("Email", client => client.Timeout = TimeSpan.FromSeconds(15));
builder.Services.AddHttpClient("GoogleCalendar", client => client.Timeout = TimeSpan.FromSeconds(20));
builder.Services.AddSingleton<GoogleCalendarService>();

var redisConnection = builder.Configuration["Redis:ConnectionString"];
var signalR = builder.Services.AddSignalR();
if (!string.IsNullOrWhiteSpace(redisConnection))
{
    // Redis: bộ đệm quyền dùng chung giữa nhiều instance API + backplane cho SignalR.
    var multiplexer = ConnectionMultiplexer.Connect(redisConnection);
    builder.Services.AddSingleton<IConnectionMultiplexer>(multiplexer);
    builder.Services.AddSingleton<IPermissionCache, RedisPermissionCache>();
    signalR.AddStackExchangeRedis(redisConnection);
}
else
{
    builder.Services.AddSingleton<IPermissionCache, MemoryPermissionCache>();
}

// Cors:Origins = danh sách domain cố định; Cors:OriginPatterns = mẫu có dấu * (VD: https://executive-desk-*.vercel.app)
// để cho phép các link xem trước (preview) của Vercel hoặc domain phụ.
var corsOrigins = builder.Configuration.GetSection("Cors:Origins").Get<string[]>()
    ?? ["http://localhost:3000", "http://localhost:8081"];
var corsPatterns = (builder.Configuration.GetSection("Cors:OriginPatterns").Get<string[]>() ?? [])
    .Where(p => !string.IsNullOrWhiteSpace(p))
    .Select(p => new System.Text.RegularExpressions.Regex(
        "^" + System.Text.RegularExpressions.Regex.Escape(p.Trim().TrimEnd('/')).Replace("\\*", "[a-z0-9-]*") + "$",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant))
    .ToArray();
var corsExact = corsOrigins.Select(o => o.Trim().TrimEnd('/')).ToHashSet(StringComparer.OrdinalIgnoreCase);
builder.Services.AddCors(options => options.AddDefaultPolicy(policy =>
    policy.SetIsOriginAllowed(origin => corsExact.Contains(origin) || corsPatterns.Any(p => p.IsMatch(origin)))
        .AllowAnyHeader()
        .AllowAnyMethod()
        .AllowCredentials()));

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = TokenFactory.Issuer,
            ValidateAudience = true,
            ValidAudiences = [TokenFactory.Audience, PlatformTokenFactory.Audience],
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = jwt.Key,
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromSeconds(30)
        };
        options.Events = new JwtBearerEvents
        {
            // Token cũ (trước khi đổi/đặt lại mật khẩu, bật/tắt 2 lớp) bị từ chối.
            OnTokenValidated = async context =>
            {
                var guard = context.HttpContext.RequestServices.GetRequiredService<SessionGuard>();
                if (context.Principal is null || !await guard.IsCurrentAsync(context.Principal))
                    context.Fail("Phiên đăng nhập đã bị thu hồi.");
            },
            OnMessageReceived = context =>
            {
                var token = context.Request.Query["access_token"];
                if (!string.IsNullOrEmpty(token) && context.HttpContext.Request.Path.StartsWithSegments("/hubs"))
                    context.Token = token;
                return Task.CompletedTask;
            }
        };
    });
builder.Services.AddAuthorization(options =>
{
    options.AddPolicy("TenantUser", policy => policy
        .RequireAuthenticatedUser()
        .RequireAssertion(context =>
            !context.User.HasClaim(PlatformTokenFactory.ClaimType, "true")
            && !string.IsNullOrWhiteSpace(context.User.FindFirstValue("org"))));
    options.AddPolicy("PlatformAdmin", policy => policy
        .RequireAuthenticatedUser()
        .RequireClaim(PlatformTokenFactory.ClaimType, "true"));
});
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("auth", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    options.AddPolicy("assistant", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? httpContext.User.FindFirst("sub")?.Value
                ?? httpContext.Connection.RemoteIpAddress?.ToString()
                ?? "unknown",
            _ => new FixedWindowRateLimiterOptions { PermitLimit = 8, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
});
// Render đứng sau proxy: lấy IP thật của người dùng từ X-Forwarded-For để giới hạn tần suất theo từng người,
// không phải theo IP của proxy (nếu không, mọi người dùng chung một hạn mức đăng nhập 10 lần/phút).
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.KnownNetworks.Clear();
    options.KnownProxies.Clear();
});
builder.Services.AddOpenApi();

var app = builder.Build();
if (app.Environment.IsDevelopment()) app.MapOpenApi();

// Lỗi không lường trước: trả JSON kèm header CORS (mặc định ASP.NET xóa header nên trình duyệt chỉ thấy
// "không kết nối được"). Chi tiết lỗi vẫn được ghi vào log của máy chủ.
app.UseExceptionHandler(errorApp => errorApp.Run(async context =>
{
    var policyProvider = context.RequestServices.GetRequiredService<ICorsPolicyProvider>();
    var cors = context.RequestServices.GetRequiredService<ICorsService>();
    var policy = await policyProvider.GetPolicyAsync(context, null);
    if (policy is not null) cors.ApplyResult(cors.EvaluatePolicy(context, policy), context.Response);
    context.Response.StatusCode = StatusCodes.Status500InternalServerError;
    // Kèm loại lỗi và vị trí trong code (không có dữ liệu người dùng) để chẩn đoán nhanh mà không phải lục log.
    var error = context.Features.Get<Microsoft.AspNetCore.Diagnostics.IExceptionHandlerFeature>()?.Error;
    var root = error;
    while (root?.InnerException is not null) root = root.InnerException;
    var location = error?.StackTrace?.Split('\n').Select(line => line.Trim())
        .FirstOrDefault(line => line.Contains("ExecutiveDesk.Api", StringComparison.Ordinal)) ?? "";
    var detail = root is null ? "" : $"{root.GetType().Name}: {root.Message}";
    if (detail.Length > 300) detail = detail[..300];
    await context.Response.WriteAsJsonAsync(new
    {
        message = $"Máy chủ gặp lỗi khi xử lý yêu cầu này. Chi tiết: {detail} {location}".Trim()
    });
}));
app.UseForwardedHeaders();
app.UseCors();
app.UseAuthentication();
app.UseRateLimiter();
app.UseAuthorization();

var db = app.Services.GetRequiredService<DeskDb>();
await db.EnsureIndexesAsync();
await DefaultRoleMigrator.UpgradeAsync(db);
await DataMigrations.ApplyAsync(db, app.Logger);

if (app.Environment.IsDevelopment() && builder.Configuration.GetValue("Demo:Enabled", true))
{
    await DevelopmentDemoSeeder.SeedAsync(db, app.Services.GetRequiredService<PasswordHasher<DeskUser>>());
    app.Logger.LogWarning(
        "Development demo is enabled. All demo accounts use password {Password}. Never use these outside local development.",
        DevelopmentDemoSeeder.Password);
}

app.MapGet("/health", () => Results.Ok(new { status = "ok" }));
app.MapAuthEndpoints();
app.MapPlatformAdminEndpoints();
app.MapAdminEndpoints();
app.MapWorkEndpoints();
app.MapProjectEndpoints();
app.MapDocumentEndpoints();
app.MapReportEndpoints();
app.MapAssistantEndpoints();
app.MapPushEndpoints();
app.MapDepartmentEndpoints();
app.MapJobEndpoints();
app.MapTaskCommentEndpoints();
app.MapExportEndpoints();
app.MapTwoFactorEndpoints();
app.MapDecisionEndpoints();
app.MapGoogleCalendarEndpoints();
app.MapNotificationEndpoints();
app.MapHub<OrganizationHub>("/hubs/organization").RequireAuthorization("TenantUser");
app.Run();
