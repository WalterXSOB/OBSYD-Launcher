using System.Windows;
using System.Windows.Media;

namespace MiLauncher;

/// <summary>Temas de color: reemplaza los pinceles del diccionario de la aplicación (la interfaz usa DynamicResource).</summary>
public static class Themes
{
    static readonly string[] Keys =
    {
        "BgBrush", "SidebarBrush", "SurfaceBrush", "Surface2Brush", "LineBrush", "TextBrush", "MutedBrush",
        "AccentBrush", "AccentHoverBrush", "OnAccentBrush", "AccentDeepBrush", "AccentDimBrush",
        "ChipBrush", "Chip2Brush", "HoverBrush", "TintBrush", "SoftTextBrush", "FaintBrush", "ScrollBrush"
    };

    // 19 pinceles (en el orden de Keys) + 2 colores del degradado del encabezado
    static readonly Dictionary<string, string[]> Palettes = new()
    {
        ["End (morado)"] = new[]
        {
            "#0A0712", "#06040C", "#130E21", "#1D1533", "#31254F", "#EEE8FA", "#B5AACF",
            "#B26BFF", "#C890FF", "#FFFFFF", "#7C3AED", "#24133F",
            "#2A1B4A", "#2D2050", "#1A1230", "#D2A8FF", "#BDB1D8", "#7A6C9E", "#4A3A6E",
            "#4A1A8C", "#140B2E"
        },
        ["Nether (rojo)"] = new[]
        {
            "#120808", "#0C0505", "#1E1010", "#2A1717", "#4A2525", "#F7E9E6", "#D0B0AA",
            "#FF6B3D", "#FF8A63", "#FFFFFF", "#D6401F", "#3A1710",
            "#3A1B14", "#4A2218", "#251212", "#FFB199", "#D9B5AD", "#A57A70", "#5E3030",
            "#7A1F10", "#2A0A07"
        },
        ["Bosque (verde)"] = new[]
        {
            "#08110C", "#050B07", "#101C15", "#17271E", "#243D2F", "#E6F3EA", "#A9C7B5",
            "#3DD68C", "#5CE8A3", "#06210F", "#1FA968", "#123324",
            "#173A2A", "#1D4833", "#0F1D15", "#9BE8C0", "#B5D3C2", "#7FA38E", "#2E5440",
            "#1F6B4A", "#0B2A1C"
        },
        ["Océano (azul)"] = new[]
        {
            "#080E18", "#050A12", "#0F1A2B", "#162540", "#25395C", "#E6EEFA", "#A9BCDB",
            "#4DA3FF", "#7DBBFF", "#04142A", "#2B7DE0", "#10294A",
            "#14335C", "#1A3F70", "#0E1B30", "#A8D0FF", "#B3C6E3", "#7B93B8", "#2D4C7E",
            "#1D5BA8", "#0A1E3D"
        },
        ["Claro"] = new[]
        {
            "#F4F1FA", "#E9E4F5", "#FFFFFF", "#EEE9F8", "#D6CCEA", "#1E1630", "#6B5F8A",
            "#7C3AED", "#6D28D9", "#FFFFFF", "#6D28D9", "#E4D9FA",
            "#E4D9FA", "#DCCFF7", "#F0EAFB", "#5B21B6", "#4A3F6B", "#8B7FAE", "#C9BCE6",
            "#6D28D9", "#3B1D78"
        }
    };

    public static string[] Names => Palettes.Keys.ToArray();

    public static int IndexOf(string name)
    {
        var i = Array.IndexOf(Names, name);
        return i < 0 ? 0 : i;
    }

    static Color C(string hex) => (Color)ColorConverter.ConvertFromString(hex)!;

    static SolidColorBrush Solid(string hex)
    {
        var b = new SolidColorBrush(C(hex));
        b.Freeze();
        return b;
    }

    static LinearGradientBrush Grad(string a, string b, Point start, Point end)
    {
        var g = new LinearGradientBrush(C(a), C(b), 0) { StartPoint = start, EndPoint = end };
        g.Freeze();
        return g;
    }

    public static void Apply(string name)
    {
        if (!Palettes.TryGetValue(name, out var p)) p = Palettes["End (morado)"];
        var r = Application.Current.Resources;
        for (int i = 0; i < Keys.Length; i++) r[Keys[i]] = Solid(p[i]);
        r["AccentGradient"] = Grad(p[7], p[10], new Point(0, 0), new Point(1, 0));
        r["HeroGradient"] = Grad(p[19], p[20], new Point(0, 0), new Point(1, 1));
    }
}
