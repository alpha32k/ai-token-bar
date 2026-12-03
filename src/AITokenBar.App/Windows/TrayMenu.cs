using System.Drawing;
using System.Runtime.InteropServices;
using AITokenBar.App.Localization;
using Forms = System.Windows.Forms;

namespace AITokenBar.App.Windows;

internal sealed class TrayMenu : IDisposable
{
    private readonly Forms.NotifyIcon icon;
    private readonly Forms.ContextMenuStrip menu = new();
    private readonly Forms.ToolStripMenuItem hide = new();
    private readonly Forms.ToolStripMenuItem settings = new();
    private readonly Forms.ToolStripMenuItem exit = new();
    private readonly Icon glyph;

    public TrayMenu(AppStrings strings, bool hidden)
    {
        glyph = DrawIcon();
        menu.Items.AddRange([hide, settings, exit]);
        hide.Click += (_, _) => ToggleHiddenRequested?.Invoke(this, EventArgs.Empty);
        settings.Click += (_, _) => SettingsRequested?.Invoke(this, EventArgs.Empty);
        exit.Click += (_, _) => ExitRequested?.Invoke(this, EventArgs.Empty);
        icon = new Forms.NotifyIcon { Icon = glyph, ContextMenuStrip = menu };
        Update(strings, hidden);
        icon.Visible = true;
    }

    public event EventHandler? ToggleHiddenRequested;
    public event EventHandler? SettingsRequested;
    public event EventHandler? ExitRequested;

    public void Update(AppStrings strings, bool hidden)
    {
        icon.Text = strings.Title;
        hide.Text = strings["HideNotch"];
        hide.Checked = hidden;
        settings.Text = strings["Settings"];
        exit.Text = strings["Exit"];
    }

    public void ShowLowQuota(string title, string message) =>
        icon.ShowBalloonTip(5000, title, message, Forms.ToolTipIcon.Warning);

    public void Dispose()
    {
        icon.Visible = false;
        icon.Dispose();
        menu.Dispose();
        glyph.Dispose();
    }

    private static Icon DrawIcon()
    {
        using var bitmap = new Bitmap(32, 32);
        using (var graphics = Graphics.FromImage(bitmap))
        {
            graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using var surface = new SolidBrush(Color.FromArgb(32, 39, 48));
            using var handle = new SolidBrush(Color.FromArgb(238, 242, 248));
            graphics.FillRectangle(surface, 3, 5, 26, 18);
            graphics.FillEllipse(surface, 3, 15, 26, 13);
            graphics.FillRectangle(handle, 10, 15, 12, 2);
        }

        var native = bitmap.GetHicon();
        try
        {
            return (Icon)Icon.FromHandle(native).Clone();
        }
        finally
        {
            DestroyIcon(native);
        }
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr icon);
}
