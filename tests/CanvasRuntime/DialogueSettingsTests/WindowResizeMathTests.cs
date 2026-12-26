using GCCanvas.Services;
using static GCCanvas.Services.WindowResizeMath;

internal static class WindowResizeMathTests
{
    internal static void Run(Action<bool, string> check)
    {
        foreach (var (fw, fh) in new[] { (16, 39), (24, 52) })
        foreach (int edge in new[] { WMSZ_LEFT, WMSZ_RIGHT, WMSZ_TOP, WMSZ_BOTTOM,
            WMSZ_TOPLEFT, WMSZ_TOPRIGHT, WMSZ_BOTTOMLEFT, WMSZ_BOTTOMRIGHT })
        {
            bool vertical = edge is WMSZ_TOP or WMSZ_BOTTOM;
            bool horizontal = edge is WMSZ_LEFT or WMSZ_RIGHT;
            bool anchorRight = edge is WMSZ_LEFT or WMSZ_TOPLEFT or WMSZ_BOTTOMLEFT;
            bool anchorBottom = edge is WMSZ_TOP or WMSZ_TOPLEFT or WMSZ_TOPRIGHT;

            void Verify(int width, int height, int expectedWidth, int expectedHeight)
            {
                var rect = new WindowRect { Left = -2100, Top = -77, Right = -2100 + width + fw, Bottom = -77 + height + fh };
                var original = rect;
                AdjustRectForAspectRatio(edge, ref rect, fw, fh);
                int cw = rect.Right - rect.Left - fw, ch = rect.Bottom - rect.Top - fh;
                string test = $"edge {edge}, frame {fw}x{fh}, input {width}x{height}, client {cw}x{ch}";
                check(anchorRight ? rect.Right == original.Right : rect.Left == original.Left, "Fixed X for " + test);
                check(anchorBottom ? rect.Bottom == original.Bottom : rect.Top == original.Top, "Fixed Y for " + test);
                check(cw == expectedWidth && ch == expectedHeight, "Driven size for " + test);
                check(cw >= 640 && ch >= 360, "Client minimum for " + test);
                check(Math.Abs(cw - ch * 16.0 / 9.0) <= 1, "16:9 rounding for " + test);
            }

            Verify(1371, 501, vertical ? 891 : 1371, vertical ? 501 : 771);
            Verify(801, 923, horizontal ? 801 : 1641, horizontal ? 451 : 923);
            Verify(1280, 720, 1280, 720);
            Verify(2, 1, 640, 360);
            Verify(-3000, -4000, 640, 360);
            Verify(1600, -9, vertical ? 640 : 1600, vertical ? 360 : 900);
            Verify(-3, 900, horizontal ? 640 : 1600, horizontal ? 360 : 900);
        }

        var negativeFrame = new WindowRect { Right = 1024, Bottom = 100 };
        AdjustRectForAspectRatio(WMSZ_RIGHT, ref negativeFrame, -16, -39);
        check(negativeFrame.Right == 1024 && negativeFrame.Bottom == 576, "Negative insets count as zero");

        var inverted = new WindowRect { Left = int.MaxValue, Top = int.MaxValue, Right = -50, Bottom = -120 };
        AdjustRectForAspectRatio(WMSZ_TOPLEFT, ref inverted, 24, 52);
        check(inverted.Left == -714 && inverted.Top == -532 && inverted.Right == -50 && inverted.Bottom == -120,
            "Inverted extents beyond Int32 clamp without moving the opposite corner");

        var extreme = new WindowRect { Left = int.MinValue, Top = int.MinValue, Right = int.MaxValue, Bottom = int.MaxValue };
        AdjustRectForAspectRatio(WMSZ_BOTTOMRIGHT, ref extreme, 16, 39);
        long width64 = (long)extreme.Right - extreme.Left - 16, height64 = (long)extreme.Bottom - extreme.Top - 39;
        check(extreme.Left == int.MinValue && extreme.Top == int.MinValue && extreme.Right == int.MaxValue &&
            Math.Abs(width64 - height64 * 16.0 / 9.0) <= 1, "Full coordinate range preserves aspect and top-left anchor");
    }
}
