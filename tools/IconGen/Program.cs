using System.Globalization;
using System.Xml.Linq;
using SkiaSharp;

// Renders the SVG sources in assets/ to the ICO and PNG files that the app uses (spec section 15).
// The renderer supports only the SVG subset that the sources use: path, circle, and line, with
// fill, stroke, stroke-width, stroke-linecap, and stroke-linejoin. A shape with data-cut="true" clears
// the pixels below it.
// Usage: IconGen <repository root>
var root = Path.GetFullPath(args.Length > 0 ? args[0] : ".");
var assets = Path.Combine(root, "assets");
var appAssets = Path.Combine(root, "src", "TimeTwin.App", "Assets");
Directory.CreateDirectory(Path.Combine(appAssets, "Tray"));

int[] appSizes = [16, 20, 24, 32, 40, 48, 64, 256];
int[] traySizes = [16, 20, 24, 32, 40, 48, 64];

var logo = SvgDocument.Load(Path.Combine(assets, "logo.svg"));
Ico.Write(Path.Combine(appAssets, "TimeTwin.ico"), appSizes.Select(s => (s, SvgDocument.Compose(s, [logo]))));
File.WriteAllBytes(Path.Combine(appAssets, "TimeTwin-256.png"), SvgDocument.Compose(256, [logo]).Encode(SKEncodedImageFormat.Png, 100).ToArray());
File.WriteAllBytes(Path.Combine(assets, "logo-256.png"), SvgDocument.Compose(256, [logo]).Encode(SKEncodedImageFormat.Png, 100).ToArray());

// The light and dark tray icons use the color logo. A badge shows the paused and error states, so
// color is not the only signal. On a dark taskbar the dark-blue back ring is hard to see, so the dark
// variant uses a lighter blue. High-contrast themes use a single-color glyph with a black halo, so
// that it shows on both black and white contrast themes.
var darkColors = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["#1F3A5F"] = "#6C9BD2" };
var badges = new Dictionary<string, SvgDocument?>
{
    ["active"] = null,
    ["paused"] = SvgDocument.Load(Path.Combine(assets, "tray", "badge-paused.svg")),
    ["error"] = SvgDocument.Load(Path.Combine(assets, "tray", "badge-error.svg")),
};

foreach (var (state, badge) in badges)
{
    SvgDocument[] light = badge is null ? [logo] : [logo, badge];
    SvgDocument[] dark = badge is null ? [logo.WithColors(darkColors)] : [logo.WithColors(darkColors), badge];
    var glyph = SvgDocument.Load(Path.Combine(assets, "tray", state + ".svg"));

    Ico.Write(Path.Combine(appAssets, "Tray", $"{state}-light.ico"), traySizes.Select(s => (s, SvgDocument.Compose(s, light))));
    Ico.Write(Path.Combine(appAssets, "Tray", $"{state}-dark.ico"), traySizes.Select(s => (s, SvgDocument.Compose(s, dark))));
    Ico.Write(Path.Combine(appAssets, "Tray", $"{state}-contrast.ico"), traySizes.Select(s => (s, glyph.Render(s, SKColors.White, halo: true))));
}

// The splash image that the Velopack installer shows while it installs.
Directory.CreateDirectory(Path.Combine(assets, "installer"));
File.WriteAllBytes(Path.Combine(assets, "installer", "splash.png"), Splash.Render(logo).Encode(SKEncodedImageFormat.Png, 100).ToArray());

Console.WriteLine($"Wrote the icons to {appAssets}");

