using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using SkiaSharp;

namespace DNO.Scan.Core;

internal static class PageOrientation
{
    private static readonly string Executable = Path.Combine(AppContext.BaseDirectory,
        OperatingSystem.IsWindows() ? "_win64/tesseract.exe" : "_linux/tesseract");

    public static async Task<int> DetectAsync(SKBitmap source, CancellationToken token)
    {
        if (!File.Exists(Executable))
            throw new InvalidOperationException("Не найдены компоненты Tesseract для автоповорота.");

        // Анализируем уменьшенную копию. Поворот применяется к полноразмерному оригиналу.
        float scale = Math.Min(1f, 2300f / Math.Max(source.Width, source.Height));
        int width = Math.Max(1, (int)Math.Round(source.Width * scale));
        int height = Math.Max(1, (int)Math.Round(source.Height * scale));
        using var sample = new SKBitmap(width, height, SKColorType.Gray8, SKAlphaType.Opaque);
        using (var canvas = new SKCanvas(sample))
        {
            canvas.Clear(SKColors.White);
            using var image = SKImage.FromBitmap(source);
            canvas.DrawImage(image, SKRect.Create(width, height), new SKSamplingOptions(SKFilterMode.Linear));
        }
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        try
        {
            if (!HasInk(sample)) return 0;
            // У поставляемого Linux Tesseract отключён legacy engine, необходимый для osd.
            var osd = OperatingSystem.IsWindows() && File.Exists(Path.Combine(AppContext.BaseDirectory, "tessdata/osd.traineddata"))
                ? await ReadAsync(sample, timeout.Token, "-l", "osd", "--psm", "0")
                : "";
            var angle = Regex.Match(osd, @"Rotate:\s*(\d+)");
            var confidence = Regex.Match(osd, @"Orientation confidence:\s*([\d.,]+)");
            if (int.TryParse(angle.Groups[1].Value, out var degrees) &&
                double.TryParse(confidence.Groups[1].Value.Replace(',', '.'), NumberStyles.Float,
                    CultureInfo.InvariantCulture, out var score) && score >= 8)
                return degrees;

            // На коротких документах OSD часто не даёт угла или занижает уверенность.
            // Сравниваем все направления, включая исходное и запрещённые в профиле.
            // Это исключает выбор неверного угла только потому, что правильный выключен.
            int bestAngle = 0;
            double best = 0, second = 0;
            foreach (var rotation in new[] { 0, 90, 180, 270 })
            {
                timeout.Token.ThrowIfCancellationRequested();
                bool side = rotation is 90 or 270;
                using var rotated = new SKBitmap(side ? height : width, side ? width : height,
                    SKColorType.Gray8, SKAlphaType.Opaque);
                using (var canvas = new SKCanvas(rotated))
                {
                    canvas.Translate(rotated.Width / 2f, rotated.Height / 2f);
                    canvas.RotateDegrees(rotation);
                    canvas.DrawBitmap(sample, -width / 2f, -height / 2f, new SKSamplingOptions(SKFilterMode.Nearest));
                }
                var words = await ReadAsync(rotated, timeout.Token, "-l", "rus+eng", "--psm", "11",
                    "-c", "tessedit_create_tsv=1");
                var rating = TextScore(words);
                if (rating > best)
                {
                    second = best;
                    best = rating;
                    bestAngle = rotation;
                }
                else second = Math.Max(second, rating);
            }
            return best >= 6 && best >= second * 1.5 ? bestAngle : 0;
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new TimeoutException("Превышено время определения ориентации.");
        }
    }

    private static bool HasInk(SKBitmap sample)
    {
        int dark = 0;
        foreach (byte value in sample.GetPixelSpan())
            if (value < 150 && ++dark >= 100) return true;
        return false;
    }

    private static double TextScore(string tsv)
    {
        double total = 0;
        foreach (var row in tsv.Split('\n'))
        {
            var cells = row.Split('\t');
            if (cells.Length != 12 || cells[0] != "5" ||
                !double.TryParse(cells[10], NumberStyles.Float, CultureInfo.InvariantCulture, out var confidence) ||
                confidence < 70) continue;
            int letters = cells[11].Count(char.IsLetter);
            if (letters >= 3) total += letters * confidence / 100;
        }
        return total;
    }

    internal static async Task<string> ReadAsync(SKBitmap bitmap, CancellationToken token, params string[] args)
    {
        var start = new ProcessStartInfo(Executable)
        {
            WorkingDirectory = AppContext.BaseDirectory,
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8
        };
        start.Environment["OMP_THREAD_LIMIT"] = "1";
        foreach (var arg in new[] { "stdin", "stdout", "--tessdata-dir", "tessdata" }.Concat(args))
            start.ArgumentList.Add(arg);
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Не удалось запустить Tesseract.");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        try
        {
            using (var input = data.AsStream())
                await input.CopyToAsync(process.StandardInput.BaseStream, token);
            process.StandardInput.Close();
            await process.WaitForExitAsync(token);
        }
        finally
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync();
            await Task.WhenAll(stdout, stderr);
        }
        if (process.ExitCode != 0 && !args.Contains("osd"))
            throw new InvalidOperationException("Ошибка распознавания Tesseract.");
        return await stdout;
    }
}

