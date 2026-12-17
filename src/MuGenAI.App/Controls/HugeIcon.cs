using System.Collections.Concurrent;
using System.Globalization;
using System.Xml.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using Avalonia.Platform;

namespace MuGenAI.App.Controls;

// Kontrol vektor ringan yang memuat SVG dari AvaloniaResource (Assets/Icons/{IconName}.svg).
// Mendukung ikon stroke Hugeicons (diwarnai via Foreground) maupun ikon brand dengan fill/gradient (linearGradient & radialGradient).
public sealed class HugeIcon : Control
{
    private sealed record SvgShape(
        Geometry Geometry,
        IBrush? ExplicitFill,
        bool UseForegroundFill,
        IBrush? ExplicitStroke,
        bool UseForegroundStroke,
        double? ExplicitStrokeWidth);

    private sealed record ParsedSvgIcon(double ViewBoxX, double ViewBoxY, double ViewBoxWidth, double ViewBoxHeight, IReadOnlyList<SvgShape> Shapes);

    private static readonly ConcurrentDictionary<string, ParsedSvgIcon> IconCache = new(StringComparer.OrdinalIgnoreCase);

    public static readonly StyledProperty<string> IconNameProperty =
        AvaloniaProperty.Register<HugeIcon, string>(nameof(IconName), defaultValue: "information-circle");

    public static readonly StyledProperty<IBrush?> ForegroundProperty =
        TextElement.ForegroundProperty.AddOwner<HugeIcon>();

    public static readonly StyledProperty<double> StrokeThicknessProperty =
        AvaloniaProperty.Register<HugeIcon, double>(nameof(StrokeThickness), defaultValue: 1.6);

    public string IconName
    {
        get => GetValue(IconNameProperty);
        set => SetValue(IconNameProperty, value);
    }

