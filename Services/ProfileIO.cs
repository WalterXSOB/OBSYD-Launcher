using System.IO.Compression;
using System.Text.Json;

namespace MiLauncher;

/// <summary>Copiar, exportar e importar perfiles, y copias de seguridad de mundos.</summary>
public static class ProfileIO
{
    static readonly string[] Dirs = { "mods", "config", "shaderpacks", "resourcepacks", "defaultconfigs", "kubejs", "scripts" };
    static readonly string[] Files = { "options.txt", "servers.dat", "installed.json" };
    const string MetaName = "obsyd-profile.json";

    public static string UniqueName(string baseName)
    {
        var name = baseName;
        int n = 2;
        while (Directory.Exists(AppPaths.InstanceDir(name))) name = $"{baseName}-{n++}";
        return name;
    }

    public static void CopyDir(string from, string to)
    {
        if (!Directory.Exists(from)) return;
        Directory.CreateDirectory(to);
        foreach (var f in Directory.GetFiles(from))
        {
            try { File.Copy(f, Path.Combine(to, Path.GetFileName(f)), true); } catch { }
        }
        foreach (var d in Directory.GetDirectories(from))
            CopyDir(d, Path.Combine(to, Path.GetFileName(d)));
    }

    static IEnumerable<string> Folders(bool withWorlds) => withWorlds ? Dirs.Append("saves") : Dirs;

    public static InstanceConfig Copy(InstanceConfig src, string newName, bool withWorlds)
    {
        var name = UniqueName(InstanceService.SafeName(newName));
        var from = AppPaths.InstanceDir(src.Name);
        var to = AppPaths.InstanceDir(name);
        Directory.CreateDirectory(to);
        foreach (var d in Folders(withWorlds)) CopyDir(Path.Combine(from, d), Path.Combine(to, d));
        foreach (var f in Files)
        {
            var p = Path.Combine(from, f);
            if (File.Exists(p)) File.Copy(p, Path.Combine(to, f), true);
        }
        if (!string.IsNullOrEmpty(src.Icon))
        {
            var ip = Path.Combine(from, src.Icon);
            if (File.Exists(ip)) File.Copy(ip, Path.Combine(to, src.Icon), true);
        }
        var inst = new InstanceConfig
        {
            Name = name, McVersion = src.McVersion, Loader = src.Loader,
            LoaderVersion = src.LoaderVersion, VersionId = src.VersionId, Group = src.Group, Icon = src.Icon,
            IconZoom = src.IconZoom, IconX = src.IconX, IconY = src.IconY
        };
        InstanceService.Save(inst);
        return inst;
    }

    public static void Export(InstanceConfig inst, string zipPath, bool withWorlds)
    {
        if (File.Exists(zipPath)) File.Delete(zipPath);
        using var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create);

        var meta = new InstanceConfig
        {
            Name = inst.Name, McVersion = inst.McVersion, Loader = inst.Loader,
            LoaderVersion = inst.LoaderVersion, VersionId = "", Group = inst.Group, Icon = inst.Icon,
            IconZoom = inst.IconZoom, IconX = inst.IconX, IconY = inst.IconY
        };
        var e = zip.CreateEntry(MetaName);
        using (var w = new StreamWriter(e.Open())) w.Write(JsonSerializer.Serialize(meta));

        var root = AppPaths.InstanceDir(inst.Name);
        foreach (var d in Folders(withWorlds))
        {
            var path = Path.Combine(root, d);
            if (!Directory.Exists(path)) continue;
            foreach (var file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
                AddFile(zip, root, file);
        }
        foreach (var f in Files)
        {
            var p = Path.Combine(root, f);
            if (File.Exists(p)) AddFile(zip, root, p);
        }
        if (!string.IsNullOrEmpty(inst.Icon))
        {
            var ip = Path.Combine(root, inst.Icon);
            if (File.Exists(ip)) AddFile(zip, root, ip);
        }
    }

