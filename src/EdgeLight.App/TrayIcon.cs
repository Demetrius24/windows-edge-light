using System.Drawing;
using System.IO;
using System.Windows;
using WinForms = System.Windows.Forms;

namespace EdgeLight.App;

/// <summary>
/// Іконка в системному треї: подвійний клік повертає панель, меню дає
/// «Відкрити панель» і «Вихід». Поки вікно сховане, оверлей і детекція
/// камери працюють далі — саме для цього програма й лишається в треї.
/// </summary>
public sealed class TrayIcon : IDisposable
{
    private const string PackUri = "pack://application:,,,/Assets/EdgeLight.ico";

    private readonly Window _window;
    private readonly PanelState _state;
    private readonly WinForms.NotifyIcon _icon;
    private readonly WinForms.ToolStripMenuItem _openItem;
    private readonly WinForms.ToolStripMenuItem _exitItem;
    private readonly Icon _image;
    private readonly Action _exit;

    public TrayIcon(Window window, PanelState state, Action exit)
    {
        _window = window;
        _state = state;
        _exit = exit;

        _openItem = new WinForms.ToolStripMenuItem();
        _exitItem = new WinForms.ToolStripMenuItem();

        _openItem.Click += (_, _) => ShowPanel();
        _exitItem.Click += (_, _) => _exit();

        var menu = new WinForms.ContextMenuStrip();
        menu.Items.Add(_openItem);
        menu.Items.Add(new WinForms.ToolStripSeparator());
        menu.Items.Add(_exitItem);

        _image = LoadIcon();

        _icon = new WinForms.NotifyIcon
        {
            Icon = _image,
            Text = "Edge Light",
            Visible = true,
            ContextMenuStrip = menu,
        };
        _icon.DoubleClick += (_, _) => ShowPanel();

        UpdateTexts();
        _state.Ui.PropertyChanged += (_, _) => UpdateTexts();
    }

    /// <summary>Повертає панель на екран і робить її активною.</summary>
    public void ShowPanel()
    {
        _window.Show();

        if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;

        _window.Activate();
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
        _image.Dispose();
    }

    private void UpdateTexts()
    {
        _openItem.Text = _state.Ui["TrayOpen"];
        _exitItem.Text = _state.Ui["TrayExit"];
    }

    private static Icon LoadIcon()
    {
        try
        {
            var resource = System.Windows.Application.GetResourceStream(new Uri(PackUri));
            if (resource?.Stream is { } stream)
            {
                using (stream)
                {
                    return new Icon(stream);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or ArgumentException)
        {
            // Іконки немає — трей усе одно має працювати.
        }

        return SystemIcons.Application;
    }
}
