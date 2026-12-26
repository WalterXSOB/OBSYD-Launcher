using System.IO.Compression;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MiLauncher;

public class SyncPlan
{
    public List<ManifestFile> Mods { get; } = new();
    public List<ManifestFile> Shaders { get; } = new();
    public int Count => Mods.Count + Shaders.Count;
    public bool Any => Count > 0;
}

/// <summary>
/// Sincronización de mods entre el anfitrión de un mundo y sus amigos.
/// El anfitrión publica un "código" (MILC1:...) con la lista exacta de mods, shaders, versión de
/// Minecraft y loader. Los amigos lo pegan una vez; al entrar al servidor el launcher compara y
/// ofrece instalar lo que falte.
/// </summary>
public static class ServerSync
{
    const string Prefix = "MILC1:";

    // ------------------------------------------------------------- código
    public static string Encode(ServerManifest m)
    {
        var json = JsonSerializer.SerializeToUtf8Bytes(m);
        using var ms = new MemoryStream();
        using (var gz = new GZipStream(ms, CompressionLevel.SmallestSize))
            gz.Write(json);
        return Prefix + Convert.ToBase64String(ms.ToArray());
    }

    public static ServerManifest Decode(string text)
    {
        text = text.Trim();
        if (text.StartsWith(Prefix))
        {
            var b64 = Regex.Replace(text[Prefix.Length..], @"\s", "");
            var bytes = Convert.FromBase64String(b64);
            using var gz = new GZipStream(new MemoryStream(bytes), CompressionMode.Decompress);
            using var o = new MemoryStream();
            gz.CopyTo(o);
            return JsonSerializer.Deserialize<ServerManifest>(o.ToArray())
                   ?? throw new InvalidDataException("Código vacío.");
        }
        return JsonSerializer.Deserialize<ServerManifest>(text)
               ?? throw new InvalidDataException("No se reconoce el formato.");
    }

