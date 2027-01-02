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
internal record ServiceTemplate(string Id, string Name, string ServiceName, Entry[] Items,
    string CreatedAt, string ModifiedAt)
{
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; init; }
}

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
    private readonly ServiceFile services;
    public IEnumerable<Service> Services => services.Values.OrderByDescending(s => s.ServiceDate);
    public Dictionary<string, ServiceTemplate> Templates { get; private set; }
    public List<Song> Songs { get; } = [];
    public Dictionary<string, SortedDictionary<string, int>> Usage { get; } = new();

    private static T Read<T>(string path) where T : class =>
        JsonSerializer.Deserialize<T>(File.ReadAllBytes(path), Json) ?? throw new InvalidDataException(path);

    public PlannerStore(string root)
    {
        this.root = root;
        data = Path.Combine(root, "APP", "DATA");
        services = new ServiceFile(data, Json);
        Templates = ReadTemplates(Path.Combine(data, "templates.json"));
        RebuildUsage();

        foreach (var path in Directory.GetDirectories(Path.Combine(root, "APP", "LIBRARY")).Order())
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

    private sealed record TemplateDocument(int Version, ServiceTemplate[] Templates);

    private static Dictionary<string, ServiceTemplate> ReadTemplates(string path)
    {
        var document = Read<TemplateDocument>(path);
        if (document.Version != 1 || document.Templates == null)
            throw new InvalidDataException($"Expected version 1 and a templates array in {path}.");

        var templates = new Dictionary<string, ServiceTemplate>(StringComparer.OrdinalIgnoreCase);
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var template in document.Templates)
        {
            if (template == null || string.IsNullOrWhiteSpace(template.Id) ||
                string.IsNullOrWhiteSpace(template.Name) || string.IsNullOrWhiteSpace(template.ServiceName) ||
                template.Items == null || template.Items.Any(item => item == null || string.IsNullOrWhiteSpace(item.Type)))
                throw new InvalidDataException($"Invalid template or order of worship in {path}.");
            if (!ids.Add(template.Id))
                throw new InvalidDataException($"Duplicate template ID: {template.Id}.");
            if (!templates.TryAdd(template.Name.Trim(), template))
                throw new InvalidDataException($"Duplicate template name: {template.Name}.");
        }
        return templates;
    }

    public void CreateTemplate(string title, Service source)
    {
        var path = Path.Combine(data, "templates.json");
        var current = ReadTemplates(path);
        var now = DateTime.Now.ToString("O");
        var template = new ServiceTemplate(Guid.NewGuid().ToString(), title, source.ServiceName,
            source.Items, now, now);
        if (!current.TryAdd(title, template))
            throw new InvalidDataException($"A template named {title} already exists.");
        Write(path, new TemplateDocument(1, current.Values.ToArray()), true);
        Templates = current;
    }

    public void DeleteService(Service service)
    {
        services.Delete(service.Id);
        RebuildUsage();
    }

    public void SaveTemplate(string key, Service draft)
    {
        var path = Path.Combine(data, "templates.json");
        var current = ReadTemplates(path);
        var original = Templates[key];
        if (!current.TryGetValue(key, out var template) || template.Id != original.Id ||
            template.ModifiedAt != original.ModifiedAt)
            throw new InvalidDataException("Template changed on disk. Reopen LitTS before saving.");
        var title = draft.Name.Trim();
        if (!title.Equals(key, StringComparison.OrdinalIgnoreCase) && current.ContainsKey(title))
            throw new InvalidDataException($"A template named {title} already exists.");
        var updated = template with
        {
            Name = title, ServiceName = draft.ServiceName, Items = draft.Items,
            ModifiedAt = DateTime.Now.ToString("O")
        };
        var rows = current.Values.Select(row => row.Id == original.Id ? updated : row).ToArray();
        var next = rows.ToDictionary(row => row.Name.Trim(), StringComparer.OrdinalIgnoreCase);
        Write(path, new TemplateDocument(1, rows), true);
        Templates = next;
    }

    public void DeleteTemplate(string key)
    {
        var path = Path.Combine(data, "templates.json");
        var current = ReadTemplates(path);
        if (!current.TryGetValue(key, out var template) || template.Id != Templates[key].Id)
            throw new InvalidDataException("Templates changed on disk. Reopen LitTS before deleting.");
        current.Remove(key);
        Write(path, new TemplateDocument(1, current.Values.ToArray()), true);
        Templates = current;
    }

    public void ImportResource(Entry hymn, string source)
    {
        if (string.IsNullOrWhiteSpace(hymn.Number) || !ServiceExport.Resources([source], hymn.Number).Any())
            throw new InvalidDataException($"Choose a MIDI or image file starting with {hymn.Number}.");

        var folder = bookPaths[hymn.HymnalFolder!];
        File.Copy(source, Path.Combine(folder, Path.GetFileName(source)), overwrite: false);
        var files = Directory.GetFiles(folder);
        for (int i = 0; i < Songs.Count; i++)
        {
            var song = Songs[i];
            if (song.Item.HymnalFolder != hymn.HymnalFolder) continue;
            var matches = ServiceExport.Resources(files, song.Item.Number!);
            Songs[i] = song with { Item = song.Item with {
                HasMidi = matches.Any(ServiceExport.IsMidi), HasImage = matches.Any(ServiceExport.IsImage)
            } };
        }
    }

    public string BookImagePath(string folder) =>
        Path.Combine(bookPaths[folder], LayoutConfig.ShowHymnalThumbnails ? "thumb.png" : "spine.png");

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
        var saved = draft with { ModifiedAt = DateTime.Now.ToString("O"),
            Name = $"{draft.ServiceDate:MM-dd-yy} {draft.ServiceName}" };
        services.Save(saved);
        RebuildUsage();
        return saved;
    }

    public void SaveUsage() =>
        Write(Path.Combine(data, "hymn_usage.json"), new { version = 1, hymnUsage = Usage }, true);
}
