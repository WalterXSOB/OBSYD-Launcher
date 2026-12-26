using System.Diagnostics;
using System.Text.Json;

namespace MiLauncher;

/// <summary>Instala Fabric, Forge y NeoForge dentro de un perfil.</summary>
public static class LoaderInstaller
{
    static string? FindIn(string dir)
    {
        try
        {
            if (!Directory.Exists(dir)) return null;
            return Directory.EnumerateFiles(dir, "java.exe", SearchOption.AllDirectories).FirstOrDefault();
        }
        catch { return null; }
    }

    /// <summary>
    /// Busca un Java para ejecutar el instalador de Forge/NeoForge: ajustes → runtime de Mojang →
    /// Java instalado en el PC → si no hay ninguno, descarga uno portátil (Temurin 21).
    /// </summary>
    public static async Task<string> FindJavaAsync(string instDir, string mc, string cfgJava, Action<string> log)
    {
        if (!string.IsNullOrWhiteSpace(cfgJava) && File.Exists(cfgJava)) return cfgJava;

        // 1) runtime que descargó la propia instalación de Minecraft
        try
        {
            var vj = Path.Combine(instDir, "versions", mc, mc + ".json");
            using var doc = JsonDocument.Parse(File.ReadAllText(vj));
            var comp = doc.RootElement.GetProperty("javaVersion").GetProperty("component").GetString()!;
            var j = FindIn(Path.Combine(instDir, "runtime", comp));
            if (j != null) return j;
        }
        catch { }
        var anyRuntime = FindIn(Path.Combine(instDir, "runtime"));
        if (anyRuntime != null) return anyRuntime;

        // 2) Java instalado en el PC
        var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var jh = Environment.GetEnvironmentVariable("JAVA_HOME");
        var candidates = new List<string?>
        {
            jh == null ? null : Path.Combine(jh, "bin", "java.exe"),
            FindIn(Path.Combine(pf, "Java")),
            FindIn(Path.Combine(pf, "Eclipse Adoptium")),
            FindIn(Path.Combine(pf, "Microsoft")),
            FindIn(Path.Combine(pf, "Zulu")),
            FindIn(Path.Combine(roaming, ".minecraft", "runtime")),
            FindIn(Path.Combine(local, "Packages"))
        };
        foreach (var c in candidates)
            if (c != null && File.Exists(c) && !c.Contains("javapath_next", StringComparison.OrdinalIgnoreCase)) return c;

        // 3) Java portátil propio
        var javaDir = Path.Combine(AppPaths.Root, "java21");
        var own = FindIn(javaDir);
        if (own != null) return own;

        log("No hay Java en este PC. Descargando Java 21 (una sola vez)...");
        var zip = Path.Combine(Path.GetTempPath(), "milauncher-java21.zip");
        await Http.DownloadAsync(
            "https://api.adoptium.net/v3/binary/latest/21/ga/windows/x64/jre/hotspot/normal/eclipse", zip, null);
        if (Directory.Exists(javaDir)) Directory.Delete(javaDir, true);
        System.IO.Compression.ZipFile.ExtractToDirectory(zip, javaDir);
        try { File.Delete(zip); } catch { }
        return FindIn(javaDir) ?? throw new InvalidOperationException(
            "No se pudo preparar Java. Instala Java 17 o 21 (adoptium.net) o indica su ruta en Ajustes.");
    }

    public static async Task<string> EnsureAsync(InstanceConfig inst, string instDir, string java, Action<string> log)
    {
        var versionsDir = Path.Combine(instDir, "versions");
        if (!string.IsNullOrEmpty(inst.VersionId) && Directory.Exists(Path.Combine(versionsDir, inst.VersionId)))
            return inst.VersionId;

        return inst.Loader switch
        {
            "fabric" => await InstallFabric(inst, versionsDir, log),
            "forge" or "neoforge" => await InstallWithInstaller(inst, instDir, java, log),
            _ => inst.McVersion
        };
    }

    // ---------------------------------------------------------------- Fabric
    static async Task<string> InstallFabric(InstanceConfig inst, string versionsDir, Action<string> log)
    {
        var mc = inst.McVersion;
        var lv = inst.LoaderVersion;
        if (string.IsNullOrEmpty(lv))
        {
            using var d = await Http.GetJsonAsync($"https://meta.fabricmc.net/v2/versions/loader/{mc}");
            foreach (var e in d.RootElement.EnumerateArray())
            {
                var l = e.GetProperty("loader");
                if (l.GetProperty("stable").GetBoolean()) { lv = l.GetProperty("version").GetString()!; break; }
            }
            if (string.IsNullOrEmpty(lv))
                throw new InvalidOperationException($"Fabric todavía no soporta Minecraft {mc}.");
        }

        log($"Instalando Fabric {lv}...");
        var json = await Http.Client.GetStringAsync(
            $"https://meta.fabricmc.net/v2/versions/loader/{mc}/{lv}/profile/json");
        using var doc = JsonDocument.Parse(json);
        var id = doc.RootElement.GetProperty("id").GetString()!;
        var dir = Path.Combine(versionsDir, id);
        Directory.CreateDirectory(dir);
        await File.WriteAllTextAsync(Path.Combine(dir, id + ".json"), json);

        inst.LoaderVersion = lv;
        inst.VersionId = id;
        InstanceService.Save(inst);
        return id;
    }

