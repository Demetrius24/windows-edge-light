using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace EdgeLight.App.Rendering;

/// <summary>
/// Свічення рамки: три шари (ядро / ореол / розсіяння), сумарний профіль яких
/// малюється однією лінійною градієнтною смугою на кожен бік екрана.
///
/// Чому не BlurEffect на трьох рамках: WPF обрізає ефект по межах елемента,
/// тому смуга, що виходить за край екрана, втрачає половину енергії розмиття —
/// при широкій рамці вздовж межі з'являється темний рубчик. Плюс ціна: 2–4 с
/// на кадр у повній роздільності. Аналітичний профіль дає точний край,
/// рівно задане розповсюдження і малюється вектором майже безкоштовно.
/// </summary>
public sealed class GlowSurface : Grid
{
    /// <summary>Далі цієї відстані від краю свічення не тягнеться.</summary>
    private const double Reach = 120;

    private const int Stops = 32;

    public static readonly DependencyProperty LineWidthProperty = DependencyProperty.Register(
        nameof(LineWidth), typeof(double), typeof(GlowSurface),
        new FrameworkPropertyMetadata(4.0, FrameworkPropertyMetadataOptions.AffectsRender, OnVisualChanged));

    public static readonly DependencyProperty KelvinProperty = DependencyProperty.Register(
        nameof(Kelvin), typeof(int), typeof(GlowSurface),
        new FrameworkPropertyMetadata(4300, FrameworkPropertyMetadataOptions.AffectsRender, OnVisualChanged));

    public static readonly DependencyProperty IntensityProperty = DependencyProperty.Register(
        nameof(Intensity), typeof(double), typeof(GlowSurface),
        new FrameworkPropertyMetadata(65.0, FrameworkPropertyMetadataOptions.AffectsRender, OnVisualChanged));

