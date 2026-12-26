using System.Text;
using System.Text.Json;

namespace MiLauncher;

public record ModUpdate(string OldPath, ManifestFile New);

/// <summary>Busca versiones nuevas de los mods/shaders instalados (los que están en Modrinth) y las aplica.</summary>
public static class ModUpdater
{
    static readonly (string Sub, string Pattern, string Kind)[] Folders =
    {
        ("mods", "*.jar", "mod"),
        ("shaderpacks", "*.zip", "shader")
    };

    public static async Task<List<ModUpdate>> CheckAsync(InstanceConfig inst)
    {
        var res = new List<ModUpdate>();
        var dir = AppPaths.InstanceDir(inst.Name);

        foreach (var (sub, pattern, kind) in Folders)
        {
            var d = Path.Combine(dir, sub);
            if (!Directory.Exists(d)) continue;
            var byHash = new Dictionary<string, string>();
            foreach (var f in Directory.GetFiles(d, pattern)) byHash[Http.Sha1(f)] = f;
            if (byHash.Count == 0) continue;

            var body = new Dictionary<string, object>
            {
                ["hashes"] = byHash.Keys.ToList(),
                ["algorithm"] = "sha1",
                ["game_versions"] = new[] { inst.McVersion }
            };
            if (kind == "mod") body["loaders"] = new[] { inst.Loader };

            using var resp = await Http.Client.PostAsync("https://api.modrinth.com/v2/version_files/update",
                new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json"));
            resp.EnsureSuccessStatusCode();
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());

            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                if (!byHash.TryGetValue(prop.Name, out var old)) continue;
                var ver = prop.Value;
                if (ver.GetProperty("version_type").GetString() != "release") continue;

                var files = ver.GetProperty("files");
                if (files.GetArrayLength() == 0) continue;
                var file = files[0];
                foreach (var f in files.EnumerateArray())
                    if (f.TryGetProperty("primary", out var p) && p.GetBoolean()) { file = f; break; }

                var sha = file.GetProperty("hashes").GetProperty("sha1").GetString() ?? "";
                if (sha == "" || sha == prop.Name) continue; // ya es la última

                res.Add(new ModUpdate(old, new ManifestFile
                {
                    Name = ver.GetProperty("name").GetString() ?? "",
                    FileName = file.GetProperty("filename").GetString()!,
                    Url = file.GetProperty("url").GetString()!,
                    Sha1 = sha,
                    Source = "modrinth",
                    Kind = kind
                }));
            }
        }
        return res;
    }

    public static async Task<int> ApplyAsync(InstanceConfig inst, List<ModUpdate> updates, Action<string, int, int> report)
    {
        var dir = AppPaths.InstanceDir(inst.Name);
        int done = 0;
        foreach (var u in updates)
        {
            report($"Actualizando {u.New.FileName}", done, updates.Count);
            var sub = u.New.Kind == "shader" ? "shaderpacks" : "mods";
            var dest = Path.Combine(dir, sub, u.New.FileName);
            await Http.DownloadAsync(u.New.Url, dest, u.New.Sha1);

            if (!string.Equals(Path.GetFullPath(dest), Path.GetFullPath(u.OldPath), StringComparison.OrdinalIgnoreCase))
            {
                try { File.Delete(u.OldPath); } catch { }
            }

            var store = InstalledStore.Load(inst.Name);
            var oldName = Path.GetFileName(u.OldPath);
            store.RemoveAll(x => x.FileName == oldName && x.Kind == u.New.Kind);
            InstalledStore.Save(inst.Name, store);
            InstalledStore.Add(inst.Name, u.New);
            done++;
        }
        report("Listo", updates.Count, updates.Count);
        return done;
    }
}
