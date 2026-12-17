using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;

// Supplement fresh log events with narrowly scoped, visible parts of the
// game's window. No full frames, files or image history.
internal static class DarktideMenu
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Bounds { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr window, out Bounds rect);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
    [DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr window, ref Point point);
    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(Point point);

    internal static Rectangle ButtonArea(int width, int height, bool right)
    {
        // Button centres follow the side panels at the edges of the viewport.
        var unit = Math.Min(height, width * 9 / 16);
        var center = right ? width - unit * 34 / 100 : unit * 39 / 100;
        return new Rectangle(center - unit / 10, height - unit * 23 / 100, unit / 5, unit * 14 / 100);
    }

    internal static Rectangle SquadArea(int width, int height)
    {
        var unit = Math.Min(height, width * 9 / 16);
        return new Rectangle(unit * 11 / 100, height - unit * 32 / 100, unit * 6 / 100, unit * 30 / 100);
    }

    // Three evenly spaced pairs of toughness and health bars. Test only after
    // the mission lobby and the transition from the hub to loading.
    internal static bool SquadVisible(Bitmap area)
    {
        var previous = -1;
        var spacing = 0;
        var cyanRun = 0;
        var endOfBar = -1;
        var unit = area.Height * 10 / 3;
        for (int y = 0; y < area.Height; y++)
        {
            int cyan = 0, health = 0;
            for (int i = 0; i < 12; i++)
            {
                var c = area.GetPixel(i * area.Width / 12, y);
                if (c.G >= 135 && c.B >= 145 && c.G - c.R >= 40 && Math.Abs(c.G - c.B) <= 26) cyan++;
                if (c.R >= 170 && c.G >= 180 && c.B >= 160 && c.G >= c.R && c.G >= c.B && c.G - c.B < 50) health++;
            }
            if (cyan >= 10)
            {
                cyanRun++;
                endOfBar = -1;
                continue;
            }
            if (cyanRun >= Math.Max(1, unit / 600) && cyanRun <= unit / 100) endOfBar = y;
            cyanRun = 0;
            if (endOfBar < 0 || y - endOfBar > unit / 180 || health < 9) continue;
            endOfBar = -1;
            var gap = y - previous;
            if (previous >= 0 && gap >= unit * 4 / 100 && gap <= unit * 8 / 100)
            {
                if (spacing > 0 && Math.Abs(spacing - gap) <= Math.Max(2, unit / 250)) return true;
                spacing = gap;
            }
            else spacing = 0;
            previous = y;
        }
        return false;
    }

    internal static bool Visible(Process game, bool mission = false)
    {
        try
        {
            var window = game.MainWindowHandle;
            Bounds bounds;
            uint owner;
            if (window == IntPtr.Zero || !IsWindowVisible(window) || IsIconic(window) ||
                GetWindowThreadProcessId(window, out owner) == 0 || owner != game.Id ||
                !GetClientRect(window, out bounds) || bounds.Right < 640 || bounds.Bottom < 360 ||
                bounds.Right > 16384 || bounds.Bottom > 8640) return false;
            var left = ButtonArea(bounds.Right, bounds.Bottom, false);
            var right = ButtonArea(bounds.Right, bounds.Bottom, true);
            Point origin = Point.Empty;
            if (!ClientToScreen(window, ref origin)) return false;
            if (mission)
            {
                var area = SquadArea(bounds.Right, bounds.Bottom);
                area.Offset(origin);
                if (!Exposed(window, area)) return false;
                using (var pixels = new Bitmap(area.Width, area.Height))
                {
                    using (var g = Graphics.FromImage(pixels)) g.CopyFromScreen(area.Location, Point.Empty, area.Size);
                    return Exposed(window, area) && SquadVisible(pixels);
                }
            }
            left.Offset(origin);
            right.Offset(origin);
            if (!Exposed(window, left) || !Exposed(window, right)) return false;
            using (var a = new Bitmap(left.Width, left.Height))
            using (var b = new Bitmap(right.Width, right.Height))
            {
                using (var g = Graphics.FromImage(a)) g.CopyFromScreen(left.Location, Point.Empty, left.Size);
                using (var g = Graphics.FromImage(b)) g.CopyFromScreen(right.Location, Point.Empty, right.Size);
                return Exposed(window, left) && Exposed(window, right) && Matches(a, b);
            }
        }
        catch (InvalidOperationException) { return false; }
        catch (ExternalException) { return false; }
        catch (ArgumentException) { return false; }
    }

    private static bool Exposed(IntPtr window, Rectangle area)
    {
        for (var row = 0; row <= 2; row++)
            for (var col = 0; col <= 2; col++)
                if (WindowFromPoint(new Point(area.Left + (area.Width - 1) * col / 2,
                    area.Top + (area.Height - 1) * row / 2)) != window) return false;
        return true;
    }

    // Language independent: both captions must have bright strokes on a dark
    // green button, with aligned backgrounds above and below the lettering.
    internal static bool Matches(Bitmap left, Bitmap right)
    {
        const int rows = 72;
        var a = new bool[rows];
        var b = new bool[rows];
        var g = new bool[rows];
        for (var y = 0; y < rows; y++)
        {
            bool greenA, greenB;
            a[y] = Caption(left, y, rows, out greenA);
            b[y] = Caption(right, y, rows, out greenB);
            g[y] = greenA && greenB;
        }
        for (var y = 10; y < rows - 10; y++)
        {
            int text = 0, above = 0, below = 0;
            for (int i = -4; i <= 4; i++) if (a[y + i] && b[y + i]) text++;
            for (int i = 7; i <= 10; i++)
            {
                if (g[y - i]) above++;
                if (g[y + i]) below++;
            }
            if (text >= 5 && above >= 2 && below >= 3) return true;
        }
        return false;
    }

    private static bool Caption(Bitmap area, int row, int rows, out bool background)
    {
        int green = 0, light = 0, strokes = 0;
        bool previous = false;
        for (int x = 0; x < 80; x++)
        {
            var c = area.GetPixel(x * area.Width / 80, row * area.Height / rows);
            if (c.G >= 38 && c.G <= 160 && c.G >= c.R + 5 && c.G >= c.B + 5) green++;
            var bright = c.G >= 172 && c.R >= 155 && c.B >= 140 && c.G >= c.R && c.G >= c.B;
            if (bright) { light++; if (!previous) strokes++; }
            previous = bright;
        }
        background = green >= 52;
        return green >= 16 && light >= 5 && light <= 52 && strokes >= 3;
    }
}

