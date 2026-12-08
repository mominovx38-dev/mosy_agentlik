using Npgsql;

namespace Mosy.Server;

internal static class TaskEndpoints
{
    private static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase)
        { "*", ".xlsx", ".jpg", ".jpeg", ".png", ".rar", ".pdf", ".docx", ".mp4" };

    public static void MapTaskEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/api/tasks");
        group.MapGet("/", ListAsync);
        group.MapGet("/employees", EmployeesAsync);
        group.MapPost("/", CreateAsync);
        group.MapPut("/{id:guid}", UpdateAsync);
        group.MapDelete("/{id:guid}", DeleteAsync);
    }

    private static async Task<IResult> EmployeesAsync(HttpContext context, NpgsqlDataSource database, CancellationToken ct)
    {
        var actor = await AuthEndpoints.AuthenticateAsync(context, database, ct);
        if (actor is null) return Results.Unauthorized();
        if (actor.Role != "Admin") return Results.Forbid();
        await using var command = database.CreateCommand("SELECT id, name FROM mosy_accounts WHERE role = 'Xodim' AND deleted_at IS NULL ORDER BY name, id");
        var employees = new List<AssigneeResponse>();
        await using var reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
            employees.Add(new AssigneeResponse(reader.GetGuid(0), reader.GetString(1)));
        return Results.Ok(employees);
    }

    private static async Task<IResult> ListAsync(HttpContext context, NpgsqlDataSource database, CancellationToken ct)
    {
        var actor = await AuthEndpoints.AuthenticateAsync(context, database, ct);
        if (actor is null) return Results.Unauthorized();

        await using var command = database.CreateCommand("""
            SELECT t.id, t.title, t.description, t.due_at, t.required_extension,
                   a.id, a.name, t.version
            FROM mosy_tasks t
            JOIN mosy_task_assignments x ON x.task_id = t.id
            JOIN mosy_accounts a ON a.id = x.employee_id
            WHERE (@is_admin OR x.employee_id = @actor) AND a.deleted_at IS NULL
            ORDER BY t.due_at, t.id, a.name, a.id
            """);
        command.Parameters.AddWithValue("is_admin", actor.Role == "Admin");
        command.Parameters.AddWithValue("actor", actor.Id);
        var tasks = new Dictionary<Guid, TaskResponse>();
        await using var reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            var id = reader.GetGuid(0);
            if (!tasks.TryGetValue(id, out var task))
            {
                task = new TaskResponse(id, reader.GetString(1), reader.GetString(2), reader.GetDateTime(3), reader.GetString(4), reader.GetInt64(7), []);
                tasks.Add(id, task);
            }
            task.Assignees.Add(new AssigneeResponse(reader.GetGuid(5), reader.GetString(6)));
        }
        return Results.Ok(tasks.Values);
    }

    private static async Task<IResult> CreateAsync(HttpContext context, TaskWriteRequest request, NpgsqlDataSource database, CancellationToken ct)
    {
        var actor = await AuthEndpoints.AuthenticateAsync(context, database, ct);
        if (actor is null) return Results.Unauthorized();
        if (actor.Role != "Admin") return Results.Forbid();
        if (!Valid(request) || request.Version != 0 || request.DueAt <= DateTimeOffset.UtcNow)
            return Results.BadRequest(new { error = "Invalid task details." });

        await using var connection = await database.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        if (!await EmployeesExistAsync(connection, transaction, request.AssigneeIds, ct))
            return Results.BadRequest(new { error = "An employee does not exist or is inactive." });

        await using var command = new NpgsqlCommand("""
            INSERT INTO mosy_tasks (id, title, description, due_at, required_extension, created_by)
            VALUES (@id, @title, @description, @due, @extension, @creator)
            ON CONFLICT (id) DO NOTHING
            """, connection, transaction);
        var id = request.Id;
        AddTaskParameters(command, request);
        command.Parameters.AddWithValue("creator", actor.Id);
        if (await command.ExecuteNonQueryAsync(ct) == 0)
            return Results.Conflict(new { error = "Task ID already exists. Refresh before retrying." });
        await InsertAssignmentsAsync(connection, transaction, id, request.AssigneeIds, ct);
        await transaction.CommitAsync(ct);
        return Results.Created("/api/tasks/", new { id, version = 1 });
    }

    private static async Task<IResult> UpdateAsync(Guid id, HttpContext context, TaskWriteRequest request, NpgsqlDataSource database, CancellationToken ct)
    {
        var actor = await AuthEndpoints.AuthenticateAsync(context, database, ct);
        if (actor is null) return Results.Unauthorized();
        if (actor.Role != "Admin") return Results.Forbid();
        if (id != request.Id || !Valid(request) || request.Version < 1)
            return Results.BadRequest(new { error = "Invalid task details." });

        await using var connection = await database.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        if (!await EmployeesExistAsync(connection, transaction, request.AssigneeIds, ct))
            return Results.BadRequest(new { error = "An employee does not exist or is inactive." });
        await using var command = new NpgsqlCommand("""
            UPDATE mosy_tasks SET title = @title, description = @description,
                due_at = @due, required_extension = @extension, version = version + 1
            WHERE id = @id AND version = @version
            """, connection, transaction);
        AddTaskParameters(command, request);
        command.Parameters.AddWithValue("version", request.Version);
        if (await command.ExecuteNonQueryAsync(ct) == 0)
            return Results.Conflict(new { error = "Task changed or no longer exists. Refresh and retry." });
        await using var delete = new NpgsqlCommand("DELETE FROM mosy_task_assignments WHERE task_id = @id AND NOT (employee_id = ANY(@employees))", connection, transaction);
        delete.Parameters.AddWithValue("id", id);
        delete.Parameters.AddWithValue("employees", request.AssigneeIds);
        await delete.ExecuteNonQueryAsync(ct);
        await InsertAssignmentsAsync(connection, transaction, id, request.AssigneeIds, ct);
        await transaction.CommitAsync(ct);
        return Results.NoContent();
    }

    private static async Task<IResult> DeleteAsync(Guid id, long version, HttpContext context, NpgsqlDataSource database, CancellationToken ct)
    {
        var actor = await AuthEndpoints.AuthenticateAsync(context, database, ct);
        if (actor is null) return Results.Unauthorized();
        if (actor.Role != "Admin") return Results.Forbid();
        if (version < 1) return Results.BadRequest(new { error = "Invalid task version." });
        await using var command = database.CreateCommand("DELETE FROM mosy_tasks WHERE id = @id AND version = @version");
        command.Parameters.AddWithValue("id", id);
        command.Parameters.AddWithValue("version", version);
        return await command.ExecuteNonQueryAsync(ct) == 0
            ? Results.Conflict(new { error = "Task changed or no longer exists. Refresh and retry." }) : Results.NoContent();
    }

    private static bool Valid(TaskWriteRequest request) =>
        request.Id != Guid.Empty && !string.IsNullOrWhiteSpace(request.Title) && request.Title.Trim().Length <= 200 &&
        request.Description is { Length: <= 5000 } && request.DueAt != default && request.DueAt.Offset == TimeSpan.Zero &&
        request.RequiredExtension is not null && Extensions.Contains(request.RequiredExtension) &&
        request.AssigneeIds is { Length: > 0 and <= 500 } && request.AssigneeIds.All(id => id != Guid.Empty) &&
        request.AssigneeIds.Distinct().Count() == request.AssigneeIds.Length;

    private static void AddTaskParameters(NpgsqlCommand command, TaskWriteRequest request)
    {
        command.Parameters.AddWithValue("id", request.Id);
        command.Parameters.AddWithValue("title", request.Title.Trim());
        command.Parameters.AddWithValue("description", request.Description.Trim());
        command.Parameters.AddWithValue("due", request.DueAt.UtcDateTime);
        command.Parameters.AddWithValue("extension", request.RequiredExtension.ToLowerInvariant());
    }

    private static async Task<bool> EmployeesExistAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, Guid[] ids, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand("SELECT count(*) FROM mosy_accounts WHERE id = ANY(@ids) AND role = 'Xodim' AND deleted_at IS NULL", connection, transaction);
        command.Parameters.AddWithValue("ids", ids);
        return (long)(await command.ExecuteScalarAsync(ct))! == ids.Length;
    }

    private static async Task InsertAssignmentsAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, Guid id, Guid[] employees, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand("INSERT INTO mosy_task_assignments (task_id, employee_id) SELECT @id, employee FROM unnest(@employees) AS employee ON CONFLICT DO NOTHING", connection, transaction);
        command.Parameters.AddWithValue("id", id);
        command.Parameters.AddWithValue("employees", employees);
        await command.ExecuteNonQueryAsync(ct);
    }
}

internal sealed record TaskWriteRequest(Guid Id, string Title, string Description, DateTimeOffset DueAt, string RequiredExtension, Guid[] AssigneeIds, long Version);
internal sealed record AssigneeResponse(Guid Id, string Name);
internal sealed record TaskResponse(Guid Id, string Title, string Description, DateTime DueAt, string RequiredExtension, long Version, List<AssigneeResponse> Assignees);