    /// <summary>Pone (o quita, si source es null) la imagen del perfil. Acepta png, jpg, gif y bmp.</summary>
    public static void SetIcon(InstanceConfig inst, string? source, CropResult? crop = null)
    {
        var dir = AppPaths.InstanceDir(inst.Name);
        var old = inst.Icon;
        if (string.IsNullOrEmpty(source)) inst.Icon = "";
        else
        {
            var ext = Path.GetExtension(source).ToLowerInvariant();
            if (ext is not (".png" or ".jpg" or ".jpeg" or ".gif" or ".bmp"))
                throw new InvalidOperationException("Usa una imagen PNG, JPG, GIF o BMP.");
            if (new FileInfo(source).Length > 25 * 1024 * 1024)
                throw new InvalidOperationException("La imagen pesa más de 25 MB. Usa una más liviana.");
            Directory.CreateDirectory(dir);
            var name = $"icon-{DateTime.Now:yyyyMMddHHmmssfff}{ext}";
            File.Copy(source, Path.Combine(dir, name), true);
            inst.Icon = name;
        }
        inst.IconZoom = crop?.Zoom ?? 1.0;
        inst.IconX = crop?.X ?? 0.0;
        inst.IconY = crop?.Y ?? 0.0;
        InstanceService.Save(inst);
        if (!string.IsNullOrEmpty(old) && old != inst.Icon)
        {
            try { File.Delete(Path.Combine(dir, old)); } catch { }
        }
    }

    static void AddFile(ZipArchive zip, string root, string file)
    {
        var rel = Path.GetRelativePath(root, file).Replace('\\', '/');
        try { zip.CreateEntryFromFile(file, rel, CompressionLevel.Optimal); } catch { /* archivo en uso */ }
    }

    public static InstanceConfig Import(string zipPath)
    {
        using var zip = ZipFile.OpenRead(zipPath);
        var meta = zip.GetEntry(MetaName) ?? throw new InvalidOperationException("Este archivo no es un perfil de OBSYD.");
        InstanceConfig? i;
        using (var r = new StreamReader(meta.Open())) i = JsonSerializer.Deserialize<InstanceConfig>(r.ReadToEnd());
        if (i == null || string.IsNullOrEmpty(i.McVersion)) throw new InvalidOperationException("El perfil está dañado.");

        var name = UniqueName(InstanceService.SafeName(i.Name));
        var dir = AppPaths.InstanceDir(name);
        Directory.CreateDirectory(dir);
        var full = Path.GetFullPath(dir) + Path.DirectorySeparatorChar;

        foreach (var e in zip.Entries)
        {
            if (e.FullName == MetaName || e.FullName.EndsWith("/")) continue;
            var dest = Path.GetFullPath(Path.Combine(dir, e.FullName));
            if (!dest.StartsWith(full, StringComparison.OrdinalIgnoreCase)) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            e.ExtractToFile(dest, true);
        }
        i.Name = name;
        i.VersionId = "";
        InstanceService.Save(i);
        return i;
    }
}

public static class Backups
{
    /// <summary>Guarda un .zip con los mundos del perfil. Devuelve la ruta, o null si no hay mundos.</summary>
    public static string? BackupSaves(InstanceConfig inst, int keep = 5)
    {
        var dir = AppPaths.InstanceDir(inst.Name);
        var saves = Path.Combine(dir, "saves");
        if (!Directory.Exists(saves) || !Directory.EnumerateFileSystemEntries(saves).Any()) return null;

        var bdir = Path.Combine(dir, "backups");
        Directory.CreateDirectory(bdir);
        var zip = Path.Combine(bdir, $"saves-{DateTime.Now:yyyyMMdd-HHmmss}.zip");
        ZipFile.CreateFromDirectory(saves, zip, CompressionLevel.Fastest, false);

        foreach (var old in new DirectoryInfo(bdir).GetFiles("saves-*.zip").OrderByDescending(f => f.CreationTime).Skip(keep))
        {
            try { old.Delete(); } catch { }
        }
        return zip;
    }
}
