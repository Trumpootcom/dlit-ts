using System.Text;
using Melanchall.DryWetMidi.Core;
using Melanchall.DryWetMidi.Interaction;

namespace Smts.Core;

public sealed record Voice(string Label, int Count, int Low, double Median, int High, bool Ignore);
public sealed record MidiAnalysis(double Tempo, int Transpose, double Beats, IReadOnlyList<Voice> Voices);

public static class MidiReports
{
    private static readonly string[] Names = ["C", "C#", "D", "Eb", "E", "F", "F#", "G", "Ab", "A", "Bb", "B"];
    internal sealed record TrackView(string Label, Note[] Notes);
    private sealed record ChordShape(int Root, string Suffix, int[] Pitches)
    {
        public string Label(int shift = 0) => Names[(Root + shift % 12 + 12) % 12] + Suffix;
    }

    internal static TrackView[] Views(MidiFile file)
    {
        var views = new List<TrackView>();
        int index = 0;
        foreach (var track in file.GetTrackChunks())
        {
            var notes = track.GetNotes().ToArray();
            var upper = new List<Note>();
            var lower = new List<Note>();
            foreach (var group in notes.GroupBy(n => n.Time))
            {
                var simultaneous = group.OrderByDescending(n => n.NoteNumber).ToArray();
                if (simultaneous.Length == 2)
                {
                    upper.Add(simultaneous[0]); lower.Add(simultaneous[1]);
                }
                else upper.AddRange(simultaneous);
            }
            if (upper.Count > 1 && lower.Count > 1)
            {
                views.Add(new($"{index}A", upper.ToArray()));
                views.Add(new($"{index}B", lower.ToArray()));
            }
            else views.Add(new($"{index}", notes));
            index++;
        }
        return views.ToArray();
    }

    public static MidiAnalysis Analyze(MidiFile file)
    {
        int resolution = Resolution(file);
        var tracks = file.GetTrackChunks().ToArray();
        var voices = new List<Voice>();
        foreach (var view in Views(file))
        {
            var pitches = view.Notes.Select(n => (int)(byte)n.NoteNumber).Order().ToArray();
            if (pitches.Length == 0) continue;
            double median = (pitches[(pitches.Length - 1) / 2] + pitches[pitches.Length / 2]) / 2d;
            bool ignore = pitches.Length >= 16 && pitches.Count(n => n > 84) >= pitches.Length * .2;
            voices.Add(new(view.Label, pitches.Length, pitches[0], median, pitches[^1], ignore));
        }
        var soprano = voices.Where(v => v.Count >= 16 && !v.Ignore).OrderByDescending(v => v.Median).ThenByDescending(v => v.High).FirstOrDefault();
        var allEvents = tracks.SelectMany(t => t.GetTimedEvents()).ToArray();
        var tempo = allEvents.Where(t => t.Event is SetTempoEvent).OrderBy(t => t.Time).FirstOrDefault()?.Event as SetTempoEvent;
        return new(tempo == null ? 90 : Math.Round(60_000_000d / tempo.MicrosecondsPerQuarterNote),
            soprano == null ? 0 : Math.Min(0, 72 - soprano.High), tracks.Select(t => t.Events.Sum(e => e.DeltaTime)).DefaultIfEmpty(0).Max() / (double)resolution, voices);
    }

    public static string Header(MidiFile file, string source)
    {
        var info = Analyze(file);
        var allEvents = file.GetTimedEvents().OrderBy(e => e.Time).ToArray();
        var meter = allEvents.Select(e => e.Event).OfType<TimeSignatureEvent>().FirstOrDefault();
        var key = allEvents.Select(e => e.Event).OfType<KeySignatureEvent>().FirstOrDefault();
        var text = new StringBuilder();
        text.AppendLine(source).AppendLine($"Tracks: {file.GetTrackChunks().Count()}   Ticks/beat: {Resolution(file)}")
            .AppendLine($"Beats: {info.Beats:0.##}   Tempo: {info.Tempo:0.##} BPM   Recommended transpose: {info.Transpose}")
            .AppendLine($"Time signature: {meter?.Numerator ?? 4}/{meter?.Denominator ?? 4}   Key signature: {KeyName(key)}")
            .AppendLine($"Duration: {file.GetDuration<MetricTimeSpan>()}");
        foreach (var timed in allEvents.Where(e => e.Event is SetTempoEvent or TimeSignatureEvent or KeySignatureEvent))
            text.AppendLine($"  {timed.Time / (double)Resolution(file):0.##} beats: {timed.Event}");
        text
            .AppendLine().AppendLine("Voice      Notes   Low   Median   High");
        var satb = info.Voices.Where(v => v.Count >= 16 && !v.Ignore).OrderByDescending(v => v.Median).ThenByDescending(v => v.High).Take(4).ToArray();
        foreach (var voice in info.Voices)
        {
            int index = Array.IndexOf(satb, voice);
            string label = index >= 0 ? $"{voice.Label} ({"SATB"[index]})" : voice.Label;
            text.AppendLine($"{label,-12}{voice.Count,5}{voice.Low,7}{voice.Median,9:0.0}{voice.High,7}{(voice.Ignore ? "  high voice ignored" : "")}");
        }
        return text.ToString();
    }