    /// <summary>Acepta un código MILC1:... o un enlace http(s) que contenga el código (o el JSON).</summary>
    public static async Task<ServerManifest> LoadAsync(string codeOrUrl)
    {
        codeOrUrl = codeOrUrl.Trim();
        if (codeOrUrl.StartsWith("http://") || codeOrUrl.StartsWith("https://"))
        {
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                using var resp = await Http.Client.GetAsync(codeOrUrl, cts.Token);
                var body = await resp.Content.ReadAsStringAsync(cts.Token);
                if (!resp.IsSuccessStatusCode)
                    throw new InvalidOperationException("El anfitrión respondió: " + (string.IsNullOrWhiteSpace(body) ? resp.StatusCode.ToString() : body.Trim()));
                return Decode(body);
            }
            catch (Exception ex) when (ex is TaskCanceledException or HttpRequestException)
            {
                throw new InvalidOperationException(
                    "No se pudo conectar con el anfitrión. Comprueba que su launcher esté abierto, " +
                    "que estén en la misma red (Radmin/LAN) y que el firewall permita el puerto.", ex);
            }
        }
        return Decode(codeOrUrl);
    }

    // ----------------------------------------------------------- publicar
    public static async Task<ServerManifest> BuildAsync(InstanceConfig inst, string name, string address, string? selfBase = null)
    {
        if (inst.Loader == "vanilla")
            throw new InvalidOperationException("Este perfil no usa mods (vanilla).");
        if (string.IsNullOrEmpty(inst.LoaderVersion))
            throw new InvalidOperationException("Inicia el perfil al menos una vez para que se fije la versión del loader.");

        var dir = AppPaths.InstanceDir(inst.Name);
        var m = new ServerManifest
        {
            Name = name,
            Address = address,
            McVersion = inst.McVersion,
            Loader = inst.Loader,
            LoaderVersion = inst.LoaderVersion,
            Revision = DateTimeOffset.UtcNow.ToUnixTimeSeconds()
        };

        var installed = InstalledStore.Load(inst.Name);
        await Collect(Path.Combine(dir, "mods"), "*.jar", "mod", installed, m.Mods, m.Unresolved, selfBase, name);
        await Collect(Path.Combine(dir, "shaderpacks"), "*.zip", "shader", installed, m.Shaders, m.Unresolved, selfBase, name);
        return m;
    }

    static async Task Collect(string folder, string pattern, string kind, List<ManifestFile> installed,
        List<ManifestFile> result, List<string> unresolved, string? selfBase, string worldName)
    {
        if (!Directory.Exists(folder)) return;
        var toLookup = new Dictionary<string, string>(); // sha1 -> nombre de archivo
        foreach (var path in Directory.GetFiles(folder, pattern))
        {
            var sha = Http.Sha1(path);
            var known = installed.FirstOrDefault(x => x.Sha1 == sha && x.Kind == kind);
            if (known != null) result.Add(new ManifestFile
            {
                Name = known.Name, FileName = known.FileName, Url = known.Url,
                Sha1 = sha, Source = known.Source, Kind = kind
            });
            else toLookup[sha] = Path.GetFileName(path);
        }

        Dictionary<string, ManifestFile> found;
        try { found = await Modrinth.LookupByHashAsync(toLookup.Keys, kind); }
        catch { found = new(); } // sin internet/Modrinth caído: se sirven directamente desde el PC del anfitrión
        foreach (var (sha, file) in toLookup)
        {
            if (found.TryGetValue(sha, out var mf)) result.Add(mf);
            else if (selfBase != null)
                // No está en Modrinth: el amigo lo descarga directamente del PC del anfitrión.
                result.Add(new ManifestFile
                {
                    Name = file, FileName = file, Sha1 = sha, Source = "host", Kind = kind,
                    Url = $"{selfBase}/{Uri.EscapeDataString(worldName)}/f/{kind}/{Uri.EscapeDataString(file)}"
                });
            else unresolved.Add(file);
        }
    }

    // ------------------------------------------------------------ amigos
    public static string InstanceName(ServerEntry s) => "srv-" + InstanceService.SafeName(s.Name);

    /// <summary>Crea o actualiza el perfil del servidor con la MISMA versión y loader que el anfitrión.</summary>
    public static InstanceConfig EnsureInstance(ServerManifest m, ServerEntry s)
    {
        var name = InstanceName(s);
        var inst = InstanceService.All().FirstOrDefault(i => i.Name == name)
                   ?? InstanceService.Create(name, m.McVersion, m.Loader);
        if (inst.McVersion != m.McVersion || inst.Loader != m.Loader || inst.LoaderVersion != m.LoaderVersion)
        {
            inst.McVersion = m.McVersion;
            inst.Loader = m.Loader;
            inst.LoaderVersion = m.LoaderVersion;
            inst.VersionId = "";
            InstanceService.Save(inst);
        }
        return inst;
    }

    public static SyncPlan Plan(ServerManifest m, string instanceName, bool verify = true)
    {
        var dir = AppPaths.InstanceDir(instanceName);
        var plan = new SyncPlan();
        foreach (var f in m.Mods) if (Missing(Path.Combine(dir, "mods", f.FileName), f, verify)) plan.Mods.Add(f);
        foreach (var f in m.Shaders) if (Missing(Path.Combine(dir, "shaderpacks", f.FileName), f, verify)) plan.Shaders.Add(f);
        return plan;
    }

    static bool Missing(string path, ManifestFile f, bool verify) =>
        !File.Exists(path) || (verify && f.Sha1 != "" && Http.Sha1(path) != f.Sha1);

    public static async Task ApplyAsync(ServerManifest m, string instanceName, SyncPlan plan,
        Action<string, int, int> progress)
    {
        var dir = AppPaths.InstanceDir(instanceName);
        var all = plan.Mods.Concat(plan.Shaders).ToList();
        for (int i = 0; i < all.Count; i++)
        {
            var f = all[i];
            progress($"Descargando {f.FileName}", i, all.Count);
            var sub = f.Kind == "shader" ? "shaderpacks" : "mods";
            await Http.DownloadAsync(f.Url, Path.Combine(dir, sub, f.FileName),
                string.IsNullOrEmpty(f.Sha1) ? null : f.Sha1);
            f.Origin = "server";
            InstalledStore.Add(instanceName, f);
        }
        progress("Listo", all.Count, all.Count);

        // Quita versiones viejas que instaló una sincronización anterior y ya no están en el servidor
        // (evita tener dos versiones del mismo mod y que el juego falle).
        var keep = m.Mods.Concat(m.Shaders).Select(x => x.Kind + "|" + x.FileName).ToHashSet();
        var list = InstalledStore.Load(instanceName);
        foreach (var old in list.Where(x => x.Origin == "server" && !keep.Contains(x.Kind + "|" + x.FileName)).ToList())
        {
            var p = Path.Combine(dir, old.Kind == "shader" ? "shaderpacks" : "mods", old.FileName);
            try { if (File.Exists(p)) File.Delete(p); } catch { }
            list.Remove(old);
        }
        InstalledStore.Save(instanceName, list);
    }
}
