using System.Text.Json;
using System.Text.Json.Serialization;

namespace LitTS;

internal record Entry(string Type, string? HymnalFolder = null, string? Number = null,
    string? Title = null, bool HasMidi = false, bool HasImage = false, string? Label = null)
{
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; init; }
    public string Key => $"{HymnalFolder}/{Number}".ToLowerInvariant();
    public override string ToString() => Number == null ? Label ?? Type :
        $"{Number}   {Title}   ·   {HymnalFolder}";
}

internal record Service(DateOnly ServiceDate, string ServiceName, Entry[] Items,
    string Id, string Name, string CreatedAt, string ModifiedAt)
{
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; init; }
    public override string ToString() => $"{ServiceDate:yyyy-MM-dd}   {ServiceName}";
}

internal record Song(Entry Item, string Search);
internal record Book(string Folder, Entry[] Songs);

internal sealed class PlannerStore
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        IgnoreReadOnlyProperties = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly string data;
    private readonly string root;
    private readonly Dictionary<string, string> bookPaths = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Service> services = new();
    public IEnumerable<Service> Services => services.Values.OrderByDescending(s => s.ServiceDate);
    public Dictionary<string, Service> Templates { get; } = new();
    public List<Song> Songs { get; } = [];
    public Dictionary<string, SortedDictionary<string, int>> Usage { get; } = new();

    private static T Read<T>(string path) where T : class =>
        JsonSerializer.Deserialize<T>(File.ReadAllBytes(path), Json) ?? throw new InvalidDataException(path);

    public PlannerStore(string root)
    {
        this.root = root;
        data = Path.Combine(root, "APP", "DATA");
        foreach (var path in Directory.GetFiles(Path.Combine(data, "SERVICES"), "*.json"))
            services.Add(Path.GetFileNameWithoutExtension(path), Read<Service>(path));
        foreach (var path in Directory.GetFiles(Path.Combine(data, "TEMPLATES"), "*.json"))
            Templates.Add(Path.GetFileNameWithoutExtension(path), Read<Service>(path));
        RebuildUsage();

        foreach (var path in Directory.GetDirectories(Path.Combine(root, "library")).Order())
        {
            var book = Read<Book>(Path.Combine(path, "index.json"));
            bookPaths.Add(book.Folder, path);
            var files = Directory.GetFiles(path);
            foreach (var row in book.Songs)
            {
                var matches = ServiceExport.Resources(files, row.Number!);
                var item = new Entry(row.Type ?? "hymn", book.Folder, row.Number, row.Title,
                    matches.Any(ServiceExport.IsMidi), matches.Any(ServiceExport.IsImage));
                var firstLine = row.Extra?.GetValueOrDefault("firstLine").ToString();
                Songs.Add(new Song(item, $"{item.Number} {item.Title} {firstLine}"));
            }
        }
    }

    public ServiceExport PlanExport(Service service) => new(root, service, bookPaths);

    public string[] ReadRecipients()
    {
        var settings = Read<EmailSettings>(Path.Combine(data, "email.json"));
        if (settings.To is not { Length: > 0 })
            throw new InvalidDataException("Add at least one address to the 'to' list in APP/DATA/email.json.");
        return settings.To.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private sealed record EmailSettings(string[] To);

    private void RebuildUsage()
    {
        Usage.Clear();
        foreach (var service in Services)
        {
            var date = service.ServiceDate.ToString("yyyy-MM-dd");
            foreach (var item in service.Items.Where(i => i.Type == "hymn"))
            {
                if (!Usage.TryGetValue(item.Key, out var counts))
                    Usage[item.Key] = counts = new();
                counts[date] = counts.GetValueOrDefault(date) + 1;
            }
        }
    }

    private static void Write(string path, object value, bool replace)
    {
        var temp = path + "." + Guid.NewGuid() + ".tmp";
        try
        {
            File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(value, Json));
            File.Move(temp, path, replace);
        }
        finally { File.Delete(temp); }
    }

    public Service Save(Service draft)
    {
        var date = draft.ServiceDate.ToString("yyyy-MM-dd");
        var previous = services.FirstOrDefault(pair => pair.Value.Id == draft.Id).Key;
        if (services.TryGetValue(date, out var other) && other.Id != draft.Id)
            throw new InvalidOperationException("A service already exists on that date.");
        var folder = Path.Combine(data, "SERVICES");
        var target = Path.Combine(folder, date + ".json");
        var saved = draft with { ModifiedAt = DateTime.Now.ToString("O"),
            Name = $"{draft.ServiceDate:MM-dd-yy} {draft.ServiceName}" };
        Write(target, saved, previous == date);
        if (previous != null && previous != date)
        {
            try { File.Delete(Path.Combine(folder, previous + ".json")); }
            catch { File.Delete(target); throw; }
            services.Remove(previous);
        }
        services[date] = saved;
        RebuildUsage();
        return saved;
    }

    public void SaveUsage() =>
        Write(Path.Combine(data, "hymn_usage.json"), new { version = 1, hymnUsage = Usage }, true);
}
