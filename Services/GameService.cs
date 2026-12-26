using System.Diagnostics;
using CmlLib.Core;
using CmlLib.Core.Auth;
using CmlLib.Core.Auth.Microsoft;
using CmlLib.Core.ProcessBuilder;

namespace MiLauncher;

public class AccountService
{
    readonly JELoginHandler _handler = JELoginHandlerBuilder.BuildDefault();

    /// <summary>Login oficial de Microsoft/Xbox (primero intenta la sesión guardada).</summary>
    public async Task<MSession> MicrosoftAsync()
    {
        try { return await _handler.AuthenticateSilently(); }
        catch { return await _handler.Authenticate(); }
    }

    public static MSession Offline(string name) => MSession.CreateOfflineSession(name);
}

public class GameService
{
    static MinecraftLauncher Create(string dir, Action<string, int, int> report)
    {
        var launcher = new MinecraftLauncher(new MinecraftPath(dir));
        launcher.FileProgressChanged += (_, e) =>
            report($"Descargando: {e.Name}", e.ProgressedTasks, e.TotalTasks);
        return launcher;
    }

    /// <summary>Instala lo necesario (Minecraft, Java, loader) y devuelve el proceso listo para iniciar.</summary>
    public async Task<Process> BuildAsync(InstanceConfig inst, MSession session, AppConfig cfg,
        string? server, Action<string, int, int> report)
    {
        var dir = AppPaths.InstanceDir(inst.Name);
        InstanceService.EnsureLinks(dir);

        var opt = new MLaunchOption
        {
            Session = session,
            MaximumRamMb = cfg.RamMb
        };
        if (!string.IsNullOrWhiteSpace(cfg.JavaPath)) opt.JavaPath = cfg.JavaPath;

        if (!string.IsNullOrWhiteSpace(server))
        {
            var parts = server.Trim().Split(':');
            opt.ServerIp = parts[0];
            if (parts.Length > 1 && int.TryParse(parts[1], out var port)) opt.ServerPort = port;
        }

        // Minecraft base (descarga el juego, los assets, Java y los nativos).
        report($"Preparando Minecraft {inst.McVersion}...", 0, 0);
        var baseLauncher = Create(dir, report);
        var vanilla = await baseLauncher.InstallAndBuildProcessAsync(inst.McVersion, opt);

        if (inst.Loader == "vanilla")
        {
            Log(inst, inst.McVersion, vanilla.StartInfo.FileName, vanilla.StartInfo.Arguments);
            report($"Iniciando {inst.McVersion}...", 0, 0);
            return vanilla;
        }

        // Loader (Fabric / Forge / NeoForge)
        var java = await LoaderInstaller.FindJavaAsync(dir, inst.McVersion, cfg.JavaPath, m => report(m, 0, 0));
        var versionId = await LoaderInstaller.EnsureAsync(inst, dir, java, m => report(m, 0, 0));

        report($"Preparando {versionId}...", 0, 0);
        var psi = await ModdedLaunch.BuildAsync(dir, versionId, vanilla.StartInfo.FileName,
            vanilla.StartInfo.Arguments, cfg.RamMb, server, report);
        var args = string.Join(" ", psi.ArgumentList);
        Log(inst, versionId, psi.FileName, args);

        if (!args.Contains(inst.Loader, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException(
                $"El perfil es {inst.Loader}, pero el comando generado no lo incluye (versión «{versionId}»). " +
                $"Revisa {Path.Combine(AppPaths.Root, "last-launch.txt")}.");

        report($"Iniciando {versionId}...", 0, 0);
        return new Process { StartInfo = psi };
    }

    static void Log(InstanceConfig inst, string versionId, string java, string args)
    {
        try
        {
            var dir = AppPaths.InstanceDir(inst.Name);
            Directory.CreateDirectory(AppPaths.Root);
            File.WriteAllText(Path.Combine(AppPaths.Root, "last-launch.txt"),
                $"Perfil: {inst.Name}\nMinecraft: {inst.McVersion}\nLoader: {inst.Loader} {inst.LoaderVersion}\n" +
                $"Version lanzada: {versionId}\n" +
                $"Versions en disco: {string.Join(", ", Directory.GetDirectories(Path.Combine(dir, "versions")).Select(x => Path.GetFileName(x)))}\n" +
                $"Java: {java}\n\nArgumentos:\n{args}\n");
        }
        catch { }
    }
}
