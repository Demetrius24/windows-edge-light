using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace EdgeLight.App.Rendering;

/// <summary>
/// Офскрін-рендер рамки в PNG + числовий профіль яскравості від краю.
/// Потрібен, щоб перевіряти геометрію свічення без живого екрана.
/// </summary>
public static class GlowRenderProbe
{
    private const int Width = 1920;
    private const int Height = 1080;

    public static void Run(string outputDirectory)
    {
        Directory.CreateDirectory(outputDirectory);

        foreach (var (lineWidth, intensity, label) in new (double, double, string)[]
                 {
                     (4, 65, "w4"),
                     (30, 65, "w30"),
                     (60, 65, "w60"),
                     (90, 65, "w90"),
                     (90, 100, "max"),
                 })
        {
            foreach (var (name, background) in new (string, Color)[]
                     {
                         ("dark", Color.FromRgb(0x10, 0x12, 0x16)),
                         ("light", Color.FromRgb(0x80, 0x80, 0x80)),
                     })
            {
                var path = Path.Combine(outputDirectory, $"glow-{label}-{name}.png");
                var first = System.Diagnostics.Stopwatch.StartNew();
                Render(lineWidth, 4300, intensity, background);
                first.Stop();

                var second = System.Diagnostics.Stopwatch.StartNew();
                var pixels = Render(lineWidth, 4300, intensity, background);
                second.Stop();

                SavePng(pixels, path);

                Console.WriteLine($"{Path.GetFileName(path)}  {lineWidth:0} px / {intensity:0} %  (перший кадр {first.ElapsedMilliseconds} ms, повторний {second.ElapsedMilliseconds} ms)");
                Console.WriteLine("  x  luminance (0-255)");
                foreach (var x in new[] { 0, 1, 2, 3, 4, 6, 9, 12, 16, 20, 24, 32, 40, 48, 56, 64, 80, 100 })
                {
                    Console.WriteLine($"  {x,3}  {LuminanceAt(pixels, x, Height / 2):0.0}");
                }
            }
        }

        Console.WriteLine("вартість кадру:");
        ReportOverlayCost();

        Console.WriteLine("прев'ю в панелі (280×158, масштаб ширини екрана 2880):");
        ReportPreview(outputDirectory);
    }

    /// <summary>
    /// Перевіряє прев'ю-прямокутник: скільки його площі закриває рамка при максимальних
    /// значеннях. Якщо прев'ю малює 1:1, максимум закриває все — це і був баг.
    /// </summary>
    private static void ReportPreview(string directory)
    {
        const int width = 280;
        const int height = 158;
        const double scale = 280.0 / 2880.0;

        foreach (var (lineWidth, intensity, label) in new (double, double, string)[]
                 {
                     (4, 65, "w4"),
                     (90, 65, "w90"),
                     (90, 100, "max"),
                 })
        {
            var surface = new GlowSurface
            {
                LineWidth = lineWidth,
                Kelvin = 6500,
                Intensity = intensity,
                Scale = scale,
            };

            var root = new Grid
            {
                Width = width,
                Height = height,
                Background = new SolidColorBrush(Color.FromRgb(0x10, 0x12, 0x16)),
            };
            root.Children.Add(surface);
            root.Measure(new Size(width, height));
            root.Arrange(new Rect(0, 0, width, height));
            root.UpdateLayout();

            var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(root);

            var stride = width * 4;
            var pixels = new byte[stride * height];
            bitmap.CopyPixels(pixels, stride, 0);

            var lit = 0;
            for (var y = 0; y < height; y++)
            {
                for (var x = 0; x < width; x++)
                {
                    if (LuminanceAt(pixels, x, y, width) > 30) lit++;
                }
            }

            var covered = lit * 100.0 / (width * height);
            Console.WriteLine($"  {label}: закрито {covered:0.0} % площі, центр {LuminanceAt(pixels, width / 2, height / 2, width):0.0}");

            var png = BitmapSource.Create(width, height, 96, 96, PixelFormats.Pbgra32, null, pixels, stride);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(png));
            using var stream = File.Create(Path.Combine(directory, $"preview-{label}.png"));
            encoder.Save(stream);
        }

