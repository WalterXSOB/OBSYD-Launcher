namespace MiLauncher;

public static class MojangVersions
{
    public static async Task<List<McVersion>> GetAsync(bool snapshots = false)
    {
        using var doc = await Http.GetJsonAsync("https://piston-meta.mojang.com/mc/game/version_manifest_v2.json");
        var list = new List<McVersion>();
        foreach (var v in doc.RootElement.GetProperty("versions").EnumerateArray())
        {
            var type = v.GetProperty("type").GetString() ?? "";
            if (type == "release" || (snapshots && type == "snapshot"))
                list.Add(new McVersion(v.GetProperty("id").GetString()!, type));
        }
        return list;
    }
}
