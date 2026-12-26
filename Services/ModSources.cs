using System.Text;
using System.Text.Json;

namespace MiLauncher;

public static class Modrinth
{
    const string Base = "https://api.modrinth.com/v2";

    static string Fmt(long n) => n >= 1_000_000 ? $"{n / 1_000_000.0:0.#}M" : n >= 1_000 ? $"{n / 1_000.0:0.#}k" : n.ToString();

    /// <param name="sort">relevance | downloads | follows | newest | updated</param>
    public static async Task<SearchPage> SearchAsync(string query, string mc, string loader, string kind,
        string sort = "downloads", int offset = 0, int limit = 30)
    {
        var facets = new List<string[]> { new[] { $"project_type:{kind}" } };
        if (kind != "modpack") facets.Add(new[] { $"versions:{mc}" });
        if (kind == "mod" && loader != "vanilla") facets.Add(new[] { $"categories:{loader}" });

        if (string.IsNullOrWhiteSpace(query) && sort == "relevance") sort = "downloads";
        var url = $"{Base}/search?query={Uri.EscapeDataString(query)}&limit={limit}&offset={offset}&index={sort}" +
                  $"&facets={Uri.EscapeDataString(JsonSerializer.Serialize(facets))}";
        using var doc = await Http.GetJsonAsync(url);
        var list = new List<SearchHit>();
        foreach (var h in doc.RootElement.GetProperty("hits").EnumerateArray())
        {
            string icon = h.TryGetProperty("icon_url", out var ic) && ic.ValueKind == JsonValueKind.String ? ic.GetString()! : "";
            string author = h.TryGetProperty("author", out var au) && au.ValueKind == JsonValueKind.String ? au.GetString()! : "";
            var cats = new List<string>();
            if (h.TryGetProperty("display_categories", out var dc) && dc.ValueKind == JsonValueKind.Array)
                foreach (var c in dc.EnumerateArray()) cats.Add(c.GetString() ?? "");
            list.Add(new SearchHit
            {
                Id = h.GetProperty("project_id").GetString()!,
                Title = h.GetProperty("title").GetString() ?? "",
                Description = h.GetProperty("description").GetString() ?? "",
                Downloads = Fmt(h.GetProperty("downloads").GetInt64()),
                Author = author,
                IconUrl = icon,
                Categories = string.Join(" · ", cats.Where(x => x != "").Take(3)),
                Source = "modrinth",
                Kind = kind
            });
        }
        return new SearchPage(list, doc.RootElement.GetProperty("total_hits").GetInt32());
    }

    /// <summary>Busca la versión más reciente compatible. El id puede ser el slug (ej. "sodium").</summary>
    public static async Task<Resolved?> ResolveAsync(string id, string mc, string loader, string kind)
    {
        var url = $"{Base}/project/{Uri.EscapeDataString(id)}/version" +
                  $"?game_versions={Uri.EscapeDataString(JsonSerializer.Serialize(new[] { mc }))}";
        if (kind == "mod" && loader != "vanilla")
            url += $"&loaders={Uri.EscapeDataString(JsonSerializer.Serialize(new[] { loader }))}";

        using var doc = await Http.GetJsonAsync(url);
        var arr = doc.RootElement;
        if (arr.GetArrayLength() == 0) return null;

        var pick = arr[0];
        foreach (var v in arr.EnumerateArray())
            if (v.GetProperty("version_type").GetString() == "release") { pick = v; break; }

        var files = pick.GetProperty("files");
        var file = files[0];
        foreach (var f in files.EnumerateArray())
            if (f.TryGetProperty("primary", out var p) && p.GetBoolean()) { file = f; break; }

        var mf = new ManifestFile
        {
            Name = pick.GetProperty("name").GetString() ?? "",
            FileName = file.GetProperty("filename").GetString()!,
            Url = file.GetProperty("url").GetString()!,
            Sha1 = file.GetProperty("hashes").GetProperty("sha1").GetString() ?? "",
            Source = "modrinth",
            Kind = kind
        };

        var deps = new List<string>();
        foreach (var d in pick.GetProperty("dependencies").EnumerateArray())
        {
            if (d.GetProperty("dependency_type").GetString() == "required" &&
                d.TryGetProperty("project_id", out var pid) && pid.ValueKind == JsonValueKind.String)
                deps.Add(pid.GetString()!);
        }
        return new Resolved(mf, deps);
    }

