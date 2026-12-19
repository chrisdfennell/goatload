using System.Windows.Forms;
using Goatload.Core.Files;

namespace Goatload.App;

/// <summary>The tray icon: total speed in the tooltip, double-click opens the window.</summary>
public sealed class Tray : IDisposable
{
    private readonly NotifyIcon _icon;

    public Tray(App app)
    {
        var menu = new ContextMenuStrip { ShowImageMargin = false, Renderer = new ToolStripProfessionalRenderer(new DuskMenuColors()) };
        menu.ForeColor = System.Drawing.Color.FromArgb(0xE9, 0xE3, 0xD6);
        menu.BackColor = System.Drawing.Color.FromArgb(0x27, 0x2A, 0x2E);
        menu.Items.Add("Open", null, (_, _) => app.ShowMain());
        menu.Items.Add("Add URL…", null, (_, _) => app.ShowAddUrl());
        menu.Items.Add("Pause all", null, async (_, _) => await app.PauseAllAsync());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Quit", null, (_, _) => app.Quit());

        using var stream = System.Windows.Application.GetResourceStream(new Uri("pack://application:,,,/goatload.ico"))!.Stream;
        _icon = new NotifyIcon
        {
            Icon = new System.Drawing.Icon(stream, SystemInformation.SmallIconSize),
            Text = "Goatload",
            ContextMenuStrip = menu,
            Visible = true,
        };
        _icon.DoubleClick += (_, _) => app.ShowMain();
    }

    public void SetSpeed(long bytesPerSec)
    {
        var text = "Goatload  ↓ " + Units.Speed(bytesPerSec);
        _icon.Text = text.Length > 127 ? text[..127] : text;
    }

    public void Notify(string title, string text) => _icon.ShowBalloonTip(3000, title, text, ToolTipIcon.None);

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
    }

    private sealed class DuskMenuColors : ProfessionalColorTable
    {
        private static readonly System.Drawing.Color Panel = System.Drawing.Color.FromArgb(0x27, 0x2A, 0x2E);
        private static readonly System.Drawing.Color Hover = System.Drawing.Color.FromArgb(0x3A, 0x2A, 0x26);
        private static readonly System.Drawing.Color Line = System.Drawing.Color.FromArgb(0x3A, 0x3D, 0x42);
        public override System.Drawing.Color ToolStripDropDownBackground => Panel;
        public override System.Drawing.Color MenuItemSelected => Hover;
        public override System.Drawing.Color MenuItemBorder => Hover;
        public override System.Drawing.Color MenuBorder => Line;
        public override System.Drawing.Color SeparatorDark => Line;
        public override System.Drawing.Color SeparatorLight => Panel;
        public override System.Drawing.Color ImageMarginGradientBegin => Panel;
        public override System.Drawing.Color ImageMarginGradientMiddle => Panel;
        public override System.Drawing.Color ImageMarginGradientEnd => Panel;
    }
}
