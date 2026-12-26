using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MiLauncher;

/// <summary>
/// Arma el comando de inicio para versiones con loader (Forge, NeoForge, Fabric).
/// Une el JSON del loader con el de Minecraft base ("inheritsFrom"), reúne las librerías
/// y sustituye los marcadores ${...}, igual que el launcher oficial.
/// </summary>
public static class ModdedLaunch
{
    static JsonDocument Load(string instDir, string id)
    {
        var f = Path.Combine(instDir, "versions", id, id + ".json");
        if (!File.Exists(f)) throw new FileNotFoundException($"No existe el archivo de versión: {f}");
        return JsonDocument.Parse(File.ReadAllText(f));
    }

    static bool RuleMatches(JsonElement rule)
    {
        if (rule.TryGetProperty("features", out _)) return false;
        if (rule.TryGetProperty("os", out var os))
        {
            if (os.TryGetProperty("name", out var n) && n.GetString() != "windows") return false;
            if (os.TryGetProperty("arch", out _)) return false;     // solo aparece para x86 (32 bits)
            if (os.TryGetProperty("version", out _)) return false;
        }
        return true;
    }

    static bool Allowed(JsonElement el)
    {
        if (!el.TryGetProperty("rules", out var rules)) return true;
        bool allowed = false;
        foreach (var r in rules.EnumerateArray())
            if (RuleMatches(r)) allowed = r.GetProperty("action").GetString() == "allow";
        return allowed;
    }

    static string LibKey(string name)
    {
        var p = name.Split('@')[0].Split(':');
        return p.Length >= 4 ? $"{p[0]}:{p[1]}:{p[3]}" : $"{p[0]}:{p[1]}";
    }

    static string MavenPath(string name)
    {
        var parts = name.Split('@');
        var ext = parts.Length > 1 ? parts[1] : "jar";
        var p = parts[0].Split(':');
        var file = p.Length >= 4 ? $"{p[1]}-{p[2]}-{p[3]}.{ext}" : $"{p[1]}-{p[2]}.{ext}";
        return $"{p[0].Replace('.', '/')}/{p[1]}/{p[2]}/{file}";
    }

    static string Arg(string args, string flag)
    {
        var m = Regex.Match(args, Regex.Escape(flag) + @"\s+(""[^""]*""|\S+)");
        return m.Success ? m.Groups[1].Value.Trim('"') : "";
    }

    static void AddArgs(JsonElement list, List<string> into)
    {
        foreach (var a in list.EnumerateArray())
        {
            if (a.ValueKind == JsonValueKind.String) { into.Add(a.GetString()!); continue; }
            if (a.ValueKind != JsonValueKind.Object || !Allowed(a)) continue;
            var v = a.GetProperty("value");
            if (v.ValueKind == JsonValueKind.String) into.Add(v.GetString()!);
            else foreach (var x in v.EnumerateArray()) into.Add(x.GetString()!);
        }
    }

