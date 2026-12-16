using System.IO.Compression;
using System.Text;

namespace Checklist;

internal static class ProjectWorkbookArchive
{
    private const int MaxXmlBytes = 32 * 1024 * 1024;
    private static readonly string[] ExportParts =
    [
        "[Content_Types].xml", "_rels/.rels", "xl/workbook.xml",
        "xl/_rels/workbook.xml.rels", "xl/styles.xml", "xl/worksheets/sheet1.xml"
    ];

    public static Dictionary<string, string> Read(string path)
    {
        var parts = new Dictionary<string, string>(StringComparer.Ordinal);
        using var archive = ZipFile.OpenRead(path);
        var remaining = MaxXmlBytes;
        foreach (var entry in archive.Entries)
        {
            var name = entry.FullName;
            if (name is not ("xl/workbook.xml" or "xl/_rels/workbook.xml.rels" or "xl/styles.xml" or "xl/sharedStrings.xml")
                && !(name.StartsWith("xl/worksheets/", StringComparison.Ordinal) && name.EndsWith(".xml", StringComparison.Ordinal))) continue;
            if (entry.Length > remaining || parts.ContainsKey(name)) throw new InvalidDataException();
            using var reader = new BinaryReader(entry.Open());
            var bytes = reader.ReadBytes((int)entry.Length + 1);
            if (bytes.Length != entry.Length) throw new InvalidDataException();
            using var text = new StreamReader(new MemoryStream(bytes));
            parts.Add(name, text.ReadToEnd());
            remaining -= bytes.Length;
        }
        return parts;
    }

    public static void Save(string path, Dictionary<string, string> parts)
    {
        if (parts.Count != ExportParts.Length || ExportParts.Any(name => !parts.TryGetValue(name, out var value) || string.IsNullOrEmpty(value))
            || parts.Values.Sum(value => (long)Encoding.UTF8.GetByteCount(value)) > MaxXmlBytes)
            throw new InvalidDataException();

        var temporary = Path.Combine(Path.GetDirectoryName(path)!, $".checklist-{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew))
            using (var archive = new ZipArchive(stream, ZipArchiveMode.Create))
            {
                foreach (var name in ExportParts)
                {
                    using var writer = new StreamWriter(archive.CreateEntry(name, CompressionLevel.Fastest).Open());
                    writer.Write(parts[name]);
                }
            }
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }
}
