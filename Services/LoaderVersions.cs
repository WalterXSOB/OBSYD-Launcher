using System.Xml.Linq;

namespace MiLauncher;

/// <summary>Lista las versiones disponibles de cada loader para una versión de Minecraft (más nuevas primero).</summary>
public static class LoaderVersions
{
    public static async Task<List<string>> ListAsync(string mc, string loader)
    {
        var list = new List<string>();
        switch (loader)
        {
            case "fabric":
            {
                using var d = await Http.GetJsonAsync($"https://meta.fabricmc.net/v2/versions/loader/{mc}");
                foreach (var e in d.RootElement.EnumerateArray())
                    list.Add(e.GetProperty("loader").GetProperty("version").GetString()!);
                break;
            }
            case "forge":
            {
                var xml = await Http.Client.GetStringAsync(
                    "https://maven.minecraftforge.net/net/minecraftforge/forge/maven-metadata.xml");
                var doc = XDocument.Parse(xml);
                foreach (var v in doc.Descendants("version"))
                {
                    var s = v.Value;
                    if (s.StartsWith(mc + "-")) list.Add(s[(mc.Length + 1)..]);
                }
                list.Reverse();
                break;
            }
            case "neoforge":
            {
                bool legacy = mc == "1.20.1"; // NeoForge 1.20.1 vive en el artefacto antiguo "forge"
                var artifact = legacy ? "forge" : "neoforge";
                using var d = await Http.GetJsonAsync(
                    $"https://maven.neoforged.net/api/maven/versions/releases/net/neoforged/{artifact}");
                var all = d.RootElement.GetProperty("versions").EnumerateArray().Select(x => x.GetString()!).ToList();
                string prefix;
                if (legacy) prefix = "1.20.1-";
                else
                {
                    var p = mc.Split('.');
                    if (p.Length < 2) break;
                    prefix = $"{p[1]}.{(p.Length > 2 ? p[2] : "0")}.";
                }
                list.AddRange(all.Where(x => x.StartsWith(prefix)));
                list.Reverse();
                break;
            }
        }
        return list.Take(60).ToList();
    }
}