    public static readonly DependencyProperty ScaleProperty = DependencyProperty.Register(
        nameof(Scale), typeof(double), typeof(GlowSurface),
        new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.AffectsRender, OnVisualChanged));

    public static readonly DependencyProperty ClipRadiusProperty = DependencyProperty.Register(
        nameof(ClipRadius), typeof(double), typeof(GlowSurface),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender, OnVisualChanged));

    private readonly Canvas _canvas = new();

    public GlowSurface()
    {
        ClipToBounds = false;
        Background = Brushes.Transparent;
        Children.Add(_canvas);
        SizeChanged += (_, _) => Rebuild();
    }

    /// <summary>Товщина рамки в пікселях (2–90).</summary>
    public double LineWidth
    {
        get => (double)GetValue(LineWidthProperty);
        set => SetValue(LineWidthProperty, value);
    }

    /// <summary>Температура свічення в кельвінах (2000–6500).</summary>
    public int Kelvin
    {
        get => (int)GetValue(KelvinProperty);
        set => SetValue(KelvinProperty, value);
    }

    /// <summary>Інтенсивність у відсотках; 65 % — базові прозорості зі специфікації.</summary>
    public double Intensity
    {
        get => (double)GetValue(IntensityProperty);
        set => SetValue(IntensityProperty, value);
    }

    /// <summary>
    /// Масштаб малювання: усе, включно з бюджетом градієнта, множиться на нього.
    /// Прев'ю в панелі малює рамку в масштабі реального екрана, а не 1:1,
    /// щоб 90 px не закривали весь прев'ю-прямокутник.
    /// </summary>
    public double Scale
    {
        get => (double)GetValue(ScaleProperty);
        set => SetValue(ScaleProperty, value);
    }

    /// <summary>Радіус заокруглення контейнера (для прев'ю-стрічки).</summary>
    public double ClipRadius
    {
        get => (double)GetValue(ClipRadiusProperty);
        set => SetValue(ClipRadiusProperty, value);
    }

    private static void OnVisualChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        ((GlowSurface)d).Rebuild();

    private void Rebuild()
    {
        var width = ActualWidth;
        var height = ActualHeight;
        if (width <= 1 || height <= 1) return;

        _canvas.Children.Clear();
        Clip = ClipRadius > 0
            ? new RectangleGeometry(new Rect(0, 0, width, height), ClipRadius, ClipRadius)
            : null;

        var color = KelvinColor.FromKelvin(Kelvin);
        var s = Math.Clamp(Scale, 0.01, 10.0);
        var reach = Reach * s;
        var w = Math.Clamp(LineWidth, 1.0, 90.0) * s;

        // До 65 % — базова яскравість зі специфікації. Вище — режим «максимум»:
        // ядро вибілюється (як у macOS, де на максимумі тіло смуги біле,
        // а відтінок температури лишається в ореолі), інакше 100 % нічого не додає,
        // бо ядро вже впирається в колір.
        var level = Math.Clamp(Intensity, 0, 100);
        var scale = level <= 65
            ? level / 65.0
            : 1.0 + (level - 65) / 35.0 * 0.95;

        if (scale <= 0) return;

        var whiten = Math.Clamp((level - 65) / 35.0, 0, 1) * 0.45;
        var coreColor = Mix(color, Colors.White, whiten);

        // Ядро — уся ширина слайдера, далі косинусний спад. Хвіст росте разом із шириною
        // (≈ 1.2 · w, не менше 24 px), але не виходить за Reach — бюджет градієнта.
        var core = w;
        var coreSoft = Math.Clamp(w * 1.2, 24.0 * s, reach - w);
        var halo = Math.Max(2.0 * s, w * 0.45);
        var haloSoft = Math.Max(4.0 * s, (reach - w) * 0.45);

        var layers = new[]
        {
            new Layer(core, coreSoft, 1.00, coreColor),
            new Layer(halo, haloSoft, 0.45, color),
        };

        var vertical = Math.Min(reach, height);
        var horizontal = Math.Min(reach, width);

        AddEdge(scale, layers, 0, 0, width, vertical, horizontal: false, reverse: false);
        AddEdge(scale, layers, 0, height - vertical, width, vertical, horizontal: false, reverse: true);
        AddEdge(scale, layers, 0, 0, horizontal, height, horizontal: true, reverse: false);
        AddEdge(scale, layers, width - horizontal, 0, horizontal, height, horizontal: true, reverse: true);
    }

    /// <summary>Шар свічення: товщина, м'якість, базова прозорість і власний колір.</summary>
    private readonly record struct Layer(double Thickness, double Soft, double Opacity, Color Color);

    /// <summary>
    /// Профіль на відстані d від краю: шари не додаються, а накладаються (1 - Π(1 - a)),
    /// тому колір у точці — зважене змішування внесків шарів.
    /// </summary>
    private static (double Alpha, Color Color) ProfileAt(double d, double scale, Layer[] layers)
    {
        var opaque = 0.0;
        var r = 0.0;
        var g = 0.0;
        var b = 0.0;

        foreach (var layer in layers)
        {
            var cover = d <= layer.Thickness
                ? 1.0
                : d >= layer.Thickness + layer.Soft
                    ? 0.0
                    : 0.5 * (1 + Math.Cos(Math.PI * (d - layer.Thickness) / layer.Soft));

            var contribution = (1 - opaque) * Math.Clamp(layer.Opacity * scale, 0, 1) * cover;
            r += contribution * layer.Color.R;
            g += contribution * layer.Color.G;
            b += contribution * layer.Color.B;
            opaque += contribution;
        }

        if (opaque <= 0) return (0, Colors.White);

        return (opaque, Color.FromRgb(
            (byte)Math.Clamp(r / opaque, 0, 255),
            (byte)Math.Clamp(g / opaque, 0, 255),
            (byte)Math.Clamp(b / opaque, 0, 255)));
    }

    private static Color Mix(Color a, Color b, double t) => Color.FromRgb(
        (byte)Math.Round(a.R + (b.R - a.R) * t),
        (byte)Math.Round(a.G + (b.G - a.G) * t),
        (byte)Math.Round(a.B + (b.B - a.B) * t));

    private void AddEdge(
        double scale,
        Layer[] layers,
        double x,
        double y,
        double width,
        double height,
        bool horizontal,
        bool reverse)
    {
        var span = horizontal ? width : height;

        var brush = new LinearGradientBrush
        {
            MappingMode = BrushMappingMode.RelativeToBoundingBox,
            StartPoint = horizontal
                ? new Point(reverse ? 1 : 0, 0.5)
                : new Point(0.5, reverse ? 1 : 0),
            EndPoint = horizontal
                ? new Point(reverse ? 0 : 1, 0.5)
                : new Point(0.5, reverse ? 0 : 1),
        };

        for (var i = 0; i <= Stops; i++)
        {
            var t = i / (double)Stops;
            var (alpha, color) = ProfileAt(t * span, scale, layers);
            brush.GradientStops.Add(new GradientStop(
                Color.FromArgb((byte)Math.Round(Math.Clamp(alpha, 0, 1) * 255), color.R, color.G, color.B), t));
        }

        brush.Freeze();

        var strip = new System.Windows.Shapes.Rectangle
        {
            Width = width,
            Height = height,
            Fill = brush,
            IsHitTestVisible = false,
        };

        Canvas.SetLeft(strip, x);
        Canvas.SetTop(strip, y);
        _canvas.Children.Add(strip);
    }
}
