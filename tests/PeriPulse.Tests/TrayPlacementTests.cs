using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Interop;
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

    [TestMethod]
    [DataRow(96)]
    [DataRow(120)]
    [DataRow(144)]
    [DataRow(168)]
    [DataRow(192)]
    public void PanelShrinksToFitEveryTaskbarEdge(int dpi)
    {
        var work = new Rectangle(-500, -300, 280, 190);
        Rectangle[] icons =
        [
            new(work.Right - 35, work.Bottom + 5, 20, 20),
            new(work.Right - 35, work.Top - 25, 20, 20),
            new(work.Left - 25, work.Bottom - 35, 20, 20),
            new(work.Right + 5, work.Bottom - 35, 20, 20)
        ];
        foreach (var icon in icons)
        {
            var panel = TrayPlacement.Place(icon, work, new Size(322, 228), dpi);
            int margin = dpi / 12;
            Assert.IsTrue(work.Contains(panel));
            Assert.IsFalse(panel.IntersectsWith(icon));
            Assert.AreEqual(work.Width - 2 * margin, panel.Width);
            Assert.AreEqual(work.Height - 2 * margin, panel.Height);
        }
    }

    [TestMethod]
    public void PositiveWorkAreaNarrowerThanBothMarginsStillGetsPositiveBounds()
    {
        var work = new Rectangle(40, 50, 12, 2);
        var panel = TrayPlacement.Place(new Rectangle(40, 52, 20, 20), work, new Size(322, 228), 192);
        Assert.IsTrue(work.Contains(panel));
        Assert.IsGreaterThan(0, panel.Width);
        Assert.IsGreaterThan(0, panel.Height);
    }

    [STATestMethod]
    public void TrayWindowUsesShrunkPixelBoundsAndRestoresPreferredSize()
    {
        var panel = new TrayPanel();
        try
        {
            var work = new Rectangle(0, 0, 280, 190);
            var icon = new Rectangle(245, 195, 20, 20);
            var preferred = new Size((int)panel.Width, (int)panel.Height);
            panel.ShowWithin(icon, work);

            Assert.IsTrue(panel.IsVisible);
            nint handle = new WindowInteropHelper(panel).Handle;
            int dpi = (int)GetDpiForWindow(handle);
            Assert.IsGreaterThan(0, dpi);
            var expected = TrayPlacement.Place(icon, work, preferred, dpi);
            Assert.AreEqual(expected, ReadWindowBounds(handle));

            panel.Hide();
            var largeWork = new Rectangle(0, 0, 1200, 700);
            panel.ShowWithin(icon, largeWork);
            var restored = TrayPlacement.Place(icon, largeWork, preferred, dpi);
            Assert.AreEqual(restored, ReadWindowBounds(handle));
            Assert.IsGreaterThan(expected.Width, restored.Width);
            Assert.IsGreaterThan(expected.Height, restored.Height);
        }
        finally
        {
            panel.Close();
        }
    }

    private static Rectangle ReadWindowBounds(nint handle)
    {
        Assert.IsTrue(GetWindowRect(handle, out var rect));
        return Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }

    [DllImport("user32")]
    private static extern bool GetWindowRect(nint window, out NativeRect rect);

    [DllImport("user32")]
    private static extern uint GetDpiForWindow(nint window);
}
