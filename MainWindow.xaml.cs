using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using CmlLib.Core.Auth;

namespace MiLauncher;

public partial class MainWindow : Window
{
    readonly AppConfig _cfg = AppConfig.Load();
    readonly AccountService _acc = new();
    readonly GameService _game = new();
    readonly SyncServer _sync;
    readonly System.Windows.Threading.DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(90) };
    List<InstanceConfig> _instances = new();
    InstanceConfig? _current;
    List<ProfileTile> _tiles = new();
    bool _busy, _syncingCombo, _loadingEdit;
    List<McVersion>? _mcVersions;
    int _editGen;

    InstanceConfig? Current => _current;

    public MainWindow()
    {
        Themes.Apply(_cfg.Theme);
        InitializeComponent();
        _sync = new SyncServer(_cfg);

        TxtOffline.Text = _cfg.OfflineName;
        CmbAccount.SelectedIndex = _cfg.AccountKind == "microsoft" ? 0 : 1;
        TxtRam.Text = _cfg.RamMb.ToString();
        TxtJava.Text = _cfg.JavaPath;
        TxtCfKey.Text = _cfg.CurseForgeKey;
        TxtSyncPort.Text = _cfg.SyncPort.ToString();
        UpdateAccountUi();
        InitSearchUi();

        _timer.Tick += async (_, _) =>
        {
            if (_busy) return;
            try { await CheckServersAsync(); } catch { }
        };

        Loaded += async (_, _) =>
        {
            RefreshInstances();
            RefreshServerList();
            StartHosting();
            InitExtras();
            _timer.Start();
            try { await CheckServersAsync(); } catch { /* sin conexión */ }
        };
    }

    protected override void OnClosed(EventArgs e)
    {
        _timer.Stop();
        _sync.Stop();
        _srv.Stop(12000);
        base.OnClosed(e);
    }

    // ================================================================ utilidades
    void Report(string text, int done, int total) => Dispatcher.Invoke(() =>
    {
        TxtStatus.Text = text;
        if (total > 0) { Progress.IsIndeterminate = false; Progress.Value = done * 100.0 / total; }
        else Progress.IsIndeterminate = true;
    });

    void SetBusy(bool busy)
    {
        _busy = busy;
        BtnPlay.IsEnabled = !busy;
        BtnSidePlay.IsEnabled = !busy;
        BtnJoin.IsEnabled = !busy;
        BtnReload.IsEnabled = !busy;
        if (!busy) Progress.IsIndeterminate = false;
    }

    void Error(Exception ex) =>
        Msg.Show(this, ex.Message, "Error", MessageBoxButton.OK, MessageBoxImage.Error);

    void Info(string text) =>
        Msg.Show(this, text, "OBSYD Launcher", MessageBoxButton.OK, MessageBoxImage.Information);

    void ShowPage(UIElement page)
    {
        PagePlay.Visibility = Visibility.Collapsed;
        PageProfile.Visibility = Visibility.Collapsed;
        PageHost.Visibility = Visibility.Collapsed;
        PageMods.Visibility = Visibility.Collapsed;
        PageServers.Visibility = Visibility.Collapsed;
        PageSettings.Visibility = Visibility.Collapsed;
        page.Visibility = Visibility.Visible;
        AnimateIn(page);
    }

    static void AnimateIn(UIElement page)
    {
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var move = new TranslateTransform(0, 18);
        page.RenderTransform = move;
        page.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(280)) { EasingFunction = ease });
        move.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(18, 0, TimeSpan.FromMilliseconds(280)) { EasingFunction = ease });
    }

    void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        if (sender == NavPlay) ShowPage(PagePlay);
        else if (sender == NavMods)
        {
            ShowPage(PageMods);
            if (_modsDirty) _ = LoadHitsAsync(true); // muestra los más populares al entrar
        }
        else if (sender == NavServers) ShowPage(PageServers);
        else if (sender == NavHost) { ShowPage(PageHost); FillHostProfiles(); }
        else if (sender == NavSettings) ShowPage(PageSettings);
    }

    void BannerGo_Click(object sender, RoutedEventArgs e) => NavServers.IsChecked = true;

    // ================================================================ perfiles (cuadros)
    static int CountMods(string inst)
    {
        try
        {
            var d = Path.Combine(AppPaths.InstanceDir(inst), "mods");
            return Directory.Exists(d) ? Directory.GetFiles(d, "*.jar").Length : 0;
        }
        catch { return 0; }
    }

    void RefreshInstances(string? select = null)
    {
        _instances = InstanceService.All();
        var want = select ?? _current?.Name ?? _cfg.LastInstance;
        _current = _instances.FirstOrDefault(i => i.Name == want) ?? _instances.FirstOrDefault();

        _tiles = _instances
            .Select(i => new ProfileTile
            {
                Inst = i,
                Selected = i.Name == _current?.Name,
                ModsText = i.Loader == "vanilla" ? "sin mods" : $"{CountMods(i.Name)} mods"
            })
            .ToList();
        ListTiles.ItemsSource = _tiles
            .GroupBy(t => string.IsNullOrWhiteSpace(t.Inst!.Group) ? "Sin grupo" : t.Inst.Group)
            .OrderBy(g => g.Key == "Sin grupo" ? "" : g.Key)
            .Select(g => new ProfileGroup { Name = g.Key, Tiles = g.ToList() })
            .ToList();
        UpdateSidePanel();
        UpdateHome();

        _syncingCombo = true;
        CmbModsProfile.ItemsSource = _instances;
        CmbModsProfile.SelectedItem = _current;
        _syncingCombo = false;
        UpdateInstanceInfo();
        if (PageProfile.Visibility == Visibility.Visible) FillProfilePage();
    }

    void SetCurrent(InstanceConfig? inst)
    {
        _current = inst;
        if (inst != null) { _cfg.LastInstance = inst.Name; _cfg.Save(); }
        _syncingCombo = true;
        CmbModsProfile.SelectedItem = inst;
        _syncingCombo = false;
        UpdateInstanceInfo();
        _modsDirty = true;
        if (_uiReady && PageMods.Visibility == Visibility.Visible) _ = LoadHitsAsync(true);
    }

    void CmbModsProfile_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingCombo) return;
        if (CmbModsProfile.SelectedItem is InstanceConfig i) SetCurrent(i);
    }

    void UpdateInstanceInfo()
    {
        var i = Current;
        if (i == null) { TxtModsInfo.Text = "Aún no tienes perfiles. Crea uno en «Perfiles»."; return; }
        TxtModsInfo.Text = $"Perfil «{i.Name}» · Minecraft {i.McVersion} · {i.Loader}. Solo se muestran mods compatibles con este perfil.";
    }

    async void Tile_Down(object sender, MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not ProfileTile t || t.Inst == null) return;
        SelectTile(t.Inst);
        if (e.ClickCount >= 2) await PlayAsync(t.Inst);
    }

    void SelectTile(InstanceConfig inst)
    {
        SetCurrent(inst);
        foreach (var t in _tiles) t.Selected = t.Inst?.Name == inst.Name;
        UpdateSidePanel();
    }

    void UpdateSidePanel()
    {
        var i = Current;
        SidePanel.Visibility = i == null ? Visibility.Collapsed : Visibility.Visible;
        if (i == null) return;
        var t = new ProfileTile { Inst = i };
        SideIcon.Text = t.Icon;
        ApplyProfileImages(i);
        SideIconBox.Background = t.Accent;
        SideName.Text = i.Name;
        Pop(SideIconBox);
        Pop(SideName);
        SideSub.Text = $"{t.Sub}\n{t.LoaderText}" + PlayedText(i.Name);
    }

    async void BtnNew_Click(object sender, RoutedEventArgs e) => await NewProfileAsync();

    void BtnEdit_Click(object sender, RoutedEventArgs e)
    {
        if (Current == null) return;
        OpenProfile(Current);
    }

    void BtnGroup_Click(object sender, RoutedEventArgs e)
    {
        var i = Current;
        if (i == null) return;
        var g = Dialogs.Prompt(this, "Cambiar grupo", "Nombre del grupo (vacío = sin grupo):", i.Group);
        if (g == null) return;
        i.Group = g.Trim();
        InstanceService.Save(i);
        RefreshInstances(i.Name);
    }

    async Task NewProfileAsync()
    {
        try
        {
            Report("Cargando versiones de Minecraft...", 0, 0);
            _mcVersions ??= await MojangVersions.GetAsync();
            Report("Listo", 0, 0); Progress.IsIndeterminate = false;
            var r = Dialogs.NewInstance(this, _mcVersions);
            if (r == null) return;
            var inst = InstanceService.Create(r.Name, r.McVersion, r.Loader);
            if (r.IconPath != null)
            {
                try
                {
                    var crop = Dialogs.CropIcon(this, r.IconPath, "Ajustar la imagen del perfil");
                    if (crop != null) ProfileIO.SetIcon(inst, r.IconPath, crop);
                }
                catch (Exception ex) { Error(ex); }
            }
            RefreshInstances(inst.Name);
            OpenProfile(inst);
        }
        catch (Exception ex) { Progress.IsIndeterminate = false; Error(ex); }
    }

    // ================================================================ detalle del perfil
    void OpenProfile(InstanceConfig inst)
    {
        SetCurrent(inst);
        ShowPage(PageProfile);
        FillProfilePage();
        _ = LoadEditorAsync();
    }

    void BtnBack_Click(object sender, RoutedEventArgs e)
    {
        RefreshInstances();
        ShowPage(PagePlay);
    }

    void FillProfilePage()
    {
        var i = Current;
        if (i == null) { ShowPage(PagePlay); return; }
        var t = new ProfileTile { Inst = i };
        TxtProfileIcon.Text = t.Icon;
        ApplyProfileImages(i);
        TxtProfileName.Text = i.Name;
        TxtProfileSub.Text = $"{t.Sub} · {t.LoaderText}";
        RefreshInstalled();
    }

    void RefreshInstalled()
    {
        var i = Current;
        var list = new List<LocalMod>();
        if (i != null)
        {
            var dir = AppPaths.InstanceDir(i.Name);
            try
            {
                var md = Path.Combine(dir, "mods");
                if (Directory.Exists(md))
                    foreach (var f in Directory.GetFiles(md, "*.jar").OrderBy(x => x))
                        list.Add(new LocalMod { Display = "🧩  " + Path.GetFileName(f), FullPath = f, Kind = "mod" });
                var sd = Path.Combine(dir, "shaderpacks");
                if (Directory.Exists(sd))
                    foreach (var f in Directory.GetFiles(sd, "*.zip").OrderBy(x => x))
                        list.Add(new LocalMod { Display = "🎨  " + Path.GetFileName(f), FullPath = f, Kind = "shader" });
            }
            catch { }
        }
        ListInstalled.ItemsSource = list;
        TxtInstalledInfo.Text = list.Count == 0
            ? "Todavía no hay mods ni shaders. Usa «Buscar mods»."
            : $"{list.Count(x => x.Kind == "mod")} mods · {list.Count(x => x.Kind == "shader")} shaders";
    }

    async Task LoadEditorAsync()
    {
        var i = Current;
        if (i == null) return;
        _loadingEdit = true;
        try
        {
            try { _mcVersions ??= await MojangVersions.GetAsync(); }
            catch { _mcVersions ??= new List<McVersion>(); }
            var ids = _mcVersions.Select(v => v.Id).ToList();
            if (!ids.Contains(i.McVersion)) ids.Insert(0, i.McVersion);
            CmbEditMc.ItemsSource = ids;
            CmbEditMc.SelectedItem = i.McVersion;
            CmbEditLoader.ItemsSource = new[] { "fabric", "forge", "neoforge", "vanilla" };
            CmbEditLoader.SelectedItem = i.Loader;
        }
        finally { _loadingEdit = false; }
        await LoadLoaderVersionsAsync();
    }

    void Edit_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingEdit) return;
        _ = LoadLoaderVersionsAsync();
    }

    async Task LoadLoaderVersionsAsync()
    {
        var i = Current;
        if (i == null) return;
        var mc = CmbEditMc.SelectedItem as string;
        var loader = CmbEditLoader.SelectedItem as string;
        if (mc == null || loader == null) return;
        int gen = ++_editGen;

        var items = new List<string> { "Automático (recomendado)" };
        CmbEditLoaderVer.IsEnabled = loader != "vanilla";
        if (loader == "vanilla")
        {
            CmbEditLoaderVer.ItemsSource = items;
            CmbEditLoaderVer.SelectedIndex = 0;
            TxtEditInfo.Text = "Vanilla no usa loader: no admite mods.";
            return;
        }

        TxtEditInfo.Text = "Buscando versiones disponibles...";
        try
        {
            var vs = await LoaderVersions.ListAsync(mc, loader);
            if (gen != _editGen) return;
            items.AddRange(vs);
            CmbEditLoaderVer.ItemsSource = items;
            bool same = mc == i.McVersion && loader == i.Loader && !string.IsNullOrEmpty(i.LoaderVersion);
            CmbEditLoaderVer.SelectedItem = same && items.Contains(i.LoaderVersion) ? i.LoaderVersion : items[0];
            TxtEditInfo.Text = vs.Count == 0
                ? $"No hay versiones de {loader} para Minecraft {mc}."
                : $"{vs.Count} versiones de {loader} para Minecraft {mc} (las más nuevas primero).";
        }
        catch (Exception ex)
        {
            if (gen != _editGen) return;
            CmbEditLoaderVer.ItemsSource = items;
            CmbEditLoaderVer.SelectedIndex = 0;
            TxtEditInfo.Text = "No se pudo leer la lista de versiones (" + ex.Message + "). Se usará la automática.";
        }
    }

    void BtnApplyVersion_Click(object sender, RoutedEventArgs e)
    {
        var i = Current;
        if (i == null) return;
        var mc = CmbEditMc.SelectedItem as string;
        var loader = CmbEditLoader.SelectedItem as string;
        if (mc == null || loader == null) return;
        var lv = CmbEditLoaderVer.SelectedIndex <= 0 ? "" : (CmbEditLoaderVer.SelectedItem as string ?? "");
        if (loader == "vanilla") lv = "";

        bool changedBase = mc != i.McVersion || loader != i.Loader;
        if (changedBase && CountMods(i.Name) > 0 &&
            Msg.Show(this,
                "Este perfil ya tiene mods. Al cambiar de versión o de loader, los mods actuales probablemente no funcionarán " +
                "y habrá que reemplazarlos por versiones compatibles.\n\n¿Cambiar de todos modos?",
                "Cambiar versión", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;

        i.McVersion = mc;
        i.Loader = loader;
        i.LoaderVersion = lv;
        i.VersionId = ""; // se reinstala el loader al jugar
        InstanceService.Save(i);
        RefreshInstances(i.Name);
        Info("Listo. El perfil usará " + (loader == "vanilla" ? "Minecraft " + mc : $"Minecraft {mc} con {loader}") +
             ". El loader se instala la próxima vez que pulses JUGAR.");
    }

    void BtnGoMods_Click(object sender, RoutedEventArgs e) => NavMods.IsChecked = true;

    void BtnRemoveMod_Click(object sender, RoutedEventArgs e)
    {
        if (ListInstalled.SelectedItem is not LocalMod m || Current == null) return;
        try
        {
            File.Delete(m.FullPath);
            var store = InstalledStore.Load(Current.Name);
            var fn = Path.GetFileName(m.FullPath);
            store.RemoveAll(x => x.FileName == fn && x.Kind == m.Kind);
            InstalledStore.Save(Current.Name, store);
            RefreshInstalled();
            Info(_cfg.Hosted.Any(h => h.Instance == Current.Name)
                ? "Quitado. Tus amigos lo notarán cuando pulsen «Recargar mods»."
                : "Quitado.");
        }
        catch (Exception ex) { Error(ex); }
    }

    void BtnDeleteProfile_Click(object sender, RoutedEventArgs e)
    {
        var i = Current;
        if (i == null) return;
        if (Msg.Show(this,
                $"¿Eliminar el perfil «{i.Name}»? Se borran sus mods, mundos y configuración. Esto no se puede deshacer.",
                "Eliminar perfil", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        try
        {
            InstanceService.Delete(i.Name);
            if (_cfg.Hosted.RemoveAll(h => h.Instance == i.Name) > 0) { _cfg.Save(); StartHosting(); }
            if (_cfg.LastInstance == i.Name) _cfg.LastInstance = "";
            _current = null;
            RefreshInstances();
            ShowPage(PagePlay);
        }
        catch (Exception ex) { Error(ex); }
    }

    // ================================================================ cuenta
    void CmbAccount_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (TxtOffline == null) return;
        _cfg.AccountKind = CmbAccount.SelectedIndex == 0 ? "microsoft" : "offline";
        _cfg.Save();
        UpdateAccountUi();
    }

    void UpdateAccountUi()
    {
        bool ms = CmbAccount.SelectedIndex == 0;
        TxtOffline.Visibility = ms ? Visibility.Collapsed : Visibility.Visible;
        BtnLogin.Content = ms ? "Iniciar sesión con Microsoft" : "Guardar nombre";
        TxtAccountInfo.Text = ms
            ? "Usa tu cuenta original de Minecraft. La sesión se recuerda."
            : "Modo offline: solo funciona en mundos propios y en servidores con online-mode=false.";
    }

    async Task<MSession> GetSessionAsync()
    {
        if (CmbAccount.SelectedIndex == 0)
        {
            Report("Iniciando sesión con Microsoft...", 0, 0);
            return await _acc.MicrosoftAsync();
        }
        var name = TxtOffline.Text.Trim();
        if (!Regex.IsMatch(name, "^[A-Za-z0-9_]{3,16}$"))
            throw new InvalidOperationException("El nombre offline debe tener de 3 a 16 caracteres (letras, números o _).");
        _cfg.OfflineName = name;
        _cfg.Save();
        return AccountService.Offline(name);
    }

    async void BtnLogin_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var s = await GetSessionAsync();
            TxtAccountInfo.Text = $"Sesión lista: {s.Username}";
            Report("Listo", 0, 0); Progress.IsIndeterminate = false;
        }
        catch (Exception ex) { Error(ex); }
    }

    // ================================================================ jugar
    async Task RunGameAsync(InstanceConfig inst, string? server)
    {
        var session = await GetSessionAsync();
        var proc = await _game.BuildAsync(inst, session, _cfg, server, Report);

        // Captura la salida del juego para poder explicar por qué se cierra.
        var output = new System.Text.StringBuilder();
        proc.StartInfo.UseShellExecute = false;
        proc.StartInfo.CreateNoWindow = true;
        proc.StartInfo.RedirectStandardOutput = true;
        proc.StartInfo.RedirectStandardError = true;
        proc.EnableRaisingEvents = true;
        proc.OutputDataReceived += (_, e) => { if (e.Data != null) lock (output) output.AppendLine(e.Data); };
        proc.ErrorDataReceived += (_, e) => { if (e.Data != null) lock (output) output.AppendLine(e.Data); };
        var instName = inst.Name;
        proc.Exited += (_, _) => _ = Task.Run(() => OnGameExited(proc, instName, output));

        _gameLog = output;
        _gameProc = proc;
        _gameStart = DateTime.Now;
        _killedByUser = false;
        proc.Start();
        proc.BeginOutputReadLine();
        proc.BeginErrorReadLine();
        Report("¡Minecraft iniciado!", 100, 100);
        RefreshInstances(inst.Name); // el perfil pudo actualizar su versión de loader
    }

    static string Tail(string text, int lines) =>
        string.Join("\n", text.Replace("\r", "").Split('\n').TakeLast(lines));

    void OnGameExited(System.Diagnostics.Process proc, string instName, System.Text.StringBuilder output)
    {
        int code;
        try { proc.WaitForExit(); code = proc.ExitCode; } catch { return; }
        var secs = (long)(DateTime.Now - _gameStart).TotalSeconds;
        Dispatcher.Invoke(() => { _gameProc = null; AddPlaytime(instName, secs); });
        if (code == 0 || _killedByUser) { _killedByUser = false; return; }

        string text;
        lock (output) text = output.ToString();
        var dir = AppPaths.InstanceDir(instName);
        string latest = "", crash = "";
        try
        {
            var lf = Path.Combine(dir, "logs", "latest.log");
            if (File.Exists(lf))
            {
                using var fs = new FileStream(lf, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using var sr = new StreamReader(fs);
                latest = sr.ReadToEnd();
            }
        }
        catch { }
        try
        {
            var cd = Path.Combine(dir, "crash-reports");
            var cf = Directory.Exists(cd)
                ? new DirectoryInfo(cd).GetFiles("*.txt").OrderByDescending(f => f.LastWriteTime).FirstOrDefault() : null;
            if (cf != null && (DateTime.Now - cf.LastWriteTime).TotalMinutes < 10) crash = File.ReadAllText(cf.FullName);
        }
        catch { }

        var report = Path.Combine(AppPaths.Root, "game-output.txt");
        try
        {
            File.WriteAllText(report,
                $"Código de salida: {code}\n\n===== SALIDA DEL PROCESO =====\n{text}\n\n" +
                $"===== crash-report =====\n{crash}\n\n===== latest.log (final) =====\n{Tail(latest, 80)}\n");
        }
        catch { }

        var hint = Tail(crash != "" ? crash : (text != "" ? text : latest), 12);
        Dispatcher.Invoke(() =>
        {
            Report("El juego se cerró", 0, 0);
            Msg.Show(this,
                $"Minecraft se cerró con el código {code}.\n\nÚltimas líneas:\n{hint}\n\n" +
                $"Se guardó el detalle completo en:\n{report}",
                "El juego se cerró", MessageBoxButton.OK, MessageBoxImage.Warning);
        });
    }

    async void BtnPlay_Click(object sender, RoutedEventArgs e)
    {
        var inst = Current;
        if (inst == null) { Info("Crea un perfil primero."); return; }
        await PlayAsync(inst);
    }

    async Task PlayAsync(InstanceConfig inst)
    {
        if (_busy) return;
        SetBusy(true);
        try
        {
            if (_cfg.AutoBackup)
            {
                Report("Copia de seguridad de tus mundos...", 0, 0);
                try { await Task.Run(() => Backups.BackupSaves(inst)); } catch { /* no bloquea el juego */ }
            }
            await RunGameAsync(inst, null);
        }
        catch (Exception ex) { Report("Error", 0, 0); Progress.IsIndeterminate = false; Error(ex); }
        finally { SetBusy(false); }
    }

    // ================================================================ mods
    // ---- búsqueda paginada con scroll infinito
    readonly System.Collections.ObjectModel.ObservableCollection<SearchHit> _hits = new();
    int _hitTotal, _searchGen;
    bool _loadingHits, _modsDirty = true, _uiReady;

    void InitSearchUi()
    {
        ListHits.ItemsSource = _hits;
        ListHits.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(HitsScrolled));
        _uiReady = true;
    }

    void HitsScrolled(object sender, ScrollChangedEventArgs e)
    {
        // al llegar cerca del final, carga la siguiente página
        if (e.VerticalChange > 0 && e.ExtentHeight > 0 &&
            e.VerticalOffset + e.ViewportHeight >= e.ExtentHeight - 300)
            _ = LoadHitsAsync(false);
    }

    void Filter_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_uiReady) return;
        _modsDirty = true;
        if (PageMods.Visibility == Visibility.Visible) _ = LoadHitsAsync(true);
    }

    void TxtSearch_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) _ = LoadHitsAsync(true);
    }

    void BtnSearch_Click(object sender, RoutedEventArgs e) => _ = LoadHitsAsync(true);

    string SortKey() => (CmbSource.SelectedIndex == 0)
        ? CmbSort.SelectedIndex switch { 1 => "relevance", 2 => "updated", 3 => "newest", _ => "downloads" }
        : CmbSort.SelectedIndex switch { 1 => "popularity", 2 => "updated", 3 => "newest", _ => "downloads" };

    async Task LoadHitsAsync(bool reset)
    {
        var inst = Current;
        var kind = CmbKind.SelectedIndex switch { 0 => "mod", 1 => "shader", _ => "modpack" };
        if (kind == "modpack" && CmbSource.SelectedIndex != 0)
        {
            _hits.Clear();
            TxtResults.Text = "Los modpacks solo están disponibles en Modrinth. Cambia la fuente a Modrinth.";
            return;
        }
        if (inst == null && kind != "modpack") { _hits.Clear(); TxtResults.Text = "Crea un perfil primero en «Perfiles»."; return; }
        if (kind == "mod" && inst!.Loader == "vanilla")
        {
            _hits.Clear();
            TxtResults.Text = "Este perfil es vanilla. Crea uno con Fabric, Forge o NeoForge para usar mods.";
            return;
        }
        if (_loadingHits && !reset) return;
        if (!reset && _hits.Count >= _hitTotal) return;

        int gen = reset ? ++_searchGen : _searchGen;
        _loadingHits = true;
        _modsDirty = false;
        try
        {
            if (reset) { _hits.Clear(); _hitTotal = 0; }
            TxtResults.Text = "Buscando...";
            var q = TxtSearch.Text.Trim();
            var sort = SortKey();
            int offset = _hits.Count;
            var page = CmbSource.SelectedIndex == 0
                ? await Modrinth.SearchAsync(q, inst?.McVersion ?? "", inst?.Loader ?? "vanilla", kind, sort, offset)
                : await CurseForge.SearchAsync(_cfg.CurseForgeKey, q, inst!.McVersion, inst.Loader, kind, sort, offset);
            if (gen != _searchGen) return; // llegó una búsqueda más nueva
            foreach (var h in page.Hits) _hits.Add(h);
            _hitTotal = page.Total;
            TxtResults.Text = _hitTotal == 0
                ? "Sin resultados para este perfil (versión y loader)."
                : $"Mostrando {_hits.Count} de {_hitTotal}. Baja para cargar más.";
        }
        catch (Exception ex)
        {
            TxtResults.Text = "Error al buscar.";
            if (gen == _searchGen) Error(ex);
        }
        finally { _loadingHits = false; }
    }

    async void HitInstall_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not SearchHit hit) return;
        if (hit.Kind == "modpack") { await InstallModpackAsync(hit); return; }
        var inst = Current;
        if (inst == null) return;
        await InstallAsync(inst, hit.Source, hit.Id, hit.Kind);
    }

    async void BtnFabricPack_Click(object sender, RoutedEventArgs e)
    {
        var inst = Current;
        if (inst == null) return;
        if (inst.Loader != "fabric")
        {
            Info("Este paquete (Sodium + Iris) es para perfiles Fabric. En Forge usa Oculus; en NeoForge, Iris desde el buscador.");
            return;
        }
        foreach (var slug in new[] { "fabric-api", "sodium", "iris" })
            await InstallAsync(inst, "modrinth", slug, "mod", quiet: true);
        Info("Listo: Fabric API, Sodium e Iris instalados. Ahora busca shaders (Mods y shaders → Shaders) y actívalos en Opciones → Shaders dentro del juego.");
    }

    async Task InstallAsync(InstanceConfig inst, string source, string id, string kind, bool quiet = false)
    {
        if (kind == "mod" && inst.Loader == "vanilla")
        {
            Info("Este perfil es vanilla; no admite mods.");
            return;
        }
        try
        {
            Progress.IsIndeterminate = true;
            var done = await ModInstaller.InstallAsync(inst, _cfg, source, id, kind, t => Report(t, 0, 0));
            Progress.IsIndeterminate = false;
            Report("Listo", 0, 0);
            if (done.Count > 0)
            {
                RefreshInstalled();
                if (_cfg.Hosted.Any(h => h.Instance == inst.Name))
                    TxtResults.Text = "✔ Instalado. Tus amigos lo recibirán cuando pulsen «Recargar mods».";
            }
            if (!quiet)
                Info(done.Count == 0
                    ? "No hay una versión compatible con este perfil."
                    : "Instalado:\n" + string.Join("\n", done.Select(f => "• " + f.FileName)));
        }
        catch (Exception ex) { Progress.IsIndeterminate = false; Error(ex); }
    }

    void BtnOpenInstance_Click(object sender, RoutedEventArgs e)
    {
        if (Current == null) return;
        var dir = AppPaths.InstanceDir(Current.Name);
        Directory.CreateDirectory(dir);
        Process.Start("explorer.exe", $"\"{dir}\"");
    }

    // ================================================================ servidores
    void RefreshServerList()
    {
        var sel = ListServers.SelectedItem;
        ListServers.ItemsSource = null;
        ListServers.ItemsSource = _cfg.Servers;
        if (sel != null && _cfg.Servers.Contains(sel)) ListServers.SelectedItem = sel;
    }

    /// <summary>Descarga la lista de mods actual del anfitrión (si es un enlace) y actualiza la dirección.</summary>
    async Task RefreshManifestAsync(ServerEntry s)
    {
        if (!s.IsUrl) return;
        s.Manifest = await ServerSync.LoadAsync(s.Source);
        if (!string.IsNullOrWhiteSpace(s.AddrOverride)) s.Address = s.AddrOverride;
        else if (!string.IsNullOrWhiteSpace(s.Manifest.Address)) s.Address = s.Manifest.Address;
    }

    /// <summary>Revisa un servidor y devuelve lo que falta (null si no se pudo).</summary>
    async Task<SyncPlan?> CheckServerAsync(ServerEntry s)
    {
        try
        {
            await RefreshManifestAsync(s);
            if (s.Manifest == null) { s.StatusText = "Sin datos"; return null; }
            var m = s.Manifest;
            var plan = await Task.Run(() => ServerSync.Plan(m, ServerSync.InstanceName(s), verify: false));
            s.StatusText = plan.Any ? $"Faltan {plan.Count}" : "Al día";
            return plan;
        }
        catch
        {
            s.StatusText = "Anfitrión no disponible";
            return null;
        }
    }

    async Task CheckServersAsync()
    {
        int pending = 0;
        string? first = null;
        foreach (var s in _cfg.Servers.ToList())
        {
            var plan = await CheckServerAsync(s);
            if (plan is { Any: true }) { pending++; first ??= s.Name; }
        }
        _cfg.Save();
        RefreshServerList();

        if (pending > 0)
        {
            BannerText.Text = pending == 1
                ? $"🔔 El servidor «{first}» tiene mods nuevos que no tienes. Ve a Servidores y pulsa «Recargar mods» para instalarlos."
                : $"🔔 {pending} servidores tienen mods pendientes por instalar.";
            Banner.Visibility = Visibility.Visible;
        }
        else Banner.Visibility = Visibility.Collapsed;
    }

    async void BtnAddServer_Click(object sender, RoutedEventArgs e)
    {
        var code = Dialogs.Prompt(this, "Agregar servidor",
            "Pega el enlace que te pasó tu amigo (empieza con http://) o un código MILC1:", "", multiline: true);
        if (string.IsNullOrWhiteSpace(code)) return;
        try
        {
            Report("Conectando con el anfitrión...", 0, 0);
            var m = await ServerSync.LoadAsync(code);
            Report("Listo", 0, 0); Progress.IsIndeterminate = false;
            if (string.IsNullOrWhiteSpace(m.Address))
            {
                var a = Dialogs.Prompt(this, "Dirección", "¿Cuál es la dirección del servidor (IP:puerto)?");
                if (string.IsNullOrWhiteSpace(a)) return;
                m.Address = a.Trim();
            }

            var existing = _cfg.Servers.FirstOrDefault(x => x.Name == m.Name);
            var entry = existing ?? new ServerEntry { Name = m.Name };
            entry.Address = m.Address;
            entry.Source = code.Trim();
            entry.Manifest = m;
            if (existing == null) _cfg.Servers.Add(entry);

            await CheckServerAsync(entry);
            _cfg.Save();
            RefreshServerList();
            ListServers.SelectedItem = entry;
            if (entry.StatusText.StartsWith("Faltan"))
                Info($"«{m.Name}» agregado. Faltan mods: pulsa «Recargar mods» o «Entrar al servidor» para instalarlos.");
        }
        catch (Exception ex) { Progress.IsIndeterminate = false; Error(ex); }
    }

    void BtnRemoveServer_Click(object sender, RoutedEventArgs e)
    {
        if (ListServers.SelectedItem is not ServerEntry s) return;
        if (Msg.Show(this, $"¿Quitar «{s.Name}» de la lista? (No borra sus mods)", "Quitar",
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        _cfg.Servers.Remove(s);
        _cfg.Save();
        RefreshServerList();
    }

    void BtnAddr_Click(object sender, RoutedEventArgs e)
    {
        if (ListServers.SelectedItem is not ServerEntry s) { Info("Selecciona un servidor de la lista."); return; }
        var a = Dialogs.Prompt(this, "IP y puerto del juego",
            "Dirección con la que entras al mundo (IP:puerto). El puerto de «Abrir a LAN» cambia cada vez: " +
            "pon aquí el que sale en el chat de tu amigo.\nDéjalo vacío para usar la que publicó el anfitrión.",
            string.IsNullOrWhiteSpace(s.AddrOverride) ? s.Address : s.AddrOverride);
        if (a == null) return;
        s.AddrOverride = a.Trim();
        if (s.AddrOverride != "") s.Address = s.AddrOverride;
        else if (s.Manifest != null) s.Address = s.Manifest.Address;
        _cfg.Save();
        RefreshServerList();
    }

    /// <summary>Muestra lo que falta y, si el usuario acepta, lo instala. Devuelve false si canceló.</summary>
    async Task<bool> OfferInstallAsync(ServerEntry s, ServerManifest m, InstanceConfig inst, SyncPlan plan, string question)
    {
        if (!plan.Any) return true;
        var all = plan.Mods.Concat(plan.Shaders).ToList();
        var lines = string.Join("\n", all.Take(15).Select(f => "• " + f.FileName));
        if (all.Count > 15) lines += $"\n… y {all.Count - 15} más";
        var ask = Msg.Show(this,
            $"Falta instalar {plan.Count} archivo(s) del servidor «{s.Name}»:\n\n{lines}\n\n" +
            $"Se instalarán en el perfil «{inst.Name}» (Minecraft {m.McVersion}, {m.Loader} {m.LoaderVersion}).\n\n{question}",
            "Mods necesarios", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (ask != MessageBoxResult.Yes) { Report("Cancelado", 0, 0); return false; }
        await ServerSync.ApplyAsync(m, inst.Name, plan, Report);
        return true;
    }

    void WarnUnresolved(ServerManifest m)
    {
        if (m.Unresolved.Count > 0)
            Info("Ojo: el anfitrión tiene archivos que no se pudieron compartir automáticamente. " +
                 "Pídeselos directamente:\n\n" + string.Join("\n", m.Unresolved.Take(15).Select(x => "• " + x)));
    }

    async void BtnReload_Click(object sender, RoutedEventArgs e)
    {
        if (ListServers.SelectedItem is not ServerEntry s) { Info("Selecciona un servidor de la lista."); return; }
        if (_busy) return;
        SetBusy(true);
        try
        {
            Report("Pidiendo la lista de mods al anfitrión...", 0, 0);
            await RefreshManifestAsync(s);
            var m = s.Manifest ?? throw new InvalidOperationException("Este servidor no tiene datos de mods.");
            var inst = ServerSync.EnsureInstance(m, s);
            var plan = await Task.Run(() => ServerSync.Plan(m, inst.Name));

            if (!plan.Any)
            {
                s.StatusText = "Al día";
                Report("Al día", 0, 0); Progress.IsIndeterminate = false;
                Info("Ya tienes todos los mods de «" + s.Name + "». No falta nada.");
            }
            else if (await OfferInstallAsync(s, m, inst, plan, "¿Quieres instalarlos ahora?"))
            {
                s.StatusText = "Al día";
                Report("Mods instalados", 100, 100);
                Info("Listo, ya tienes todo. Pulsa «Entrar al servidor» cuando quieras jugar.");
            }
            WarnUnresolved(m);
            _cfg.Save();
            RefreshServerList();
            RefreshInstances();
            await CheckServersAsync();
        }
        catch (Exception ex) { Report("Error", 0, 0); Progress.IsIndeterminate = false; Error(ex); }
        finally { SetBusy(false); }
    }

    async void BtnJoin_Click(object sender, RoutedEventArgs e)
    {
        if (ListServers.SelectedItem is not ServerEntry s) { Info("Selecciona un servidor de la lista."); return; }
        if (_busy) return;
        SetBusy(true);
        try
        {
            Report("Revisando los mods del servidor...", 0, 0);
            try { await RefreshManifestAsync(s); }
            catch (Exception ex) when (s.Manifest != null)
            {
                if (Msg.Show(this, ex.Message + "\n\nSe usará la última lista guardada. ¿Continuar?", "Anfitrión no disponible",
                        MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) { Report("Cancelado", 0, 0); return; }
            }
            var m = s.Manifest ?? throw new InvalidOperationException("Este servidor no tiene datos de mods.");

            var inst = ServerSync.EnsureInstance(m, s);
            var plan = await Task.Run(() => ServerSync.Plan(m, inst.Name));
            if (!await OfferInstallAsync(s, m, inst, plan, "¿Instalar y entrar?")) return;
            WarnUnresolved(m);

            s.StatusText = "Al día";
            RefreshServerList();
            _cfg.Save();
            Banner.Visibility = Visibility.Collapsed;

            await RunGameAsync(inst, string.IsNullOrWhiteSpace(s.Address) ? m.Address : s.Address);
        }
        catch (Exception ex) { Report("Error", 0, 0); Progress.IsIndeterminate = false; Error(ex); }
        finally { SetBusy(false); }
    }

    // ---------------------------------------------------------------- anfitrión
    void StartHosting()
    {
        _sync.Stop();
        if (_cfg.Hosted.Count == 0) { TxtHostStatus.Text = ""; return; }
        if (_sync.Start())
            TxtHostStatus.Text = $"📡 Compartiendo {_cfg.Hosted.Count} mundo(s) en el puerto {_cfg.SyncPort}. Mantén el launcher abierto para que tus amigos puedan recargar.";
        else
            TxtHostStatus.Text = "⚠ No se pudo compartir tus mundos: " + _sync.Error;
    }

    async void BtnPublish_Click(object sender, RoutedEventArgs e)
    {
        var candidates = _instances.Where(i => i.Loader != "vanilla").ToList();
        if (candidates.Count == 0) { Info("Necesitas un perfil con Fabric, Forge o NeoForge que tenga los mods de tu mundo."); return; }

        var pick = Dialogs.Choose(this, "Compartir mi mundo", "¿Qué perfil tiene los mods de tu mundo?",
            candidates.Select(i => i.Name), Current?.Name);
        if (pick == null) return;
        var inst = candidates.First(i => i.Name == pick);

        var prev = _cfg.Hosted.FirstOrDefault(h => h.Instance == inst.Name);
        var name = Dialogs.Prompt(this, "Compartir mi mundo",
            "Nombre de tu servidor/mundo (así lo verán tus amigos):", prev?.Name ?? inst.Name);
        if (string.IsNullOrWhiteSpace(name)) return;
        var addr = Dialogs.Prompt(this, "Compartir mi mundo",
            "Tu IP con la que tus amigos entran al juego (IP:puerto), ej. 26.208.209.255:25565.\n" +
            "Con Radmin usa tu IP de Radmin; en la misma red, tu IP local:",
            prev?.Address ?? "");
        if (string.IsNullOrWhiteSpace(addr)) return;
        addr = addr.Trim();

        var w = prev ?? new HostedWorld { Instance = inst.Name };
        var oldName = w.Name; var oldAddr = w.Address;
        w.Name = name.Trim();
        w.Address = addr;
        bool isNew = prev == null;
        if (isNew) _cfg.Hosted.Add(w);

        try
        {
            Report("Preparando la lista de mods...", 0, 0);
            StartHosting();
            var code = await _sync.GetCodeAsync(w);
            var m = ServerSync.Decode(code);
            _cfg.Save();
            Report("Listo", 0, 0); Progress.IsIndeterminate = false;

            var host = addr.Split(':')[0];
            var link = $"http://{host}:{_cfg.SyncPort}/{Uri.EscapeDataString(w.Name)}";
            var intro = $"Listo: {m.Mods.Count} mods y {m.Shaders.Count} shaders " +
                        $"(Minecraft {m.McVersion}, {m.Loader} {m.LoaderVersion}).\n\n" +
                        "Pásale este ENLACE a tus amigos UNA sola vez (Servidores → Agregar enlace). " +
                        "Luego, cuando instales mods nuevos, solo diles que pulsen «Recargar mods»: tu launcher " +
                        "les manda la lista y los archivos directamente.\n\n" +
                        "• Mantén tu launcher abierto mientras juegan.\n" +
                        "• Si Windows pregunta por el firewall, pulsa «Permitir».\n" +
                        $"• Si no usan Radmin ni la misma red, abre el puerto TCP {_cfg.SyncPort} en tu router.";
            if (m.Unresolved.Count > 0)
                intro += $"\n\n⚠ {m.Unresolved.Count} archivo(s) no se pudieron incluir: " + string.Join(", ", m.Unresolved.Take(8));
            Dialogs.ShowText(this, "Enlace de tu mundo", intro, link, $"{InstanceService.SafeName(w.Name)}.txt");
        }
        catch (Exception ex)
        {
            Progress.IsIndeterminate = false;
            if (isNew) _cfg.Hosted.Remove(w); else { w.Name = oldName; w.Address = oldAddr; }
            StartHosting();
            Error(ex);
        }
    }

    // ================================================================ ajustes
    void BtnSaveSettings_Click(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(TxtRam.Text.Trim(), out var ram) || ram < 1024)
        {
            Info("La RAM debe ser un número en MB, mínimo 1024.");
            return;
        }
        if (!int.TryParse(TxtSyncPort.Text.Trim(), out var port) || port < 1024 || port > 65535)
        {
            Info("El puerto para compartir mods debe estar entre 1024 y 65535.");
            return;
        }
        _cfg.AutoBackup = ChkAutoBackup.IsChecked == true;
        bool portChanged = port != _cfg.SyncPort;
        _cfg.SyncPort = port;
        _cfg.RamMb = ram;
        _cfg.JavaPath = TxtJava.Text.Trim();
        _cfg.CurseForgeKey = TxtCfKey.Text.Trim();
        _cfg.Save();
        if (portChanged) StartHosting();
        Info("Ajustes guardados.");
    }

    void BtnOpenRoot_Click(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(AppPaths.Root);
        Process.Start("explorer.exe", $"\"{AppPaths.Root}\"");
    }
}
