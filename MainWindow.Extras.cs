using System.Diagnostics;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using WpfAnimatedGif;

namespace MiLauncher;

// Funciones agregadas: servidor propio, actualizaciones, modpacks, perfiles, registro del juego, tiempo jugado.
public partial class MainWindow
{
    readonly ServerHost _srv = new();
    Process? _gameProc;
    StringBuilder _gameLog = new();
    DateTime _gameStart = DateTime.Now;
    bool _killedByUser, _themeReady;

    void CmbTheme_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_themeReady || CmbTheme.SelectedItem is not string name) return;
        Themes.Apply(name);
        _cfg.Theme = name;
        _cfg.Save();
    }

    void InitExtras()
    {
        ChkAutoBackup.IsChecked = _cfg.AutoBackup;
        CmbTheme.ItemsSource = Themes.Names;
        CmbTheme.SelectedIndex = Themes.IndexOf(_cfg.Theme);
        SldDim.Value = _cfg.BackgroundDim is >= 0.4 and <= 1 ? _cfg.BackgroundDim : 0.8;
        _themeReady = true;
        ApplyBackground();

        BtnDiscord.Visibility = Branding.HasDiscord ? Visibility.Visible : Visibility.Collapsed;
        BtnDonate.Visibility = Branding.HasDonate ? Visibility.Visible : Visibility.Collapsed;
        TxtAbout.Text = $"Versión {Branding.Version}. OBSYD Launcher es un proyecto independiente y gratuito, " +
                        "no afiliado a Mojang Studios ni a Microsoft. Minecraft es una marca de Mojang Studios. " +
                        "Compra el juego para apoyar a sus creadores.";
        _ = LoadSponsorAsync();
        _ = CheckUpdateAsync(false);
        UpdatePlaytime();

        _srv.Line += l => Dispatcher.BeginInvoke(() => AppendServerLog(l));
        _srv.Stopped += () => Dispatcher.BeginInvoke(() => SetHostUi(false));

        // acceso directo: OBSYD-Launcher.exe --play "Perfil"
        var args = Environment.GetCommandLineArgs();
        int ix = Array.IndexOf(args, "--play");
        if (ix >= 0 && ix + 1 < args.Length)
        {
            var inst = _instances.FirstOrDefault(i => i.Name == args[ix + 1]);
            if (inst != null) { SelectTile(inst); _ = PlayAsync(inst); }
        }
    }

    // ============================================================ tiempo jugado
    static string FmtTime(long s) => s >= 3600 ? $"{s / 3600} h {(s % 3600) / 60} min" : $"{s / 60} min";

    string PlayedText(string inst) =>
        _cfg.PlaySeconds.TryGetValue(inst, out var s) && s >= 60 ? $"\nJugado: {FmtTime(s)}" : "";

    void AddPlaytime(string inst, long secs)
    {
        if (secs <= 0) return;
        _cfg.TotalPlaySeconds += secs;
        _cfg.PlaySeconds[inst] = (_cfg.PlaySeconds.TryGetValue(inst, out var v) ? v : 0) + secs;
        _cfg.Save();
        UpdatePlaytime();
        UpdateSidePanel();
        UpdateHome();
    }

    void UpdatePlaytime() =>
        TxtPlaytime.Text = _cfg.TotalPlaySeconds >= 60 ? $"⏱ Tiempo total jugado: {FmtTime(_cfg.TotalPlaySeconds)}" : "";

    // ============================================================ registro y cerrar el juego
    void BtnLog_Click(object sender, RoutedEventArgs e) =>
        Dialogs.ShowLog(this, "Registro del juego", () =>
        {
            lock (_gameLog) return _gameLog.Length == 0 ? "Todavía no hay salida. Inicia un perfil y vuelve aquí." : _gameLog.ToString();
        });

    void BtnKill_Click(object sender, RoutedEventArgs e)
    {
        if (_gameProc is { HasExited: false } p)
        {
            if (Msg.Show(this, "¿Cerrar Minecraft a la fuerza? Se perderá lo que no esté guardado.", "Cerrar el juego",
                    MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
            _killedByUser = true;
            try { p.Kill(true); } catch (Exception ex) { Error(ex); }
        }
        else Info("No hay ningún juego abierto desde el launcher.");
    }

    // ============================================================ perfiles: copiar, exportar, importar, acceso directo
    async void BtnCopy_Click(object sender, RoutedEventArgs e)
    {
        var src = Current;
        if (src == null) return;
        var name = Dialogs.Prompt(this, "Copiar perfil", "Nombre del perfil nuevo:", src.Name + "-copia");
        if (string.IsNullOrWhiteSpace(name)) return;
        var worlds = Msg.Show(this, "¿Copiar también los mundos guardados?", "Copiar perfil",
            MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
        try
        {
            Report("Copiando el perfil...", 0, 0);
            var inst = await Task.Run(() => ProfileIO.Copy(src, name.Trim(), worlds));
            Report("Listo", 0, 0); Progress.IsIndeterminate = false;
            RefreshInstances(inst.Name);
        }
        catch (Exception ex) { Progress.IsIndeterminate = false; Error(ex); }
    }

    async void BtnExport_Click(object sender, RoutedEventArgs e)
    {
        var inst = Current;
        if (inst == null) return;
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            FileName = inst.Name + ".obsyd", Filter = "Perfil OBSYD (*.obsyd)|*.obsyd", DefaultExt = ".obsyd"
        };
        if (dlg.ShowDialog(this) != true) return;
        var worlds = Msg.Show(this, "¿Incluir también los mundos? (el archivo puede pesar mucho más)", "Exportar perfil",
            MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
        try
        {
            Report("Exportando el perfil...", 0, 0);
            await Task.Run(() => ProfileIO.Export(inst, dlg.FileName, worlds));
            Report("Listo", 0, 0); Progress.IsIndeterminate = false;
            Info("Perfil exportado. Tu amigo lo abre con «📥 Importar» en su OBSYD Launcher.");
        }
        catch (Exception ex) { Progress.IsIndeterminate = false; Error(ex); }
    }

    async void BtnImport_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Filter = "Perfil OBSYD (*.obsyd)|*.obsyd|Todos los archivos|*.*" };
        if (dlg.ShowDialog(this) != true) return;
        try
        {
            Report("Importando el perfil...", 0, 0);
            var inst = await Task.Run(() => ProfileIO.Import(dlg.FileName));
            Report("Listo", 0, 0); Progress.IsIndeterminate = false;
            RefreshInstances(inst.Name);
            Info($"Perfil «{inst.Name}» importado. Al pulsar Jugar se instalará su loader si hace falta.");
        }
        catch (Exception ex) { Progress.IsIndeterminate = false; Error(ex); }
    }

    void BtnShortcut_Click(object sender, RoutedEventArgs e)
    {
        var inst = Current;
        if (inst == null) return;
        try
        {
            var exe = Environment.ProcessPath ?? throw new InvalidOperationException("No se encontró el ejecutable del launcher.");
            var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            var lnk = Path.Combine(desktop, $"{inst.Name} - OBSYD.lnk");
            static string Q(string s) => s.Replace("'", "''");
            var script = $"$s=(New-Object -ComObject WScript.Shell).CreateShortcut('{Q(lnk)}');" +
                         $"$s.TargetPath='{Q(exe)}';$s.Arguments='--play \"{Q(inst.Name)}\"';" +
                         $"$s.WorkingDirectory='{Q(Path.GetDirectoryName(exe)!)}';$s.IconLocation='{Q(exe)},0';$s.Save()";
            var psi = new ProcessStartInfo("powershell.exe") { UseShellExecute = false, CreateNoWindow = true };
            psi.ArgumentList.Add("-NoProfile");
            psi.ArgumentList.Add("-Command");
            psi.ArgumentList.Add(script);
            using var p = Process.Start(psi)!;
            p.WaitForExit(15000);
            if (!File.Exists(lnk)) throw new InvalidOperationException("No se pudo crear el acceso directo.");
            Info($"Acceso directo creado en el escritorio: «{inst.Name} - OBSYD». Al abrirlo, el perfil se inicia solo.");
        }
        catch (Exception ex) { Error(ex); }
    }

    // ============================================================ actualizar mods y copias de seguridad
    async void BtnUpdateMods_Click(object sender, RoutedEventArgs e)
    {
        var inst = Current;
        if (inst == null || _busy) return;
        if (inst.Loader == "vanilla") { Info("Este perfil no tiene mods."); return; }
        SetBusy(true);
        try
        {
            Report("Buscando actualizaciones en Modrinth...", 0, 0);
            var ups = await ModUpdater.CheckAsync(inst);
            Report("Listo", 0, 0); Progress.IsIndeterminate = false;
            if (ups.Count == 0)
            {
                Info("Todo está al día. (Solo se revisan los archivos que existen en Modrinth.)");
                return;
            }
            var lines = string.Join("\n", ups.Take(15).Select(u => $"• {Path.GetFileName(u.OldPath)}  →  {u.New.FileName}"));
            if (ups.Count > 15) lines += $"\n… y {ups.Count - 15} más";
            if (Msg.Show(this, $"Hay {ups.Count} actualización(es) para este perfil:\n\n{lines}\n\n¿Actualizar ahora?",
                    "Actualizaciones", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;

            var n = await ModUpdater.ApplyAsync(inst, ups, Report);
            Progress.IsIndeterminate = false;
            RefreshInstalled();
            RefreshInstances(inst.Name);
            var hosted = _cfg.Hosted.Any(h => h.Instance == inst.Name);
            Info($"Se actualizaron {n} archivo(s)." + (hosted ? "\nTus amigos recibirán los cambios al pulsar «Recargar mods»." : ""));
        }
        catch (Exception ex) { Report("Error", 0, 0); Progress.IsIndeterminate = false; Error(ex); }
        finally { SetBusy(false); }
    }

    async void BtnBackup_Click(object sender, RoutedEventArgs e)
    {
        var inst = Current;
        if (inst == null) return;
        try
        {
            Report("Guardando copia de seguridad...", 0, 0);
            var path = await Task.Run(() => Backups.BackupSaves(inst));
            Report("Listo", 0, 0); Progress.IsIndeterminate = false;
            Info(path == null
                ? "Este perfil todavía no tiene mundos que guardar."
                : "Copia guardada en:\n" + path + "\n\nSe conservan las últimas 5.");
        }
        catch (Exception ex) { Progress.IsIndeterminate = false; Error(ex); }
    }

    // ============================================================ modpacks
    async Task InstallModpackAsync(SearchHit hit)
    {
        if (_busy) return;
        if (hit.Source != "modrinth") { Info("Los modpacks solo se pueden instalar desde Modrinth."); return; }
        if (Msg.Show(this, $"Se creará un perfil nuevo con el modpack «{hit.Title}» y todos sus mods. Puede tardar varios minutos.\n\n¿Continuar?",
                "Instalar modpack", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        SetBusy(true);
        try
        {
            var inst = await Modpacks.InstallModrinthAsync(hit.Id, hit.Title, Report);
            Report("Modpack instalado", 100, 100);
            RefreshInstances(inst.Name);
            Info($"Listo: se creó el perfil «{inst.Name}» (Minecraft {inst.McVersion}, {inst.Loader}).\n" +
                 "Ve a «Perfiles» y pulsa Jugar; la primera vez se instalará el loader.");
        }
        catch (Exception ex) { Report("Error", 0, 0); Progress.IsIndeterminate = false; Error(ex); }
        finally { SetBusy(false); }
    }

    // ============================================================ mi servidor
    void FillHostProfiles()
    {
        if (_srv.Running) return;
        var list = _instances.Where(i => i.Loader != "vanilla" && !i.Name.StartsWith("srv-")).ToList();
        var keep = (CmbHostProfile.SelectedItem as InstanceConfig)?.Name ?? Current?.Name;
        CmbHostProfile.ItemsSource = list;
        CmbHostProfile.SelectedItem = list.FirstOrDefault(i => i.Name == keep) ?? list.FirstOrDefault();
    }

    void SetHostUi(bool running)
    {
        BtnHostStart.IsEnabled = !running;
        BtnHostStop.IsEnabled = running;
        CmbHostProfile.IsEnabled = !running;
        TxtHostPort.IsEnabled = !running;
        if (!running) TxtServerState.Text = "Servidor detenido.";
    }

    void AppendServerLog(string line)
    {
        TxtServerLog.AppendText(line + "\n");
        if (TxtServerLog.Text.Length > 200_000) TxtServerLog.Text = TxtServerLog.Text[^100_000..];
        TxtServerLog.ScrollToEnd();
    }

    async void BtnHostStart_Click(object sender, RoutedEventArgs e)
    {
        if (_srv.Running) return;
        if (CmbHostProfile.SelectedItem is not InstanceConfig inst)
        {
            Info("Elige un perfil con Fabric, Forge o NeoForge. Si no tienes, créalo en «Perfiles».");
            return;
        }
        if (!int.TryParse(TxtHostPort.Text.Trim(), out var port) || port < 1024 || port > 65535)
        {
            Info("El puerto debe estar entre 1024 y 65535 (por defecto 25565).");
            return;
        }
        if (!_cfg.EulaAccepted)
        {
            if (Msg.Show(this,
                    "Para ejecutar un servidor de Minecraft tienes que aceptar el EULA de Mojang:\nhttps://aka.ms/MinecraftEULA\n\n¿Lo aceptas?",
                    "EULA de Minecraft", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            _cfg.EulaAccepted = true;
            _cfg.Save();
        }

        // ¿con qué mundo empieza?
        string? import = null;
        var dir = ServerHost.Dir(inst.Name);
        var saves = Path.Combine(AppPaths.InstanceDir(inst.Name), "saves");
        if (!Directory.Exists(Path.Combine(dir, "world")) && Directory.Exists(saves))
        {
            var worlds = Directory.GetDirectories(saves).Select(x => Path.GetFileName(x)).ToList();
            if (worlds.Count > 0)
            {
                const string NEW = "(Crear un mundo nuevo)";
                var items = new List<string> { NEW };
                items.AddRange(worlds);
                var pick = Dialogs.Choose(this, "Mundo del servidor", "¿Con qué mundo quieres iniciar el servidor?", items, worlds[0]);
                if (pick == null) return;
                if (pick != NEW) import = Path.Combine(saves, pick);
            }
        }

        TxtServerLog.Clear();
        SetHostUi(true);
        TxtServerState.Text = "Preparando el servidor (la primera vez descarga e instala; puede tardar)...";
        try
        {
            await _srv.StartAsync(inst, _cfg, port, import, s => Report(s, 0, 0));
            Progress.IsIndeterminate = false;
            Report("Servidor iniciado", 0, 0);
            Progress.IsIndeterminate = false;
            TxtServerState.Text = $"🟢 Servidor en marcha en el puerto {port}. Tus amigos entran con tu IP de Radmin: IP:{port}";
        }
        catch (Exception ex)
        {
            Progress.IsIndeterminate = false;
            SetHostUi(false);
            Error(ex);
        }
    }

    async void BtnHostStop_Click(object sender, RoutedEventArgs e)
    {
        BtnHostStop.IsEnabled = false;
        TxtServerState.Text = "Guardando y deteniendo el servidor...";
        await _srv.StopAsync();
        SetHostUi(false);
    }

    void BtnHostFolder_Click(object sender, RoutedEventArgs e)
    {
        if (CmbHostProfile.SelectedItem is not InstanceConfig inst) return;
        var dir = ServerHost.Dir(inst.Name);
        Directory.CreateDirectory(dir);
        Process.Start("explorer.exe", $"\"{dir}\"");
    }

    void BtnHostShare_Click(object sender, RoutedEventArgs e)
    {
        Info("Se generará el enlace de mods de tu mundo. Elige el mismo perfil del servidor y, en la dirección, " +
             "pon tu IP de Radmin con el puerto del servidor (por ejemplo 26.208.209.255:25565).\n\n" +
             "Tus amigos agregan el enlace una vez y luego solo pulsan «Recargar mods». Entran siempre al mismo IP:puerto.");
        BtnPublish_Click(sender, e);
    }

    void BtnServerSend_Click(object sender, RoutedEventArgs e) => SendServerCommand();

    void TxtServerCmd_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) SendServerCommand();
    }

    void SendServerCommand()
    {
        var cmd = TxtServerCmd.Text.Trim();
        if (cmd == "") return;
        if (!_srv.Running) { Info("El servidor no está en marcha."); return; }
        AppendServerLog("> " + cmd);
        _srv.Send(cmd);
        TxtServerCmd.Clear();
    }

    // ============================================================ imagen del perfil
    static readonly string ImgFilter = "Imágenes (png, jpg, gif)|*.png;*.jpg;*.jpeg;*.gif;*.bmp";

    static void ShowImage(Image img, ImageSource? src) => ImageBehavior.SetAnimatedSource(img, src);

    /// <summary>Muestra la imagen del perfil (si tiene) en el panel lateral y en la cabecera.</summary>
    void ApplyProfileImages(InstanceConfig i)
    {
        var src = ProfileTile.LoadIcon(i);
        var has = src != null;
        foreach (var v in new[] { SideImg, ProfileImg })
        {
            v.Source = src;
            v.Zoom = i.IconZoom;
            v.OffsetX = i.IconX;
            v.OffsetY = i.IconY;
            v.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
        }
        SideIcon.Visibility = has ? Visibility.Collapsed : Visibility.Visible;
        TxtProfileIcon.Visibility = has ? Visibility.Collapsed : Visibility.Visible;
    }

    void BtnIcon_Click(object sender, RoutedEventArgs e)
    {
        var inst = Current;
        if (inst == null) return;
        var dlg = new Microsoft.Win32.OpenFileDialog { Filter = ImgFilter };
        if (dlg.ShowDialog(this) != true) return;
        try
        {
            var crop = Dialogs.CropIcon(this, dlg.FileName, "Ajustar la imagen del perfil");
            if (crop == null) return;
            ProfileIO.SetIcon(inst, dlg.FileName, crop);
            RefreshInstances(inst.Name);
        }
        catch (Exception ex) { Error(ex); }
    }

    void BtnIconAdjust_Click(object sender, RoutedEventArgs e)
    {
        var inst = Current;
        if (inst == null) return;
        if (string.IsNullOrEmpty(inst.Icon))
        {
            Info("Este perfil todavía no tiene imagen. Pulsa «Cambiar imagen» para elegir una.");
            return;
        }
        var path = Path.Combine(AppPaths.InstanceDir(inst.Name), inst.Icon);
        var crop = Dialogs.CropIcon(this, path, "Ajustar la imagen del perfil",
            new CropResult(inst.IconZoom, inst.IconX, inst.IconY));
        if (crop == null) return;
        inst.IconZoom = crop.Zoom;
        inst.IconX = crop.X;
        inst.IconY = crop.Y;
        InstanceService.Save(inst);
        RefreshInstances(inst.Name);
    }

    void BtnIconClear_Click(object sender, RoutedEventArgs e)
    {
        var inst = Current;
        if (inst == null) return;
        try
        {
            ProfileIO.SetIcon(inst, null);
            RefreshInstances(inst.Name);
        }
        catch (Exception ex) { Error(ex); }
    }

    // ============================================================ fondo personalizado
    void ApplyBackground()
    {
        ImageSource? src = null;
        if (!string.IsNullOrEmpty(_cfg.BackgroundFile))
        {
            try
            {
                var p = Path.Combine(AppPaths.Root, _cfg.BackgroundFile);
                if (File.Exists(p))
                {
                    var b = new BitmapImage();
                    b.BeginInit();
                    b.CacheOption = BitmapCacheOption.OnLoad;
                    b.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
                    b.UriSource = new Uri(p);
                    b.EndInit();
                    src = b;
                }
            }
            catch { src = null; }
        }
        ShowImage(ImgBackground, src);
        BgOverlay.Opacity = src == null ? 1 : Math.Clamp(_cfg.BackgroundDim, 0.4, 1);
    }

    void BtnBgPick_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Filter = ImgFilter };
        if (dlg.ShowDialog(this) != true) return;
        try
        {
            var ext = Path.GetExtension(dlg.FileName).ToLowerInvariant();
            if (ext is not (".png" or ".jpg" or ".jpeg" or ".gif" or ".bmp"))
                throw new InvalidOperationException("Usa una imagen PNG, JPG, GIF o BMP.");
            if (new FileInfo(dlg.FileName).Length > 40 * 1024 * 1024)
                throw new InvalidOperationException("La imagen pesa más de 40 MB. Usa una más liviana.");
            Directory.CreateDirectory(AppPaths.Root);
            var name = $"background-{DateTime.Now:yyyyMMddHHmmssfff}{ext}";
            File.Copy(dlg.FileName, Path.Combine(AppPaths.Root, name), true);
            var old = _cfg.BackgroundFile;
            _cfg.BackgroundFile = name;
            _cfg.Save();
            ApplyBackground();
            if (!string.IsNullOrEmpty(old)) { try { File.Delete(Path.Combine(AppPaths.Root, old)); } catch { } }
        }
        catch (Exception ex) { Error(ex); }
    }

    void BtnBgClear_Click(object sender, RoutedEventArgs e)
    {
        var old = _cfg.BackgroundFile;
        _cfg.BackgroundFile = "";
        _cfg.Save();
        ApplyBackground();
        if (!string.IsNullOrEmpty(old)) { try { File.Delete(Path.Combine(AppPaths.Root, old)); } catch { } }
    }

    void SldDim_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_themeReady) return;
        _cfg.BackgroundDim = SldDim.Value;
        _cfg.Save();
        ApplyBackground();
    }

    // ============================================================ Discord, donaciones y patrocinador
    string? _sponsorUrl;

    void BtnDiscord_Click(object sender, RoutedEventArgs e) => Branding.Open(Branding.DiscordUrl);
    void BtnDonate_Click(object sender, RoutedEventArgs e) => Branding.Open(Branding.DonateUrl);

    void Sponsor_Click(object sender, MouseButtonEventArgs e)
    {
        if (!string.IsNullOrEmpty(_sponsorUrl)) Branding.Open(_sponsorUrl);
    }

    async Task LoadSponsorAsync()
    {
        SponsorInfo? s = null;
        try { s = await Sponsors.LoadAsync(); } catch { /* sin conexión o feed no disponible */ }

        if (s != null)
        {
            SponsorLabel.Text = "PATROCINADO";
            SponsorText.Text = s.Text;
            _sponsorUrl = s.Url;
            if (Uri.TryCreate(s.Image, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps)
            {
                try { SponsorImg.Source = new BitmapImage(u); SponsorImg.Visibility = Visibility.Visible; } catch { }
            }
            SupportBar.Visibility = Visibility.Visible;
        }
        else if (Branding.HasDonate || Branding.HasDiscord)
        {
            SponsorLabel.Text = "OBSYD LAUNCHER";
            SponsorText.Text = Branding.HasDonate
                ? "❤ OBSYD es gratis. Si te gusta, apóyalo con una donación para seguir mejorándolo."
                : "💬 Únete a nuestro Discord para dar tu opinión y proponer ideas.";
            _sponsorUrl = Branding.HasDonate ? Branding.DonateUrl : Branding.DiscordUrl;
            SupportBar.Visibility = Visibility.Visible;
        }
    }

    // ============================================================ actualizaciones del launcher
    bool _updating;

    async void BtnCheckUpdate_Click(object sender, RoutedEventArgs e) => await CheckUpdateAsync(true);

    async Task CheckUpdateAsync(bool manual)
    {
        if (_updating) return;
        if (!Updater.Configured)
        {
            if (manual) Info("Las actualizaciones automáticas todavía no están configuradas en esta versión.");
            return;
        }
        try
        {
            if (manual) Report("Buscando actualizaciones...", 0, 0);
            var u = await Updater.CheckAsync();
            if (manual) { Report("Listo", 0, 0); Progress.IsIndeterminate = false; }
            if (u == null)
            {
                if (manual) Info($"Ya tienes la última versión ({Branding.Version}).");
                return;
            }

            var notes = string.IsNullOrWhiteSpace(u.Notes) ? "" : "\n\nNovedades:\n" + u.Notes;
            var text = $"Hay una nueva versión de OBSYD Launcher: {u.Version.ToString(3)} (tienes {Branding.Version}).{notes}\n\n" +
                       "Tus perfiles, mods y mundos no se tocan.";
            if (u.Required) Info(text + "\n\nEsta actualización es obligatoria y se instalará ahora.");
            else if (Msg.Show(this, text + "\n\n¿Actualizar ahora?", "Actualización disponible",
                         MessageBoxButton.YesNo, MessageBoxImage.Information) != MessageBoxResult.Yes) return;

            _updating = true;
            SetBusy(true);
            var file = await Updater.DownloadAsync(u, p => Report($"Descargando la actualización... {p}%", p, 100));
            Report("Reiniciando con la versión nueva...", 100, 100);
            Updater.ApplyAndRestart(file);
        }
        catch (Exception ex)
        {
            var wasUpdating = _updating;
            _updating = false;
            SetBusy(false);
            Report("Listo", 0, 0); Progress.IsIndeterminate = false;
            if (manual || wasUpdating) Error(ex);
        }
    }

    // ============================================================ inicio dinámico
    void UpdateHome()
    {
        var h = DateTime.Now.Hour;
        var saludo = h < 12 ? "Buenos días" : h < 19 ? "Buenas tardes" : "Buenas noches";
        var who = _cfg.AccountKind == "offline" && !string.IsNullOrWhiteSpace(_cfg.OfflineName) ? ", " + _cfg.OfflineName : "";
        TxtWelcome.Text = $"{saludo}{who} 👋";

        var last = _instances.FirstOrDefault(i => i.Name == _cfg.LastInstance) ?? _instances.FirstOrDefault();
        BtnContinue.Content = last == null ? "＋   Crea tu primer perfil" : $"▶   Continuar: {last.Name}";
        TxtWelcomeSub.Text = last == null
            ? "Crea un perfil para empezar a jugar."
            : $"Último perfil: {last.Name} · Minecraft {last.McVersion}";

        TxtStatProfiles.Text = _instances.Count.ToString();
        TxtStatMods.Text = _instances.Sum(i => CountMods(i.Name)).ToString();
        TxtStatTime.Text = _cfg.TotalPlaySeconds >= 60 ? FmtTime(_cfg.TotalPlaySeconds) : "0 min";
    }

    async void BtnContinue_Click(object sender, RoutedEventArgs e)
    {
        var last = _instances.FirstOrDefault(i => i.Name == _cfg.LastInstance) ?? _instances.FirstOrDefault();
        if (last == null) { await NewProfileAsync(); return; }
        SelectTile(last);
        await PlayAsync(last);
    }

    /// <summary>Pequeño efecto de aparición al cambiar la selección.</summary>
    static void Pop(UIElement el)
    {
        el.BeginAnimation(UIElement.OpacityProperty,
            new DoubleAnimation(0.25, 1, TimeSpan.FromMilliseconds(220)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
    }
}
