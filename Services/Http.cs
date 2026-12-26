using System.Security.Cryptography;
using System.Text.Json;

namespace MiLauncher;

public static class Http
{
    public static readonly HttpClient Client = Create();

    static HttpClient Create()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        // Modrinth pide un User-Agent descriptivo.
        c.DefaultRequestHeaders.UserAgent.ParseAdd("MiLauncher/1.0 (launcher-personal)");
        return c;
    }

    public static async Task<JsonDocument> GetJsonAsync(string url, CancellationToken ct = default)
    {
        using var r = await Client.GetAsync(url, ct);
        r.EnsureSuccessStatusCode();
        return JsonDocument.Parse(await r.Content.ReadAsStringAsync(ct));
    }

    public static string Sha1(string path)
    {
        using var s = File.OpenRead(path);
        return Convert.ToHexString(SHA1.HashData(s)).ToLowerInvariant();
    }

    public static async Task DownloadAsync(string url, string dest, string? sha1, CancellationToken ct = default)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
        var tmp = dest + ".part";
        using (var r = await Client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct))
        {
            r.EnsureSuccessStatusCode();
            await using var fs = File.Create(tmp);
            await r.Content.CopyToAsync(fs, ct);
        }
        if (!string.IsNullOrEmpty(sha1) && Sha1(tmp) != sha1.ToLowerInvariant())
        {
            File.Delete(tmp);
            throw new InvalidOperationException(
                $"El archivo descargado no coincide con su firma SHA-1: {Path.GetFileName(dest)}");
        }
        File.Move(tmp, dest, true);
    }
}
