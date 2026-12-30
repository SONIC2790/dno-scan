using DNO.Scan.Core;
using System.IO.Compression;
using System.Net;
using System.Text;
using SkiaSharp;
using ZXing;

static class WorkspaceTests
{
    static void Check(bool success, string what)
    {
        if (!success) throw new Exception(what);
        Console.WriteLine(what + " PASS");
    }

    public static async Task Run(ScanService service, byte[] textPage, CancellationToken token)
    {
        var folder = Directory.CreateTempSubdirectory("dno-scan-test-");
        try
        {
            using var png = SKBitmap.Decode(textPage);
            using var encoded = png.Encode(SKEncodedImageFormat.Png,100);
            var data = encoded.ToArray();
            using var page = await service.FromPngAsync(data,300);
            using var blankBitmap = new SKBitmap(800,1000);
            blankBitmap.Erase(SKColors.White);
            using var white = blankBitmap.Encode(SKEncodedImageFormat.Png,100);
            using var blank = await service.FromPngAsync(white.ToArray(),300);
            Check(PaperFormat.All.Single(f => f.Name == "B5") is { Width: 176, Height: 250 }
                && PaperFormat.All.Single(f => f.Name == "B5 JIS") is { Width: 182, Height: 257 }, "B5 sizes");
            foreach (var original in new[] { page, blank })
            {
                using var before = SKBitmap.Decode(service.EncodePng(original));
                using var copy = original.Copy();
                service.Crop(copy, .25, .1, .75, .9);
                using var after = SKBitmap.Decode(service.EncodePng(copy));
                using var unchanged = SKBitmap.Decode(service.EncodePng(original));
                Check(after.Width == before.Width / 2 && after.Height == before.Height * 4 / 5
                    && unchanged.Width == before.Width && unchanged.Height == before.Height, "Proportional crop on copy");
            }
            Check(service.IsBlank(blank) && !service.IsBlank(page),"Blank detection");
            var p = new ScanProfile { PdfOcr = false, MultiPage = true, Split = Separation.Count, BatchSize = 2 };
            async Task<List<string>> Export(OutputFormat format, params ScannedPage[] pages) =>
                await service.ExportBatchAsync(pages,folder.FullName,"test",format,p,null,token);
            foreach (var format in new[]{OutputFormat.Pdf, OutputFormat.Tiff, OutputFormat.TiffLossless, OutputFormat.Png, OutputFormat.Jpg})
            {
                var files = await Export(format,page,page,page);
                int count = 0;
                foreach (var file in files)
                    await foreach (var imported in service.ImportAsync(file,150,token))
                    {
                        using (imported) Check(!service.IsBlank(imported),format+" import");
                        count++;
                    }
                Check(count==3 && files.Count==(format is OutputFormat.Png or OutputFormat.Jpg ? 3 : 2),format+" split");
            }
            p.Split = Separation.Blank;
            Check((await Export(OutputFormat.Pdf,page,blank,page)).Count==2,"Blank separator");
            p.Split = Separation.None;
            var text = await service.RecognizeAsync(page,token);
            Check(text.Length > 10,"OCR");
            Check(File.ReadAllText((await Export(OutputFormat.Txt,page)).Single()).Contains(text),"TXT");
            using (var docx = ZipFile.OpenRead((await Export(OutputFormat.Docx,page)).Single()))
                Check(docx.GetEntry("word/document.xml")?.Length > 50,"DOCX");
            Check(ScanService.DocumentName("№ 654 от 07.11.2026", Naming.NumberDate,"X")=="654_07.11.2026","Number/date");
            foreach (var type in new[]{ BarcodeFormat.QR_CODE,BarcodeFormat.CODE_128 })
            {
                var matrix = new MultiFormatWriter().encode("DNO12345",type,480,480);
                using var image = new SKBitmap(480,480);
                for (int x=0;x<480;x++) for (int y=0;y<480;y++)
                    image.SetPixel(x,y,matrix[x,y]?SKColors.Black:SKColors.White);
                using var bytes=image.Encode(SKEncodedImageFormat.Png,100);
                using var code=await service.FromPngAsync(bytes.ToArray(),300);
                Check(service.Barcode(code)=="DNO12345",type.ToString());
                p.Split=Separation.Code; p.Naming=Naming.Code;
                var files=await Export(OutputFormat.Pdf,code,page,code);
                Check(files.Count==2 && files.All(f=>Path.GetFileName(f).StartsWith("DNO12345")),"Code split/name");
            }
            var processed=await service.ProcessAsync(page.Copy(),new ScanProfile{ Book=true,Clean=true,Trim=true,Holes=true,AutoColor=true });
            Check(processed.Count==2 && !service.IsBlank(processed[0]),"Filters/book");
            foreach (var part in processed) part.Dispose();
            using (var journal = new ScanJournal(folder.FullName))
            {
                journal.Capture(page,data); journal.Capture(blank,white.ToArray()); journal.Commit([blank,page]);
            }
            using (var journal = new ScanJournal(folder.FullName))
            {
                var restored=await journal.RestoreAsync(service);
                Check(restored.Count==2 && service.IsBlank(restored[0]) && !service.IsBlank(restored[1]),"Recovery");
                foreach (var item in restored) item.Dispose();
                journal.Clear();
            }
            using var stop=CancellationTokenSource.CreateLinkedTokenSource(token);
            using var server=new ScanServer(IPAddress.Loopback,0);
            int jobs=0;
            async IAsyncEnumerable<byte[]> Mock()
            {
                jobs++;
                await Task.Yield();
                yield return data;
            }
            var run=server.ServeAsync(_=>Mock(),300,stop.Token);
            try
            {
                try
                {
                    var wrong = server.Pairing[..^1]+(server.Pairing.EndsWith("0")?"1":"0");
                    await foreach (var bad in ScanServer.Receive(service,"127.0.0.1",server.Port,wrong,token))
                        bad.Dispose();
                }
                catch (IOException) {}
                Check(jobs==0,"Reject wrong pairing");
                await foreach (var copy in ScanServer.Receive(service,"127.0.0.1",server.Port,server.Pairing,token))
                    using(copy) Check(!service.IsBlank(copy),"TLS scan");
                Check(jobs==1,"Server jobs");
            }
            finally
            {
                stop.Cancel();
                try { await run; } catch (OperationCanceledException) {}
            }
        }
        finally { folder.Delete(true); }
    }
}
