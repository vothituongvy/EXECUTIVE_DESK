using System.Security.Claims;
using System.Text;
using System.Threading.RateLimiting;
using ExecutiveDesk.Api;
using ExecutiveDesk.Api.Endpoints;
using ExecutiveDesk.Api.Security;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http.Features;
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
    Lifetime = TimeSpan.FromHours(builder.Configuration.GetValue("Jwt:LifetimeHours", 8))
};

// ── Dịch vụ ──
builder.Services.AddSingleton(new MongoClient(mongoConnection).GetDatabase(databaseName));
builder.Services.AddSingleton<DeskDb>();
builder.Services.AddSingleton(jwt);
builder.Services.AddSingleton<PasswordHasher<DeskUser>>();
builder.Services.AddSingleton<PasswordHasher<PlatformAdmin>>();
builder.Services.AddSingleton<AccessControl>();
builder.Services.AddSingleton<AuditWriter>();
builder.Services.AddSingleton<PushSender>();
builder.Services.AddSingleton<CloudinaryStorage>();
builder.Services.AddSingleton<Notifier>();
builder.Services.AddHttpClient("Gemini", client => client.Timeout = TimeSpan.FromSeconds(45));
builder.Services.AddHttpClient("Fcm", client => client.Timeout = TimeSpan.FromSeconds(15));
builder.Services.AddHttpClient("Cloudinary", client => client.Timeout = TimeSpan.FromSeconds(60));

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

builder.Services.AddCors(options => options.AddDefaultPolicy(policy =>
    policy.WithOrigins(builder.Configuration.GetSection("Cors:Origins").Get<string[]>()
            ?? ["http://localhost:3000", "http://localhost:8081"])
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
builder.Services.AddOpenApi();

var app = builder.Build();
if (app.Environment.IsDevelopment()) app.MapOpenApi();

app.UseCors();
app.UseAuthentication();
app.UseRateLimiter();
app.UseAuthorization();

var db = app.Services.GetRequiredService<DeskDb>();
await db.EnsureIndexesAsync();
await DefaultRoleMigrator.UpgradeAsync(db);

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
app.MapHub<OrganizationHub>("/hubs/organization").RequireAuthorization("TenantUser");
app.Run();
