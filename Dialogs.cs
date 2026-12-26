using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace MiLauncher;

public record CropResult(double Zoom, double X, double Y);

public record NewInstanceResult(string Name, string McVersion, string Loader, string? IconPath = null);

public static class Dialogs
{
    static Brush Res(string key) => (Brush)Application.Current.Resources[key];

    static Window Make(Window? owner, string title, double width = 520) => new()
    {
        Title = title,
        Owner = owner,
        WindowStartupLocation = owner == null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner,
        Width = width + 32,
        SizeToContent = SizeToContent.Height,
        ResizeMode = ResizeMode.NoResize,
        WindowStyle = WindowStyle.None,
        AllowsTransparency = true,
        Background = Brushes.Transparent,
        ShowInTaskbar = false,
        Foreground = Res("TextBrush"),
        FontFamily = new FontFamily("Segoe UI"),
        FontSize = 13
    };

    /// <summary>Pone el contenido dentro del marco OBSYD (barra de título, borde redondeado, sombra).</summary>
    internal static void ShellPublic(Window win, UIElement body) => Shell(win, body);

    static void Shell(Window win, UIElement body)
    {
        var close = new Button
        {
            Content = "✕", Background = Brushes.Transparent, BorderThickness = new Thickness(0),
            Padding = new Thickness(10, 3, 10, 3), Foreground = Res("MutedBrush"), IsTabStop = false
        };
        close.Click += (_, _) => { try { win.DialogResult = false; } catch { win.Close(); } };

        var bar = new DockPanel { Margin = new Thickness(20, 12, 10, 0), LastChildFill = true };
        DockPanel.SetDock(close, Dock.Right);
        bar.Children.Add(close);
        bar.Children.Add(new TextBlock
        {
            Text = win.Title, FontWeight = FontWeights.Bold, FontSize = 14,
            VerticalAlignment = VerticalAlignment.Center, Foreground = Res("MutedBrush")
        });
        bar.MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) try { win.DragMove(); } catch { } };
        bar.Background = Brushes.Transparent;

        var stack = new StackPanel();
        stack.Children.Add(new Border
        {
            Height = 3, CornerRadius = new CornerRadius(14, 14, 0, 0),
            Background = (Brush)Application.Current.Resources["AccentGradient"]
        });
        stack.Children.Add(bar);
        stack.Children.Add(body);

        win.Content = new Border
        {
            Margin = new Thickness(16),
            Effect = new DropShadowEffect { BlurRadius = 24, ShadowDepth = 0, Opacity = 0.7, Color = ((SolidColorBrush)Res("AccentDeepBrush")).Color },
            Child = new Border
            {
                Background = Res("BgBrush"), BorderBrush = Res("LineBrush"), BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(14), Child = stack, SnapsToDevicePixels = true
            }
        };
    }

    static Button Btn(string text, bool isDefault = false, bool isCancel = false)
    {
        var b = Btn0(text, isDefault, isCancel);
        if (isDefault) b.Style = (Style)Application.Current.Resources["Primary"];
        return b;
    }

    static Button Btn0(string text, bool isDefault, bool isCancel) => new()
    {
        Content = text,
        MinWidth = 90,
        Padding = new Thickness(10, 6, 10, 6),
        Margin = new Thickness(8, 0, 0, 0),
        IsDefault = isDefault,
        IsCancel = isCancel
    };


    public static string? Prompt(Window owner, string title, string label, string initial = "", bool multiline = false)
    {
        var win = Make(owner, title);
        var tb = new TextBox
        {
            Text = initial,
            Margin = new Thickness(0, 8, 0, 14),
            Padding = new Thickness(6),
            TextWrapping = TextWrapping.Wrap
        };
        if (multiline)
        {
            tb.AcceptsReturn = true;
            tb.Height = 150;
            tb.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        }
        var ok = Btn("Aceptar", isDefault: !multiline);
        var cancel = Btn("Cancelar", isCancel: true);
        ok.Click += (_, _) => win.DialogResult = true;

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);

        var root = new StackPanel { Margin = new Thickness(20) };
        root.Children.Add(new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap });
        root.Children.Add(tb);
        root.Children.Add(buttons);
        Shell(win, root);
        win.Loaded += (_, _) => tb.Focus();
        return win.ShowDialog() == true ? tb.Text : null;
    }

    public static string? Choose(Window owner, string title, string label, IEnumerable<string> items, string? selected = null)
    {
        var win = Make(owner, title, 460);
        var cb = new ComboBox { Margin = new Thickness(0, 8, 0, 16) };
        foreach (var i in items) cb.Items.Add(i);
        if (selected != null && cb.Items.Contains(selected)) cb.SelectedItem = selected;
        else if (cb.Items.Count > 0) cb.SelectedIndex = 0;

        var ok = Btn("Aceptar", isDefault: true);
        var cancel = Btn("Cancelar", isCancel: true);
        ok.Click += (_, _) => win.DialogResult = true;
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);

        var root = new StackPanel { Margin = new Thickness(20) };
        root.Children.Add(new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap });
        root.Children.Add(cb);
        root.Children.Add(buttons);
        Shell(win, root);
        return win.ShowDialog() == true ? cb.SelectedItem as string : null;
    }

    public static void ShowText(Window owner, string title, string intro, string text, string? saveName = null)
    {
        var win = Make(owner, title, 620);
        var tb = new TextBox
        {
            Text = text,
            IsReadOnly = true,
            Height = 170,
            TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Margin = new Thickness(0, 10, 0, 14),
            Padding = new Thickness(6)
        };
        var copy = Btn("Copiar");
        copy.Click += (_, _) => { Clipboard.SetText(text); copy.Content = "¡Copiado!"; };
        var save = Btn("Guardar archivo...");
        save.Click += (_, _) =>
        {
            var dlg = new Microsoft.Win32.SaveFileDialog { FileName = saveName ?? "servidor.milc.txt", Filter = "Texto|*.txt" };
            if (dlg.ShowDialog(win) == true) File.WriteAllText(dlg.FileName, text);
        };
        var close = Btn("Cerrar", isCancel: true);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(copy);
        buttons.Children.Add(save);
        buttons.Children.Add(close);

        var root = new StackPanel { Margin = new Thickness(20) };
        root.Children.Add(new TextBlock { Text = intro, TextWrapping = TextWrapping.Wrap });
        root.Children.Add(tb);
        root.Children.Add(buttons);
        Shell(win, root);
        win.ShowDialog();
    }

    public static void ShowLog(Window owner, string title, Func<string> get)
    {
        var win = Make(owner, title, 820);
        var tb = new TextBox
        {
            IsReadOnly = true, Height = 420, FontFamily = new FontFamily("Consolas"), FontSize = 12,
            TextWrapping = TextWrapping.NoWrap, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 10, 0, 14), Padding = new Thickness(8)
        };
        void Refresh()
        {
            var t = get();
            if (tb.Text != t) { tb.Text = t; tb.ScrollToEnd(); }
        }
        Refresh();
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) => Refresh();
        timer.Start();
        win.Closed += (_, _) => timer.Stop();

        var copy = Btn("Copiar");
        copy.Click += (_, _) => { if (tb.Text != "") Clipboard.SetText(tb.Text); copy.Content = "¡Copiado!"; };
        var close = Btn("Cerrar", isDefault: true, isCancel: true);
        close.Click += (_, _) => win.Close();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(copy);
        buttons.Children.Add(close);

        var root = new StackPanel { Margin = new Thickness(20) };
        root.Children.Add(new TextBlock { Text = "Salida del juego (se actualiza sola mientras juegas):", TextWrapping = TextWrapping.Wrap });
        root.Children.Add(tb);
        root.Children.Add(buttons);
        Shell(win, root);
        win.ShowDialog();
    }

    /// <summary>Ventana para encuadrar una imagen: zoom, posición y arrastre con el mouse. Devuelve null si se cancela.</summary>
    public static CropResult? CropIcon(Window owner, string imagePath, string title = "Ajustar la imagen", CropResult? initial = null)
    {
        var src = ProfileTile.LoadFile(imagePath);
        if (src == null)
        {
            Msg.Show(owner, "No se pudo abrir la imagen. Prueba con un PNG, JPG o GIF.", title, MessageBoxButton.OK, MessageBoxImage.Error);
            return null;
        }

        const double S = 300;
        var win = Make(owner, title, 520);

        var view = new CropImage
        {
            Width = S, Height = S, Radius = 28, Source = src,
            Zoom = initial?.Zoom ?? 1, OffsetX = initial?.X ?? 0, OffsetY = initial?.Y ?? 0
        };
        var frame = new Border
        {
            Width = S + 4, Height = S + 4, CornerRadius = new CornerRadius(30), Child = view,
            BorderBrush = Res("AccentBrush"), BorderThickness = new Thickness(2), Background = Res("Surface2Brush"),
            Cursor = Cursors.SizeAll, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 12, 0, 12)
        };
        var small = new CropImage
        {
            Width = 72, Height = 72, Radius = 14, Source = src,
            Zoom = initial?.Zoom ?? 1, OffsetX = initial?.X ?? 0, OffsetY = initial?.Y ?? 0
        };

        Slider MakeSlider(double min, double max, double value) => new()
        {
            Minimum = min, Maximum = max, Value = value, Margin = new Thickness(0, 2, 0, 10)
        };
        var zoom = MakeSlider(1, 4, initial?.Zoom ?? 1);
        var sx = MakeSlider(-1, 1, initial?.X ?? 0);
        var sy = MakeSlider(-1, 1, initial?.Y ?? 0);

        void Sync()
        {
            view.Zoom = zoom.Value; view.OffsetX = sx.Value; view.OffsetY = sy.Value;
            small.Zoom = zoom.Value; small.OffsetX = sx.Value; small.OffsetY = sy.Value;
        }
        zoom.ValueChanged += (_, _) => Sync();
        sx.ValueChanged += (_, _) => Sync();
        sy.ValueChanged += (_, _) => Sync();

        // arrastrar la imagen con el mouse y zoom con la rueda
        Point last = default;
        frame.MouseLeftButtonDown += (_, e) => { last = e.GetPosition(frame); frame.CaptureMouse(); };
        frame.MouseLeftButtonUp += (_, _) => frame.ReleaseMouseCapture();
        frame.MouseMove += (_, e) =>
        {
            if (!frame.IsMouseCaptured) return;
            var p = e.GetPosition(frame);
            double dx = p.X - last.X, dy = p.Y - last.Y;
            last = p;
            var (dw, dh) = CropImage.DisplaySize(src, S, S, zoom.Value);
            double slackX = (dw - S) / 2, slackY = (dh - S) / 2;
            if (slackX > 0.5) sx.Value = Math.Clamp(sx.Value - dx / slackX, -1, 1);
            if (slackY > 0.5) sy.Value = Math.Clamp(sy.Value - dy / slackY, -1, 1);
        };
        frame.MouseWheel += (_, e) => zoom.Value = Math.Clamp(zoom.Value + e.Delta / 1200.0, 1, 4);

        var reset = Btn("Restablecer");
        reset.Click += (_, _) => { zoom.Value = 1; sx.Value = 0; sy.Value = 0; };
        var ok = Btn("Aceptar", isDefault: true);
        var cancel = Btn("Cancelar", isCancel: true);
        ok.Click += (_, _) => win.DialogResult = true;
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 6, 0, 0) };
        buttons.Children.Add(reset);
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);

        var preview = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 12) };
        preview.Children.Add(small);
        preview.Children.Add(new TextBlock
        {
            Text = "Así se verá en la lista de perfiles", Foreground = Res("MutedBrush"),
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 0, 0)
        });

        var root = new StackPanel { Margin = new Thickness(20) };
        root.Children.Add(new TextBlock
        {
            Text = "Arrastra la imagen para moverla y usa la rueda del mouse o las barras para acercarla.",
            TextWrapping = TextWrapping.Wrap, Foreground = Res("MutedBrush")
        });
        root.Children.Add(frame);
        root.Children.Add(preview);
        root.Children.Add(new TextBlock { Text = "Zoom", FontWeight = FontWeights.SemiBold });
        root.Children.Add(zoom);
        root.Children.Add(new TextBlock { Text = "Posición horizontal", FontWeight = FontWeights.SemiBold });
        root.Children.Add(sx);
        root.Children.Add(new TextBlock { Text = "Posición vertical", FontWeight = FontWeights.SemiBold });
        root.Children.Add(sy);
        root.Children.Add(buttons);
        Shell(win, root);

        return win.ShowDialog() == true ? new CropResult(zoom.Value, sx.Value, sy.Value) : null;
    }

    public static NewInstanceResult? NewInstance(Window owner, List<McVersion> versions)
    {
        var win = Make(owner, "Nuevo perfil", 440);
        var name = new TextBox { Padding = new Thickness(6), Margin = new Thickness(0, 4, 0, 12) };
        var ver = new ComboBox { Padding = new Thickness(6), Margin = new Thickness(0, 4, 0, 12) };
        foreach (var v in versions) ver.Items.Add(v.Id);
        ver.SelectedIndex = 0;
        var loader = new ComboBox { Padding = new Thickness(6), Margin = new Thickness(0, 4, 0, 16) };
        foreach (var l in new[] { "fabric", "forge", "neoforge", "vanilla" }) loader.Items.Add(l);
        loader.SelectedIndex = 0;

        string? iconPath = null;
        var iconLbl = new TextBlock
        {
            Text = "Sin imagen (se usa el icono del loader)", Foreground = Res("MutedBrush"),
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis
        };
        var iconBtn = Btn("Elegir imagen…");
        iconBtn.Margin = new Thickness(0);
        iconBtn.Click += (_, _) =>
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Filter = "Imágenes (png, jpg, gif)|*.png;*.jpg;*.jpeg;*.gif;*.bmp" };
            if (dlg.ShowDialog(win) == true) { iconPath = dlg.FileName; iconLbl.Text = Path.GetFileName(dlg.FileName); }
        };
        var iconRow = new DockPanel { Margin = new Thickness(0, 4, 0, 16) };
        DockPanel.SetDock(iconBtn, Dock.Left);
        iconRow.Children.Add(iconBtn);
        iconRow.Children.Add(iconLbl);

        var ok = Btn("Crear", isDefault: true);
        var cancel = Btn("Cancelar", isCancel: true);
        ok.Click += (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(name.Text)) { Msg.Show(win, "Escribe un nombre.", "Nuevo perfil", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
            win.DialogResult = true;
        };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);

        var root = new StackPanel { Margin = new Thickness(20) };
        root.Children.Add(new TextBlock { Text = "Nombre del perfil" });
        root.Children.Add(name);
        root.Children.Add(new TextBlock { Text = "Versión de Minecraft" });
        root.Children.Add(ver);
        root.Children.Add(new TextBlock { Text = "Loader de mods" });
        root.Children.Add(loader);
        root.Children.Add(new TextBlock { Text = "Imagen del perfil (opcional: PNG, JPG o GIF)" });
        root.Children.Add(iconRow);
        root.Children.Add(buttons);
        Shell(win, root);

        if (win.ShowDialog() != true) return null;
        return new NewInstanceResult(name.Text.Trim(), (string)ver.SelectedItem, (string)loader.SelectedItem, iconPath);
    }
}

