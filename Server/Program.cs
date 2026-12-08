using Microsoft.AspNetCore.RateLimiting;
using Mosy.Server;
using Npgsql;

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = 64 * 1024);
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddFixedWindowLimiter("auth", limiter =>
    {
        limiter.PermitLimit = 30;
        limiter.Window = TimeSpan.FromMinutes(1);
        limiter.QueueLimit = 0;
    });
});
var databaseConnection = builder.Configuration.GetConnectionString("Database");
if (!string.IsNullOrWhiteSpace(databaseConnection))
    builder.Services.AddSingleton(NpgsqlDataSource.Create(databaseConnection));
var port = builder.Configuration["PORT"];
if (!string.IsNullOrEmpty(port))
{
    if (!int.TryParse(port, out var portNumber) || portNumber is < 1 or > 65535)
        throw new InvalidOperationException("PORT must be a valid TCP port.");
    builder.WebHost.UseUrls($"http://0.0.0.0:{portNumber}");
}

var app = builder.Build();
app.UseRateLimiter();
app.Use(async (context, next) =>
{
    if (context.Request.Path.StartsWithSegments("/api"))
        context.Response.Headers.CacheControl = "no-store";
    await next(context);
});
if (string.IsNullOrWhiteSpace(databaseConnection) || !builder.Configuration.GetValue<bool>("ExperimentalAuth:Enabled"))
{
    app.Map("/api/auth/{**path}", () => Results.StatusCode(StatusCodes.Status503ServiceUnavailable));
    app.Map("/api/tasks/{**path}", () => Results.StatusCode(StatusCodes.Status503ServiceUnavailable));
}
else
{
    app.MapAuthEndpoints();
    app.MapTaskEndpoints();
}

app.MapGet("/health", () => Results.Ok(new { status = "alive" }));
app.MapGet("/app-update", (IConfiguration configuration) =>
{
    var version = configuration["AppUpdate:VersionCode"];
    var name = configuration["AppUpdate:VersionName"];
    var url = configuration["AppUpdate:ApkUrl"];
    var hash = configuration["AppUpdate:Sha256"];
    if (new[] { version, name, url, hash }.All(string.IsNullOrWhiteSpace))
        return Results.NoContent();
    if (!int.TryParse(version, out var versionCode) || versionCode < 1 || string.IsNullOrWhiteSpace(name) || name.Length > 50 ||
        !Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps ||
        hash is null || hash.Length != 64 || !hash.All(Uri.IsHexDigit))
        return Results.Problem("Update configuration is invalid.", statusCode: 503);
    return Results.Ok(new { versionCode, versionName = name, apkUrl = url, sha256 = hash });
});
app.MapGet("/ready", async (IConfiguration configuration, ILogger<Program> logger, CancellationToken cancellationToken) =>
{
    var connectionString = configuration.GetConnectionString("Database");
    if (string.IsNullOrWhiteSpace(connectionString))
    {
        logger.LogWarning("Database connection is not configured.");
        return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
    }

    try
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand("SELECT 1", connection);
        await command.ExecuteScalarAsync(cancellationToken);
        return Results.Ok(new { status = "ready" });
    }
    catch (Exception exception) when (exception is NpgsqlException or InvalidOperationException or ArgumentException or TimeoutException)
    {
        logger.LogWarning("Database readiness check failed: {ErrorType}", exception.GetType().Name);
        return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
    }
});

app.Run();