    /// <summary>Identifica archivos ya descargados por su SHA-1 (para publicar el mundo del anfitrión).</summary>
    public static async Task<Dictionary<string, ManifestFile>> LookupByHashAsync(IEnumerable<string> hashes, string kind)
    {
        var res = new Dictionary<string, ManifestFile>();
        var list = hashes.Distinct().ToList();
        if (list.Count == 0) return res;

        var body = JsonSerializer.Serialize(new { hashes = list, algorithm = "sha1" });
        using var resp = await Http.Client.PostAsync($"{Base}/version_files",
            new StringContent(body, Encoding.UTF8, "application/json"));
        resp.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());

        foreach (var prop in doc.RootElement.EnumerateObject())
        {
            foreach (var f in prop.Value.GetProperty("files").EnumerateArray())
            {
                var sha = f.GetProperty("hashes").GetProperty("sha1").GetString() ?? "";
                if (sha != prop.Name) continue;
                res[sha] = new ManifestFile
                {
                    Name = prop.Value.GetProperty("name").GetString() ?? "",
                    FileName = f.GetProperty("filename").GetString()!,
                    Url = f.GetProperty("url").GetString()!,
                    Sha1 = sha,
                    Source = "modrinth",
                    Kind = kind
                };
            }
        }
        return res;
    }
}

public static class CurseForge
{
    const string Base = "https://api.curseforge.com/v1";

    static int LoaderId(string l) => l switch { "forge" => 1, "fabric" => 4, "neoforge" => 6, _ => 0 };

    static async Task<JsonDocument> GetAsync(string url, string key)
    {
        if (string.IsNullOrWhiteSpace(key))
            throw new InvalidOperationException("Falta la API key de CurseForge (pestaña Ajustes).");
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Add("x-api-key", key);
        using var resp = await Http.Client.SendAsync(req);
        if (resp.StatusCode is System.Net.HttpStatusCode.Forbidden or System.Net.HttpStatusCode.Unauthorized)
            throw new InvalidOperationException(
                "CurseForge rechazó la API key (error " + (int)resp.StatusCode + "). " +
                "Revisa en Ajustes que esté completa y sin espacios, o genera una nueva en console.curseforge.com.");
        resp.EnsureSuccessStatusCode();
        return JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
    }

    /// <param name="sort">downloads | popularity | updated | newest | name</param>
    public static async Task<SearchPage> SearchAsync(string key, string query, string mc, string loader, string kind,
        string sort = "downloads", int offset = 0, int limit = 30)
    {
        int sortField = sort switch { "popularity" => 2, "updated" => 3, "newest" => 11, "name" => 4, _ => 6 };
        string order = sort == "name" ? "asc" : "desc";
        var url = $"{Base}/mods/search?gameId=432&classId={(kind == "shader" ? 6552 : 6)}" +
                  $"&searchFilter={Uri.EscapeDataString(query)}&gameVersion={Uri.EscapeDataString(mc)}" +
                  $"&sortField={sortField}&sortOrder={order}&pageSize={limit}&index={offset}";
        if (kind == "mod" && LoaderId(loader) > 0) url += $"&modLoaderType={LoaderId(loader)}";

        using var doc = await GetAsync(url, key);
        var list = new List<SearchHit>();
        foreach (var h in doc.RootElement.GetProperty("data").EnumerateArray())
        {
            long dl = h.TryGetProperty("downloadCount", out var d) ? (long)d.GetDouble() : 0;
            string icon = h.TryGetProperty("logo", out var lg) && lg.ValueKind == JsonValueKind.Object &&
                          lg.TryGetProperty("thumbnailUrl", out var tu) && tu.ValueKind == JsonValueKind.String
                ? tu.GetString()! : "";
            string author = "";
            if (h.TryGetProperty("authors", out var aus) && aus.ValueKind == JsonValueKind.Array && aus.GetArrayLength() > 0)
                author = aus[0].GetProperty("name").GetString() ?? "";
            list.Add(new SearchHit
            {
                Id = h.GetProperty("id").GetInt64().ToString(),
                Title = h.GetProperty("name").GetString() ?? "",
                Description = h.GetProperty("summary").GetString() ?? "",
                Downloads = dl >= 1_000_000 ? $"{dl / 1_000_000.0:0.#}M" : dl >= 1_000 ? $"{dl / 1_000.0:0.#}k" : dl.ToString(),
                Author = author,
                IconUrl = icon,
                Source = "curseforge",
                Kind = kind
            });
        }
        int total = doc.RootElement.TryGetProperty("pagination", out var pg) && pg.TryGetProperty("totalCount", out var tc)
            ? tc.GetInt32() : list.Count;
        return new SearchPage(list, total);
    }

