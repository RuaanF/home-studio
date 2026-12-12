using Microsoft.EntityFrameworkCore;
using HomeStudio.Api.Auth;
using HomeStudio.Api.Data;
using HomeStudio.Api.Today;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.HttpLogging;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.IdentityModel.Tokens;
using Npgsql;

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
builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowAll", policy =>
    {
        policy.AllowAnyOrigin()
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
app.UseCors("AllowAll");
// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.UseHttpsRedirection();
}

app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();

// Health checks run often, so keep them out of the request log.
app.MapHealthChecks("/health").WithHttpLogging(HttpLoggingFields.None);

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
