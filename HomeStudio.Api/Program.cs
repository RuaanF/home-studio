using Microsoft.EntityFrameworkCore;
using HomeStudio.Api.Auth;
using HomeStudio.Api.Data;
using HomeStudio.Api.Today;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.HttpLogging;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.IdentityModel.Tokens;
using Npgsql;
using System.Security.Claims;
using System.Threading.RateLimiting;

var builder = WebApplication.CreateBuilder(args);

// Hosts like Railway tell the app which port to listen on through PORT.
var port = Environment.GetEnvironmentVariable("PORT");
if (!string.IsNullOrEmpty(port))
{
    builder.WebHost.UseUrls($"http://0.0.0.0:{port}");
}

// Logs: one readable line per entry locally, one JSON line per entry when
// hosted, so Railway's log view can filter on level and fields.
builder.Logging.ClearProviders();
if (builder.Environment.IsDevelopment())
{
    builder.Logging.AddSimpleConsole(o =>
    {
        o.SingleLine = true;
        o.TimestampFormat = "HH:mm:ss ";
    });
}
else
{
    builder.Logging.AddJsonConsole(o =>
    {
        o.UseUtcTimestamp = true;
        o.TimestampFormat = "yyyy-MM-ddTHH:mm:ss.fffZ";
    });
}

// One log line per request: method, path, status and how long it took.
builder.Services.AddHttpLogging(o =>
{
    o.LoggingFields = HttpLoggingFields.RequestMethod
        | HttpLoggingFields.RequestPath
        | HttpLoggingFields.ResponseStatusCode
        | HttpLoggingFields.Duration;
    o.CombineLogs = true;
});

// Unhandled errors are logged with their stack trace and returned as a
// problem+json body that carries the trace id, so a failed call can be
// matched to its log line.
builder.Services.AddProblemDetails();

// Add services to the container.
// Learn more about configuring OpenAPI at https://aka.ms/aspnet/openapi
builder.Services.AddOpenApi();
builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseNpgsql(GetConnectionString(builder.Configuration)));
// Browsers only let pages from these origins (scheme + host + port) call the API.
// The list lives in config: Cors:AllowedOrigins in appsettings*.json, or
// Cors__AllowedOrigins__0, __1 ... as Railway variables.
var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
builder.Services.AddCors(options =>
{
    options.AddPolicy("Frontend", policy =>
    {
        policy.WithOrigins(allowedOrigins)
              .AllowAnyMethod()
              .AllowAnyHeader();
    });
});
builder.Services.AddControllers();
builder.Services.AddHealthChecks();

// Railway terminates HTTPS at its proxy, so trust the forwarded scheme.
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.KnownNetworks.Clear();
    options.KnownProxies.Clear();
});

var firebaseProjectId = builder.Configuration["Firebase:ProjectId"];
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
.AddJwtBearer(options =>
{
    options.Authority = $"https://securetoken.google.com/{firebaseProjectId}";
    options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer = true,
        ValidIssuer = $"https://securetoken.google.com/{firebaseProjectId}",
        ValidateAudience = true,
        ValidAudience = firebaseProjectId,
        ValidateLifetime = true
    };
});

builder.Services.AddAuthorization(options =>
{
    options.AddPolicy(AllowedUser.Policy, policy => policy
        .RequireAuthenticatedUser()
        .RequireAssertion(ctx => AllowedUser.IsAllowed(ctx.User, builder.Configuration)));
});

// Rate limiting: each caller gets a fixed number of requests per minute.
// Signed-in users are counted by their user id; everyone else by IP address,
// with a lower limit. Over the limit, the API answers 429 Too Many Requests.
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(ctx =>
    {
        var userId = ctx.User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (userId != null)
        {
            return RateLimitPartition.GetFixedWindowLimiter($"user:{userId}", _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 120,
                Window = TimeSpan.FromMinutes(1),
            });
        }

        var ip = ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        return RateLimitPartition.GetFixedWindowLimiter($"ip:{ip}", _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 30,
            Window = TimeSpan.FromMinutes(1),
        });
    });
    options.OnRejected = (context, _) =>
    {
        if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
        {
            context.HttpContext.Response.Headers.RetryAfter = ((int)retryAfter.TotalSeconds).ToString();
        }
        var logger = context.HttpContext.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("RateLimiting");
        logger.LogWarning("Rate limit hit on {Path}", context.HttpContext.Request.Path);
        return ValueTask.CompletedTask;
    };
});

// Today page: weather and fixtures from free public sources, cached in memory.
builder.Services.AddMemoryCache();
builder.Services.Configure<TodayOptions>(builder.Configuration.GetSection("Today"));
builder.Services.AddHttpClient<WeatherService>(c => c.Timeout = TimeSpan.FromSeconds(10));
builder.Services.AddHttpClient<FixturesService>(c => c.Timeout = TimeSpan.FromSeconds(10));

var app = builder.Build();

// Bring the database schema up to date on startup, so a fresh database works.
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    try
    {
        var pending = db.Database.GetPendingMigrations().ToList();
        db.Database.Migrate();
        app.Logger.LogInformation("Database ready, {Count} migration(s) applied", pending.Count);
    }
    catch (Exception ex)
    {
        app.Logger.LogCritical(ex, "Database migration failed at startup");
        throw;
    }
}

app.UseExceptionHandler();
app.UseHttpLogging();
app.UseForwardedHeaders();
app.UseCors("Frontend");
// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.UseHttpsRedirection();
}

app.UseAuthentication();
// After authentication, so the limiter knows who the caller is.
app.UseRateLimiter();
app.UseAuthorization();
app.MapControllers();

// Health checks run often, so keep them out of the request log and the rate limit.
app.MapHealthChecks("/health")
    .WithHttpLogging(HttpLoggingFields.None)
    .DisableRateLimiting();

app.Logger.LogInformation("HomeStudio API starting in {Environment}", app.Environment.EnvironmentName);
app.Run();

// Uses ConnectionStrings:DefaultConnection if set; otherwise turns a
// postgres:// DATABASE_URL (the form Railway provides) into an Npgsql string.
static string? GetConnectionString(IConfiguration config)
{
    var connectionString = config.GetConnectionString("DefaultConnection");
    if (!string.IsNullOrEmpty(connectionString))
    {
        return connectionString;
    }

    var databaseUrl = config["DATABASE_URL"];
    if (string.IsNullOrEmpty(databaseUrl))
    {
        return null;
    }

    var uri = new Uri(databaseUrl);
    var userInfo = uri.UserInfo.Split(':', 2);
    var csb = new NpgsqlConnectionStringBuilder
    {
        Host = uri.Host,
        Port = uri.Port > 0 ? uri.Port : 5432,
        Database = uri.AbsolutePath.TrimStart('/'),
        Username = Uri.UnescapeDataString(userInfo[0]),
        Password = userInfo.Length > 1 ? Uri.UnescapeDataString(userInfo[1]) : null
    };
    return csb.ConnectionString;
}
