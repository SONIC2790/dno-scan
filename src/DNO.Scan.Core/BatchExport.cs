using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace DNO.Scan.Core;

public sealed partial class ScanService
{
    public static string DocumentName(string text, Naming mode, string fallback)
    {
        if (mode == Naming.Text)
            return SafeName(text.Split('\n', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault(), fallback);
        var number = Regex.Match(text, @"(?:№|N[oо]?\.?|номер)\s*([\p{L}\d][\p{L}\d./-]{0,39})", RegexOptions.IgnoreCase);
        var date = Regex.Match(text, @"\b(?:0?[1-9]|[12]\d|3[01])[./-](?:0?[1-9]|1[0-2])[./-](?:19|20)\d{2}\b");
        return SafeName(string.Join("_", new[] { number.Groups[1].Value, date.Value }.Where(x => x.Length != 0)), fallback);
    }

    private static string SafeName(string? value, string fallback)
    {
        var name = Regex.Replace(value ?? "", @"[<>:""/\\|?*\p{C}]", "_").Trim(' ', '.');
        if (name.Length > 90) name = name[..90].TrimEnd(' ', '.');
        if (Regex.IsMatch(name, @"^(con|prn|aux|nul|com\d|lpt\d)(\.|$)", RegexOptions.IgnoreCase)) name = "_" + name;
        return name.Length == 0 ? fallback : name;
    }

    public async Task<List<string>> ExportBatchAsync(IReadOnlyList<ScannedPage> pages, string folder,
        string name, OutputFormat format, ScanProfile profile, IProgress<string>? progress, CancellationToken token)
    {
        var files = new List<string>();
        var group = new List<ScannedPage>();
        name = SafeName(name, "Скан");
        Directory.CreateDirectory(folder);
        async Task Flush()
        {
            if (group.Count == 0) return;
            token.ThrowIfCancellationRequested();
            var first = group[0];
            var title = profile.Naming switch
            {
                Naming.Code => SafeName(Barcode(first), name),
                Naming.NumberDate or Naming.Text => DocumentName(await RecognizeAsync(first, token), profile.Naming, name),
                _ => name
            };
            if (format is OutputFormat.Txt or OutputFormat.Docx)
            {
                var text = new List<string>();
                foreach (var page in group)
                {
                    progress?.Report($"Распознавание · {text.Count+1} / {group.Count}");
                    text.Add(await RecognizeAsync(page, token));
                }
                var path = UniquePath(folder, title, format == OutputFormat.Txt ? ".txt" : ".docx");
                await SaveAtomically(path, async tmp =>
                {
                    if (format == OutputFormat.Txt) await File.WriteAllTextAsync(tmp, string.Join("\n\f\n", text), token);
                    else WriteDocx(tmp, text);
                });
                files.Add(path);
            }
            else files.AddRange(await SaveAsync(group, folder, title, format, profile.MultiPage, profile.PdfOcr));
            group.Clear();
        }
        for (int i = 0; i < pages.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            progress?.Report($"Подготовка страниц · {i+1} / {pages.Count}");
            var page = pages[i];
            if (profile.Split == Separation.Blank && IsBlank(page)) { await Flush(); continue; }
            if (page.BreakBefore || profile.Split == Separation.Count && group.Count >= Math.Max(1,profile.BatchSize)
                || profile.Split == Separation.Code && Barcode(page).Length > 0
                || !profile.MultiPage && format is OutputFormat.Txt or OutputFormat.Docx)
                await Flush();
            group.Add(page);
        }
        progress?.Report("Запись документов…");
        await Flush();
        if (files.Count == 0) throw new InvalidOperationException("Все страницы пустые. Измените режим разделения.");
        return files;
    }

    private static void WriteDocx(string file, List<string> pages)
    {
        using var zip = ZipFile.Open(file, ZipArchiveMode.Create);
        void Write(string path, string xml)
        {
            using var writer = new StreamWriter(zip.CreateEntry(path).Open(), new UTF8Encoding(false));
            writer.Write(xml);
        }
        Write("[Content_Types].xml", """
            <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
              <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>
              <Override PartName="/word/document.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"/>
            </Types>
            """);
        Write("_rels/.rels", """
            <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
              <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="word/document.xml"/>
            </Relationships>
            """);
        XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        var body = new XElement(w+"body");
        for (int i=0; i<pages.Count; i++)
        {
            if (i > 0) body.Add(new XElement(w+"p", new XElement(w+"r", new XElement(w+"br", new XAttribute(w+"type","page")))));
            foreach (var line in pages[i].Split('\n'))
                body.Add(new XElement(w+"p", new XElement(w+"r", new XElement(w+"t",
                    new string(line.Where(System.Xml.XmlConvert.IsXmlChar).ToArray())))));
        }
        Write("word/document.xml", new XElement(w+"document", new XAttribute(XNamespace.Xmlns+"w",w), body).ToString());
    }
}
