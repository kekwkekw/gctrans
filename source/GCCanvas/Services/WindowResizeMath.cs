using System;
using System.Runtime.InteropServices;

namespace GCCanvas.Services;

[StructLayout(LayoutKind.Sequential)]
public struct WindowRect
{
    public int Left, Top, Right, Bottom;
}

public static class WindowResizeMath
{
    public const int MinClientWidth = 640;
    public const int MinClientHeight = 360;

    public const int WMSZ_LEFT = 1;
    public const int WMSZ_RIGHT = 2;
    public const int WMSZ_TOP = 3;
    public const int WMSZ_TOPLEFT = 4;
    public const int WMSZ_TOPRIGHT = 5;
    public const int WMSZ_BOTTOM = 6;
    public const int WMSZ_BOTTOMLEFT = 7;
    public const int WMSZ_BOTTOMRIGHT = 8;

    public static void AdjustRectForAspectRatio(int edge, ref WindowRect rect, int frameWidth, int frameHeight)
    {
        if (edge < WMSZ_LEFT || edge > WMSZ_BOTTOMRIGHT) return;
        frameWidth = Math.Max(0, frameWidth);
        frameHeight = Math.Max(0, frameHeight);
        long cw = Math.Max(MinClientWidth, (long)rect.Right - rect.Left - frameWidth);
        long ch = Math.Max(MinClientHeight, (long)rect.Bottom - rect.Top - frameHeight);
        bool widthDrives = edge switch
        {
            WMSZ_LEFT or WMSZ_RIGHT => true,
            WMSZ_TOP or WMSZ_BOTTOM => false,
            _ => cw / 16.0 >= ch / 9.0
        };
        if (widthDrives) ch = Math.Max(MinClientHeight, (long)Math.Round(cw * 9.0 / 16.0));
        else cw = Math.Max(MinClientWidth, (long)Math.Round(ch * 16.0 / 9.0));

        bool left = edge is WMSZ_LEFT or WMSZ_TOPLEFT or WMSZ_BOTTOMLEFT;
        bool top = edge is WMSZ_TOP or WMSZ_TOPLEFT or WMSZ_TOPRIGHT;
        // Limit extreme extents before converting the moving coordinates back to RECT integers.
        long maxWidth = (left ? (long)rect.Right - int.MinValue : (long)int.MaxValue - rect.Left) - frameWidth;
        long maxHeight = (top ? (long)rect.Bottom - int.MinValue : (long)int.MaxValue - rect.Top) - frameHeight;
        if (maxWidth < MinClientWidth || maxHeight < MinClientHeight) return;
        if (cw > maxWidth)
        {
            cw = maxWidth;
            ch = (long)Math.Round(cw * 9.0 / 16.0);
        }
        if (ch > maxHeight)
        {
            ch = maxHeight;
            cw = Math.Min(maxWidth, (long)Math.Round(ch * 16.0 / 9.0));
        }

        if (left) rect.Left = (int)(rect.Right - cw - frameWidth);
        else rect.Right = (int)(rect.Left + cw + frameWidth);
        if (top) rect.Top = (int)(rect.Bottom - ch - frameHeight);
        else rect.Bottom = (int)(rect.Top + ch + frameHeight);
    }
}
