using System.Text.Json;
using System.Text.Json.Serialization;

namespace Smts.Core;

public sealed record SongArrangementSettings
{
    public double Tempo { get; init; } = 90;
    public int Transpose { get; init; }
    public string VerseStart { get; init; } = "START";
    public string VerseEnd { get; init; } = "END";
    public int Verses { get; init; } = 4;
    public bool IncludeIntro { get; init; }
    public string IntroStart { get; init; } = "-4";
    public string IntroEnd { get; init; } = "END";

    public string GenerateScript()
    {
        if (Verses < 1) throw new FormatException("At least one verse is required.");
        var lines = new List<string>
        {
            FormattableString.Invariant($"TEMPO({Tempo})"),
            FormattableString.Invariant($"TRANSPOSE({Transpose})")
        };
        if (IncludeIntro) lines.Add($"SLICE({Position(IntroStart)},{Position(IntroEnd)})");
        lines.Add($"REPEAT({Verses},SLICE({Position(VerseStart)},{Position(VerseEnd)}))");
        return string.Join(Environment.NewLine, lines);
    }

    private static string Position(string value)
    {
        var token = value.Trim().ToUpperInvariant();
        if (token is "START" or "END") return token;
        return MidiScript.Number(token).ToString("R", System.Globalization.CultureInfo.InvariantCulture);
    }
}

public sealed record SongProject
{
    public int SchemaVersion { get; init; } = 1;
    public required string Name { get; init; }
    public required string SourceMidi { get; init; }
    public required string OutputMidi { get; init; }
    public required SongArrangementSettings Settings { get; init; }
    public string? CustomScript { get; init; }
    public int Capo { get; init; }
    public bool Baritone { get; init; } = true;

    [JsonIgnore]
    public string Script => CustomScript ?? Settings.GenerateScript();
}

public static class SongProjectStorage
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public static SongProject Load(string path)
    {
        var project = JsonSerializer.Deserialize<SongProject>(File.ReadAllText(path), Options)
            ?? throw new InvalidDataException("Empty song project.");
        if (project.SchemaVersion != 1) throw new InvalidDataException($"Unsupported song project version {project.SchemaVersion}.");
        if (string.IsNullOrWhiteSpace(project.SourceMidi) || string.IsNullOrWhiteSpace(project.OutputMidi) || project.Settings == null)
            throw new InvalidDataException("The song project is missing its source, output or arrangement settings.");
        return project with { SourceMidi = Resolve(path, project.SourceMidi), OutputMidi = Resolve(path, project.OutputMidi) };
    }

    public static void Save(string path, SongProject project, bool overwrite)
    {
        var portable = project with
        {
            SourceMidi = StorePath(path, project.SourceMidi),
            OutputMidi = StorePath(path, project.OutputMidi)
        };
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(portable, Options));
            File.Move(temporary, path, overwrite);
        }
        finally { File.Delete(temporary); }
    }

    private static string Resolve(string project, string midi) => Path.GetFullPath(midi, Path.GetDirectoryName(Path.GetFullPath(project))!);

    private static string StorePath(string project, string midi)
    {
        string path = Path.GetFullPath(midi);
        string directory = Path.GetDirectoryName(Path.GetFullPath(project))!;
        // Paths within the portable installation must survive changing USB drive letters.
        var root = FindPortableRoot(directory);
        if (root != null)
        {
            string fromRoot = Path.GetRelativePath(root, path);
            if (Path.IsPathRooted(fromRoot) || fromRoot == ".." || fromRoot.StartsWith(".." + Path.DirectorySeparatorChar)) return path;
        }
        return Path.GetRelativePath(directory, path);
    }

    public static string? FindPortableRoot(string fromDirectory)
    {
        for (var directory = new DirectoryInfo(fromDirectory); directory != null; directory = directory.Parent)
            if (directory.Name.Equals("APP", StringComparison.OrdinalIgnoreCase)) return directory.Parent?.FullName;
        return null;
    }
}
