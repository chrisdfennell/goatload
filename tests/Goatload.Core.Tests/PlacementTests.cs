using Goatload.Core.Ipc;
using Goatload.Core.Ui;

namespace Goatload.Core.Tests;

public sealed class PlacementTests
{
    private static readonly ScreenRect Primary = new(0, 0, 1920, 1040);

    [Fact]
    public void CenterOn_CentersInsideBrowser() =>
        Assert.Equal((400.0, 350.0), Placement.CenterOn(new ScreenRect(100, 100, 1000, 800), Primary, 400, 300));

    [Fact]
    public void CenterOn_ClampsToWorkArea()
    {
        var (x, y) = Placement.CenterOn(new ScreenRect(-900, 700, 1000, 800), Primary, 400, 300);
        Assert.True(x >= 0 && y >= 0 && x + 400 <= 1920 && y + 300 <= 1040, $"{x},{y}");
    }

    [Fact]
    public void CenterOn_SecondMonitor() =>
        Assert.Equal((2400.0, 400.0), Placement.CenterOn(new ScreenRect(2000, 100, 1200, 900), new ScreenRect(1920, 0, 2560, 1400), 400, 300));

    [Fact]
    public void CenterOn_DialogBiggerThanWorkArea_PinsTopLeft() =>
        Assert.Equal((0.0, 0.0), Placement.CenterOn(new ScreenRect(0, 0, 500, 500), new ScreenRect(0, 0, 300, 200), 400, 300));
}