internal static class Splash
{
    public static SKBitmap Render(SvgDocument logo)
    {
        const int width = 420, height = 300;
        var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul));
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Transparent);
        using (var card = new SKPaint { IsAntialias = true, Color = SKColors.White })
        {
            canvas.DrawRoundRect(new SKRect(0, 0, width, height), 16, 16, card);
        }

        using (var border = new SKPaint { IsAntialias = true, Color = new SKColor(0xD0, 0xD7, 0xDE), Style = SKPaintStyle.Stroke, StrokeWidth = 1 })
        {
            canvas.DrawRoundRect(new SKRect(0.5f, 0.5f, width - 0.5f, height - 0.5f), 16, 16, border);
        }

        using (var image = SvgDocument.Compose(160, [logo]))
        {
            canvas.DrawBitmap(image, (width - 160) / 2f, 36);
        }

        using var title = new SKFont(SKTypeface.FromFamilyName("Segoe UI", SKFontStyle.Bold), 34);
        using var subtitle = new SKFont(SKTypeface.FromFamilyName("Segoe UI"), 15);
        using var titlePaint = new SKPaint { IsAntialias = true, Color = new SKColor(0x1F, 0x3A, 0x5F) };
        using var subtitlePaint = new SKPaint { IsAntialias = true, Color = new SKColor(0x59, 0x63, 0x6E) };
        canvas.DrawText("TimeTwin", width / 2f, 236, SKTextAlign.Center, title, titlePaint);
        canvas.DrawText("Installing…", width / 2f, 266, SKTextAlign.Center, subtitle, subtitlePaint);
        canvas.Flush();
        return bitmap;
    }
}
internal sealed class SvgDocument(float viewWidth, float viewHeight, IReadOnlyList<XElement> shapes, IReadOnlyDictionary<string, string>? colorMap = null)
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

    // Returns a copy that draws each mapped color as its replacement.
    public SvgDocument WithColors(IReadOnlyDictionary<string, string> map) => new(viewWidth, viewHeight, shapes, map);

    // Draws the documents in order on one canvas. A cut shape in a later document clears the earlier ones.
    public static SKBitmap Compose(int size, IReadOnlyList<SvgDocument> layers)
    {
        var bitmap = new SKBitmap(new SKImageInfo(size, size, SKColorType.Bgra8888, SKAlphaType.Premul));
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Transparent);
        foreach (var layer in layers)
        {
            canvas.Save();
            canvas.Scale(size / layer.ViewWidth, size / layer.ViewHeight);
            layer.Draw(canvas, SKColors.Black);
            canvas.Restore();
        }

        canvas.Flush();
        return bitmap;
    }

    private float ViewWidth => viewWidth;

    private float ViewHeight => viewHeight;

    public SKBitmap Render(int size, SKColor currentColor, bool halo)
    {
        using var glyph = new SKBitmap(new SKImageInfo(size, size, SKColorType.Bgra8888, SKAlphaType.Premul));
        using (var glyphCanvas = new SKCanvas(glyph))
        {
            glyphCanvas.Clear(SKColors.Transparent);
            glyphCanvas.Scale(size / viewWidth, size / viewHeight);
            Draw(glyphCanvas, currentColor);
        }

        var bitmap = new SKBitmap(new SKImageInfo(size, size, SKColorType.Bgra8888, SKAlphaType.Premul));
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Transparent);
        if (halo)
        {
            // One pixel of black halo around the glyph, also inside the cut-out shapes.
            using var haloPaint = new SKPaint
            {
                ImageFilter = SKImageFilter.CreateDilate(1, 1),
                ColorFilter = SKColorFilter.CreateBlendMode(SKColors.Black, SKBlendMode.SrcIn),
            };
            canvas.DrawBitmap(glyph, 0, 0, haloPaint);
        }

        canvas.DrawBitmap(glyph, 0, 0);
        canvas.Flush();
        return bitmap;
    }

    private void Draw(SKCanvas canvas, SKColor currentColor)
    {
        foreach (var shape in shapes)
        {
            using var path = ToPath(shape);
            var cut = (string?)shape.Attribute("data-cut") == "true";
            var blend = cut ? SKBlendMode.Clear : SKBlendMode.SrcOver;
            var fill = ParseColor((string?)shape.Attribute("fill"), currentColor);
            var stroke = ParseColor((string?)shape.Attribute("stroke"), currentColor);
            var strokeWidth = Number(shape, "stroke-width", 1);

            if (shape.Name.LocalName != "line" && fill is { } fillColor)
            {
                using var paint = new SKPaint { IsAntialias = true, Color = fillColor, Style = SKPaintStyle.Fill, BlendMode = blend };
                canvas.DrawPath(path, paint);
            }

            if (stroke is { } strokeColor)
            {
                using var paint = new SKPaint
                {
                    IsAntialias = true,
                    Color = strokeColor,
                    Style = SKPaintStyle.Stroke,
                    StrokeWidth = strokeWidth,
                    StrokeCap = (string?)shape.Attribute("stroke-linecap") == "round" ? SKStrokeCap.Round : SKStrokeCap.Butt,
                    StrokeJoin = (string?)shape.Attribute("stroke-linejoin") == "round" ? SKStrokeJoin.Round : SKStrokeJoin.Miter,
                    BlendMode = blend,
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

    private SKColor? ParseColor(string? value, SKColor currentColor) => value switch
    {
        null or "none" => null,
        "currentColor" => currentColor,
        _ => SKColor.Parse(colorMap is not null && colorMap.TryGetValue(value, out var mapped) ? mapped : value),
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
