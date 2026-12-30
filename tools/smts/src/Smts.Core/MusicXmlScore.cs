using System.Text;
using System.Xml.Linq;
using Melanchall.DryWetMidi.Core;
using Melanchall.DryWetMidi.Interaction;

namespace Smts.Core;

/// <summary>Creates a readable, quantized grand-staff transcription of MIDI notes.</summary>
public static class MusicXmlScore
{
    private const int Divisions = 32;
    private sealed record Tone(int Pitch, long Start, long End);
    private sealed record Chord(Tone[] Notes, long Start, long End);
    private sealed record StaffVoice(int Staff, int Number, List<Chord> Chords);
    private sealed record Measure(long Start, long End, int Beats, int BeatType, int Fifths, bool Minor, bool NewMeter, bool NewKey);
    private sealed record Rhythm(int Length, string Type, int Dots);

    private static readonly Rhythm[] Rhythms =
    [new(224, "whole", 2), new(192, "whole", 1), new(128, "whole", 0),
        new(112, "half", 2), new(96, "half", 1), new(64, "half", 0),
        new(56, "quarter", 2), new(48, "quarter", 1), new(32, "quarter", 0),
        new(28, "eighth", 2), new(24, "eighth", 1), new(16, "eighth", 0),
        new(14, "16th", 2), new(12, "16th", 1), new(8, "16th", 0),
        new(6, "32nd", 1), new(4, "32nd", 0), new(3, "64th", 1), new(2, "64th", 0), new(1, "128th", 0)];

