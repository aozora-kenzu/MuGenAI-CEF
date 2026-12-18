using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using Avalonia.Controls;
using MuGenAI.Core.Models;
using AvaloniaBitmap = Avalonia.Media.Imaging.Bitmap;

namespace MuGenAI.App.Services;

// Renders crisp per-profile and split-workspace taskbar icons:
// Original Muse / Gemini brand logo centered inside a thin circular badge-colored ring on a transparent background.
public static class ProfileIconGenerator
{
    private static readonly int[] IcoSizes = [16, 24, 32, 48, 64];
    private static readonly Color MuseBrandBlue = Color.FromArgb(255, 88, 166, 255); // #58a6ff

    public static WindowIcon CreateWindowIcon(AccountProfile primary, AccountProfile? secondary = null)
    {
        using var bmp = RenderIconBitmap(primary, secondary, size: 64);
        using var ms = new MemoryStream();
        bmp.Save(ms, ImageFormat.Png);
        ms.Position = 0;
        return new WindowIcon(new AvaloniaBitmap(ms));
    }

    // Exports a crisp transparent PNG (logo + circular badge-colored ring) for Windows Toast Notifications.
    public static bool TryWriteToastPngFile(string pngPath, AccountProfile primary, AccountProfile? secondary = null, int size = 128)
    {
        try
        {
            var dir = Path.GetDirectoryName(pngPath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            var tempPath = pngPath + ".tmp";
            using (var bmp = RenderIconBitmap(primary, secondary, Math.Clamp(size, 48, 256)))
            {
                bmp.Save(tempPath, ImageFormat.Png);
            }

            File.Move(tempPath, pngPath, overwrite: true);
            return true;
        }
        catch
        {
            return false;
        }
    }

    // Writes a multi-size PNG-in-ICO file so Windows Taskbar and Pin-to-Taskbar stay sharp at every DPI.
    public static bool TryWriteIcoFile(string icoPath, AccountProfile primary, AccountProfile? secondary = null)
    {
        try
        {
            var dir = Path.GetDirectoryName(icoPath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            var pngFrames = new List<(int Size, byte[] Data)>(IcoSizes.Length);
            foreach (var size in IcoSizes)
            {
                using var bmp = RenderIconBitmap(primary, secondary, size);
                using var ms = new MemoryStream();
                bmp.Save(ms, ImageFormat.Png);
                pngFrames.Add((size, ms.ToArray()));
            }

            var tempPath = icoPath + ".tmp";
            using (var fs = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
            using (var writer = new BinaryWriter(fs))
            {
                // ICONDIR header (6 bytes)
                writer.Write((ushort)0); // Reserved
                writer.Write((ushort)1); // Type: ICO
                writer.Write((ushort)pngFrames.Count);

                var dataOffset = 6 + (16 * pngFrames.Count);
                foreach (var (size, data) in pngFrames)
                {
                    writer.Write((byte)(size >= 256 ? 0 : size));
                    writer.Write((byte)(size >= 256 ? 0 : size));
                    writer.Write((byte)0);  // Palette
                    writer.Write((byte)0);  // Reserved
                    writer.Write((ushort)1);  // Color planes
                    writer.Write((ushort)32); // Bits per pixel
                    writer.Write((uint)data.Length);
                    writer.Write((uint)dataOffset);
                    dataOffset += data.Length;
                }

                foreach (var (_, data) in pngFrames)
                    writer.Write(data);
            }

            File.Move(tempPath, icoPath, overwrite: true);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static Bitmap RenderIconBitmap(AccountProfile primary, AccountProfile? secondary, int size)
    {
        var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.CompositingQuality = CompositingQuality.HighQuality;
        g.Clear(Color.Transparent);

        var outerPad = Math.Max(0.8f, size * 0.025f);
        var ringThickness = Math.Max(1.6f, size * 0.082f);
        var ringInset = outerPad + (ringThickness / 2f);
        var ringDiameter = size - (ringInset * 2f);
        var ringRect = new RectangleF(ringInset, ringInset, ringDiameter, ringDiameter);

        var innerDiameter = size - (2f * (outerPad + ringThickness));
        var centerX = size / 2f;
        var centerY = size / 2f;

        if (secondary is null)
        {
            var badgeColor = ParseBadgeColor(primary.AccentColor, primary.ServiceId);
            using (var ringPen = new Pen(badgeColor, ringThickness))
                g.DrawEllipse(ringPen, ringRect);

            var scale = primary.ServiceId == ServiceId.Gemini ? 0.82f : 0.78f;
            var glyphSize = innerDiameter * scale;
            var glyphBox = new RectangleF(
                centerX - (glyphSize / 2f),
                centerY - (glyphSize / 2f),
                glyphSize,
                glyphSize);

            DrawOriginalServiceLogo(g, primary.ServiceId, glyphBox);
        }
        else
        {
            var leftColor = ParseBadgeColor(primary.AccentColor, primary.ServiceId);
            var rightColor = ParseBadgeColor(secondary.AccentColor, secondary.ServiceId);

            // Split circular ring: left half arc = primary badge color, right half arc = secondary badge color
            using (var leftPen = new Pen(leftColor, ringThickness) { StartCap = LineCap.Flat, EndCap = LineCap.Flat })
                g.DrawArc(leftPen, ringRect, startAngle: 94f, sweepAngle: 172f);

            using (var rightPen = new Pen(rightColor, ringThickness) { StartCap = LineCap.Flat, EndCap = LineCap.Flat })
                g.DrawArc(rightPen, ringRect, startAngle: 274f, sweepAngle: 172f);

            var miniSize = innerDiameter * 0.44f;
            var offsetX = innerDiameter * 0.22f;

            var leftBox = new RectangleF(
                (centerX - offsetX) - (miniSize / 2f),
                centerY - (miniSize / 2f),
                miniSize,
                miniSize);
            var rightBox = new RectangleF(
                (centerX + offsetX) - (miniSize / 2f),
                centerY - (miniSize / 2f),
                miniSize,
                miniSize);

            DrawOriginalServiceLogo(g, primary.ServiceId, leftBox);
            DrawOriginalServiceLogo(g, secondary.ServiceId, rightBox);
        }

        return bmp;
    }

    private static void DrawOriginalServiceLogo(Graphics g, ServiceId serviceId, RectangleF box)
    {
        if (serviceId == ServiceId.Gemini)
            DrawOriginalGeminiLogo(g, box);
        else
            DrawOriginalMuseLogo(g, box);
    }

    // Reproduces Assets/Icons/gemini.svg (4-color Google Gemini radial gradients over #4285F4 base).
    private static void DrawOriginalGeminiLogo(Graphics g, RectangleF box)
    {
        using var starPath = BuildGeminiPath(box);

        var state = g.Save();
        g.SetClip(starPath);

        using (var baseBrush = new SolidBrush(Color.FromArgb(255, 66, 133, 244))) // #4285F4
            g.FillPath(baseBrush, starPath);

        // Top red radial glow (#EA4335, cx=0.50, cy=0.06, r=0.62)
        FillRadialOverlay(g, box, 0.50f, 0.06f, 0.62f,
            Color.FromArgb(255, 234, 67, 53),
            midStopFromCenter: 0.55f,
            midColor: Color.FromArgb(184, 234, 67, 53),
            outerTransparent: Color.FromArgb(0, 234, 67, 53));

        // Left yellow radial glow (#FBBC05, cx=0.08, cy=0.50, r=0.58)
        FillRadialOverlay(g, box, 0.08f, 0.50f, 0.58f,
            Color.FromArgb(255, 251, 188, 5),
            midStopFromCenter: 0.52f,
            midColor: Color.FromArgb(199, 251, 188, 5),
            outerTransparent: Color.FromArgb(0, 251, 188, 5));

        // Bottom green radial glow (#34A853, cx=0.50, cy=0.94, r=0.60)
        FillRadialOverlay(g, box, 0.50f, 0.94f, 0.60f,
            Color.FromArgb(255, 52, 168, 83),
            midStopFromCenter: 0.52f,
            midColor: Color.FromArgb(199, 52, 168, 83),
            outerTransparent: Color.FromArgb(0, 52, 168, 83));

        // Right blue radial glow (#3186FF -> #4285F4, cx=0.80, cy=0.52, r=0.65)
        FillRadialOverlay(g, box, 0.80f, 0.52f, 0.65f,
            Color.FromArgb(255, 49, 134, 255),
            midStopFromCenter: 0.60f,
            midColor: Color.FromArgb(217, 66, 133, 244),
            outerTransparent: Color.FromArgb(0, 66, 133, 244));

        g.Restore(state);
    }

    private static void FillRadialOverlay(
        Graphics g,
        RectangleF box,
        float cxNorm,
        float cyNorm,
        float rNorm,
        Color centerColor,
        float midStopFromCenter,
        Color midColor,
        Color outerTransparent)
    {
        var cx = box.X + (cxNorm * box.Width);
        var cy = box.Y + (cyNorm * box.Height);
        var r = rNorm * Math.Max(box.Width, box.Height);

        using var circlePath = new GraphicsPath();
        circlePath.AddEllipse(cx - r, cy - r, r * 2f, r * 2f);

        using var brush = new PathGradientBrush(circlePath)
        {
            CenterPoint = new PointF(cx, cy),
            InterpolationColors = new ColorBlend
            {
                Positions = [0f, Math.Clamp(1f - midStopFromCenter, 0.05f, 0.95f), 1f],
                Colors = [outerTransparent, midColor, centerColor]
            }
        };

        g.FillPath(brush, circlePath);
    }

    // Reproduces Assets/Icons/muse.svg in its original MuGenAI AccentBlue (#58a6ff).
    private static void DrawOriginalMuseLogo(Graphics g, RectangleF box)
    {
        using var path = BuildMusePath(box);
        var strokeWidth = Math.Max(1.5f, box.Width * (2.85f / 24f));

        using var pen = new Pen(MuseBrandBlue, strokeWidth)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round,
            LineJoin = LineJoin.Round
        };
        g.DrawPath(pen, path);
    }

    private static GraphicsPath BuildGeminiPath(RectangleF box)
    {
        PointF P(float x, float y) => new(
            box.X + (x / 24f * box.Width),
            box.Y + (y / 24f * box.Height));

        var path = new GraphicsPath();
        path.AddBezier(P(12f, 0.8f), P(12.55f, 0.8f), P(12.88f, 1.38f), P(13.38f, 2.86f));
        path.AddBezier(P(13.38f, 2.86f), P(14.72f, 6.82f), P(17.18f, 9.28f), P(21.14f, 10.62f));
        path.AddBezier(P(21.14f, 10.62f), P(22.62f, 11.12f), P(23.2f, 11.45f), P(23.2f, 12f));
        path.AddBezier(P(23.2f, 12f), P(23.2f, 12.55f), P(22.62f, 12.88f), P(21.14f, 13.38f));
        path.AddBezier(P(21.14f, 13.38f), P(17.18f, 14.72f), P(14.72f, 17.18f), P(13.38f, 21.14f));
        path.AddBezier(P(13.38f, 21.14f), P(12.88f, 22.62f), P(12.55f, 23.2f), P(12f, 23.2f));
        path.AddBezier(P(12f, 23.2f), P(11.45f, 23.2f), P(11.12f, 22.62f), P(10.62f, 21.14f));
        path.AddBezier(P(10.62f, 21.14f), P(9.28f, 17.18f), P(6.82f, 14.72f), P(2.86f, 13.38f));
        path.AddBezier(P(2.86f, 13.38f), P(1.38f, 12.88f), P(0.8f, 12.55f), P(0.8f, 12f));
        path.AddBezier(P(0.8f, 12f), P(0.8f, 11.45f), P(1.38f, 11.12f), P(2.86f, 10.62f));
        path.AddBezier(P(2.86f, 10.62f), P(6.82f, 9.28f), P(9.28f, 6.82f), P(10.62f, 2.86f));
        path.AddBezier(P(10.62f, 2.86f), P(11.12f, 1.38f), P(11.45f, 0.8f), P(12f, 0.8f));
        path.CloseFigure();
        return path;
    }

    private static GraphicsPath BuildMusePath(RectangleF box)
    {
        PointF P(float x, float y) => new(
            box.X + (x / 24f * box.Width),
            box.Y + (y / 24f * box.Height));

        var path = new GraphicsPath();
        path.AddBezier(P(1.7f, 10.8f), P(3.1f, 8.5f), P(5.0f, 5.3f), P(6.0f, 5.3f));
        path.AddBezier(P(6.0f, 5.3f), P(6.9f, 5.3f), P(4.0f, 18.7f), P(4.7f, 18.7f));
        path.AddBezier(P(4.7f, 18.7f), P(5.6f, 18.7f), P(10.8f, 6.5f), P(12.2f, 6.5f));
        path.AddBezier(P(12.2f, 6.5f), P(13.2f, 6.5f), P(10.6f, 18.7f), P(11.5f, 18.7f));
        path.AddBezier(P(11.5f, 18.7f), P(12.4f, 18.7f), P(16.8f, 8.9f), P(18.0f, 8.9f));
        path.AddBezier(P(18.0f, 8.9f), P(18.9f, 8.9f), P(17.0f, 18.8f), P(18.0f, 18.8f));
        path.AddBezier(P(18.0f, 18.8f), P(19.1f, 18.8f), P(21.0f, 15.4f), P(22.3f, 13.2f));
        return path;
    }

    private static Color ParseBadgeColor(string? hex, ServiceId fallbackService)
    {
        var normalized = ProfileColorPalette.NormalizeColor(hex, fallbackService);
        try
        {
            return ColorTranslator.FromHtml(normalized);
        }
        catch
        {
            return ColorTranslator.FromHtml(ProfileColorPalette.GetDefaultColor(fallbackService));
        }
    }
}