/// <summary>Reemplazo de MessageBox con el estilo de OBSYD Launcher.</summary>
public static class Msg
{
    public static MessageBoxResult Show(Window? owner, string text, string title = "OBSYD Launcher",
        MessageBoxButton buttons = MessageBoxButton.OK, MessageBoxImage icon = MessageBoxImage.None)
    {
        var win = new Window
        {
            Title = title, Owner = owner,
            WindowStartupLocation = owner == null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner,
            Width = 572, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize,
            WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent,
            ShowInTaskbar = false, Foreground = (Brush)Application.Current.Resources["TextBrush"],
            FontFamily = new FontFamily("Segoe UI"), FontSize = 13
        };
        var result = MessageBoxResult.None;

        var (glyph, color) = icon switch
        {
            MessageBoxImage.Error => ("✕", "#F0506E"),
            MessageBoxImage.Warning => ("!", "#F5B73B"),
            MessageBoxImage.Question => ("?", "#B26BFF"),
            MessageBoxImage.Information => ("i", "#B26BFF"),
            _ => ("", "#B26BFF")
        };
        var c = (Color)ColorConverter.ConvertFromString(color)!;

        var row = new Grid { Margin = new Thickness(22, 6, 22, 18) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        if (glyph != "")
        {
            row.Children.Add(new Border
            {
                Width = 42, Height = 42, CornerRadius = new CornerRadius(21), VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 2, 16, 0),
                Background = new SolidColorBrush(Color.FromArgb(0x30, c.R, c.G, c.B)),
                BorderBrush = new SolidColorBrush(c), BorderThickness = new Thickness(1.5),
                Child = new TextBlock
                {
                    Text = glyph, FontSize = 20, FontWeight = FontWeights.Bold, Foreground = new SolidColorBrush(c),
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
                }
            });
        }
        var msg = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 14, LineHeight = 21 };
        var scroll = new ScrollViewer
        {
            Content = msg, MaxHeight = 380, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(scroll, 1);
        row.Children.Add(scroll);

        var panel = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(22, 0, 22, 20) };
        void Add(string label, MessageBoxResult r, bool def, bool cancel)
        {
            var b = new Button
            {
                Content = label, MinWidth = 96, Padding = new Thickness(18, 8, 18, 8), Margin = new Thickness(8, 0, 0, 0),
                IsDefault = def, IsCancel = cancel
            };
            if (def) b.Style = (Style)Application.Current.Resources["Primary"];
            b.Click += (_, _) => { result = r; win.DialogResult = true; };
            panel.Children.Add(b);
        }
        switch (buttons)
        {
            case MessageBoxButton.OK: Add("Aceptar", MessageBoxResult.OK, true, true); break;
            case MessageBoxButton.OKCancel: Add("Cancelar", MessageBoxResult.Cancel, false, true); Add("Aceptar", MessageBoxResult.OK, true, false); break;
            case MessageBoxButton.YesNo: Add("No", MessageBoxResult.No, false, true); Add("Sí", MessageBoxResult.Yes, true, false); break;
            default: Add("Cancelar", MessageBoxResult.Cancel, false, true); Add("No", MessageBoxResult.No, false, false); Add("Sí", MessageBoxResult.Yes, true, false); break;
        }

        var body = new StackPanel();
        body.Children.Add(row);
        body.Children.Add(panel);
        Shell0(win, body);
        win.ShowDialog();
        if (result == MessageBoxResult.None)
            result = buttons switch
            {
                MessageBoxButton.OK => MessageBoxResult.OK,
                MessageBoxButton.YesNo => MessageBoxResult.No,
                _ => MessageBoxResult.Cancel
            };
        return result;
    }

    static void Shell0(Window win, UIElement body) => Dialogs.ShellPublic(win, body);
}