        RenderDesktopPreview(directory, scale);
    }

    /// <summary>
    /// Кадр прев'ю на шпалерах — те, що реально бачить користувач у панелі.
    /// Окремо від числових замірів, щоб світлі шпалери не ламали метрику «закрито площі».
    /// </summary>
    private static void RenderDesktopPreview(string directory, double scale)
    {
        const int width = 280;
        const int height = 158;

        var surface = new GlowSurface
        {
            LineWidth = 30,
            Kelvin = 4300,
            Intensity = 65,
            Scale = scale,
            ClipRadius = 12,
            Background = LoadWallpaper(),
        };

        var root = new Grid { Width = width, Height = height };
        root.Children.Add(surface);
        root.Measure(new Size(width, height));
        root.Arrange(new Rect(0, 0, width, height));
        root.UpdateLayout();

        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(root);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(Path.Combine(directory, "preview-desktop.png"));
        encoder.Save(stream);
    }

    private static Brush LoadWallpaper()
    {
        try
        {
            var resource = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/wallpaper.jpg"));
            if (resource?.Stream is { } stream)
            {
                var image = new BitmapImage();
                image.BeginInit();
                image.StreamSource = stream;
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.EndInit();
                image.Freeze();
                return new ImageBrush(image) { Stretch = Stretch.UniformToFill };
            }
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or ArgumentException)
        {
            Console.WriteLine($"  шпалери недоступні: {ex.GetType().Name}");
        }

        return new SolidColorBrush(Color.FromRgb(0x0A, 0x16, 0x26));
    }

    /// <summary>Ціна кадру в тій роздільності, яку реально використовує overlay (900 px).</summary>
    public static void ReportOverlayCost()
    {
        foreach (var lineWidth in new double[] { 4, 30, 90 })
        {
            TimeRender(lineWidth, 2880, 1800);          // перший кадр — прогрів
            var ms = TimeRender(lineWidth, 2880, 1800);
            Console.WriteLine($"  overlay 2880x1800, w={lineWidth:0}: {ms} ms на кадр");
            var maxMs = TimeRender(lineWidth, 2880, 1800, 100);
            Console.WriteLine($"  overlay 2880x1800, w={lineWidth:0}, 100 %: {maxMs} ms на кадр");
        }
    }

    private static long TimeRender(double lineWidth, int width, int height, double intensity = 65)
    {
        var surface = new GlowSurface { LineWidth = lineWidth, Kelvin = 4300, Intensity = intensity };
        var root = new Grid
        {
            Width = width,
            Height = height,
            Background = new SolidColorBrush(Color.FromRgb(0x10, 0x12, 0x16)),
        };
        root.Children.Add(surface);
        root.Measure(new Size(width, height));
        root.Arrange(new Rect(0, 0, width, height));
        root.UpdateLayout();

        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        bitmap.Render(root);
        watch.Stop();
        return watch.ElapsedMilliseconds;
    }

    private static byte[] Render(double lineWidth, int kelvin, double intensity, Color background)
    {
        var surface = new GlowSurface
        {
            LineWidth = lineWidth,
            Kelvin = kelvin,
            Intensity = intensity,
        };

        var root = new Grid
        {
            Width = Width,
            Height = Height,
            Background = new SolidColorBrush(background),
        };
        root.Children.Add(surface);

        root.Measure(new Size(Width, Height));
        root.Arrange(new Rect(0, 0, Width, Height));
        root.UpdateLayout();

        var bitmap = new RenderTargetBitmap(Width, Height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(root);

        var stride = Width * 4;
        var pixels = new byte[stride * Height];
        bitmap.CopyPixels(pixels, stride, 0);
        return pixels;
    }

    private static double LuminanceAt(byte[] pixels, int x, int y, int width = Width)
    {
        var i = y * width * 4 + x * 4;
        var b = pixels[i];
        var g = pixels[i + 1];
        var r = pixels[i + 2];
        return 0.2126 * r + 0.7152 * g + 0.0722 * b;
    }

    private static void SavePng(byte[] pixels, string path)
    {
        var bitmap = BitmapSource.Create(Width, Height, 96, 96, PixelFormats.Pbgra32, null, pixels, Width * 4);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));

        using var stream = File.Create(path);
        encoder.Save(stream);
    }
}
