using System.Diagnostics;
using System.Text.Json;

namespace MiLauncher;

/// <summary>
/// Enlaces del proyecto. EDITA AQUÍ tus datos y vuelve a generar el .exe:
/// si un enlace está vacío, el botón correspondiente se oculta.
/// </summary>
public static class Branding
{
    // ======================= EDITA ESTOS TRES =======================
    /// <summary>Invitación de tu servidor de Discord, ej. "https://discord.gg/abcdEFG".</summary>
    public const string DiscordUrl = "https://discord.gg/qN6kMZNKRA";
    /// <summary>Donaciones: Ko-fi, Patreon, Buy Me a Coffee, PayPal.me, etc. Ej. "https://ko-fi.com/tuusuario".</summary>
    public const string DonateUrl = "https://ko-fi.com/obsyd";
    /// <summary>
    /// (Opcional) Dirección de un archivo JSON tuyo con el patrocinador actual. Formato:
    /// { "text": "Servidores baratos en ...", "image": "https://.../banner.png", "url": "https://..." }
    /// También puede ser una lista [ {...}, {...} ] y se muestra uno al azar. Se puede alojar en cualquier hosting estático.
    /// </summary>
    public const string SponsorFeedUrl = "";
    /// <summary>
    /// (Opcional) Dirección https de tu update.json para las actualizaciones automáticas del launcher.
    /// Ej. con GitHub: "https://github.com/USUARIO/REPO/releases/latest/download/update.json".
    /// </summary>
    public const string UpdateFeedUrl = "https://github.com/WalterXSOB/OBSYD-Launcher/releases/latest/download/update.json";
    // ================================================================

    /// <summary>La versión sale de &lt;Version&gt; en MiLauncher.csproj.</summary>
    public static string Version => Updater.Current.ToString(3);
    public static bool HasUpdateFeed => IsWeb(UpdateFeedUrl);

    public static bool HasDiscord => IsWeb(DiscordUrl);
    public static bool HasDonate => IsWeb(DonateUrl);

    static bool IsWeb(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeHttps);

    /// <summary>Abre un enlace en el navegador (solo http/https).</summary>
    public static void Open(string url)
    {
        if (!IsWeb(url)) return;
        try { Process.Start(new ProcessStartInfo(new Uri(url).AbsoluteUri) { UseShellExecute = true }); } catch { }
    }
}

public class SponsorInfo
{
    public string Text { get; set; } = "";
    public string Image { get; set; } = "";
    public string Url { get; set; } = "";
}

public static class Sponsors
{
    public static async Task<SponsorInfo?> LoadAsync()
    {
        if (string.IsNullOrWhiteSpace(Branding.SponsorFeedUrl)) return null;
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var json = await Http.Client.GetStringAsync(Branding.SponsorFeedUrl, cts.Token);
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.ValueKind == JsonValueKind.Array)
        {
            var n = root.GetArrayLength();
            if (n == 0) return null;
            root = root[Random.Shared.Next(n)];
        }
        string Get(string k) => root.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
        var s = new SponsorInfo { Text = Get("text"), Image = Get("image"), Url = Get("url") };
        return s.Text == "" && s.Image == "" ? null : s;
    }
}
