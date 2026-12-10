namespace Conduit.App.Services;

public enum IconState { App, Disconnected, Connecting, Connected }

/// <summary>
/// Draws the Conduit icon at any size: a tunnel through a green hill, light at the end, under a sky with clouds
/// (flat illustration style, Parachute's palette). For the notification area the same picture gets a status
/// badge, or turns gray when nothing is connected. Plain pixels, 4×4 supersampled: no image assets needed.
/// </summary>
public static class IconRenderer
{
    private readonly record struct Rgb(double R, double G, double B)
    {
        public static Rgb Hex(int v) => new((v >> 16) & 0xFF, (v >> 8) & 0xFF, v & 0xFF);
    }

    private static readonly Rgb Sky = Rgb.Hex(0xC6E6FD), Cloud = Rgb.Hex(0xFFFFFF);
    private static readonly Rgb HillBack = Rgb.Hex(0x8FD19E), Hill = Rgb.Hex(0x4DAF62);
    private static readonly Rgb Portal = Rgb.Hex(0xFF6A13), PortalShade = Rgb.Hex(0xE85A0C);
    private static readonly Rgb Mouth = Rgb.Hex(0x2B3250), Light = Rgb.Hex(0xFFC24A), Road = Rgb.Hex(0x4A5274);
    private static readonly Rgb Green = Rgb.Hex(0x13A10E), Amber = Rgb.Hex(0xF7A800);

    /// <summary>Straight-alpha BGRA pixels, top row first.</summary>
    public static uint[] Render(int size, IconState state)
    {
        var px = new uint[size * size];
        const int ss = 4;
        bool badge = state is IconState.Connecting or IconState.Connected;
        bool gray = state == IconState.Disconnected;
        // Small icons drop the clouds: at 16-24 px they are noise.
        bool detail = size >= 32;

        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            double a = 0, cr = 0, cg = 0, cb = 0;
            for (int sy = 0; sy < ss; sy++)
            for (int sx = 0; sx < ss; sx++)
            {
                double u = (x + (sx + 0.5) / ss) / size, v = (y + (sy + 0.5) / ss) / size;
                Rgb? c = Sample(u, v, detail, badge ? (state == IconState.Connected ? Green : Amber) : null);
                if (c is not { } k) continue;
                if (gray)
                {
                    double l = 0.2126 * k.R + 0.7152 * k.G + 0.0722 * k.B;
                    k = new Rgb(l, l, l);
                }
                a += 1;
                cr += k.R; cg += k.G; cb += k.B;
            }
            if (a == 0) continue;
            byte alpha = (byte)Math.Round(255 * a / (ss * ss));
            px[y * size + x] = (uint)alpha << 24 | (uint)Math.Round(cr / a) << 16 | (uint)Math.Round(cg / a) << 8 | (uint)Math.Round(cb / a);
        }
        return px;
    }

    /// <summary>The colour at one point, painting back to front; null outside the icon.</summary>
    private static Rgb? Sample(double u, double v, bool detail, Rgb? badge)
    {
        if (badge is { } b && Dist(u, v, 0.77, 0.77) <= 0.23)
            return Dist(u, v, 0.77, 0.77) <= 0.165 ? b : Cloud;

        if (!InRoundedSquare(u, v, 0.06, 0.2)) return null;

        Rgb c = Sky;
        if (detail && (InCloud(u, v, 0.27, 0.30, 1.0) || InCloud(u, v, 0.74, 0.22, 0.75))) c = Cloud;
        if (InEllipse(u, v, 0.86, 0.98, 0.36, 0.46) || InEllipse(u, v, 0.12, 1.0, 0.32, 0.40)) c = HillBack;
        if (InEllipse(u, v, 0.50, 1.02, 0.64, 0.60)) c = Hill;

        // The tunnel: a wide orange portal, a dark mouth, the road running in, and daylight at the far end.
        const double cx = 0.5, cy = 0.76, outer = 0.29, inner = 0.205;
        double dx = Math.Abs(u - cx);
        if (InArch(u, v, cx, cy, inner))
        {
            c = Mouth;
            if (InArch(u, v, cx, 0.80, 0.075)) c = Light;                       // the exit, far away
            else if (v > 0.80 && dx <= 0.075 + (v - 0.80) * 1.0) c = Road;      // the road, in perspective
            if (detail && v > 0.83 && dx <= 0.006 + (v - 0.83) * 0.05 && (int)((v - 0.83) / 0.03) % 2 == 0) c = Light;
        }
        else if (InArch(u, v, cx, cy, outer))
        {
            c = u > cx && v > cy - 0.16 ? PortalShade : Portal;
        }
        return c;
    }

    /// <summary>A round-topped arch standing on the bottom edge: half circle above <paramref name="cy"/>, straight sides below.</summary>
    private static bool InArch(double u, double v, double cx, double cy, double r) =>
        v <= cy ? Dist(u, v, cx, cy) <= r : Math.Abs(u - cx) <= r;

    private static bool InCloud(double u, double v, double x, double y, double s) =>
        v <= y + 0.035 * s
        && (Dist(u, v, x - 0.06 * s, y) <= 0.045 * s || Dist(u, v, x, y - 0.02 * s) <= 0.06 * s || Dist(u, v, x + 0.06 * s, y + 0.005 * s) <= 0.04 * s
            || (Math.Abs(u - x) <= 0.07 * s && v >= y - 0.005 && v <= y + 0.035 * s));

    private static double Dist(double x, double y, double cx, double cy) => Math.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy));

    private static bool InEllipse(double u, double v, double cx, double cy, double rx, double ry) =>
        (u - cx) * (u - cx) / (rx * rx) + (v - cy) * (v - cy) / (ry * ry) <= 1;

    private static bool InRoundedSquare(double u, double v, double inset, double radius)
    {
        double lo = inset, hi = 1 - inset;
        if (u < lo || u > hi || v < lo || v > hi) return false;
        double qx = Math.Max(Math.Max(lo + radius - u, u - (hi - radius)), 0);
        double qy = Math.Max(Math.Max(lo + radius - v, v - (hi - radius)), 0);
        return qx * qx + qy * qy <= radius * radius;
    }

    /// <summary>The image as an icon resource (BITMAPINFOHEADER, bottom-up BGRA, empty AND mask), for ICO files and CreateIconFromResourceEx.</summary>
    public static byte[] ToIconResource(uint[] px, int size)
    {
        int maskRow = (size + 31) / 32 * 4;
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write(40); w.Write(size); w.Write(size * 2); w.Write((short)1); w.Write((short)32);
        w.Write(0); w.Write(size * size * 4 + maskRow * size); w.Write(0); w.Write(0); w.Write(0); w.Write(0);
        for (int y = size - 1; y >= 0; y--)
            for (int x = 0; x < size; x++) w.Write(px[y * size + x]);
        w.Write(new byte[maskRow * size]);
        return ms.ToArray();
    }
}
