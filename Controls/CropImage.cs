using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WpfAnimatedGif;

namespace MiLauncher;

/// <summary>
/// Muestra una imagen (o GIF animado) llenando el cuadro, con zoom (1 = ajustada) y posición (-1..1) elegidos por el usuario,
/// y con las esquinas redondeadas.
/// </summary>
public class CropImage : Grid
{
    readonly Image _img = new()
    {
        Stretch = Stretch.Fill,
        HorizontalAlignment = HorizontalAlignment.Left,
        VerticalAlignment = VerticalAlignment.Top
    };

    public CropImage()
    {
        ClipToBounds = true;
        Children.Add(_img);
    }

    public static readonly DependencyProperty SourceProperty = DependencyProperty.Register(
        nameof(Source), typeof(ImageSource), typeof(CropImage), new PropertyMetadata(null, OnSourceChanged));
    public static readonly DependencyProperty ZoomProperty = DependencyProperty.Register(
        nameof(Zoom), typeof(double), typeof(CropImage), new PropertyMetadata(1.0, OnLayoutChanged));
    public static readonly DependencyProperty OffsetXProperty = DependencyProperty.Register(
        nameof(OffsetX), typeof(double), typeof(CropImage), new PropertyMetadata(0.0, OnLayoutChanged));
    public static readonly DependencyProperty OffsetYProperty = DependencyProperty.Register(
        nameof(OffsetY), typeof(double), typeof(CropImage), new PropertyMetadata(0.0, OnLayoutChanged));
    public static readonly DependencyProperty RadiusProperty = DependencyProperty.Register(
        nameof(Radius), typeof(double), typeof(CropImage), new PropertyMetadata(0.0, OnLayoutChanged));

    public ImageSource? Source { get => (ImageSource?)GetValue(SourceProperty); set => SetValue(SourceProperty, value); }
    public double Zoom { get => (double)GetValue(ZoomProperty); set => SetValue(ZoomProperty, value); }
    public double OffsetX { get => (double)GetValue(OffsetXProperty); set => SetValue(OffsetXProperty, value); }
    public double OffsetY { get => (double)GetValue(OffsetYProperty); set => SetValue(OffsetYProperty, value); }
    public double Radius { get => (double)GetValue(RadiusProperty); set => SetValue(RadiusProperty, value); }

    static void OnSourceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var c = (CropImage)d;
        ImageBehavior.SetAnimatedSource(c._img, e.NewValue as ImageSource);
        c.Update();
    }

    static void OnLayoutChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) => ((CropImage)d).Update();

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        Update();
    }

    /// <summary>Tamaño al que se dibuja la imagen dentro de un cuadro w×h con ese zoom (llena el cuadro como mínimo).</summary>
    public static (double W, double H) DisplaySize(ImageSource? src, double w, double h, double zoom)
    {
        if (src is not BitmapSource bs || bs.PixelWidth == 0 || bs.PixelHeight == 0 || w <= 0 || h <= 0) return (w, h);
        double s = Math.Max(w / bs.PixelWidth, h / bs.PixelHeight) * Math.Max(1, zoom);
        return (bs.PixelWidth * s, bs.PixelHeight * s);
    }

    void Update()
    {
        double w = ActualWidth, h = ActualHeight;
        if (w <= 0 || h <= 0) return;
        Clip = new RectangleGeometry(new Rect(0, 0, w, h), Radius, Radius);

        var (dw, dh) = DisplaySize(Source, w, h, Zoom);
        double ox = Math.Clamp(OffsetX, -1, 1), oy = Math.Clamp(OffsetY, -1, 1);
        // offset positivo = se ve más la parte derecha/inferior de la imagen
        double x = (w - dw) / 2 - ox * (dw - w) / 2;
        double y = (h - dh) / 2 - oy * (dh - h) / 2;
        _img.Width = dw;
        _img.Height = dh;
        _img.Margin = new Thickness(x, y, 0, 0);
    }
}
