using System.Diagnostics;
using System.Text.Json;

namespace MiLauncher;

public static class InstanceService
{
    // Se comparten entre perfiles (junction de Windows) para no duplicar ~1 GB por perfil.
    static readonly string[] SharedDirs = { "assets", "libraries", "versions", "runtime" };
    static readonly JsonSerializerOptions Opt = new() { WriteIndented = true };

    public static string SafeName(string s)
    {
        var bad = Path.GetInvalidFileNameChars();
        var r = new string(s.Select(c => bad.Contains(c) || c == ' ' ? '-' : c).ToArray()).Trim('-');
        return r.Length == 0 ? "perfil" : r;
    }

    public static List<InstanceConfig> All()
    {
        var list = new List<InstanceConfig>();
        if (!Directory.Exists(AppPaths.Instances)) return list;
        foreach (var dir in Directory.GetDirectories(AppPaths.Instances))
        {
            var f = Path.Combine(dir, "instance.json");
            if (!File.Exists(f)) continue;
            try
            {
                var i = JsonSerializer.Deserialize<InstanceConfig>(File.ReadAllText(f));
                if (i != null) list.Add(i);
            }
            catch { /* perfil dañado, se ignora */ }
        }
        return list.OrderBy(i => i.Name).ToList();
    }

    public static InstanceConfig Create(string name, string mc, string loader)
    {
        var inst = new InstanceConfig { Name = SafeName(name), McVersion = mc, Loader = loader };
        Save(inst);
        return inst;
    }

    public static void Save(InstanceConfig i)
    {
        var dir = AppPaths.InstanceDir(i.Name);
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "instance.json"), JsonSerializer.Serialize(i, Opt));
    }

    /// <summary>Borra el perfil sin tocar los datos compartidos (assets, librerías, versiones, runtime).</summary>
    public static void Delete(string name)
    {
        var dir = AppPaths.InstanceDir(name);
        if (!Directory.Exists(dir)) return;
        foreach (var d in SharedDirs)
        {
            var link = Path.Combine(dir, d);
            try
            {
                if (Directory.Exists(link) &&
                    new DirectoryInfo(link).Attributes.HasFlag(FileAttributes.ReparsePoint))
                    Directory.Delete(link, false); // quita solo el acceso directo (junction)
            }
            catch { }
        }
        Directory.Delete(dir, true);
    }

    public static void EnsureLinks(string instDir)
    {
        Directory.CreateDirectory(instDir);
        foreach (var d in SharedDirs)
        {
            var link = Path.Combine(instDir, d);
            var target = Path.Combine(AppPaths.Shared, d);
            Directory.CreateDirectory(target);
            if (Directory.Exists(link)) continue;
            try
            {
                var psi = new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{target}\"")
                { CreateNoWindow = true, UseShellExecute = false };
                using var p = Process.Start(psi)!;
                p.WaitForExit();
            }
            catch { /* si falla, la carpeta se crea normal (duplicada) */ }
        }
    }
}

public static class InstalledStore
{
    static readonly JsonSerializerOptions Opt = new() { WriteIndented = true };
    static string F(string inst) => Path.Combine(AppPaths.InstanceDir(inst), "installed.json");

    public static List<ManifestFile> Load(string inst)
    {
        try { return JsonSerializer.Deserialize<List<ManifestFile>>(File.ReadAllText(F(inst))) ?? new(); }
        catch { return new(); }
    }

    public static void Save(string inst, List<ManifestFile> list)
    {
        Directory.CreateDirectory(AppPaths.InstanceDir(inst));
        File.WriteAllText(F(inst), JsonSerializer.Serialize(list, Opt));
    }

    public static void Add(string inst, ManifestFile f)
    {
        var l = Load(inst);
        l.RemoveAll(x => x.FileName == f.FileName && x.Kind == f.Kind);
        l.Add(f);
        Save(inst, l);
    }
}
