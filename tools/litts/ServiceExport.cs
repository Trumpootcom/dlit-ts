using System.Globalization;
using System.IO.Compression;

namespace LitTS;

internal sealed class ServiceExport
{
    private readonly List<(int Position, string File)> midi = [];
    private readonly Dictionary<string, string> images = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> missing = [];
    private readonly string midiFolder;
    private readonly string imageFolder;
    public string ArchivePath { get; }

    public static bool IsMidi(string file) => Path.GetExtension(file).ToLowerInvariant() is ".mid" or ".midi";
    public static bool IsImage(string file) => Path.GetExtension(file).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg";

    public static IEnumerable<string> Resources(string[] files, string number) =>
        files.Where(file => Path.GetFileNameWithoutExtension(file).StartsWith(number, StringComparison.OrdinalIgnoreCase)
            && (IsMidi(file) || IsImage(file)));

    public ServiceExport(string root, Service service, Dictionary<string, string> bookPaths)
    {
        var date = service.ServiceDate.ToString("yyyy_MM_dd", CultureInfo.InvariantCulture);
        midiFolder = Path.Combine(root, date);
        var export = Path.Combine(root, "APP", "EXPORT");
        imageFolder = Path.Combine(export, date + "_img");
        ArchivePath = Path.Combine(export, date + "_liturgy.zip");
        var folders = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var (index, item) in service.Items.Index())
        {
            if (item.Type == "placeholder") continue;
            if (string.IsNullOrWhiteSpace(item.Number) || item.HymnalFolder == null ||
                !bookPaths.TryGetValue(item.HymnalFolder, out var path))
            {
                missing.Add(item.ToString());
                continue;
            }
            if (!folders.TryGetValue(path, out var files))
                folders[path] = files = Directory.GetFiles(path).Order(StringComparer.OrdinalIgnoreCase).ToArray();
            var matches = Resources(files, item.Number).ToList();
            if (matches.Count == 0) missing.Add(item.Number);
            foreach (var file in matches)
            {
                if (IsMidi(file)) midi.Add((index + 1, file));
                else if (!images.TryAdd(Path.GetFileName(file), file) && images[Path.GetFileName(file)] != file)
                    throw new IOException($"Two different images share the name {Path.GetFileName(file)}. Resolve the conflict before exporting.");
            }
        }
        if (midi.Count + images.Count == 0)
            throw new InvalidOperationException("No MIDI files or images found for this service.");
    }

    public string Summary => $"{midi.Count} MIDI files → {midiFolder}\n{images.Count} images → {imageFolder}" +
        (missing.Count == 0 ? "" : $"\nNo files found for {string.Join(", ", missing)}.");

    public void WriteArchive()
    {
        Write();
        var temp = ArchivePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var archive = ZipFile.Open(temp, ZipArchiveMode.Create))
            {
                foreach (var folder in new[] { midiFolder, imageFolder })
                {
                    var prefix = Path.GetFileName(folder) + "/";
                    archive.CreateEntry(prefix);
                    foreach (var file in Directory.GetFiles(folder).Order(StringComparer.OrdinalIgnoreCase))
                        archive.CreateEntryFromFile(file, prefix + Path.GetFileName(file));
                }
            }
            File.Move(temp, ArchivePath, true);
        }
        finally { File.Delete(temp); }
    }

    public void Write()
    {
        var destinations = new[] { midiFolder, imageFolder };
        var suffix = "." + Guid.NewGuid().ToString("N");
        var backups = new List<string>();
        var installed = new List<string>();
        try
        {
            // Finish copying both sets before touching a previous export.
            foreach (var folder in destinations) Directory.CreateDirectory(folder + suffix);
            foreach (var (position, file) in midi)
            {
                var name = position.ToString("D2", CultureInfo.InvariantCulture) + " " + Path.GetFileName(file);
                File.Copy(file, Path.Combine(midiFolder + suffix, name));
            }
            foreach (var (name, file) in images)
                File.Copy(file, Path.Combine(imageFolder + suffix, name));

            foreach (var folder in destinations)
            {
                if (Directory.Exists(folder))
                {
                    var allowed = folder == midiFolder ? (Func<string, bool>)IsMidi : IsImage;
                    if (Directory.EnumerateFileSystemEntries(folder).Any(f => Directory.Exists(f) || !allowed(f)))
                        throw new IOException($"Move unrelated files or subfolders out of {folder} before replacing this export.");
                    Directory.Move(folder, folder + suffix + ".old");
                    backups.Add(folder);
                }
                Directory.Move(folder + suffix, folder);
                installed.Add(folder);
            }
        }
        catch
        {
            foreach (var folder in installed) Directory.Move(folder, folder + suffix);
            foreach (var folder in backups) Directory.Move(folder + suffix + ".old", folder);
            throw;
        }
        finally
        {
            foreach (var folder in destinations)
                if (Directory.Exists(folder + suffix)) Directory.Delete(folder + suffix, true);
        }
        foreach (var folder in backups) Directory.Delete(folder + suffix + ".old", true);
    }
}
