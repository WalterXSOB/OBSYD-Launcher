using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace MiLauncher;

public static class AppPaths
{
    public static string Root { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MiLauncher");

    /// <summary>Assets, libraries, versions y runtime compartidos entre perfiles.</summary>
    public static string Shared => Path.Combine(Root, "shared");

    public static string Instances => Path.Combine(Root, "instances");

    public static string InstanceDir(string name) => Path.Combine(Instances, name);
}

public class AppConfig
{
    public string AccountKind { get; set; } = "offline"; // "microsoft" | "offline"
    public string OfflineName { get; set; } = "Jugador";
    public string LastInstance { get; set; } = "";
    public int RamMb { get; set; } = 4096;
    public string JavaPath { get; set; } = "";
    public string CurseForgeKey { get; set; } = "";
    public List<ServerEntry> Servers { get; set; } = new();
    /// <summary>Mundos que yo hospedo: mi launcher sirve su lista de mods a mis amigos.</summary>
    public List<HostedWorld> Hosted { get; set; } = new();
    /// <summary>Puerto TCP donde mi launcher comparte la lista de mods.</summary>
    public int SyncPort { get; set; } = 25580;
    public bool AutoBackup { get; set; }
    public string Theme { get; set; } = "End (morado)";
    public string BackgroundFile { get; set; } = "";
    public double BackgroundDim { get; set; } = 0.8;
    public bool EulaAccepted { get; set; }
    public long TotalPlaySeconds { get; set; }
    public Dictionary<string, long> PlaySeconds { get; set; } = new();

    static readonly JsonSerializerOptions Opt = new() { WriteIndented = true };
    static string ConfigFile => Path.Combine(AppPaths.Root, "config.json");

    public static AppConfig Load()
    {
        try { return JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(ConfigFile)) ?? new(); }
        catch { return new(); }
    }

    public void Save()
    {
        Directory.CreateDirectory(AppPaths.Root);
        File.WriteAllText(ConfigFile, JsonSerializer.Serialize(this, Opt));
    }
}

public class InstanceConfig
{
    public string Name { get; set; } = "";
    public string McVersion { get; set; } = "";
    /// <summary>vanilla | fabric | forge | neoforge</summary>
    public string Loader { get; set; } = "vanilla";
    public string LoaderVersion { get; set; } = "";
    /// <summary>Id de versión que se lanza (carpeta dentro de versions/).</summary>
    public string VersionId { get; set; } = "";
    /// <summary>Grupo visual en la pantalla de perfiles (vacío = sin grupo).</summary>
    public string Group { get; set; } = "";
    /// <summary>Nombre del archivo de imagen del perfil (png, jpg o gif) dentro de la carpeta del perfil.</summary>
    public string Icon { get; set; } = "";
    /// <summary>Encuadre de la imagen: zoom (1 = ajustada), posición horizontal y vertical (-1..1).</summary>
    public double IconZoom { get; set; } = 1.0;
    public double IconX { get; set; }
    public double IconY { get; set; }

    public override string ToString() => Name;
}

public class ManifestFile
{
    public string Name { get; set; } = "";
    public string FileName { get; set; } = "";
    public string Url { get; set; } = "";
    public string Sha1 { get; set; } = "";
    /// <summary>modrinth | curseforge</summary>
    public string Source { get; set; } = "";
    /// <summary>mod | shader</summary>
    public string Kind { get; set; } = "mod";
    /// <summary>"server" si lo instaló la sincronización de un servidor.</summary>
    public string Origin { get; set; } = "";
}

public class ServerManifest
{
    public string Name { get; set; } = "";
    public string Address { get; set; } = "";
    public string McVersion { get; set; } = "";
    public string Loader { get; set; } = "";
    public string LoaderVersion { get; set; } = "";
    public long Revision { get; set; }
    public List<ManifestFile> Mods { get; set; } = new();
    public List<ManifestFile> Shaders { get; set; } = new();
    /// <summary>Archivos que el anfitrión tiene pero no se encontraron en Modrinth.</summary>
    public List<string> Unresolved { get; set; } = new();
}

/// <summary>Mundo que yo hospedo y publico (mi launcher sirve su lista de mods).</summary>
public class HostedWorld
{
    public string Name { get; set; } = "";
    public string Address { get; set; } = "";
    /// <summary>Perfil del launcher cuyos mods se publican.</summary>
    public string Instance { get; set; } = "";
}

public class ServerEntry
{
    public string Name { get; set; } = "";
    public string Address { get; set; } = "";
    /// <summary>Código MILC1:... o enlace http(s) a un manifiesto.</summary>
    public string Source { get; set; } = "";
    public ServerManifest? Manifest { get; set; }
    /// <summary>Si el amigo la fija, se usa en vez de la dirección del anfitrión (el puerto de LAN cambia en cada partida).</summary>
    public string AddrOverride { get; set; } = "";

