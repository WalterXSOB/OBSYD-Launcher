using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace MiLauncher;

/// <summary>
/// Servidor propio para amigos: descarga el servidor de la misma versión/loader que un perfil,
/// copia sus mods y lo inicia con online-mode=false (acepta cuentas offline y premium).
/// </summary>
public sealed class ServerHost
{
    Process? _proc;
    public bool Running => _proc is { HasExited: false };
    public event Action<string>? Line;
    public event Action? Stopped;

    public static string Dir(string instName) => Path.Combine(AppPaths.Root, "servers", instName);

    public async Task StartAsync(InstanceConfig inst, AppConfig cfg, int port, string? importWorld, Action<string> status)
    {
        if (Running) throw new InvalidOperationException("El servidor ya está en marcha.");
        if (inst.Loader == "vanilla") throw new InvalidOperationException("Elige un perfil con Fabric, Forge o NeoForge.");

        var dir = Dir(inst.Name);
        Directory.CreateDirectory(dir);

        status("Buscando Java...");
        var java = await LoaderInstaller.FindJavaAsync(AppPaths.InstanceDir(inst.Name), inst.McVersion, cfg.JavaPath, status);

        await EnsureInstalledAsync(inst, dir, java, status);

        status("Copiando los mods del perfil...");
        await Task.Run(() => SyncMods(inst, dir));

        if (importWorld != null && Directory.Exists(importWorld))
        {
            status("Copiando tu mundo al servidor...");
            var target = Path.Combine(dir, "world");
            await Task.Run(() => ProfileIO.CopyDir(importWorld, target));
        }

        File.WriteAllText(Path.Combine(dir, "eula.txt"), "eula=true\n");
        SetProps(Path.Combine(dir, "server.properties"), new Dictionary<string, string>
        {
            ["online-mode"] = "false",
            ["enforce-secure-profile"] = "false",
            ["server-port"] = port.ToString(),
            ["level-name"] = "world",
            ["motd"] = "OBSYD - " + inst.Name
        });

        File.WriteAllText(Path.Combine(dir, "user_jvm_args.txt"), $"-Xmx{cfg.RamMb}M\n-Xms1024M\n");

        var psi = new ProcessStartInfo(java)
        {
            WorkingDirectory = dir,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };

        if (inst.Loader == "fabric")
        {
            psi.ArgumentList.Add($"-Xmx{cfg.RamMb}M");
            psi.ArgumentList.Add("-jar");
            psi.ArgumentList.Add("fabric-server-launch.jar");
            psi.ArgumentList.Add("nogui");
        }
        else
        {
            var lib = Path.Combine(dir, "libraries");
            var win = Directory.Exists(lib)
                ? Directory.EnumerateFiles(lib, "win_args.txt", SearchOption.AllDirectories).FirstOrDefault()
                : null;
            if (win != null)
            {
                psi.ArgumentList.Add("@user_jvm_args.txt");
                psi.ArgumentList.Add("@" + win);
                psi.ArgumentList.Add("nogui");
            }
            else
            {
                var jar = Directory.GetFiles(dir, "forge-*.jar")
                              .FirstOrDefault(x => !x.Contains("installer", StringComparison.OrdinalIgnoreCase))
                          ?? throw new InvalidOperationException("No se encontró el servidor de Forge instalado.");
                psi.ArgumentList.Add($"-Xmx{cfg.RamMb}M");
                psi.ArgumentList.Add("-jar");
                psi.ArgumentList.Add(Path.GetFileName(jar));
                psi.ArgumentList.Add("nogui");
            }
        }

        var p = new Process { StartInfo = psi, EnableRaisingEvents = true };
        p.OutputDataReceived += (_, e) => { if (e.Data != null) Line?.Invoke(e.Data); };
        p.ErrorDataReceived += (_, e) => { if (e.Data != null) Line?.Invoke(e.Data); };
        p.Exited += (_, _) =>
        {
            Line?.Invoke("[El servidor se detuvo]");
            Stopped?.Invoke();
        };
        p.Start();
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();
        _proc = p;
    }

    public void Send(string command)
    {
        if (!Running) return;
        try { _proc!.StandardInput.WriteLine(command); } catch { }
    }

    /// <summary>Pide al servidor que guarde y se cierre; si no responde en unos segundos, lo fuerza.</summary>
    public void Stop(int waitMs = 15000)
    {
        var p = _proc;
        if (p == null) return;
        try
        {
            if (!p.HasExited)
            {
                try { p.StandardInput.WriteLine("stop"); } catch { }
                if (!p.WaitForExit(waitMs)) p.Kill(true);
            }
        }
        catch { }
    }

    public Task StopAsync() => Task.Run(() => Stop());