    private static string KeyName(KeySignatureEvent? key)
    {
        if (key == null) return "C major (default)";
        string[] major = ["Cb", "Gb", "Db", "Ab", "Eb", "Bb", "F", "C", "G", "D", "A", "E", "B", "F#", "C#"];
        string[] minor = ["Ab", "Eb", "Bb", "F", "C", "G", "D", "A", "E", "B", "F#", "C#", "G#", "D#", "A#"];
        int index = key.Key + 7;
        return index is >= 0 and < 15 ? (key.Scale == 0 ? major[index] + " major" : minor[index] + " minor") : key.ToString();
    }

    public static string List(MidiFile file, int capo = 0, bool baritone = false)
    {
        if (capo is < 0 or > 11) throw new ArgumentOutOfRangeException(nameof(capo));
        int resolution = Resolution(file);
        var tracks = Views(file);
        var ticks = tracks.SelectMany(t => t.Notes).SelectMany(n => new[] { n.Time, n.EndTime }).Append(0).Distinct().Order();
        var text = new StringBuilder("BEAT    ");
        foreach (var track in tracks) text.Append($"{track.Label,-11}");
        text.AppendLine("CHORD        GTR");
        var rows = new List<(string Cells, string Label, ChordShape? Shape)>();
        ChordShape? previous = null;
        foreach (long tick in ticks)
        {
            var cells = new StringBuilder($"{tick / (double)resolution,7:0.00} ");
            var all = new List<int>();
            foreach (var track in tracks)
            {
                var active = track.Notes.Where(n => n.Time <= tick && n.EndTime > tick).Select(n => (int)(byte)n.NoteNumber).OrderDescending().ToArray();
                all.AddRange(active);
                cells.Append($"{string.Join('/', active),-11}");
            }
            int[] pcs = all.Select(n => n % 12).Distinct().Order().ToArray();
            var shape = DetectChord(pcs);
            if (shape == null && pcs.Length is > 0 and < 3 && previous != null && pcs.All(previous.Pitches.Contains)) shape = previous;
            if (shape != null) previous = shape;
            string label = shape?.Label() ?? (pcs.Length == 0 ? "" : "{" + string.Join(',', pcs.Select(p => Names[p])) + "}");
            rows.Add((cells.ToString(), label, shape));
        }
        ChordShape? guitar = null;
        for (int i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            if (row.Shape is { Suffix: not "dim" } chord)
            {
                // Skip brief passing chords while retaining the last guitar shape through gaps.
                var next = i + 1 < rows.Count ? rows[i + 1].Shape : null;
                guitar = next is { Suffix: not "dim" } && next.Label() != chord.Label() &&
                    (i == 0 || rows[i - 1].Shape?.Label() != chord.Label()) ? next : chord;
            }
            text.AppendLine($"{row.Cells}{row.Label,-13}{guitar?.Label(-capo + (baritone ? 5 : 0))}");
        }
        return text.ToString();
    }

    private static ChordShape? DetectChord(int[] pcs)
    {
        (int[] Intervals, string Suffix)[] shapes =
        [([0,4,7], ""), ([0,3,7], "m"), ([0,4,7,9], "6"), ([0,4,7,10], "7"),
            ([0,4,7,2], "9"), ([0,3,7,9], "m6"), ([0,3,7,10], "m7"), ([0,4,7,11], "maj7"),
            ([0,3,6], "dim"), ([0,4,8], "aug"), ([0,5,7], "sus")];
        ChordShape? best = null;
        int bestScore = int.MinValue;
        foreach (int root in pcs)
            foreach (var shape in shapes)
            {
                if (!shape.Intervals.All(i => pcs.Contains((root + i) % 12))) continue;
                int score = 100 - (pcs.Length - shape.Intervals.Length) - (shape.Intervals.Length == 3 ? 0 : 1);
                if (score <= bestScore) continue;
                bestScore = score;
                best = new(root, shape.Suffix, pcs);
            }
        return best;
    }

    private static int Resolution(MidiFile file) => file.TimeDivision is TicksPerQuarterNoteTimeDivision division
        ? division.TicksPerQuarterNote : throw new NotSupportedException("Only beat-based MIDI files are supported.");
}
