using System.Reflection;
using Melanchall.DryWetMidi.Core;
using Smts.Core;

try
{
    if (args is ["--version"])
    {
        Console.WriteLine(Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion);
        return 0;
    }
    if (args.Length == 0 || args is ["--help"] or ["-h"])
    {
        Console.WriteLine("""
            SweetMidiToolSuite
            smts export <input.mid> <output.mid> -s <script>
            smts play   <input.mid> -s <script> [--device <name>]
            smts header <input.mid>
            smts list   <input.mid> [-s <script>] [--capo <0-11>] [--baritone]
            smts debug  <input.mid> -s <script>
            smts devices
            smts --version
            Use --script-file <file> in place of -s to load a script.
            """);
        return 0;
    }
    if (args is ["devices"])
    {
        foreach (string device in MidiPlayback.Devices()) Console.WriteLine(device);
        return 0;
    }
    string command = args[0].ToLowerInvariant();
    var paths = new List<string>();
    string? script = null, deviceName = null;
    int capo = 0;
    bool baritone = false;
    for (int i = 1; i < args.Length; i++)
    {
        string Next() => i + 1 < args.Length ? args[++i] : throw new ArgumentException($"Missing value for {args[i]}.");
        switch (args[i])
        {
            case "-s" or "--script": script = Next(); break;
            case "--script-file": script = File.ReadAllText(Next()); break;
            case "--device": deviceName = Next(); break;
            case "--capo": capo = int.Parse(Next()); break;
            case "--baritone": baritone = true; break;
            default:
                if (args[i].StartsWith('-')) throw new ArgumentException($"Unknown option {args[i]}.");
                paths.Add(args[i]); break;
        }
    }
    if (paths.Count != (command == "export" ? 2 : 1)) throw new ArgumentException("Invalid input/output paths. See --help.");
    var source = MidiFiles.Read(paths[0]);
    if (command == "header") { Console.WriteLine(MidiReports.Header(source, paths[0])); return 0; }
    if (command is not ("export" or "play" or "list" or "debug")) throw new ArgumentException($"Unknown command {command}.");
    if (script == null && command != "list") throw new ArgumentException("Specify -s or --script-file.");
    var result = script == null ? new ArrangementResult(source, []) : Arrangement.Render(source, script);
    switch (command)
    {
        case "export":
            MidiFiles.Export(result.File, paths[1], paths[0]);
            Console.WriteLine($"Saved {paths[1]}");
            break;
        case "list": Console.WriteLine(MidiReports.List(result.File, capo, baritone)); break;
        case "debug": foreach (var row in result.Trace) Console.WriteLine(row); break;
        case "play":
            using (var cancellation = new CancellationTokenSource())
            {
                Console.CancelKeyPress += (_, e) => { e.Cancel = true; cancellation.Cancel(); };
                await MidiPlayback.PlayAsync(result.File, deviceName ?? MidiPlayback.Devices().FirstOrDefault() ?? throw new InvalidOperationException("No MIDI output device found."), cancellation.Token);
            }
            break;
    }
    return 0;
}
catch (OperationCanceledException) { return 0; }
catch (Exception ex) { Console.Error.WriteLine(ex.Message); return 1; }