    // ------------------------------------------------------------ instalación
    static async Task EnsureInstalledAsync(InstanceConfig inst, string dir, string java, Action<string> log)
    {
        var marker = Path.Combine(dir, "obsyd-server.txt");
        var stamp = $"{inst.McVersion}|{inst.Loader}|{inst.LoaderVersion}";
        if (File.Exists(marker) && File.ReadAllText(marker) == stamp) return;

        if (string.IsNullOrEmpty(inst.LoaderVersion))
            throw new InvalidOperationException(
                "Inicia el perfil al menos una vez (botón Jugar) para que se fije la versión del loader.");

        // restos de otra versión
        try { var lib = Path.Combine(dir, "libraries"); if (Directory.Exists(lib)) Directory.Delete(lib, true); } catch { }
        foreach (var j in Directory.GetFiles(dir, "*.jar")) { try { File.Delete(j); } catch { } }

        var mc = inst.McVersion;
        var lv = inst.LoaderVersion;

        if (inst.Loader == "fabric")
        {
            log("Descargando el servidor de Fabric...");
            using var d = await Http.GetJsonAsync("https://meta.fabricmc.net/v2/versions/installer");
            string? iv = null;
            foreach (var e in d.RootElement.EnumerateArray())
                if (e.GetProperty("stable").GetBoolean()) { iv = e.GetProperty("version").GetString(); break; }
            if (iv == null) throw new InvalidOperationException("No se pudo obtener el instalador de Fabric.");
            await Http.DownloadAsync($"https://meta.fabricmc.net/v2/versions/loader/{mc}/{lv}/{iv}/server/jar",
                Path.Combine(dir, "fabric-server-launch.jar"), null);
        }
        else
        {
            string url;
            if (inst.Loader == "forge")
                url = $"https://maven.minecraftforge.net/net/minecraftforge/forge/{mc}-{lv}/forge-{mc}-{lv}-installer.jar";
            else if (mc == "1.20.1")
                url = $"https://maven.neoforged.net/releases/net/neoforged/forge/{lv}/forge-{lv}-installer.jar";
            else
                url = $"https://maven.neoforged.net/releases/net/neoforged/neoforge/{lv}/neoforge-{lv}-installer.jar";

            log($"Descargando el instalador de {inst.Loader} {lv}...");
            var jar = Path.Combine(dir, "installer.jar");
            await Http.DownloadAsync(url, jar, null);

            log($"Instalando el servidor de {inst.Loader} (puede tardar varios minutos)...");
            var psi = new ProcessStartInfo(java)
            {
                WorkingDirectory = dir,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            psi.ArgumentList.Add("-jar");
            psi.ArgumentList.Add("installer.jar");
            psi.ArgumentList.Add("--installServer");
            using var proc = Process.Start(psi) ?? throw new InvalidOperationException("No se pudo ejecutar Java.");
            var outT = proc.StandardOutput.ReadToEndAsync();
            var errT = proc.StandardError.ReadToEndAsync();
            await proc.WaitForExitAsync();
            var output = (await errT) + (await outT);
            if (proc.ExitCode != 0)
                throw new InvalidOperationException("El instalador del servidor falló:\n" +
                    string.Join("\n", output.Split('\n').TakeLast(12)));
            try { File.Delete(jar); } catch { }
        }
        File.WriteAllText(marker, stamp);
    }

    static void SyncMods(InstanceConfig inst, string dir)
    {
        var src = Path.Combine(AppPaths.InstanceDir(inst.Name), "mods");
        var dst = Path.Combine(dir, "mods");
        Directory.CreateDirectory(dst);
        var names = Directory.Exists(src)
            ? Directory.GetFiles(src, "*.jar").Select(f => Path.GetFileName(f)).ToHashSet()
            : new HashSet<string>();

        foreach (var f in Directory.GetFiles(dst, "*.jar"))
            if (!names.Contains(Path.GetFileName(f))) { try { File.Delete(f); } catch { } }

        foreach (var name in names)
        {
            var from = Path.Combine(src, name);
            var to = Path.Combine(dst, name);
            if (!File.Exists(to) || new FileInfo(to).Length != new FileInfo(from).Length)
                File.Copy(from, to, true);
        }

        // la configuración de los mods se copia una sola vez
        var cfgSrc = Path.Combine(AppPaths.InstanceDir(inst.Name), "config");
        var cfgDst = Path.Combine(dir, "config");
        if (Directory.Exists(cfgSrc) && !Directory.Exists(cfgDst)) ProfileIO.CopyDir(cfgSrc, cfgDst);
    }

    static void SetProps(string file, Dictionary<string, string> set)
    {
        var lines = File.Exists(file) ? File.ReadAllLines(file).ToList() : new List<string>();
        foreach (var (k, v) in set)
        {
            int idx = lines.FindIndex(l => l.StartsWith(k + "="));
            if (idx >= 0) lines[idx] = $"{k}={v}"; else lines.Add($"{k}={v}");
        }
        File.WriteAllLines(file, lines);
    }
}
