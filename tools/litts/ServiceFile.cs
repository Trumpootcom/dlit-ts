using System.Text.Json;

namespace LitTS;

internal sealed class ServiceFile
{
    private const int CurrentVersion = 1;
    private sealed record Document(int Version, Service[] Services);
    private readonly string path;
    private readonly JsonSerializerOptions json;
    private byte[]? loaded;
    public IReadOnlyList<Service> Values { get; private set; } = [];

    public ServiceFile(string data, JsonSerializerOptions json)
    {
        this.json = json;
        path = Path.Combine(data, "services.json");
        if (File.Exists(path))
        {
            loaded = File.ReadAllBytes(path);
            Values = Validate(loaded);
        }
        else if (File.Exists(path + ".bak") || Directory.Exists(Path.Combine(data, "SERVICES")))
        {
            throw new FileNotFoundException($"Missing {path}. Restore the latest services.json from backup before editing.");
        }
    }

    private Service[] Validate(byte[] bytes)
    {
        var document = JsonSerializer.Deserialize<Document>(bytes, json);
        if (document?.Version != CurrentVersion || document.Services == null)
            throw new InvalidDataException($"Expected version {CurrentVersion} and a services array in {path}.");

        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var dates = new HashSet<DateOnly>();
        foreach (var service in document.Services)
        {
            if (service == null || string.IsNullOrWhiteSpace(service.Id) ||
                string.IsNullOrWhiteSpace(service.ServiceName) || service.ServiceDate == default ||
                service.Items == null || service.Items.Any(item => item == null || string.IsNullOrWhiteSpace(item.Type)))
                throw new InvalidDataException($"Invalid service or order of worship in {path}.");
            if (!ids.Add(service.Id))
                throw new InvalidDataException($"Duplicate service ID: {service.Id}.");
            if (!dates.Add(service.ServiceDate))
                throw new InvalidOperationException($"A service already exists on {service.ServiceDate:yyyy-MM-dd}.");
        }
        return document.Services;
    }

    public void Save(Service saved)
    {
        var next = Values.ToList();
        var index = next.FindIndex(s => s.Id == saved.Id);
        if (index < 0) next.Add(saved);
        else next[index] = saved;

        Commit(next);
    }

    public void Delete(string id)
    {
        var next = Values.Where(service => service.Id != id).ToList();
        Commit(next);
    }

    private void Commit(List<Service> next)
    {
        var temp = path + "." + Guid.NewGuid() + ".tmp";
        try
        {
            File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(new Document(CurrentVersion, next.ToArray()), json));
            var bytes = File.ReadAllBytes(temp);
            var verified = Validate(bytes);
            if (verified.Length != next.Count)
                throw new InvalidDataException("The saved service count changed during serialization.");

            // Keep another LitTS instance from replacing the file between the stale check and the swap.
            using var guard = new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.Write,
                FileShare.None, 1, FileOptions.DeleteOnClose);
            if (loaded == null) File.Move(temp, path);
            else
            {
                if (!File.ReadAllBytes(path).AsSpan().SequenceEqual(loaded))
                    throw new IOException("Services changed outside this window. Reopen LitTS before saving.");
                File.Replace(temp, path, path + ".bak");
            }
            loaded = bytes;
            Values = next;
        }
        finally { File.Delete(temp); }
    }
}
