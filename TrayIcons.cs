using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace Blinder;

/// <summary>Genera en tiempo de ejecución los iconos de la bandeja (activo / en pausa).</summary>
internal static class TrayIcons
{
    public static Icon Create(bool active)
    {
        using var bitmap = new Bitmap(32, 32, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);

            Color bright = active ? Color.FromArgb(255, 214, 79) : Color.FromArgb(150, 150, 150);
            Color dim = active ? Color.FromArgb(66, 66, 80) : Color.FromArgb(105, 105, 105);
            Color edge = active ? Color.FromArgb(235, 235, 240) : Color.FromArgb(170, 170, 170);

            var left = new Rectangle(1, 6, 14, 17);
            var right = new Rectangle(17, 6, 14, 17);

            using (var path = RoundRect(left, 3))
            using (var fill = new SolidBrush(bright))
                g.FillPath(fill, path);

            using (var path = RoundRect(right, 3))
            using (var fill = new SolidBrush(dim))
            using (var pen = new Pen(edge, 1.6f))
            {
                g.FillPath(fill, path);
                g.DrawPath(pen, path);
            }

            using var stand = new SolidBrush(edge);
            g.FillRectangle(stand, 4, 26, 8, 3);
            g.FillRectangle(stand, 20, 26, 8, 3);
        }

        IntPtr hIcon = bitmap.GetHicon();
        try
        {
            using var temp = Icon.FromHandle(hIcon);
            return (Icon)temp.Clone();
        }
        finally
        {
            NativeMethods.DestroyIcon(hIcon);
        }
    }

    private static GraphicsPath RoundRect(Rectangle r, int radius)
    {
        int d = radius * 2;
        var path = new GraphicsPath();
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}