    public static byte[] Create(MidiFile midi, string title, int quantization = 16)
    {
        if (midi.TimeDivision is not TicksPerQuarterNoteTimeDivision division)
            throw new NotSupportedException("Sheet music requires a beat-based MIDI file.");
        if (quantization is not (8 or 16 or 32)) throw new ArgumentOutOfRangeException(nameof(quantization));
        int grid = Divisions * 4 / quantization;
        long Quantize(long ticks) => (long)Math.Round(ticks * (double)Divisions / (division.TicksPerQuarterNote * grid), MidpointRounding.AwayFromZero) * grid;

        var tracks = MidiReports.Views(midi).Where(v => v.Notes.Length > 0).ToArray();
        if (tracks.Length == 0) throw new InvalidOperationException("The MIDI contains no complete notes to display.");
        var upper = new List<Tone>();
        var lower = new List<Tone>();
        var ordered = tracks.OrderByDescending(t => t.Notes.Average(n => (byte)n.NoteNumber)).ToArray();
        for (int i = 0; i < ordered.Length; i++)
        {
            foreach (var note in ordered[i].Notes)
            {
                long start = Quantize(note.Time);
                long end = Math.Max(start + grid, Quantize(note.EndTime));
                int pitch = (byte)note.NoteNumber;
                // For separate SATB tracks keep higher voices together and lower voices together.
                // A single polyphonic track is divided around middle C.
                bool treble = ordered.Length is >= 2 and <= 4 ? i < (ordered.Length + 1) / 2 : pitch >= 60;
                (treble ? upper : lower).Add(new(pitch, start, end));
            }
        }
        var voices = new List<StaffVoice>();
        AddVoices(voices, upper, 1);
        AddVoices(voices, lower, 2);
        long total = Math.Max(upper.Concat(lower).Max(n => n.End), Quantize(midi.GetTrackChunks().Max(t => t.Events.Sum(e => e.DeltaTime))));
        var timed = midi.GetTrackChunks().SelectMany(t => t.GetTimedEvents()).OrderBy(e => e.Time).ToArray();
        var meters = timed.Where(e => e.Event is TimeSignatureEvent).GroupBy(e => Quantize(e.Time)).ToDictionary(g => g.Key, g => (TimeSignatureEvent)g.Last().Event);
        var keys = timed.Where(e => e.Event is KeySignatureEvent).GroupBy(e => Quantize(e.Time)).ToDictionary(g => g.Key, g => (KeySignatureEvent)g.Last().Event);
        var tempos = timed.Where(e => e.Event is SetTempoEvent).GroupBy(e => Quantize(e.Time)).ToDictionary(g => g.Key, g => (SetTempoEvent)g.Last().Event);
        var measures = MakeMeasures(total, meters, keys);

        var part = new XElement("part", new XAttribute("id", "P1"));
        for (int i = 0; i < measures.Count; i++)
        {
            var bar = measures[i];
            var measure = new XElement("measure", new XAttribute("number", i + 1));
            long length = bar.End - bar.Start;
            if (length != Divisions * 4L * bar.Beats / bar.BeatType) measure.SetAttributeValue("implicit", "yes");
            var attributes = new XElement("attributes");
            if (i == 0) attributes.Add(new XElement("divisions", Divisions));
            if (i == 0 || bar.NewKey) attributes.Add(new XElement("key", new XElement("fifths", bar.Fifths), new XElement("mode", bar.Minor ? "minor" : "major")));
            if (i == 0 || bar.NewMeter) attributes.Add(new XElement("time", new XElement("beats", bar.Beats), new XElement("beat-type", bar.BeatType)));
            if (i == 0) attributes.Add(new XElement("staves", 2),
                new XElement("clef", new XAttribute("number", 1), new XElement("sign", "G"), new XElement("line", 2)),
                new XElement("clef", new XAttribute("number", 2), new XElement("sign", "F"), new XElement("line", 4)));
            if (attributes.HasElements) measure.Add(attributes);
            foreach (var tempo in tempos.Where(t => t.Key >= bar.Start && t.Key < bar.End))
            {
                double bpm = Math.Round(60_000_000d / tempo.Value.MicrosecondsPerQuarterNote, 2);
                measure.Add(new XElement("direction", new XAttribute("placement", "above"),
                    new XElement("direction-type", new XElement("metronome", new XElement("beat-unit", "quarter"), new XElement("per-minute", bpm))),
                    new XElement("offset", tempo.Key - bar.Start), new XElement("staff", 1), new XElement("sound", new XAttribute("tempo", bpm))));
            }
            for (int voice = 0; voice < voices.Count; voice++)
            {
                if (voice > 0) measure.Add(new XElement("backup", new XElement("duration", length)));
                WriteVoice(measure, voices[voice], bar);
            }
            part.Add(measure);
        }
        var score = new XDocument(new XElement("score-partwise", new XAttribute("version", "4.0"),
            new XElement("work", new XElement("work-title", title)),
            new XElement("part-list", new XElement("score-part", new XAttribute("id", "P1"), new XElement("part-name", "Piano"),
                new XElement("score-instrument", new XAttribute("id", "P1-I1"), new XElement("instrument-name", "Piano")),
                new XElement("midi-instrument", new XAttribute("id", "P1-I1"), new XElement("midi-channel", 1), new XElement("midi-program", 1)))), part));
        return Encoding.UTF8.GetBytes("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n" + score.ToString(SaveOptions.DisableFormatting));
    }

    private static void AddVoices(List<StaffVoice> voices, List<Tone> notes, int staff)
    {
        var lanes = new List<List<Chord>>();
        foreach (var group in notes.GroupBy(n => (n.Start, n.End)).OrderBy(g => g.Key.Start).ThenByDescending(g => g.Max(n => n.Pitch)))
        {
            var chord = new Chord(group.DistinctBy(n => n.Pitch).OrderBy(n => n.Pitch).ToArray(), group.Key.Start, group.Key.End);
            var lane = lanes.FirstOrDefault(l => l[^1].End <= chord.Start);
            if (lane == null) { lane = []; lanes.Add(lane); }
            lane.Add(chord);
        }
        if (lanes.Count == 0) lanes.Add([]);
        foreach (var lane in lanes) voices.Add(new(staff, voices.Count + 1, lane));
    }

