using Melanchall.DryWetMidi.Core;

namespace Smts.Core;

public static class MidiFiles
{
    public static MidiFile Read(string path) => MidiFile.Read(path, new ReadingSettings
    {
        EndOfTrackStoringPolicy = EndOfTrackStoringPolicy.Store
    });

    public static void Export(MidiFile file, string path, string sourcePath, bool overwrite = false)
    {
        string destination = Path.GetFullPath(path);
        if (destination.Equals(Path.GetFullPath(sourcePath), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Choose an output file different from the source MIDI.");
        string temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            file.Write(temporary, overwriteFile: false);
            File.Move(temporary, destination, overwrite);
        }
        finally { File.Delete(temporary); }
    }
}
