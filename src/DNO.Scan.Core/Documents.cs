using BitMiracle.LibTiff.Classic;
using NAPS2.Images;
using NAPS2.Images.Skia;
using NAPS2.ImportExport;
using SkiaSharp;
using ZXing;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace DNO.Scan.Core;

public enum Separation { None, Blank, Count, Code }
public enum Naming { Manual, Code, Text, NumberDate }

public sealed partial class ScanService
{
    public async Task<ScannedPage> FromPngAsync(byte[] bytes, int dpi)
    {
        using var stream = new MemoryStream(bytes);
        await foreach (var image in new ImageImporter(_context).Import(stream))
        {
            var page = new ScannedPage(image) { Dpi = dpi };
            if (dpi > 0)
            {
                using var rendered = _context.ImageContext.Render(image);
                var size = new PageSize((decimal)rendered.Width / dpi, (decimal)rendered.Height / dpi, PageSizeUnit.Inch);
                page.Image = image.WithMetadata(image.Metadata with { PageSize = size }, true);
            }
            return page;
        }
        throw new InvalidDataException("Пустое изображение.");
    }

    public async IAsyncEnumerable<ScannedPage> ImportAsync(string path, int dpi,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext is ".pdf" or ".tiff" or ".tif")
        {
            foreach (var frame in Frames(path, ext == ".pdf", dpi))
            {
                using (frame)
                {
                    ct.ThrowIfCancellationRequested();
                    using var png = frame.Encode(SKEncodedImageFormat.Png, 100);
                    yield return await FromPngAsync(png.ToArray(), dpi);
                }
            }
        }
        else
        {
            await foreach (var image in new ImageImporter(_context).Import(path))
            {
                if (ct.IsCancellationRequested) { image.Dispose(); ct.ThrowIfCancellationRequested(); }
                yield return new ScannedPage(image);
            }
        }
    }

    private static IEnumerable<SKBitmap> Frames(string path, bool pdf, int dpi)
    {
        if (pdf)
        {
            using var stream = File.OpenRead(path);
            foreach (var frame in PDFtoImage.Conversion.ToImages(stream, options: new PDFtoImage.RenderOptions(dpi)))
                yield return frame;
            yield break;
        }
        using var tif = Tiff.Open(path, "r") ?? throw new InvalidDataException("Не удалось открыть TIFF");
        do
        {
            int w = tif.GetField(TiffTag.IMAGEWIDTH)[0].ToInt(), h = tif.GetField(TiffTag.IMAGELENGTH)[0].ToInt();
            if (w <= 0 || h <= 0 || (long)w * h > 120_000_000) throw new InvalidDataException("Недопустимый размер TIFF.");
            var raster = new int[w * h];
            if (!tif.ReadRGBAImageOriented(w, h, raster, Orientation.TOPLEFT))
                throw new InvalidDataException("Не удалось прочитать страницу TIFF");
            var bitmap = new SKBitmap(w, h, SKColorType.Rgba8888, SKAlphaType.Premul);
            Marshal.Copy(raster, 0, bitmap.GetPixels(), raster.Length);
            yield return bitmap;
        } while (tif.ReadDirectory());
    }

    public async Task<string> RecognizeAsync(ScannedPage page, CancellationToken ct)
    {
        if (page.Text != null) return page.Text;
        using var rendered = (SkiaImage)_context.ImageContext.Render(page.Image);
        return page.Text = (await PageOrientation.ReadAsync(rendered.Bitmap, ct, "-l", "rus+eng", "--psm", "3")).Trim();
    }

    public string Barcode(ScannedPage page)
    {
        if (page.Code != null) return page.Code;
        using var rendered = (SkiaImage)_context.ImageContext.Render(page.Image);
        using var gray = rendered.Bitmap.Copy(SKColorType.Gray8);
        var reader = new BarcodeReaderGeneric { AutoRotate = true };
        reader.Options.TryHarder = true;
        return page.Code = reader.Decode(gray.Bytes, gray.Width, gray.Height, RGBLuminanceSource.BitmapFormat.Gray8)?.Text ?? "";
    }

    public static bool Blank(SKBitmap bitmap)
    {
        using var gray = bitmap.Copy(SKColorType.Gray8);
        var bytes = gray.GetPixelSpan();
        int dark = 0, max = Math.Max(12, gray.Width * gray.Height / 30000);
        for (int y = 0; y < gray.Height; y++)
        for (int x = 0; x < gray.Width; x++)
            if (bytes[y * gray.RowBytes + x] < 205 && ++dark > max) return false;
        return true;
    }

    public bool IsBlank(ScannedPage page)
    {
        using var rendered = (SkiaImage)_context.ImageContext.Render(page.Image);
        return Blank(rendered.Bitmap);
    }

    public async Task<List<ScannedPage>> ProcessAsync(ScannedPage page, ScanProfile p)
    {
        if (p.Clean || p.Trim || p.Holes || p.AutoColor || p.AutoSize)
        {
            using var rendered = (SkiaImage)_context.ImageContext.Render(page.Image);
            using var result = PaperFilter.Apply(rendered.Bitmap, p);
            using var data = result.Encode(SKEncodedImageFormat.Png, 100);
            using var replacement = await FromPngAsync(data.ToArray(), page.Dpi);
            page.Replace(replacement.Image.Clone());
        }
        if (p.Book)
        {
            var right = page.Copy();
            Crop(page, 0, 0, .5, 1);
            Crop(right, .5, 0, 1, 1);
            right.BreakBefore = false;
            return [page, right];
        }
        return [page];
    }
}

