// Builds the Lounge's flag atlas (#77) from flag-icons' 4x3 SVGs (MIT, https://github.com/lipis/flag-icons).
// One PNG with every country flag in one size, and a text index the mod reads (Core FlagAtlasIndex):
//
//   cell=<w>x<h> pad=<p> cols=<n>
//   AD AE AF …            (ISO 3166-1 alpha-2, row by row, left to right)
//
// Each cell is the flag at <w>x<h> with <p> transparent pixels around it (so filtering never bleeds a neighbour in).
//
//   dotnet run --project tools/flagatlas -- <flag-icons>/flags/4x3 art/flags/flags.png art/flags/flags.txt [w h]
//
// Only two-letter files are used (no regions like gb-eng, no groups like arab). Left out: eu and un (not countries),
// ic, cp, dg and pc (reserved codes, not ISO 3166-1 countries; flag-icons country.json "iso": false)
// and xx (flag-icons' "unknown" flag — an unknown code shows no flag instead).
using SkiaSharp;
using Svg.Skia;

if (args.Length < 3)
{
    Console.WriteLine("usage: flagatlas <svgDir> <out.png> <out.txt> [cellWidth cellHeight]");
    return 1;
}
string svgDir = args[0];
int w = args.Length > 4 ? int.Parse(args[3]) : 32;
int h = args.Length > 4 ? int.Parse(args[4]) : 24;
const int Pad = 1;
const int Cols = 16;
var skip = new HashSet<string>(StringComparer.Ordinal) { "eu", "un", "xx", "ic", "cp", "dg", "pc" };

List<string> codes = Directory.GetFiles(svgDir, "*.svg")
    .Select(p => Path.GetFileNameWithoutExtension(p))
    .Where(c => c.Length == 2 && c.All(ch => ch is >= 'a' and <= 'z') && !skip.Contains(c))
    .OrderBy(c => c, StringComparer.Ordinal)
    .ToList();

int cw = w + 2 * Pad, ch = h + 2 * Pad;
int rows = (codes.Count + Cols - 1) / Cols;
using var bitmap = new SKBitmap(new SKImageInfo(Cols * cw, rows * ch, SKColorType.Rgba8888, SKAlphaType.Unpremul));
using (var canvas = new SKCanvas(bitmap))
{
    canvas.Clear(SKColors.Transparent);
    for (int i = 0; i < codes.Count; i++)
    {
        using var svg = new SKSvg();
        svg.Load(Path.Combine(svgDir, codes[i] + ".svg"));
        if (svg.Picture is not { } picture) throw new Exception("could not read " + codes[i]);
        SKRect cull = picture.CullRect;
        // Draw large, then scale down with high quality: thin stripes and small emblems stay even.
        const int Big = 8;
        using var big = new SKBitmap(new SKImageInfo(w * Big, h * Big, SKColorType.Rgba8888, SKAlphaType.Premul));
        using (var bc = new SKCanvas(big))
        {
            bc.Clear(SKColors.Transparent);
            bc.Scale(w * Big / cull.Width, h * Big / cull.Height);
            bc.Translate(-cull.Left, -cull.Top);
            bc.DrawPicture(picture);
        }
        int x = (i % Cols) * cw + Pad, y = (i / Cols) * ch + Pad;
        using SKBitmap small = big.Resize(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Premul), SKFilterQuality.High);
        canvas.DrawBitmap(small, x, y);
    }
}
using (SKData png = bitmap.Encode(SKEncodedImageFormat.Png, 100))
using (FileStream f = File.Create(args[1]))
{
    png.SaveTo(f);
}
var lines = new List<string> { $"cell={w}x{h} pad={Pad} cols={Cols}" };
for (int r = 0; r < rows; r++)
{
    lines.Add(string.Join(" ", codes.Skip(r * Cols).Take(Cols).Select(c => c.ToUpperInvariant())));
}
File.WriteAllText(args[2], string.Join("\n", lines) + "\n");
Console.WriteLine($"{codes.Count} flags, {Cols * cw}x{rows * ch}, {new FileInfo(args[1]).Length} bytes");
return 0;
