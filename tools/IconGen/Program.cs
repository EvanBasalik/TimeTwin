using System.Globalization;
using System.Xml.Linq;
using SkiaSharp;

// Renders the SVG sources in assets/ to the ICO and PNG files that the app uses (spec section 15).
// The renderer supports only the SVG subset that the sources use: path, circle, and line, with
// fill, stroke, stroke-width, stroke-linecap, and stroke-linejoin.
// Usage: IconGen <repository root>
var root = Path.GetFullPath(args.Length > 0 ? args[0] : ".");
var assets = Path.Combine(root, "assets");
var appAssets = Path.Combine(root, "src", "TimeTwin.App", "Assets");
Directory.CreateDirectory(Path.Combine(appAssets, "Tray"));

int[] appSizes = [16, 20, 24, 32, 40, 48, 64, 256];
int[] traySizes = [16, 20, 24, 32, 40, 48, 64];

var logo = SvgDocument.Load(Path.Combine(assets, "logo.svg"));
Ico.Write(Path.Combine(appAssets, "TimeTwin.ico"), appSizes.Select(s => (s, logo.Render(s, SKColors.Black, halo: false))));
File.WriteAllBytes(Path.Combine(appAssets, "TimeTwin-256.png"), logo.Render(256, SKColors.Black, halo: false).Encode(SKEncodedImageFormat.Png, 100).ToArray());
File.WriteAllBytes(Path.Combine(assets, "logo-256.png"), logo.Render(256, SKColors.Black, halo: false).Encode(SKEncodedImageFormat.Png, 100).ToArray());

// The light theme has a light taskbar, so the glyph is dark. The contrast variant has a black halo
// around a white glyph, so that it shows on both black and white contrast themes.
(string Name, SKColor Color, bool Halo)[] themes =
[
    ("light", new SKColor(0x1B, 0x1B, 0x1B), false),
    ("dark", SKColors.White, false),
    ("contrast", SKColors.White, true),
];

foreach (var state in new[] { "active", "paused", "error" })
{
    var svg = SvgDocument.Load(Path.Combine(assets, "tray", state + ".svg"));
    foreach (var theme in themes)
    {
        var file = Path.Combine(appAssets, "Tray", $"{state}-{theme.Name}.ico");
        Ico.Write(file, traySizes.Select(s => (s, svg.Render(s, theme.Color, theme.Halo))));
    }
}

Console.WriteLine($"Wrote the icons to {appAssets}");

internal sealed class SvgDocument(float viewWidth, float viewHeight, IReadOnlyList<XElement> shapes)
{
    private static readonly XNamespace Svg = "http://www.w3.org/2000/svg";

    public static SvgDocument Load(string path)
    {
        var doc = XDocument.Load(path);
        var rootElement = doc.Root ?? throw new InvalidDataException($"{path} has no root element.");
        var viewBox = ((string?)rootElement.Attribute("viewBox") ?? "0 0 32 32")
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(v => float.Parse(v, CultureInfo.InvariantCulture))
            .ToArray();
        var shapes = rootElement.Elements().Where(e => e.Name != Svg + "title").ToList();
        return new SvgDocument(viewBox[2], viewBox[3], shapes);
    }

    public SKBitmap Render(int size, SKColor currentColor, bool halo)
    {
        var bitmap = new SKBitmap(new SKImageInfo(size, size, SKColorType.Bgra8888, SKAlphaType.Premul));
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Transparent);
        canvas.Scale(size / viewWidth, size / viewHeight);

        if (halo)
        {
            // One pixel of halo on each side of a stroke, at each size, in view units.
            var extra = 2f * viewWidth / size;
            Draw(canvas, SKColors.Black, extra);
        }