internal static class PaperFilter
{
    public static SKBitmap Apply(SKBitmap source, ScanProfile p)
    {
        using var pixels = source.Copy(SKColorType.Bgra8888);
        int w = pixels.Width, h = pixels.Height;
        var colors = MemoryMarshal.Cast<byte, SKColor>(pixels.GetPixelSpan());
        int chromatic = 0;
        var rows = new int[h];
        var cols = new int[w];
        for (int i = 0; i < colors.Length; i++)
        {
            var c = colors[i];
            int hi = Math.Max(c.Red, Math.Max(c.Green, c.Blue));
            int lo = Math.Min(c.Red, Math.Min(c.Green, c.Blue));
            if (hi - lo > 36) chromatic++;
            if (hi < 90) { rows[i / w]++; cols[i % w]++; }
        }
        int left = 0, top = 0, right = w, bottom = h;
        if (p.Trim || p.AutoSize)
        {
            while (top < h / 5 && rows[top] > w * .72) top++;
            while (bottom > h * .8 && rows[bottom - 1] > w * .72) bottom--;
            while (left < w / 5 && cols[left] > h * .72) left++;
            while (right > w * .8 && cols[right - 1] > h * .72) right--;
        }
        if (p.Holes) RemoveHoles(colors, w, h, p.Dpi);
        bool mono = p.AutoColor && chromatic < colors.Length * .0005;
        int x0 = w, y0 = h, x1 = 0, y1 = 0;
        for (int y = top; y < bottom; y++)
        for (int x = left; x < right; x++)
        {
            int i = y * w + x;
            var c = colors[i];
            int v = (c.Red * 77 + c.Green * 150 + c.Blue * 29) >> 8;
            if (p.Clean)
            {
                if (v > 222 || (v < 160 && x > 0 && x < w - 1 && y > 0 && y < h - 1 &&
                    colors[i-1].Green > 220 && colors[i+1].Green > 220 &&
                    colors[i-w].Green > 220 && colors[i+w].Green > 220))
                    c = SKColors.White;
                else c = new SKColor(Stretch(c.Red), Stretch(c.Green), Stretch(c.Blue));
            }
            if (mono)
            {
                byte tone = c.Green < 165 ? (byte)0 : (byte)255;
                c = new SKColor(tone, tone, tone);
            }
            colors[i] = c;
            if (Math.Min(c.Red, Math.Min(c.Green, c.Blue)) >= 195) continue;
            x0 = Math.Min(x0, x); x1 = Math.Max(x1, x);
            y0 = Math.Min(y0, y); y1 = Math.Max(y1, y);
        }
        if (p.Trim && x1 > x0 && y1 > y0)
        {
            int margin = Math.Max(4, p.Dpi / 5);
            left = Math.Max(left, x0 - margin); top = Math.Max(top, y0 - margin);
            right = Math.Min(right, x1 + margin + 1); bottom = Math.Min(bottom, y1 + margin + 1);
        }
        var result = new SKBitmap();
        if (!pixels.ExtractSubset(result, new SKRectI(left, top, right, bottom)))
            throw new InvalidDataException("Неверные границы листа.");
        return result;
    }

    private static byte Stretch(byte v) => (byte)Math.Clamp((v - 28) * 255 / 195, 0, 255);

    // Удаляем только изолированные округлые тёмные области в полосах вдоль краёв.
    private static void RemoveHoles(Span<SKColor> colors, int w, int h, int dpi)
    {
        int band = Math.Min(w / 6, dpi * 3 / 4);
        var seen = new bool[w * h];
        var points = new List<int>();
        int[] steps = [-1, 1, -w, w];
        for (int y = 1; y < h - 1; y++)
        for (int k = 1; k < band * 2; k++)
        {
            int start = y*w + (k < band ? k : w - 1 - (k - band));
            if (seen[start] || colors[start].Green > 100) continue;
            points.Clear(); points.Add(start); seen[start] = true;
            int l = w, r = 0, t = h, b = 0;
            for (int j = 0; j < points.Count; j++)
            {
                int i = points[j], x = i % w, row = i / w;
                l = Math.Min(l,x); r = Math.Max(r,x); t = Math.Min(t,row); b = Math.Max(b,row);
                if (x == 0 || x == w-1 || row == 0 || row == h-1 || x >= band && x < w-band) continue;
                foreach (int d in steps)
                    if (!seen[i+d] && colors[i+d].Green < 140) { seen[i+d] = true; points.Add(i+d); }
            }
            int width = r-l+1, height = b-t+1;
            double fill = points.Count / (double)(width*height);
            if (width < dpi*.14 || width > dpi*.34 || Math.Abs(width-height) > width*.18 ||
                fill < .62 || fill > .9 || l < 2 || t < 2 || b >= h-2 || r >= w-2) continue;
            foreach (int i in points) colors[i] = SKColors.White;
        }
    }
}
