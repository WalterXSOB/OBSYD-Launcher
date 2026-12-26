using System.Net;
using System.Net.Sockets;
using System.Text;

namespace MiLauncher;

/// <summary>
/// Servidor HTTP mínimo que vive dentro del launcher del anfitrión. Entrega, en vivo, la lista de
/// mods de cada mundo que hospeda y los archivos que no existen en Modrinth. No usa servicios
/// externos: los amigos se conectan directo a la IP del anfitrión (LAN, Radmin, IP pública…).
/// Rutas:  /            → lista de mundos
///         /{mundo}     → código MILC1 con los mods actuales
///         /{mundo}/f/{mod|shader}/{archivo} → el archivo
/// </summary>
public sealed class SyncServer
{
    readonly AppConfig _cfg;
    TcpListener? _listener;
    readonly Dictionary<string, (string Fingerprint, string Code)> _cache = new();
    readonly SemaphoreSlim _buildLock = new(1, 1);

    public string? Error { get; private set; }
    public bool Running => _listener != null;

    public SyncServer(AppConfig cfg) => _cfg = cfg;

    public bool Start()
    {
        if (_listener != null) return true;
        try
        {
            var l = new TcpListener(IPAddress.Any, _cfg.SyncPort);
            l.Start();
            _listener = l;
            Error = null;
            _ = Task.Run(() => AcceptLoop(l));
            return true;
        }
        catch (Exception ex)
        {
            Error = ex.Message;
            _listener = null;
            return false;
        }
    }

    public void Stop()
    {
        try { _listener?.Stop(); } catch { }
        _listener = null;
    }

    async Task AcceptLoop(TcpListener l)
    {
        while (true)
        {
            TcpClient c;
            try { c = await l.AcceptTcpClientAsync(); }
            catch { return; }
            _ = Task.Run(() => HandleAsync(c));
        }
    }

    // ------------------------------------------------------------ mundos
    public static string SelfBase(HostedWorld w, int port) => $"http://{w.Address.Split(':')[0]}:{port}";

    static InstanceConfig? FindInstance(HostedWorld w) => InstanceService.All().FirstOrDefault(i => i.Name == w.Instance);

    static string Fingerprint(HostedWorld w, InstanceConfig inst)
    {
        var dir = AppPaths.InstanceDir(inst.Name);
        var sb = new StringBuilder();
        sb.Append(w.Address).Append('|').Append(inst.McVersion).Append('|').Append(inst.Loader).Append('|').Append(inst.LoaderVersion);
        foreach (var (sub, pat) in new[] { ("mods", "*.jar"), ("shaderpacks", "*.zip") })
        {
            var d = Path.Combine(dir, sub);
            if (!Directory.Exists(d)) continue;
            foreach (var f in new DirectoryInfo(d).GetFiles(pat).OrderBy(x => x.Name))
                sb.Append('|').Append(f.Name).Append(':').Append(f.Length).Append(':').Append(f.LastWriteTimeUtc.Ticks);
        }
        return sb.ToString();
    }

    /// <summary>Código MILC1 con los mods actuales del mundo (se recalcula solo si cambió algo).</summary>
    public async Task<string> GetCodeAsync(HostedWorld w)
    {
        var inst = FindInstance(w) ?? throw new InvalidOperationException($"El perfil «{w.Instance}» ya no existe.");
        var fp = Fingerprint(w, inst);
        await _buildLock.WaitAsync();
        try
        {
            if (_cache.TryGetValue(w.Name, out var c) && c.Fingerprint == fp) return c.Code;
            var m = await ServerSync.BuildAsync(inst, w.Name, w.Address, SelfBase(w, _cfg.SyncPort));
            var code = ServerSync.Encode(m);
            _cache[w.Name] = (fp, code);
            return code;
        }
        finally { _buildLock.Release(); }
    }

    // ------------------------------------------------------------ HTTP
    static async Task<string> ReadHeadAsync(NetworkStream stream)
    {
        var buf = new byte[8192];
        int len = 0;
        while (len < buf.Length)
        {
            int n = await stream.ReadAsync(buf.AsMemory(len, buf.Length - len));
            if (n == 0) break;
            len += n;
            if (Encoding.ASCII.GetString(buf, 0, len).Contains("\r\n\r\n")) break;
        }
        return Encoding.ASCII.GetString(buf, 0, len);
    }

    static async Task SendAsync(NetworkStream stream, int status, string type, byte[] body)
    {
        var reason = status switch { 200 => "OK", 404 => "Not Found", 405 => "Method Not Allowed", _ => "Error" };
        var head = $"HTTP/1.1 {status} {reason}\r\nContent-Type: {type}\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(head));
        await stream.WriteAsync(body);
    }

    static Task SendTextAsync(NetworkStream stream, int status, string text) =>
        SendAsync(stream, status, "text/plain; charset=utf-8", Encoding.UTF8.GetBytes(text));

    async Task HandleAsync(TcpClient client)
    {
        NetworkStream? stream = null;
        try
        {
            client.ReceiveTimeout = 10000;
            client.SendTimeout = 60000;
            stream = client.GetStream();
            var head = await ReadHeadAsync(stream);
            var line = head.Split("\r\n")[0].Split(' ');
            if (line.Length < 2 || line[0] != "GET") { await SendTextAsync(stream, 405, "Metodo no permitido"); return; }

            var path = line[1].Split('?')[0];
            var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries).Select(Uri.UnescapeDataString).ToArray();
            var worlds = _cfg.Hosted.ToList();

            if (parts.Length == 0)
            {
                await SendTextAsync(stream, 200, "OBSYD Launcher\n" + string.Join("\n", worlds.Select(w => w.Name)));
                return;
            }

            var world = worlds.FirstOrDefault(w => string.Equals(w.Name, parts[0], StringComparison.OrdinalIgnoreCase));
            if (world == null) { await SendTextAsync(stream, 404, "Mundo no encontrado"); return; }

            if (parts.Length == 1)
            {
                await SendTextAsync(stream, 200, await GetCodeAsync(world));
                return;
            }

            // /{mundo}/f/{kind}/{archivo}
            if (parts.Length == 4 && parts[1] == "f" && (parts[2] == "mod" || parts[2] == "shader"))
            {
                var file = parts[3];
                var ext = Path.GetExtension(file).ToLowerInvariant();
                if (file != Path.GetFileName(file) || (ext != ".jar" && ext != ".zip"))
                {
                    await SendTextAsync(stream, 404, "Archivo no válido");
                    return;
                }
                var inst = FindInstance(world);
                var full = inst == null ? "" : Path.Combine(AppPaths.InstanceDir(inst.Name),
                    parts[2] == "shader" ? "shaderpacks" : "mods", file);
                if (!File.Exists(full)) { await SendTextAsync(stream, 404, "Archivo no encontrado"); return; }

                await using var fs = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                var h = $"HTTP/1.1 200 OK\r\nContent-Type: application/octet-stream\r\nContent-Length: {fs.Length}\r\nConnection: close\r\n\r\n";
                await stream.WriteAsync(Encoding.ASCII.GetBytes(h));
                await fs.CopyToAsync(stream);
                return;
            }

            await SendTextAsync(stream, 404, "Ruta no encontrada");
        }
        catch (Exception ex)
        {
            // Si el anfitrión no pudo armar la lista (p. ej. perfil sin loader fijado), se lo decimos al amigo.
            try { if (stream != null) await SendAsync(stream, 500, "text/plain; charset=utf-8", Encoding.UTF8.GetBytes(ex.Message)); }
            catch { /* conexión cortada por el cliente */ }
        }
        finally { client.Dispose(); }
    }
}
