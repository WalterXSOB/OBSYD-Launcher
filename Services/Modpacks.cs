using System.IO.Compression;
using System.Text.Json;

namespace MiLauncher;

/// <summary>Instala modpacks de Modrinth (.mrpack) como un perfil nuevo.</summary>
public static class Modpacks
{
    public static async Task<InstanceConfig> InstallModrinthAsync(string projectId, string title, Action<string, int, int> report)
    {
        report("Buscando la última versión del modpack...", 0, 0);
        using var vdoc = await Http.GetJsonAsync($"https://api.modrinth.com/v2/project/{Uri.EscapeDataString(projectId)}/version");
        var arr = vdoc.RootElement;
        if (arr.GetArrayLength() == 0) throw new InvalidOperationException("El modpack no tiene versiones publicadas.");

        var pick = arr[0];
        foreach (var v in arr.EnumerateArray())
            if (v.GetProperty("version_type").GetString() == "release") { pick = v; break; }

        string? packUrl = null;
        foreach (var f in pick.GetProperty("files").EnumerateArray())
            if ((f.GetProperty("filename").GetString() ?? "").EndsWith(".mrpack", StringComparison.OrdinalIgnoreCase))
            { packUrl = f.GetProperty("url").GetString(); break; }
        if (packUrl == null) throw new InvalidOperationException("Este modpack no tiene un archivo .mrpack compatible.");

        var tmp = Path.Combine(Path.GetTempPath(), "obsyd-" + Guid.NewGuid().ToString("N") + ".mrpack");
        try
        {
            report("Descargando el modpack...", 0, 0);
            await Http.DownloadAsync(packUrl, tmp, null);
            using var zip = ZipFile.OpenRead(tmp);
            var indexEntry = zip.GetEntry("modrinth.index.json")
                             ?? throw new InvalidOperationException("El modpack no tiene modrinth.index.json.");
            string json;
            using (var sr = new StreamReader(indexEntry.Open())) json = await sr.ReadToEndAsync();
            using var idx = JsonDocument.Parse(json);
            var root = idx.RootElement;

            string mc = "", loader = "vanilla", lv = "";
            foreach (var d in root.GetProperty("dependencies").EnumerateObject())
            {
                switch (d.Name)
                {
                    case "minecraft": mc = d.Value.GetString() ?? ""; break;
                    case "forge": loader = "forge"; lv = d.Value.GetString() ?? ""; break;
                    case "neoforge": loader = "neoforge"; lv = d.Value.GetString() ?? ""; break;
                    case "fabric-loader": loader = "fabric"; lv = d.Value.GetString() ?? ""; break;
                    case "quilt-loader":
                        throw new InvalidOperationException("Este modpack usa Quilt, que todavía no está soportado.");
                }
            }
            if (mc == "") throw new InvalidOperationException("El modpack no indica la versión de Minecraft.");
            if (loader == "neoforge" && mc == "1.20.1") lv = "1.20.1-" + lv; // formato de NeoForge para 1.20.1

            var packName = root.TryGetProperty("name", out var nm) && nm.ValueKind == JsonValueKind.String
                ? nm.GetString()! : title;
            var name = ProfileIO.UniqueName(InstanceService.SafeName(packName));
            var inst = InstanceService.Create(name, mc, loader);
            inst.LoaderVersion = lv;
            InstanceService.Save(inst);

            var dir = AppPaths.InstanceDir(inst.Name);
            var full = Path.GetFullPath(dir) + Path.DirectorySeparatorChar;
            var files = root.GetProperty("files").EnumerateArray().ToList();
            var store = new List<ManifestFile>();
            var gate = new SemaphoreSlim(4);
            int finished = 0;

            var tasks = files.Select(async f =>
            {
                var path = f.GetProperty("path").GetString() ?? "";
                if (f.TryGetProperty("env", out var env) && env.TryGetProperty("client", out var cl) &&
                    cl.GetString() == "unsupported") return;
                var dest = Path.GetFullPath(Path.Combine(dir, path));
                if (!dest.StartsWith(full, StringComparison.OrdinalIgnoreCase)) return; // ruta sospechosa

                var urls = f.GetProperty("downloads");
                if (urls.GetArrayLength() == 0) return;
                var url = urls[0].GetString()!;
                string? sha = f.GetProperty("hashes").TryGetProperty("sha1", out var s) ? s.GetString() : null;

                await gate.WaitAsync();
                try
                {
                    await Http.DownloadAsync(url, dest, sha);
                    var n = Interlocked.Increment(ref finished);
                    report($"Descargando mods ({n}/{files.Count})", n, files.Count);
                    if (path.Replace('\\', '/').StartsWith("mods/"))
                        lock (store)
                            store.Add(new ManifestFile
                            {
                                Name = Path.GetFileName(dest), FileName = Path.GetFileName(dest),
                                Url = url, Sha1 = sha ?? "", Source = "modrinth", Kind = "mod"
                            });
                }
                finally { gate.Release(); }
            }).ToList();
            await Task.WhenAll(tasks);

            report("Copiando la configuración del modpack...", 0, 0);
            foreach (var e in zip.Entries)
            {
                string rel;
                if (e.FullName.StartsWith("overrides/")) rel = e.FullName["overrides/".Length..];
                else if (e.FullName.StartsWith("client-overrides/")) rel = e.FullName["client-overrides/".Length..];
                else continue;
                if (rel == "" || rel.EndsWith("/")) continue;
                var dest = Path.GetFullPath(Path.Combine(dir, rel));
                if (!dest.StartsWith(full, StringComparison.OrdinalIgnoreCase)) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                e.ExtractToFile(dest, true);
            }

            InstalledStore.Save(inst.Name, store);
            return inst;
        }
        finally { try { File.Delete(tmp); } catch { } }
    }
}
