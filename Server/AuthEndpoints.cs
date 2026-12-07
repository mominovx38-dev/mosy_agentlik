using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Npgsql;

namespace Mosy.Server;

internal static class AuthEndpoints
{
    private static readonly PasswordHasher<Account> Passwords = new();

    public static void MapAuthEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/api/auth");
        group.MapPost("/bootstrap", BootstrapAsync).RequireRateLimiting("auth");
        group.MapPost("/invites", CreateInviteAsync).RequireRateLimiting("auth");
        group.MapPost("/register", RegisterAsync).RequireRateLimiting("auth");
        group.MapPost("/login", LoginAsync).RequireRateLimiting("auth");
        group.MapGet("/me", MeAsync);
        group.MapPost("/logout", LogoutAsync);
    }

    private static async Task<IResult> BootstrapAsync(BootstrapRequest request, IConfiguration configuration, NpgsqlDataSource database, CancellationToken ct)
    {
        var secret = configuration["Bootstrap:Secret"];
        if (string.IsNullOrEmpty(secret) || secret.Length < 32 || !EqualSecret(secret, request.Secret))
            return Results.Unauthorized();
        if (!ValidAccount(request.Name, request.Phone, request.Password))
            return Results.BadRequest(new { error = "Invalid account details." });

        await using var connection = await database.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        await using (var guard = new NpgsqlCommand("SELECT pg_advisory_xact_lock(726593417)", connection, transaction))
            await guard.ExecuteNonQueryAsync(ct);
        await using (var exists = new NpgsqlCommand("SELECT EXISTS (SELECT 1 FROM mosy_accounts WHERE role = 'Admin')", connection, transaction))
            if ((bool)(await exists.ExecuteScalarAsync(ct))!)
                return Results.Conflict(new { error = "Administrator already exists." });

        var account = new Account(Guid.NewGuid(), request.Name.Trim(), request.Phone, "Admin");
        await InsertAccountAsync(connection, transaction, account, request.Password, "", "", "", ct);
        await transaction.CommitAsync(ct);
        return Results.Created("/api/auth/me", new { account.Id, account.Name, account.Phone, account.Role });
    }

    private static async Task<IResult> CreateInviteAsync(HttpContext context, NpgsqlDataSource database, CancellationToken ct)
    {
        var actor = await AuthenticateAsync(context, database, ct);
        if (actor is null) return Results.Unauthorized();
        if (actor.Role != "Admin") return Results.Forbid();

        var code = NewToken();
        await using var command = database.CreateCommand("INSERT INTO mosy_invites (code_hash, expires_at, created_by) VALUES (@hash, @expires, @creator)");
        command.Parameters.AddWithValue("hash", TokenHash(code));
        command.Parameters.AddWithValue("expires", DateTime.UtcNow.AddHours(24));
        command.Parameters.AddWithValue("creator", actor.Id);
        await command.ExecuteNonQueryAsync(ct);
        return Results.Ok(new { code, expiresInHours = 24 });
    }

    private static async Task<IResult> RegisterAsync(RegisterRequest request, NpgsqlDataSource database, CancellationToken ct)
    {
        if (!ValidAccount(request.Name, request.Phone, request.Password) || string.IsNullOrWhiteSpace(request.Mfy) || request.Mfy.Length > 200 ||
            request.Email is null || request.Email.Length > 254 || request.TelegramUsername is null || request.TelegramUsername.Length > 100 ||
            string.IsNullOrEmpty(request.InviteCode) || request.InviteCode.Length > 200)
            return Results.BadRequest(new { error = "Invalid account details." });

        await using var connection = await database.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        await using var invite = new NpgsqlCommand("SELECT code_hash FROM mosy_invites WHERE code_hash = @hash AND expires_at > now() AND consumed_at IS NULL FOR UPDATE", connection, transaction);
        invite.Parameters.AddWithValue("hash", TokenHash(request.InviteCode));
        if (await invite.ExecuteScalarAsync(ct) is null)
            return Results.BadRequest(new { error = "Invite is invalid or expired." });

        var account = new Account(Guid.NewGuid(), request.Name.Trim(), request.Phone, "Xodim");
        try
        {
            await InsertAccountAsync(connection, transaction, account, request.Password, request.Mfy.Trim(), request.Email.Trim(), request.TelegramUsername.Trim(), ct);
            await using var consume = new NpgsqlCommand("UPDATE mosy_invites SET consumed_at = now() WHERE code_hash = @hash", connection, transaction);
            consume.Parameters.AddWithValue("hash", TokenHash(request.InviteCode));
            await consume.ExecuteNonQueryAsync(ct);
            await transaction.CommitAsync(ct);
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            return Results.Conflict(new { error = "Phone number already registered." });
        }
        return Results.StatusCode(StatusCodes.Status201Created);
    }

    private static async Task<IResult> LoginAsync(LoginRequest request, NpgsqlDataSource database, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Phone) || request.Phone.Length > 15 || request.Password is null || request.Password.Length > 256)
            return Results.Unauthorized();
        await using var connection = await database.OpenConnectionAsync(ct);
        await using var command = new NpgsqlCommand("SELECT id, name, phone, role, password_hash, deleted_at IS NOT NULL FROM mosy_accounts WHERE phone = @phone", connection);
        command.Parameters.AddWithValue("phone", request.Phone);
        Account? account = null;
        string? passwordHash = null;
        bool deleted = false;
        await using (var reader = await command.ExecuteReaderAsync(ct))
        {
            if (await reader.ReadAsync(ct))
            {
                account = new Account(reader.GetGuid(0), reader.GetString(1), reader.GetString(2), reader.GetString(3));
                passwordHash = reader.GetString(4);
                deleted = reader.GetBoolean(5);
            }
        }
        if (account is null || passwordHash is null || Passwords.VerifyHashedPassword(account, passwordHash, request.Password) == PasswordVerificationResult.Failed)
            return Results.Unauthorized();
        if (deleted)
            return Results.Json(new { error = "account_deleted" }, statusCode: StatusCodes.Status403Forbidden);
        var token = NewToken();
        await using var session = new NpgsqlCommand("INSERT INTO mosy_sessions (token_hash, account_id, expires_at) VALUES (@hash, @account, @expires)", connection);
        session.Parameters.AddWithValue("hash", TokenHash(token));
        session.Parameters.AddWithValue("account", account.Id);
        session.Parameters.AddWithValue("expires", DateTime.UtcNow.AddDays(30));
        await session.ExecuteNonQueryAsync(ct);
        return Results.Ok(new { token, expiresInDays = 30, account });
    }

    private static async Task<IResult> MeAsync(HttpContext context, NpgsqlDataSource database, CancellationToken ct)
    {
        var account = await AuthenticateAsync(context, database, ct);
        return account is null ? Results.Unauthorized() : Results.Ok(account);
    }

    private static async Task<IResult> LogoutAsync(HttpContext context, NpgsqlDataSource database, CancellationToken ct)
    {
        var token = BearerToken(context);
        if (token is null) return Results.Unauthorized();
        await using var command = database.CreateCommand("DELETE FROM mosy_sessions WHERE token_hash = @hash");
        command.Parameters.AddWithValue("hash", TokenHash(token));
        await command.ExecuteNonQueryAsync(ct);
        return Results.NoContent();
    }

    internal static async Task<Account?> AuthenticateAsync(HttpContext context, NpgsqlDataSource database, CancellationToken ct)
    {
        var token = BearerToken(context);
        if (token is null) return null;
        await using var command = database.CreateCommand("SELECT a.id, a.name, a.phone, a.role FROM mosy_sessions s JOIN mosy_accounts a ON a.id = s.account_id WHERE s.token_hash = @hash AND s.expires_at > now() AND a.deleted_at IS NULL");
        command.Parameters.AddWithValue("hash", TokenHash(token));
        await using var reader = await command.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? new Account(reader.GetGuid(0), reader.GetString(1), reader.GetString(2), reader.GetString(3)) : null;
    }

    private static async Task InsertAccountAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, Account account, string password, string mfy, string email, string telegram, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand("INSERT INTO mosy_accounts (id, name, phone, role, password_hash, mfy, email, telegram_username) VALUES (@id, @name, @phone, @role, @password, @mfy, @email, @telegram)", connection, transaction);
        command.Parameters.AddWithValue("id", account.Id);
        command.Parameters.AddWithValue("name", account.Name);
        command.Parameters.AddWithValue("phone", account.Phone);
        command.Parameters.AddWithValue("role", account.Role);
        command.Parameters.AddWithValue("password", Passwords.HashPassword(account, password));
        command.Parameters.AddWithValue("mfy", mfy);
        command.Parameters.AddWithValue("email", email);
        command.Parameters.AddWithValue("telegram", telegram);
        await command.ExecuteNonQueryAsync(ct);
    }

    private static bool ValidAccount(string? name, string? phone, string? password) =>
        !string.IsNullOrWhiteSpace(name) && name.Trim().Length <= 200 && phone is { Length: >= 8 and <= 15 } && phone.All(c => c is >= '0' and <= '9') && password is { Length: >= 8 and <= 256 };
    private static bool EqualSecret(string expected, string? actual) => actual is not null && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(expected), Encoding.UTF8.GetBytes(actual));
    private static string NewToken() => Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    private static byte[] TokenHash(string token) => SHA256.HashData(Encoding.UTF8.GetBytes(token));
    private static string? BearerToken(HttpContext context)
    {
        var header = context.Request.Headers.Authorization.ToString();
        return header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) && header.Length == 71 ? header[7..] : null;
    }
}

internal sealed record Account(Guid Id, string Name, string Phone, string Role);
internal sealed record BootstrapRequest(string Name, string Phone, string Password, string Secret);
internal sealed record RegisterRequest(string Name, string Phone, string Password, string InviteCode, string Mfy, string Email, string TelegramUsername);
internal sealed record LoginRequest(string Phone, string Password);
