using System;
using System.Drawing;

namespace PeriPulse.Desktop;

internal static class TrayPlacement
{
    public static Rectangle Place(Rectangle icon, Rectangle work, Size panel, int dpi)
    {
        // Work entirely in screen pixels; WPF measures the panel in DIPs.
        int gap = Scale(8, dpi);
        int horizontalMargin = Math.Min(gap, (work.Width - 1) / 2);
        int verticalMargin = Math.Min(gap, (work.Height - 1) / 2);
        int width = Math.Min(Scale(panel.Width, dpi), work.Width - 2 * horizontalMargin);
        int height = Math.Min(Scale(panel.Height, dpi), work.Height - 2 * verticalMargin);
        int centerX = icon.Left + icon.Width / 2;
        int centerY = icon.Top + icon.Height / 2;
        int fromBottom = work.Bottom - centerY;
        int fromTop = centerY - work.Top;
        int fromRight = work.Right - centerX;
        int fromLeft = centerX - work.Left;
        int x = centerX - width / 2;
        int y = centerY - height / 2;

        // An icon in a reserved taskbar strip is outside the work area.
        // For auto-hide and the overflow flyout choose the nearest work-area edge.
        int nearest = Math.Min(Math.Min(fromBottom, fromTop), Math.Min(fromLeft, fromRight));
        if (nearest == fromBottom)
            y = icon.Top - gap - height;
        else if (nearest == fromTop)
            y = icon.Bottom + gap;
        else if (nearest == fromRight)
            x = icon.Left - gap - width;
        else
            x = icon.Right + gap;

        return new Rectangle(
            Math.Clamp(x, work.Left + horizontalMargin, work.Right - width - horizontalMargin),
            Math.Clamp(y, work.Top + verticalMargin, work.Bottom - height - verticalMargin),
            width, height);
    }

    private static int Scale(int dips, int dpi) =>
        (int)Math.Round(dips * (dpi / 96.0), MidpointRounding.AwayFromZero);
}
