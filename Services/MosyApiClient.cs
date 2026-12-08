using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Mosy_proekt_2.Services;

internal sealed class MosyApiClient
{
    private static readonly Uri BaseAddress = new("https://mosy-agentlik-server.onrender.com/");
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly HttpClient Http = new() { BaseAddress = BaseAddress, Timeout = TimeSpan.FromSeconds(45) };
    private const string TokenKey = "mosy-cloud-session-v1";

    public async Task<ApiAccount> BootstrapAdminAsync(string name, string phone, string password, string secret, CancellationToken ct = default)
    {
        using var response = await Http.PostAsJsonAsync("api/auth/bootstrap", new { name, phone, password, secret }, JsonOptions, ct);
        await EnsureSuccessAsync(response, ct);
        return await LoginAsync(phone, password, ct);
    }

    public async Task<ApiAccount> RegisterEmployeeAsync(string name, string phone, string password, string inviteCode, string mfy, string email, string telegram, CancellationToken ct = default)
    {
        using var response = await Http.PostAsJsonAsync("api/auth/register", new { name, phone, password, inviteCode, mfy, email, telegramUsername = telegram }, JsonOptions, ct);
        await EnsureSuccessAsync(response, ct);
        return await LoginAsync(phone, password, ct);
    }

    public async Task<ApiAccount> LoginAsync(string phone, string password, CancellationToken ct = default)
    {
        using var response = await Http.PostAsJsonAsync("api/auth/login", new { phone, password }, JsonOptions, ct);
        await EnsureSuccessAsync(response, ct);
        var result = await response.Content.ReadFromJsonAsync<LoginResponse>(JsonOptions, ct)
            ?? throw new InvalidDataException("Serverdan kirish javobi kelmadi.");
        if (string.IsNullOrWhiteSpace(result.Token) || result.Account.Id == Guid.Empty)
            throw new InvalidDataException("Serverning kirish javobi noto'g'ri.");
        await SecureStorage.Default.SetAsync(TokenKey, result.Token);
        return result.Account;
    }

    public async Task<bool> HasSessionAsync() => !string.IsNullOrWhiteSpace(await SecureStorage.Default.GetAsync(TokenKey));

    public async Task<ApiAccount> GetCurrentAccountAsync(CancellationToken ct = default)
    {
        using var request = await AuthorizedRequestAsync(HttpMethod.Get, "api/auth/me", ct);
        using var response = await Http.SendAsync(request, ct);
        await EnsureSuccessAsync(response, ct);
        return await response.Content.ReadFromJsonAsync<ApiAccount>(JsonOptions, ct)
            ?? throw new InvalidDataException("Server foydalanuvchi javobini bermadi.");
    }

    public async Task<string> CreateInviteAsync(CancellationToken ct = default)
    {
        using var request = await AuthorizedRequestAsync(HttpMethod.Post, "api/auth/invites", ct);
        using var response = await Http.SendAsync(request, ct);
        await EnsureSuccessAsync(response, ct);
        var invite = await response.Content.ReadFromJsonAsync<InviteResponse>(JsonOptions, ct)
            ?? throw new InvalidDataException("Server taklif kodi bermadi.");
        if (string.IsNullOrWhiteSpace(invite.Code)) throw new InvalidDataException("Server taklif kodi bo'sh.");
        return invite.Code;
    }

    public async Task<IReadOnlyList<ApiEmployee>> GetEmployeesAsync(CancellationToken ct = default)
    {
        using var request = await AuthorizedRequestAsync(HttpMethod.Get, "api/tasks/employees", ct);
        using var response = await Http.SendAsync(request, ct);
        await EnsureSuccessAsync(response, ct);
        return await response.Content.ReadFromJsonAsync<List<ApiEmployee>>(JsonOptions, ct) ?? [];
    }

    public async Task<IReadOnlyList<ApiTask>> GetTasksAsync(CancellationToken ct = default)
    {
        using var request = await AuthorizedRequestAsync(HttpMethod.Get, "api/tasks/", ct);
        using var response = await Http.SendAsync(request, ct);
        await EnsureSuccessAsync(response, ct);
        return await response.Content.ReadFromJsonAsync<List<ApiTask>>(JsonOptions, ct) ?? [];
    }

    public async Task CreateTaskAsync(ApiTaskWrite task, CancellationToken ct = default)
    {
        using var request = await AuthorizedRequestAsync(HttpMethod.Post, "api/tasks/", ct);
        request.Content = JsonContent.Create(task, options: JsonOptions);
        using var response = await Http.SendAsync(request, ct);
        await EnsureSuccessAsync(response, ct);
    }

    public void ClearSession() => SecureStorage.Default.Remove(TokenKey);

    public async Task LogoutAsync(CancellationToken ct = default)
    {
        try
        {
            using var request = await AuthorizedRequestAsync(HttpMethod.Post, "api/auth/logout", ct);
            using var response = await Http.SendAsync(request, ct);
            if (response.StatusCode is not (HttpStatusCode.NoContent or HttpStatusCode.Unauthorized))
                await EnsureSuccessAsync(response, ct);
        }
        finally
        {
            SecureStorage.Default.Remove(TokenKey);
        }
    }

    private static async Task<HttpRequestMessage> AuthorizedRequestAsync(HttpMethod method, string path, CancellationToken ct)
    {
        var request = new HttpRequestMessage(method, path);
        var token = await SecureStorage.Default.GetAsync(TokenKey);
        ct.ThrowIfCancellationRequested();
        if (!string.IsNullOrWhiteSpace(token)) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return request;
    }

    private static async Task EnsureSuccessAsync(HttpResponseMessage response, CancellationToken ct)
    {
        if (response.IsSuccessStatusCode) return;
        var body = await response.Content.ReadAsStringAsync(ct);
        var message = response.StatusCode switch
        {
            HttpStatusCode.ServiceUnavailable => "Server tayyor emas: Render sozlamalari yoki baza jadvallarini tekshiring.",
            HttpStatusCode.Unauthorized => "Telefon/parol noto'g'ri yoki sessiya tugagan.",
            HttpStatusCode.Forbidden => "Bu amal uchun ruxsatingiz yo'q.",
            HttpStatusCode.Conflict => "Ma'lumot boshqa qurilmada o'zgargan yoki telefon band.",
            HttpStatusCode.BadRequest => "Kiritilgan ma'lumotlar yoki taklif kodi noto'g'ri.",
            HttpStatusCode.NotFound => "Server API versiyasi mos emas. Render deploy yakunlanganini kuting.",
            HttpStatusCode.TooManyRequests => "Juda ko'p urinish bo'ldi. Birozdan so'ng qayta urinib ko'ring.",
            _ => $"Server so'rovni qabul qilmadi ({(int)response.StatusCode})."
        };
        throw new HttpRequestException(string.IsNullOrWhiteSpace(body) ? message : $"{message} {body}", null, response.StatusCode);
    }

    private sealed record LoginResponse(string Token, int ExpiresInDays, ApiAccount Account);
    private sealed record InviteResponse(string Code, int ExpiresInHours);
}

internal sealed record ApiAccount(Guid Id, string Name, string Phone, string Role, string Mfy = "", string Email = "", string TelegramUsername = "");
internal sealed record ApiEmployee(Guid Id, string Name);
internal sealed record ApiTask(Guid Id, string Title, string Description, DateTime DueAt, string RequiredExtension, long Version, List<ApiEmployee> Assignees);
internal sealed record ApiTaskWrite(Guid Id, string Title, string Description, DateTimeOffset DueAt, string RequiredExtension, Guid[] AssigneeIds, long Version);