    // ------------------------------------------------------- Forge / NeoForge
    static async Task<string> InstallWithInstaller(InstanceConfig inst, string instDir, string java, Action<string> log)
    {
        var mc = inst.McVersion;
        var versionsDir = Path.Combine(instDir, "versions");
        string ver, url, tail;

        if (inst.Loader == "forge")
        {
            string? v = string.IsNullOrEmpty(inst.LoaderVersion) ? null : inst.LoaderVersion;
            if (v == null)
            {
                using var d = await Http.GetJsonAsync("https://files.minecraftforge.net/net/minecraftforge/forge/promotions_slim.json");
                var promos = d.RootElement.GetProperty("promos");
                if (promos.TryGetProperty($"{mc}-recommended", out var r)) v = r.GetString();
                else if (promos.TryGetProperty($"{mc}-latest", out var l)) v = l.GetString();
            }
            if (v == null) throw new InvalidOperationException($"Forge no tiene versión para Minecraft {mc}.");
            ver = v;
            tail = v;
            url = $"https://maven.minecraftforge.net/net/minecraftforge/forge/{mc}-{v}/forge-{mc}-{v}-installer.jar";
        }
        else
        {
            // NeoForge: para 1.20.1 vive en el artefacto antiguo "forge" (versiones 1.20.1-47.1.x).
            bool legacy = mc == "1.20.1";
            var artifact = legacy ? "forge" : "neoforge";
            string? v = string.IsNullOrEmpty(inst.LoaderVersion) ? null : inst.LoaderVersion;
            if (v == null)
            {
                using var d = await Http.GetJsonAsync(
                    $"https://maven.neoforged.net/api/maven/versions/releases/net/neoforged/{artifact}");
                var all = d.RootElement.GetProperty("versions").EnumerateArray()
                    .Select(x => x.GetString()!).ToList();
                string prefix;
                if (legacy) prefix = "1.20.1-";
                else
                {
                    var p = mc.Split('.');
                    prefix = $"{p[1]}.{(p.Length > 2 ? p[2] : "0")}.";
                }
                var c = all.Where(x => x.StartsWith(prefix)).ToList();
                v = c.LastOrDefault(x => !x.Contains("beta")) ?? c.LastOrDefault();
            }
            if (v == null) throw new InvalidOperationException($"NeoForge no tiene versión para Minecraft {mc}.");
            ver = v;
            tail = legacy ? v.Split('-').Last() : v;
            url = $"https://maven.neoforged.net/releases/net/neoforged/{artifact}/{v}/{artifact}-{v}-installer.jar";
        }

        string? Find() => Directory.GetDirectories(versionsDir).Select(x => Path.GetFileName(x))
            .FirstOrDefault(n => n != null && n.EndsWith("-" + tail) && n.Contains("forge", StringComparison.OrdinalIgnoreCase));

        var found = Find();
        if (found == null)
        {
            log($"Descargando instalador de {inst.Loader} {ver}...");
            var jar = Path.Combine(Path.GetTempPath(), $"{inst.Loader}-installer-{ver}.jar");
            await Http.DownloadAsync(url, jar, null);

            var profiles = Path.Combine(instDir, "launcher_profiles.json");
            if (!File.Exists(profiles)) await File.WriteAllTextAsync(profiles, "{\"profiles\":{}}");

            log($"Instalando {inst.Loader} {ver} (puede tardar unos minutos)...");
            var psi = new ProcessStartInfo(java)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                WorkingDirectory = instDir
            };
            psi.ArgumentList.Add("-jar");
            psi.ArgumentList.Add(jar);
            psi.ArgumentList.Add("--installClient");
            psi.ArgumentList.Add(instDir);

            using var proc = Process.Start(psi) ?? throw new InvalidOperationException("No se pudo ejecutar Java.");
            var outT = proc.StandardOutput.ReadToEndAsync();
            var errT = proc.StandardError.ReadToEndAsync();
            await proc.WaitForExitAsync();
            var output = (await errT) + (await outT);
            if (proc.ExitCode != 0)
            {
                var last = string.Join("\n", output.Split('\n').TakeLast(12));
                throw new InvalidOperationException($"El instalador de {inst.Loader} falló:\n{last}");
            }
            found = Find() ?? throw new InvalidOperationException(
                $"El instalador terminó pero no se encontró la versión de {inst.Loader} en versions/.");
        }

        inst.LoaderVersion = ver;
        inst.VersionId = found;
        InstanceService.Save(inst);
        return found;
    }
}