    public static async Task<Resolved?> ResolveAsync(string key, string id, string mc, string loader, string kind)
    {
        var url = $"{Base}/mods/{id}/files?gameVersion={Uri.EscapeDataString(mc)}&pageSize=15";
        if (kind == "mod" && LoaderId(loader) > 0) url += $"&modLoaderType={LoaderId(loader)}";

        using var doc = await GetAsync(url, key);
        var data = doc.RootElement.GetProperty("data");
        if (data.GetArrayLength() == 0) return null;

        JsonElement? pick = null;
        bool anyWithoutUrl = false;
        foreach (var f in data.EnumerateArray())
        {
            var hasUrl = f.TryGetProperty("downloadUrl", out var du) && du.ValueKind == JsonValueKind.String;
            if (!hasUrl) { anyWithoutUrl = true; continue; }
            bool release = f.TryGetProperty("releaseType", out var rt) && rt.GetInt32() == 1;
            if (pick == null || release) pick = f;
            if (release) break;
        }
        if (pick == null)
        {
            if (anyWithoutUrl)
                throw new InvalidOperationException(
                    "El autor de este mod no permite descargarlo desde launchers. Descárgalo desde curseforge.com.");
            return null;
        }

        var file = pick.Value;
        string sha1 = "";
        if (file.TryGetProperty("hashes", out var hs))
            foreach (var h in hs.EnumerateArray())
                if (h.GetProperty("algo").GetInt32() == 1) sha1 = h.GetProperty("value").GetString() ?? "";

        var mf = new ManifestFile
        {
            Name = file.GetProperty("displayName").GetString() ?? "",
            FileName = file.GetProperty("fileName").GetString()!,
            Url = file.GetProperty("downloadUrl").GetString()!,
            Sha1 = sha1,
            Source = "curseforge",
            Kind = kind
        };

        var deps = new List<string>();
        if (file.TryGetProperty("dependencies", out var ds))
            foreach (var d in ds.EnumerateArray())
                if (d.GetProperty("relationType").GetInt32() == 3) // 3 = dependencia requerida
                    deps.Add(d.GetProperty("modId").GetInt64().ToString());
        return new Resolved(mf, deps);
    }
}

public static class ModInstaller
{
    public static string TargetDir(InstanceConfig inst, string kind) =>
        Path.Combine(AppPaths.InstanceDir(inst.Name), kind == "shader" ? "shaderpacks" : "mods");

    /// <summary>Instala un mod/shader y todas sus dependencias obligatorias.</summary>
    public static async Task<List<ManifestFile>> InstallAsync(InstanceConfig inst, AppConfig cfg,
        string source, string id, string kind, Action<string> log)
    {
        var done = new List<ManifestFile>();
        var seen = new HashSet<string>();
        await Rec(id);
        return done;

        async Task Rec(string pid)
        {
            if (!seen.Add($"{source}:{pid}")) return;

            Resolved? r = source == "curseforge"
                ? await CurseForge.ResolveAsync(cfg.CurseForgeKey, pid, inst.McVersion, inst.Loader, kind)
                : await Modrinth.ResolveAsync(pid, inst.McVersion, inst.Loader, kind);

            if (r == null)
            {
                log($"Sin versión compatible para {pid} ({inst.McVersion} / {inst.Loader})");
                return;
            }

            var dest = Path.Combine(TargetDir(inst, kind), r.File.FileName);
            var needs = !File.Exists(dest) || (r.File.Sha1 != "" && Http.Sha1(dest) != r.File.Sha1);
            if (needs)
            {
                log($"Descargando {r.File.FileName}...");
                await Http.DownloadAsync(r.File.Url, dest, string.IsNullOrEmpty(r.File.Sha1) ? null : r.File.Sha1);
            }
            InstalledStore.Add(inst.Name, r.File);
            done.Add(r.File);

            foreach (var dep in r.Deps) await Rec(dep);
        }
    }
}