    private static List<Measure> MakeMeasures(long total, Dictionary<long, TimeSignatureEvent> meters, Dictionary<long, KeySignatureEvent> keys)
    {
        var result = new List<Measure>();
        int beats = 4, beatType = 4, fifths = 0;
        bool minor = false;
        var changes = meters.Keys.Concat(keys.Keys).Distinct().Order().ToArray();
        for (long start = 0; start < total;)
        {
            bool newMeter = meters.TryGetValue(start, out var meter);
            if (newMeter) { beats = meter!.Numerator; beatType = meter.Denominator; }
            if (beats <= 0 || beatType <= 0 || Divisions * 4L * beats / beatType < 1) throw new InvalidDataException("Unsupported MIDI time signature.");
            bool newKey = keys.TryGetValue(start, out var key);
            if (newKey) { fifths = key!.Key; minor = key.Scale != 0; }
            long stop = Math.Min(total, start + Divisions * 4L * beats / beatType);
            foreach (long change in changes)
                if (change > start && change < stop) { stop = change; break; }
            result.Add(new(start, stop, beats, beatType, fifths, minor, newMeter, newKey));
            start = stop;
        }
        return result;
    }

    private static void WriteVoice(XElement measure, StaffVoice voice, Measure bar)
    {
        long cursor = bar.Start;
        foreach (var chord in voice.Chords.Where(c => c.Start < bar.End && c.End > bar.Start))
        {
            long start = Math.Max(chord.Start, bar.Start), end = Math.Min(chord.End, bar.End);
            if (start > cursor) WriteRhythm(measure, voice, null, cursor, start, bar.Fifths);
            WriteRhythm(measure, voice, chord, start, end, bar.Fifths);
            cursor = end;
        }
        if (cursor < bar.End) WriteRhythm(measure, voice, null, cursor, bar.End, bar.Fifths);
    }

    private static void WriteRhythm(XElement measure, StaffVoice voice, Chord? chord, long start, long end, int fifths)
    {
        while (start < end)
        {
            var rhythm = Rhythms.First(r => r.Length <= end - start);
            var tones = chord == null ? new Tone?[] { null } : chord.Notes.Cast<Tone?>().ToArray();
            for (int i = 0; i < tones.Length; i++)
            {
                var tone = tones[i];
                bool stopTie = tone != null && start > tone.Start;
                bool startTie = tone != null && start + rhythm.Length < tone.End;
                var xml = new XElement("note");
                if (i > 0) xml.Add(new XElement("chord"));
                xml.Add(tone == null ? new XElement("rest") : Pitch(tone.Pitch, fifths));
                xml.Add(new XElement("duration", rhythm.Length));
                if (stopTie) xml.Add(new XElement("tie", new XAttribute("type", "stop")));
                if (startTie) xml.Add(new XElement("tie", new XAttribute("type", "start")));
                xml.Add(new XElement("voice", voice.Number), new XElement("type", rhythm.Type));
                for (int d = 0; d < rhythm.Dots; d++) xml.Add(new XElement("dot"));
                xml.Add(new XElement("staff", voice.Staff));
                if (stopTie || startTie) xml.Add(new XElement("notations", stopTie ? new XElement("tied", new XAttribute("type", "stop")) : null, startTie ? new XElement("tied", new XAttribute("type", "start")) : null));
                measure.Add(xml);
            }
            start += rhythm.Length;
        }
    }

    private static XElement Pitch(int pitch, int fifths)
    {
        string[] sharp = ["C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B"];
        string[] flat = ["C", "Db", "D", "Eb", "E", "F", "Gb", "G", "Ab", "A", "Bb", "B"];
        string name = (fifths < 0 ? flat : sharp)[pitch % 12];
        var value = new XElement("pitch", new XElement("step", name[0]));
        if (name.Length > 1) value.Add(new XElement("alter", name[1] == '#' ? 1 : -1));
        value.Add(new XElement("octave", pitch / 12 - 1));
        return value;
    }
}