    [JsonIgnore] public bool IsUrl => Source.StartsWith("http://") || Source.StartsWith("https://");
    [JsonIgnore] public string StatusText { get; set; } = "Sin revisar";
    [JsonIgnore] public string McInfo => Manifest?.McVersion ?? "—";
    [JsonIgnore] public string LoaderInfo => Manifest == null ? "—" : $"{Manifest.Loader} {Manifest.LoaderVersion}";
    [JsonIgnore] public string ModsInfo => Manifest == null ? "—" : $"{Manifest.Mods.Count} mods, {Manifest.Shaders.Count} shaders";
}

public class SearchHit
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public string Downloads { get; set; } = "";
    public string Author { get; set; } = "";
    public string IconUrl { get; set; } = "";
    public string Categories { get; set; } = "";
    public string DownloadsText => Downloads == "" ? "" : "⬇ " + Downloads;
    public string AuthorText => Author == "" ? "" : "por " + Author;
    /// <summary>modrinth | curseforge</summary>
    public string Source { get; set; } = "";
    public string SourceLabel => Source == "curseforge" ? "CurseForge" : "Modrinth";
    public string Kind { get; set; } = "mod";
}

public record SearchPage(List<SearchHit> Hits, int Total);
public record McVersion(string Id, string Type);
public record Resolved(ManifestFile File, List<string> Deps);


public class LocalMod
{
    public string Display { get; set; } = "";
    public string FullPath { get; set; } = "";
    public string Kind { get; set; } = "mod";
}

/// <summary>Icono de perfil (estilo Prism): icono grande y nombre debajo.</summary>
public class ProfileTile : INotifyPropertyChanged
{
    public InstanceConfig? Inst { get; set; }
    public string ModsText { get; set; } = "";
    bool _selected;
    public bool Selected
    {
        get => _selected;
        set { _selected = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Selected))); }
    }
    public event PropertyChangedEventHandler? PropertyChanged;

    public string Name => Inst?.Name ?? "";
    public string Sub => Inst == null ? "" : $"Minecraft {Inst.McVersion}";
    public string LoaderText => Inst == null ? "" : Inst.Loader == "vanilla" ? "Vanilla"
        : char.ToUpper(Inst.Loader[0]) + Inst.Loader[1..] + (string.IsNullOrEmpty(Inst.LoaderVersion) ? "" : " " + Inst.LoaderVersion);
    ImageSource? _img;
    bool _imgLoaded;
    /// <summary>Imagen personalizada del perfil (null si no tiene).</summary>
    public ImageSource? Image
    {
        get
        {
            if (!_imgLoaded) { _img = LoadIcon(Inst); _imgLoaded = true; }
            return _img;
        }
    }
    public Visibility ImageVis => Image != null ? Visibility.Visible : Visibility.Collapsed;
    public Visibility EmojiVis => Image != null ? Visibility.Collapsed : Visibility.Visible;

    public double CropZoom => Inst?.IconZoom ?? 1.0;
    public double CropX => Inst?.IconX ?? 0.0;
    public double CropY => Inst?.IconY ?? 0.0;

    public static ImageSource? LoadIcon(InstanceConfig? i)
    {
        if (i == null || string.IsNullOrEmpty(i.Icon)) return null;
        return LoadFile(Path.Combine(AppPaths.InstanceDir(i.Name), i.Icon));
    }

    public static ImageSource? LoadFile(string p)
    {
        try
        {
            if (!File.Exists(p)) return null;
            var b = new BitmapImage();
            b.BeginInit();
            b.CacheOption = BitmapCacheOption.OnLoad;
            b.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
            b.UriSource = new Uri(p);
            b.EndInit();
            return b;
        }
        catch { return null; }
    }

    public string Icon => Inst?.Loader switch { "fabric" => "🧵", "forge" => "⚒", "neoforge" => "🦊", _ => "🌱" };
    public Brush Accent => Gradient(Inst?.Loader);

    static Brush Gradient(string? loader)
    {
        var (a, b) = loader switch
        {
            "forge" => ("#C2601F", "#6B2D12"),
            "fabric" => ("#6B8FC7", "#2E4468"),
            "neoforge" => ("#E0902F", "#8A4A12"),
            _ => ("#3FAE68", "#1F5A35")
        };
        var br = new LinearGradientBrush((Color)ColorConverter.ConvertFromString(a)!,
            (Color)ColorConverter.ConvertFromString(b)!, 45);
        br.Freeze();
        return br;
    }
}

public class ProfileGroup
{
    public string Name { get; set; } = "";
    public List<ProfileTile> Tiles { get; set; } = new();
}
