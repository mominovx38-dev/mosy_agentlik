using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;

namespace Mosy_proekt_2.Services;

internal static class AppUpdateService
{
    private const string ManifestUrl = "https://mosy-agentlik-server.onrender.com/app-update";
    private const long MaximumApkBytes = 150L * 1024 * 1024;
    private static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromMinutes(5) };

    public static async Task<UpdateInfo?> CheckAsync(CancellationToken cancellationToken = default)
    {
        using var response = await Client.GetAsync(ManifestUrl, cancellationToken);
        if (response.StatusCode == HttpStatusCode.NoContent)
            return null;
        response.EnsureSuccessStatusCode();
        var info = await response.Content.ReadFromJsonAsync<UpdateInfo>(cancellationToken: cancellationToken)
            ?? throw new InvalidDataException("Yangilanish ma'lumotlari bo'sh.");
        if (info.VersionCode < 1 || string.IsNullOrWhiteSpace(info.VersionName) || info.VersionName.Length > 50 ||
            !Uri.TryCreate(info.ApkUrl, UriKind.Absolute, out var uri) || !IsAllowed(uri) ||
            info.Sha256 is null || info.Sha256.Length != 64 || !info.Sha256.All(Uri.IsHexDigit))
            throw new InvalidDataException("Yangilanish ma'lumotlari noto'g'ri.");
        if (!int.TryParse(AppInfo.Current.BuildString, out var current))
            throw new InvalidDataException("Ilovaning joriy versiyasini aniqlab bo'lmadi.");
        return info.VersionCode > current ? info : null;
    }

    public static async Task<string> DownloadAsync(UpdateInfo info, CancellationToken cancellationToken = default)
    {
        var uri = new Uri(info.ApkUrl);
        for (var redirects = 0; redirects < 5; redirects++)
        {
            if (!IsAllowed(uri)) throw new InvalidDataException("APK manzili ruxsat etilgan HTTPS manzillardan emas.");
            using var response = await Client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            if ((int)response.StatusCode is >= 300 and < 400)
            {
                var location = response.Headers.Location ?? throw new InvalidDataException("Yuklash manzili yo'q.");
                uri = location.IsAbsoluteUri ? location : new Uri(uri, location);
                continue;
            }
            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength is > MaximumApkBytes or 0)
                throw new InvalidDataException("APK hajmi ruxsat etilgan chegaradan tashqarida.");
            var path = Path.Combine(FileSystem.CacheDirectory, "mosy-update.apk");
            var temporary = path + ".download";
            try
            {
                await using (var input = await response.Content.ReadAsStreamAsync(cancellationToken))
                await using (var output = File.Create(temporary))
                using (var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
                {
                    var buffer = new byte[81920];
                    long total = 0;
                    int count;
                    while ((count = await input.ReadAsync(buffer, cancellationToken)) > 0)
                    {
                        total += count;
                        if (total > MaximumApkBytes) throw new InvalidDataException("APK juda katta.");
                        hash.AppendData(buffer, 0, count);
                        await output.WriteAsync(buffer.AsMemory(0, count), cancellationToken);
                    }
                    if (total == 0 || !CryptographicOperations.FixedTimeEquals(hash.GetHashAndReset(), Convert.FromHexString(info.Sha256)))
                        throw new InvalidDataException("APK yaxlitligi tekshiruvdan o'tmadi.");
                }
                File.Move(temporary, path, true);
                return path;
            }
            finally
            {
                if (File.Exists(temporary)) File.Delete(temporary);
            }
        }
        throw new InvalidDataException("Yuklash manzili juda ko'p marta o'zgardi.");
    }

    private static bool IsAllowed(Uri uri) => uri.Scheme == Uri.UriSchemeHttps && uri.IsDefaultPort &&
        string.IsNullOrEmpty(uri.UserInfo) && uri.Host is "mosy-agentlik-server.onrender.com" or "github.com" or "release-assets.githubusercontent.com" or "objects.githubusercontent.com";
}

internal sealed record UpdateInfo(int VersionCode, string VersionName, string ApkUrl, string Sha256);
