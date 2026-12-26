using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;

namespace MiLauncher;

public record UpdateInfo(Version Version, string Url, string Sha256, string Notes, bool Required);

/// <summary>
/// Actualizaciones del propio launcher. Lee un update.json tuyo:
/// { "version": "1.4.0", "url": "https://.../OBSYD-Launcher.exe", "sha256": "...", "notes": "Novedades", "required": false }
/// y, si la versión es mayor que la instalada, descarga el exe, verifica su SHA-256 y se reemplaza al reiniciar.
/// </summary>
public static class Updater
{
    public static Version Current => typeof(Updater).Assembly.GetName().Version ?? new Version(1, 0, 0);
    public static bool Configured => Branding.HasUpdateFeed;

    public static async Task<UpdateInfo?> CheckAsync()
    {
        if (!Configured) return null;
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var sep = Branding.UpdateFeedUrl.Contains('?') ? "&" : "?";
        var json = (await Http.Client.GetStringAsync($"{Branding.UpdateFeedUrl}{sep}t={DateTime.UtcNow.Ticks}", cts.Token))
            .TrimStart('\uFEFF');
        using var doc = JsonDocument.Parse(json);
        var r = doc.RootElement;
        string Get(string k) => r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

        if (!Version.TryParse(Get("version"), out var ver)) return null;
        var cur = Current;
        // se compara solo mayor.menor.parche (el 4.º número de .NET no se usa)
        var curCmp = new Version(cur.Major, cur.Minor, Math.Max(cur.Build, 0));
        var newCmp = new Version(ver.Major, ver.Minor, Math.Max(ver.Build, 0));
        if (newCmp <= curCmp) return null;

        var url = Get("url");
        var sha = Get("sha256");
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps)
            throw new InvalidOperationException("La dirección de descarga de la actualización debe ser https.");
        if (sha.Length != 64)
            throw new InvalidOperationException("La actualización no incluye una firma SHA-256 válida.");
        bool required = r.TryGetProperty("required", out var rq) && rq.ValueKind == JsonValueKind.True;
        return new UpdateInfo(ver, url, sha, Get("notes"), required);
    }

    public static async Task<string> DownloadAsync(UpdateInfo u, Action<int> progress)
    {
        var dest = Path.Combine(Path.GetTempPath(), $"obsyd-update-{u.Version}.exe");
        try
        {
            using var resp = await Http.Client.GetAsync(u.Url, HttpCompletionOption.ResponseHeadersRead);
            resp.EnsureSuccessStatusCode();
            var total = resp.Content.Headers.ContentLength ?? 0;
            await using (var src = await resp.Content.ReadAsStreamAsync())
            await using (var fs = File.Create(dest))
            {
                var buf = new byte[81920];
                long done = 0;
                int n, last = -1;
                while ((n = await src.ReadAsync(buf)) > 0)
                {
                    await fs.WriteAsync(buf.AsMemory(0, n));
                    done += n;
                    if (total > 0)
                    {
                        var pct = (int)(done * 100 / total);
                        if (pct != last) { last = pct; progress(pct); }
                    }
                }
            }

            string hash;
            await using (var rs = File.OpenRead(dest))
                hash = Convert.ToHexString(await SHA256.HashDataAsync(rs));
            if (!hash.Equals(u.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException(
                    "El archivo descargado no coincide con su firma SHA-256, así que no se instaló. Inténtalo de nuevo más tarde.");
            return dest;
        }
        catch
        {
            try { File.Delete(dest); } catch { }
            throw;
        }
    }

    /// <summary>Reemplaza el exe actual por el nuevo y lo vuelve a abrir. Cierra el launcher.</summary>
    public static void ApplyAndRestart(string newExe)
    {
        var exe = Environment.ProcessPath ?? throw new InvalidOperationException("No se encontró el ejecutable actual.");
        if (Path.GetFileName(exe).Equals("dotnet.exe", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("La actualización automática solo funciona con el .exe publicado, no con «dotnet run».");

        var bat = Path.Combine(Path.GetTempPath(), "obsyd-update.bat");
        var script =
            "@echo off\r\n" +
            "set n=0\r\n" +
            ":retry\r\n" +
            "set /a n+=1\r\n" +
            "ping -n 2 127.0.0.1 >nul\r\n" +
            $"move /Y \"{newExe}\" \"{exe}\" >nul 2>&1\r\n" +
            "if errorlevel 1 (\r\n" +
            "  if %n% lss 40 goto retry\r\n" +
            "  exit /b 1\r\n" +
            ")\r\n" +
            $"start \"\" \"{exe}\"\r\n" +
            "(goto) 2>nul & del \"%~f0\"\r\n";
        File.WriteAllText(bat, script);

        var psi = new ProcessStartInfo("cmd.exe") { UseShellExecute = false, CreateNoWindow = true };
        psi.ArgumentList.Add("/c");
        psi.ArgumentList.Add(bat);
        Process.Start(psi);
        System.Windows.Application.Current.Shutdown();
    }
}
