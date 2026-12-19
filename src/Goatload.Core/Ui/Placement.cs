using Goatload.Core.Ipc;

namespace Goatload.Core.Ui;

public static class Placement
{
    /// <summary>Centers a dialog on the browser window, kept fully inside the monitor's work area.</summary>
    public static (double X, double Y) CenterOn(ScreenRect browser, ScreenRect workArea, double width, double height)
    {
        var x = browser.X + (browser.Width - width) / 2;
        var y = browser.Y + (browser.Height - height) / 2;
        x = Math.Max(workArea.X, Math.Min(x, workArea.X + workArea.Width - width));
        y = Math.Max(workArea.Y, Math.Min(y, workArea.Y + workArea.Height - height));
        return (x, y);
    }
}
