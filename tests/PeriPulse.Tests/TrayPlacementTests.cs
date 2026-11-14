using System.Drawing;
using PeriPulse.Desktop;

namespace PeriPulse.Tests;

[TestClass]
public sealed class TrayPlacementTests
{
    [TestMethod]
    [DataRow("bottom", 96)]
    [DataRow("top", 120)]
    [DataRow("left", 144)]
    [DataRow("right", 192)]
    public void PanelStaysInsideWorkAreaOnTheInnerSideOfTheIcon(string taskbarSide, int dpi)
    {
        var work = new Rectangle(0, 0, 1600, 900);
        var icon = taskbarSide switch
        {
            "bottom" => new Rectangle(1540, 905, 20, 20),
            "top" => new Rectangle(1540, -25, 20, 20),
            "left" => new Rectangle(-25, 820, 20, 20),
            _ => new Rectangle(1605, 820, 20, 20)
        };
        var panel = TrayPlacement.Place(icon, work, new Size(322, 228), dpi);

        Assert.IsTrue(work.Contains(panel));
        Assert.IsFalse(panel.IntersectsWith(icon));
        Assert.AreEqual(dpi switch { 96 => 322, 120 => 403, 144 => 483, _ => 644 }, panel.Width);
        Assert.AreEqual(dpi switch { 96 => 228, 120 => 285, 144 => 342, _ => 456 }, panel.Height);
        Assert.IsTrue(taskbarSide switch
        {
            "bottom" => panel.Bottom < icon.Top,
            "top" => panel.Top > icon.Bottom,
            "left" => panel.Left > icon.Right,
            _ => panel.Right < icon.Left
        });
    }

    [TestMethod]
    public void OverflowIconUsesItsOwnMonitorEvenWithNegativeScreenCoordinates()
    {
        var work = new Rectangle(-2560, -300, 2560, 1400);
        var icon = new Rectangle(-120, 1020, 24, 24);
        var panel = TrayPlacement.Place(icon, work, new Size(322, 228), 144);

        Assert.IsTrue(work.Contains(panel));
        Assert.AreEqual(icon.Top - 12, panel.Bottom);
        Assert.IsTrue(panel.Left <= icon.Left && panel.Right >= icon.Right);
    }
}