    public IBrush? Foreground
    {
        get => GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    public double StrokeThickness
    {
        get => GetValue(StrokeThicknessProperty);
        set => SetValue(StrokeThicknessProperty, value);
    }

    static HugeIcon()
    {
        AffectsRender<HugeIcon>(IconNameProperty, ForegroundProperty, StrokeThicknessProperty);
        WidthProperty.OverrideDefaultValue<HugeIcon>(15);
        HeightProperty.OverrideDefaultValue<HugeIcon>(15);
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);

        if (string.IsNullOrWhiteSpace(IconName) || Bounds.Width <= 0 || Bounds.Height <= 0)
            return;

        var icon = IconCache.GetOrAdd(IconName.Trim(), LoadSvgIcon);
        if (icon.Shapes.Count == 0 || icon.ViewBoxWidth <= 0 || icon.ViewBoxHeight <= 0)
            return;

        var fgBrush = Foreground ?? Brushes.White;
        var scale = Math.Min(Bounds.Width / icon.ViewBoxWidth, Bounds.Height / icon.ViewBoxHeight);
        var offsetX = (Bounds.Width - icon.ViewBoxWidth * scale) / 2.0 - icon.ViewBoxX * scale;
        var offsetY = (Bounds.Height - icon.ViewBoxHeight * scale) / 2.0 - icon.ViewBoxY * scale;

        var matrix = Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(offsetX, offsetY);

        using (context.PushTransform(matrix))
        {
            foreach (var shape in icon.Shapes)
            {
                var fillBrush = shape.UseForegroundFill ? fgBrush : shape.ExplicitFill;
                IPen? pen = null;

                var strokeBrush = shape.UseForegroundStroke ? fgBrush : shape.ExplicitStroke;
                if (strokeBrush is not null)
                {
                    var width = shape.ExplicitStrokeWidth ?? StrokeThickness;
                    pen = new Pen(strokeBrush, width, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
                }

                if (fillBrush is not null || pen is not null)
                    context.DrawGeometry(fillBrush, pen, shape.Geometry);
            }
        }
    }

    private static ParsedSvgIcon LoadSvgIcon(string iconName)
    {
        var shapes = new List<SvgShape>();
        double vbX = 0, vbY = 0, vbW = 24, vbH = 24;
        var uri = new Uri($"avares://MuGenAI-CEF/Assets/Icons/{iconName}.svg");

        try
        {
            if (!AssetLoader.Exists(uri))
                return new ParsedSvgIcon(vbX, vbY, vbW, vbH, shapes);

            using var stream = AssetLoader.Open(uri);
            var doc = XDocument.Load(stream);
            if (doc.Root is null)
                return new ParsedSvgIcon(vbX, vbY, vbW, vbH, shapes);

            ParseViewBox(doc.Root.Attribute("viewBox")?.Value, ref vbX, ref vbY, ref vbW, ref vbH);
            var gradients = ParseGradients(doc.Root);
            var rootFill = doc.Root.Attribute("fill")?.Value?.Trim();

            foreach (var el in doc.Root.Descendants())
            {
                var geometry = TryCreateGeometry(el);
                if (geometry is null)
                    continue;

                var fillAttr = el.Attribute("fill")?.Value?.Trim();
                var strokeAttr = el.Attribute("stroke")?.Value?.Trim();
                var strokeWidthAttr = el.Attribute("stroke-width")?.Value?.Trim();

                // Resolusi Fill
                IBrush? explicitFill = null;
                var useForegroundFill = false;
                var effectiveFill = !string.IsNullOrEmpty(fillAttr) ? fillAttr : rootFill;

                if (!string.IsNullOrEmpty(effectiveFill) && !effectiveFill.Equals("none", StringComparison.OrdinalIgnoreCase))
                {
                    if (effectiveFill.Equals("currentColor", StringComparison.OrdinalIgnoreCase))
                    {
                        useForegroundFill = true;
                    }
                    else if (TryResolveGradientUrl(effectiveFill, gradients, out var gradBrush))
                    {
                        explicitFill = gradBrush;
                    }
                    else if (Color.TryParse(effectiveFill, out var fillColor))
                    {
                        explicitFill = new SolidColorBrush(fillColor);
                    }
                }

                // Resolusi Stroke (Hugeicons default memakai stroke="#141B34" -> ikuti Foreground)
                IBrush? explicitStroke = null;
                var useForegroundStroke = false;
                double? explicitStrokeWidth = null;

                if (!string.IsNullOrEmpty(strokeAttr) && !strokeAttr.Equals("none", StringComparison.OrdinalIgnoreCase))
                {
                    if (strokeAttr.Equals("currentColor", StringComparison.OrdinalIgnoreCase) ||
                        strokeAttr.Equals("#141B34", StringComparison.OrdinalIgnoreCase))
                    {
                        useForegroundStroke = true;
                    }
                    else if (TryResolveGradientUrl(strokeAttr, gradients, out var strokeGrad))
                    {
                        explicitStroke = strokeGrad;
                    }
                    else if (Color.TryParse(strokeAttr, out var strokeColor))
                    {
                        explicitStroke = new SolidColorBrush(strokeColor);
                    }
                    else
                    {
                        useForegroundStroke = true;
                    }

                    // Pertahankan stroke-width eksplisit untuk stroke="currentColor" (mis. logo Muse yang tebal)
                    if (strokeAttr.Equals("currentColor", StringComparison.OrdinalIgnoreCase) &&
                        !string.IsNullOrEmpty(strokeWidthAttr))
                    {
                        var parsedWidth = ParseDouble(strokeWidthAttr);
                        if (parsedWidth > 0)
                            explicitStrokeWidth = parsedWidth;
                    }
                }
                else if (explicitFill is null && !useForegroundFill)
                {
                    // Fallback aman untuk SVG stroke tanpa atribut stroke eksplisit
                    useForegroundStroke = true;
                }

                shapes.Add(new SvgShape(geometry, explicitFill, useForegroundFill, explicitStroke, useForegroundStroke, explicitStrokeWidth));
            }
        }
        catch
        {
            // Hindari crash jika ada SVG yang tidak valid
        }

        return new ParsedSvgIcon(vbX, vbY, vbW, vbH, shapes);
    }

    private static Dictionary<string, IBrush> ParseGradients(XElement root)
    {
        var result = new Dictionary<string, IBrush>(StringComparer.OrdinalIgnoreCase);

        foreach (var el in root.Descendants())
        {
            var local = el.Name.LocalName;
            var id = el.Attribute("id")?.Value?.Trim();
            if (string.IsNullOrEmpty(id))
                continue;

            if (local.Equals("linearGradient", StringComparison.OrdinalIgnoreCase))
            {
                var x1 = ParseFraction(el.Attribute("x1")?.Value, 0.0);
                var y1 = ParseFraction(el.Attribute("y1")?.Value, 0.0);
                var x2 = ParseFraction(el.Attribute("x2")?.Value, 1.0);
                var y2 = ParseFraction(el.Attribute("y2")?.Value, 0.0);

                var brush = new LinearGradientBrush
                {
                    StartPoint = new RelativePoint(x1, y1, RelativeUnit.Relative),
                    EndPoint = new RelativePoint(x2, y2, RelativeUnit.Relative),
                    GradientStops = ParseGradientStops(el)
                };
                result[id] = brush;
            }
            else if (local.Equals("radialGradient", StringComparison.OrdinalIgnoreCase))
            {
                var cx = ParseFraction(el.Attribute("cx")?.Value, 0.5);
                var cy = ParseFraction(el.Attribute("cy")?.Value, 0.5);
                var fx = ParseFraction(el.Attribute("fx")?.Value, cx);
                var fy = ParseFraction(el.Attribute("fy")?.Value, cy);
                var r = ParseFraction(el.Attribute("r")?.Value, 0.5);

                var brush = new RadialGradientBrush
                {
                    Center = new RelativePoint(cx, cy, RelativeUnit.Relative),
                    GradientOrigin = new RelativePoint(fx, fy, RelativeUnit.Relative),
                    RadiusX = new RelativeScalar(r, RelativeUnit.Relative),
                    RadiusY = new RelativeScalar(r, RelativeUnit.Relative),
                    GradientStops = ParseGradientStops(el)
                };
                result[id] = brush;
            }
        }

        return result;
    }

    private static GradientStops ParseGradientStops(XElement gradientEl)
    {
        var stops = new GradientStops();
        foreach (var stopEl in gradientEl.Elements().Where(e => e.Name.LocalName.Equals("stop", StringComparison.OrdinalIgnoreCase)))
        {
            var offset = ParseFraction(stopEl.Attribute("offset")?.Value, 0.0);
            var colorStr = stopEl.Attribute("stop-color")?.Value?.Trim();
            var opacity = ParseFraction(stopEl.Attribute("stop-opacity")?.Value, 1.0);

            if (!string.IsNullOrEmpty(colorStr) && Color.TryParse(colorStr, out var baseColor))
            {
                var alpha = (byte)Math.Clamp((int)Math.Round(baseColor.A * opacity), 0, 255);
                var finalColor = Color.FromArgb(alpha, baseColor.R, baseColor.G, baseColor.B);
                stops.Add(new GradientStop(finalColor, Math.Clamp(offset, 0.0, 1.0)));
            }
        }
        return stops;
    }

    private static bool TryResolveGradientUrl(string value, Dictionary<string, IBrush> gradients, out IBrush? brush)
    {
        brush = null;
        if (!value.StartsWith("url(#", StringComparison.OrdinalIgnoreCase) || !value.EndsWith(')'))
            return false;

        var id = value[5..^1].Trim().Trim('\'', '"');
        return gradients.TryGetValue(id, out brush);
    }

    private static Geometry? TryCreateGeometry(XElement el)
    {
        var local = el.Name.LocalName;
        if (local.Equals("path", StringComparison.OrdinalIgnoreCase))
        {
            var d = el.Attribute("d")?.Value;
            if (string.IsNullOrWhiteSpace(d))
                return null;

            if (d.Replace(" ", "").Equals("M00h24v24H0z", StringComparison.OrdinalIgnoreCase))
                return null;

            return Geometry.Parse(d);
        }

        if (local.Equals("circle", StringComparison.OrdinalIgnoreCase))
        {
            var cx = ParseDouble(el.Attribute("cx")?.Value);
            var cy = ParseDouble(el.Attribute("cy")?.Value);
            var r = ParseDouble(el.Attribute("r")?.Value);
            return r > 0 ? new EllipseGeometry(new Rect(cx - r, cy - r, r * 2, r * 2)) : null;
        }

        if (local.Equals("ellipse", StringComparison.OrdinalIgnoreCase))
        {
            var cx = ParseDouble(el.Attribute("cx")?.Value);
            var cy = ParseDouble(el.Attribute("cy")?.Value);
            var rx = ParseDouble(el.Attribute("rx")?.Value);
            var ry = ParseDouble(el.Attribute("ry")?.Value);
            return rx > 0 && ry > 0 ? new EllipseGeometry(new Rect(cx - rx, cy - ry, rx * 2, ry * 2)) : null;
        }

        if (local.Equals("line", StringComparison.OrdinalIgnoreCase))
        {
            var x1 = ParseDouble(el.Attribute("x1")?.Value);
            var y1 = ParseDouble(el.Attribute("y1")?.Value);
            var x2 = ParseDouble(el.Attribute("x2")?.Value);
            var y2 = ParseDouble(el.Attribute("y2")?.Value);
            return new LineGeometry(new Point(x1, y1), new Point(x2, y2));
        }

        if (local.Equals("rect", StringComparison.OrdinalIgnoreCase))
        {
            var x = ParseDouble(el.Attribute("x")?.Value);
            var y = ParseDouble(el.Attribute("y")?.Value);
            var w = ParseDouble(el.Attribute("width")?.Value);
            var h = ParseDouble(el.Attribute("height")?.Value);
            var rx = ParseDouble(el.Attribute("rx")?.Value);
            return w > 0 && h > 0 ? new RectangleGeometry(new Rect(x, y, w, h), rx, rx) : null;
        }

        return null;
    }

    private static void ParseViewBox(string? raw, ref double x, ref double y, ref double w, ref double h)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return;

        var parts = raw.Split([' ', ','], StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 4)
            return;

        var px = ParseDouble(parts[0]);
        var py = ParseDouble(parts[1]);
        var pw = ParseDouble(parts[2]);
        var ph = ParseDouble(parts[3]);
        if (pw > 0 && ph > 0)
        {
            x = px;
            y = py;
            w = pw;
            h = ph;
        }
    }

    private static double ParseFraction(string? raw, double fallback)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return fallback;

        var trimmed = raw.Trim();
        if (trimmed.EndsWith('%'))
            return ParseDouble(trimmed[..^1]) / 100.0;

        return double.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : fallback;
    }

    private static double ParseDouble(string? val) =>
        double.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : 0;
}