        Draw(canvas, currentColor, 0);
        canvas.Flush();
        return bitmap;
    }

    private void Draw(SKCanvas canvas, SKColor currentColor, float extraStroke)
    {
        foreach (var shape in shapes)
        {
            using var path = ToPath(shape);
            var fill = ParseColor((string?)shape.Attribute("fill"), currentColor);
            var stroke = ParseColor((string?)shape.Attribute("stroke"), currentColor);
            var strokeWidth = Number(shape, "stroke-width", 1);

            if (shape.Name.LocalName != "line" && fill is { } fillColor)
            {
                using var paint = new SKPaint { IsAntialias = true, Color = fillColor, Style = SKPaintStyle.Fill };
                canvas.DrawPath(path, paint);
                if (extraStroke > 0)
                {
                    using var outline = new SKPaint { IsAntialias = true, Color = fillColor, Style = SKPaintStyle.Stroke, StrokeWidth = extraStroke };
                    canvas.DrawPath(path, outline);
                }
            }

            if (stroke is { } strokeColor)
            {
                using var paint = new SKPaint
                {
                    IsAntialias = true,
                    Color = strokeColor,
                    Style = SKPaintStyle.Stroke,
                    StrokeWidth = strokeWidth + extraStroke,
                    StrokeCap = (string?)shape.Attribute("stroke-linecap") == "round" ? SKStrokeCap.Round : SKStrokeCap.Butt,
                    StrokeJoin = (string?)shape.Attribute("stroke-linejoin") == "round" ? SKStrokeJoin.Round : SKStrokeJoin.Miter,
                };
                canvas.DrawPath(path, paint);
            }
        }
    }

    private static SKPath ToPath(XElement shape)
    {
        switch (shape.Name.LocalName)
        {
            case "path":
                return SKPath.ParseSvgPathData((string?)shape.Attribute("d") ?? string.Empty)
                    ?? throw new InvalidDataException("The path data is not valid.");
            case "circle":
                var circle = new SKPath();
                circle.AddCircle(Number(shape, "cx", 0), Number(shape, "cy", 0), Number(shape, "r", 0));
                return circle;
            case "line":
                var line = new SKPath();
                line.MoveTo(Number(shape, "x1", 0), Number(shape, "y1", 0));
                line.LineTo(Number(shape, "x2", 0), Number(shape, "y2", 0));
                return line;
            default:
                throw new NotSupportedException($"The element <{shape.Name.LocalName}> is not supported.");
        }
    }

    private static float Number(XElement element, string name, float fallback) =>
        element.Attribute(name) is { } a ? float.Parse(a.Value, CultureInfo.InvariantCulture) : fallback;

    private static SKColor? ParseColor(string? value, SKColor currentColor) => value switch
    {
        null or "none" => null,
        "currentColor" => currentColor,
        _ => SKColor.Parse(value),
    };
}

internal static class Ico
{
    // Writes 32-bit DIB entries for the small sizes and a PNG entry for 256, so that all Windows
    // icon loaders can read the file.
    public static void Write(string path, IEnumerable<(int Size, SKBitmap Bitmap)> images)
    {
        var entries = images.Select(i => (i.Size, Data: i.Size >= 256 ? Png(i.Bitmap) : Dib(i.Bitmap))).ToList();
        using var stream = File.Create(path);
        using var writer = new BinaryWriter(stream);
        writer.Write((ushort)0);
        writer.Write((ushort)1);
        writer.Write((ushort)entries.Count);

        var offset = 6 + (16 * entries.Count);
        foreach (var (size, data) in entries)
        {
            writer.Write((byte)(size >= 256 ? 0 : size));
            writer.Write((byte)(size >= 256 ? 0 : size));
            writer.Write((byte)0);
            writer.Write((byte)0);
            writer.Write((ushort)1);
            writer.Write((ushort)32);
            writer.Write(data.Length);
            writer.Write(offset);
            offset += data.Length;
        }

        foreach (var (_, data) in entries)
        {
            writer.Write(data);
        }
    }

    private static byte[] Png(SKBitmap bitmap) => bitmap.Encode(SKEncodedImageFormat.Png, 100).ToArray();

    private static byte[] Dib(SKBitmap source)
    {
        using var bitmap = source.Copy(SKColorType.Bgra8888);
        var size = bitmap.Width;
        var maskStride = ((size + 31) / 32) * 4;
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);

        writer.Write(40);
        writer.Write(size);
        writer.Write(size * 2);
        writer.Write((ushort)1);
        writer.Write((ushort)32);
        writer.Write(0);
        writer.Write((size * size * 4) + (maskStride * size));
        writer.Write(0);
        writer.Write(0);
        writer.Write(0);
        writer.Write(0);

        // Rows go from the bottom to the top. A DIB in an icon uses straight (not premultiplied) alpha.
        for (var y = size - 1; y >= 0; y--)
        {
            for (var x = 0; x < size; x++)
            {
                var c = bitmap.GetPixel(x, y);
                writer.Write(c.Blue);
                writer.Write(c.Green);
                writer.Write(c.Red);
                writer.Write(c.Alpha);
            }
        }

        writer.Write(new byte[maskStride * size]);
        return stream.ToArray();
    }
}