    /// <param name="vanillaArgs">Argumentos que generó CmlLib para Minecraft base (de ahí se toma la sesión).</param>
    public static async Task<ProcessStartInfo> BuildAsync(string instDir, string versionId, string java,
        string vanillaArgs, int ramMb, string? server, Action<string, int, int> report)
    {
        // Cadena de versiones: base primero, loader al final.
        var chain = new List<JsonDocument>();
        var ids = new List<string>();
        var id = versionId;
        while (true)
        {
            var d = Load(instDir, id);
            chain.Insert(0, d);
            ids.Insert(0, id);
            if (d.RootElement.TryGetProperty("inheritsFrom", out var p) && p.ValueKind == JsonValueKind.String)
                id = p.GetString()!;
            else break;
        }
        var baseId = ids[0];

        // Librerías (las del loader reemplazan a las de Minecraft con la misma clave).
        var libs = new List<(string Key, JsonElement Lib)>();
        foreach (var d in chain)
        {
            if (!d.RootElement.TryGetProperty("libraries", out var ls)) continue;
            foreach (var lib in ls.EnumerateArray())
            {
                if (!Allowed(lib)) continue;
                var name = lib.GetProperty("name").GetString()!;
                var key = LibKey(name);
                var i = libs.FindIndex(x => x.Key == key);
                if (i >= 0) libs[i] = (key, lib); else libs.Add((key, lib));
            }
        }

        var libDir = Path.Combine(instDir, "libraries");
        var cp = new List<string>();
        int n = 0;
        foreach (var (_, lib) in libs)
        {
            n++;
            string path = "", url = "", sha1 = "";
            if (lib.TryGetProperty("downloads", out var dl) && dl.TryGetProperty("artifact", out var art))
            {
                path = art.TryGetProperty("path", out var pp) ? pp.GetString() ?? "" : "";
                url = art.TryGetProperty("url", out var uu) ? uu.GetString() ?? "" : "";
                sha1 = art.TryGetProperty("sha1", out var ss) ? ss.GetString() ?? "" : "";
            }
            if (path == "") path = MavenPath(lib.GetProperty("name").GetString()!);
            if (url == "" && lib.TryGetProperty("url", out var bu) && bu.ValueKind == JsonValueKind.String)
                url = bu.GetString()!.TrimEnd('/') + "/" + path;

            var full = Path.Combine(libDir, path.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(full) && url != "")
            {
                report($"Descargando librería {Path.GetFileName(full)}", n, libs.Count);
                await Http.DownloadAsync(url, full, sha1 == "" ? null : sha1);
            }
            if (File.Exists(full)) cp.Add(full);
        }

        // Jar del cliente de Minecraft
        string jarId = baseId;
        foreach (var d in chain)
            if (d.RootElement.TryGetProperty("jar", out var j) && j.ValueKind == JsonValueKind.String) jarId = j.GetString()!;
        var clientJar = Path.Combine(instDir, "versions", jarId, jarId + ".jar");

        string mainClass = "";
        string assetIndex = "";
        string legacyArgs = "";
        var jvm = new List<string>();
        var game = new List<string>();
        foreach (var d in chain)
        {
            var r = d.RootElement;
            if (r.TryGetProperty("mainClass", out var mc) && mc.ValueKind == JsonValueKind.String) mainClass = mc.GetString()!;
            if (r.TryGetProperty("assetIndex", out var ai) && ai.TryGetProperty("id", out var aid)) assetIndex = aid.GetString()!;
            else if (assetIndex == "" && r.TryGetProperty("assets", out var asx) && asx.ValueKind == JsonValueKind.String) assetIndex = asx.GetString()!;
            if (r.TryGetProperty("arguments", out var ar))
            {
                if (ar.TryGetProperty("jvm", out var jv)) AddArgs(jv, jvm);
                if (ar.TryGetProperty("game", out var gm)) AddArgs(gm, game);
            }
            if (r.TryGetProperty("minecraftArguments", out var ma) && ma.ValueKind == JsonValueKind.String)
                legacyArgs = ma.GetString()!;
        }
        if (mainClass == "") throw new InvalidOperationException($"La versión «{versionId}» no tiene clase principal.");

        // Forge/NeoForge (BootstrapLauncher) traen su propio cliente parcheado: añadir el jar vanilla
        // al classpath duplica los paquetes de Minecraft y rompe el arranque. Fabric sí lo necesita.
        bool bootstrap = mainClass.Contains("bootstraplauncher", StringComparison.OrdinalIgnoreCase);
        if (!bootstrap && File.Exists(clientJar)) cp.Add(clientJar);
        if (legacyArgs != "" && game.Count == 0) game.AddRange(legacyArgs.Split(' ', StringSplitOptions.RemoveEmptyEntries));

        if (!jvm.Contains("-cp") && !jvm.Contains("-classpath"))
        {
            jvm.Add("-Djava.library.path=${natives_directory}");
            jvm.Add("-cp");
            jvm.Add("${classpath}");
        }

        var natives = Path.Combine(instDir, "versions", baseId, "natives");
        Directory.CreateDirectory(natives);
        var assetsRoot = Path.Combine(instDir, "assets");

        var vars = new Dictionary<string, string>
        {
            ["natives_directory"] = natives,
            ["launcher_name"] = "MiLauncher",
            ["launcher_version"] = "1.0",
            ["classpath"] = string.Join(";", cp),
            ["classpath_separator"] = ";",
            ["library_directory"] = libDir,
            ["auth_player_name"] = Arg(vanillaArgs, "--username"),
            ["auth_uuid"] = Arg(vanillaArgs, "--uuid"),
            ["auth_access_token"] = Arg(vanillaArgs, "--accessToken"),
            ["auth_session"] = Arg(vanillaArgs, "--accessToken"),
            ["clientid"] = Arg(vanillaArgs, "--clientId"),
            ["auth_xuid"] = Arg(vanillaArgs, "--xuid"),
            ["user_type"] = Arg(vanillaArgs, "--userType") is { Length: > 0 } ut ? ut : "msa",
            ["user_properties"] = "{}",
            ["version_name"] = versionId,
            ["version_type"] = "release",
            ["game_directory"] = instDir,
            ["assets_root"] = assetsRoot,
            ["game_assets"] = Path.Combine(assetsRoot, "virtual", "legacy"),
            ["assets_index_name"] = assetIndex
        };

        string Sub(string s) => Regex.Replace(s, @"\$\{(\w+)\}", m => vars.TryGetValue(m.Groups[1].Value, out var v) ? v : m.Value);

        var psi = new ProcessStartInfo(java) { WorkingDirectory = instDir, UseShellExecute = false };
        psi.ArgumentList.Add($"-Xmx{ramMb}m");
        psi.ArgumentList.Add($"-Xms{Math.Max(512, ramMb / 4)}m");
        foreach (var a in jvm) psi.ArgumentList.Add(Sub(a));
        psi.ArgumentList.Add(mainClass);
        foreach (var a in game) psi.ArgumentList.Add(Sub(a));

        if (!string.IsNullOrWhiteSpace(server))
        {
            var sp = server.Trim().Split(':');
            psi.ArgumentList.Add("--server");
            psi.ArgumentList.Add(sp[0]);
            if (sp.Length > 1 && int.TryParse(sp[1], out _)) { psi.ArgumentList.Add("--port"); psi.ArgumentList.Add(sp[1]); }
        }

        foreach (var d in chain) d.Dispose();
        return psi;
    }
}
