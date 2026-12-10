using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace Checklist;

internal sealed record Attachment(string Id, string Name);
internal sealed record AttachmentTransfer(string Id, string Name, string NewId);

internal sealed class AttachmentStore(string root)
{
    private const int MaxBackupDataBytes = 64 * 1024 * 1024;
    private static readonly Regex AssetId = new("\\A[0-9a-f]{32}\\z");
    private static readonly Regex Extension = new("\\A\\.[A-Za-z0-9]{1,12}\\z");

    public string FilePath(Attachment file)
    {
        if (!AssetId.IsMatch(file.Id) || string.IsNullOrEmpty(file.Name)) throw new InvalidDataException();
        var extension = Path.GetExtension(file.Name);
        return Path.Combine(root, file.Id, "file" + (Extension.IsMatch(extension) ? extension : ""));
    }

    public List<Attachment> Add(IEnumerable<string> paths)
    {
        var added = new List<Attachment>();
        try
        {
            foreach (var path in paths)
            {
                var file = new Attachment(Guid.NewGuid().ToString("N"), Path.GetFileName(path));
                using var source = File.OpenRead(path);
                Copy(file, source);
                added.Add(file);
            }
            return added;
        }
        catch
        {
            foreach (var file in added) RemoveFolder(file.Id);
            throw;
        }
    }

    private void Copy(Attachment file, Stream source)
    {
        var path = FilePath(file);
        var directory = Path.GetDirectoryName(path)!;
        if (Directory.Exists(directory)) throw new IOException("Attachment already exists.");
        Directory.CreateDirectory(directory);
        try
        {
            using var destination = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
            source.CopyTo(destination);
        }
        catch
        {
            RemoveFolder(file.Id);
            throw;
        }
    }

    private void RemoveFolder(string id)
    {
        var folder = Path.Combine(root, id);
        try
        {
            if (!Directory.Exists(folder) || (File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0) return;
            foreach (var path in Directory.EnumerateFiles(folder)) File.Delete(path);
            Directory.Delete(folder);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }

    public void Prune(IReadOnlyCollection<Attachment> files)
    {
        if (!Directory.Exists(root)) return;
        var keep = files.Select(file => file.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var folder in Directory.EnumerateDirectories(root))
        {
            var id = Path.GetFileName(folder);
            if (AssetId.IsMatch(id) && !keep.Contains(id)) RemoveFolder(id);
        }
    }

    public void Export(string path, string data, IEnumerable<Attachment> files)
    {
        if (Encoding.UTF8.GetByteCount(data) > MaxBackupDataBytes) throw new InvalidDataException();
        var temporary = Path.Combine(Path.GetDirectoryName(path)!, $".checklist-{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write))
            using (var archive = new ZipArchive(stream, ZipArchiveMode.Create))
            {
                using (var writer = new StreamWriter(archive.CreateEntry("data.json", CompressionLevel.Fastest).Open(), new UTF8Encoding(false)))
                    writer.Write(data);
                foreach (var file in files)
                {
                    using var input = File.OpenRead(FilePath(file));
                    using var entry = archive.CreateEntry("files/" + file.Id, CompressionLevel.Fastest).Open();
                    input.CopyTo(entry);
                }
            }
            File.Move(temporary, path, overwrite: true);
        }
        finally { File.Delete(temporary); }
    }

    public static string ReadBackup(string path, bool zipped)
    {
        if (!zipped)
        {
            if (new FileInfo(path).Length > MaxBackupDataBytes) throw new InvalidDataException();
            return File.ReadAllText(path);
        }
        using var archive = ZipFile.OpenRead(path);
        var entry = archive.Entries.SingleOrDefault(item => item.FullName == "data.json");
        if (entry is null || entry.Length > MaxBackupDataBytes) throw new InvalidDataException();
        using var reader = new StreamReader(entry.Open());
        return reader.ReadToEnd();
    }

    public void Restore(string? path, IReadOnlyCollection<AttachmentTransfer> files)
    {
        if (files.Count == 0) return;
        if (path is null) throw new InvalidDataException();
        using var archive = ZipFile.OpenRead(path);
        var entries = archive.Entries.ToLookup(entry => entry.FullName);
        var copied = new List<string>();
        try
        {
            foreach (var file in files)
            {
                if (!AssetId.IsMatch(file.Id)) throw new InvalidDataException();
                var entry = entries["files/" + file.Id].SingleOrDefault() ?? throw new InvalidDataException();
                using var source = entry.Open();
                Copy(new Attachment(file.NewId, file.Name), source);
                copied.Add(file.NewId);
            }
        }
        catch
        {
            foreach (var id in copied) RemoveFolder(id);
            throw;
        }
    }
}
