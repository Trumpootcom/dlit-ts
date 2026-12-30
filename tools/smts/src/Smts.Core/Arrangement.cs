using Melanchall.DryWetMidi.Common;
using Melanchall.DryWetMidi.Core;
using Melanchall.DryWetMidi.Interaction;

namespace Smts.Core;

public sealed record ArrangementResult(MidiFile File, IReadOnlyList<string> Trace);

public sealed class Arrangement
{
    private readonly MidiFile source;
    private readonly TrackChunk[] tracks;
    private readonly Note[][] notes;
    private readonly TimedEvent[][] events;
    private readonly short resolution;
    private readonly long end;
    private readonly List<TimedEvent>[] output;
    private readonly List<string> trace = [];
    private long cursor;
    private int transpose;
    private long? tempoOverride;
    private (byte Numerator, byte Denominator)? currentMeter;
    private (sbyte Fifths, byte Scale)? currentKey;

    private Arrangement(MidiFile source)
    {
        this.source = source;
        if (source.TimeDivision is not TicksPerQuarterNoteTimeDivision division)
            throw new NotSupportedException("Only beat-based MIDI files are supported.");
        resolution = division.TicksPerQuarterNote;
        tracks = source.GetTrackChunks().ToArray();
        if (tracks.Length == 0) throw new InvalidDataException("The MIDI has no tracks.");
        notes = tracks.Select(track => track.GetNotes().ToArray()).ToArray();
        events = tracks.Select(track => track.GetTimedEvents().ToArray()).ToArray();
        end = tracks.Max(track => track.Events.Sum(e => e.DeltaTime));
        output = tracks.Select(_ => new List<TimedEvent>()).ToArray();
    }

    public static ArrangementResult Render(MidiFile source, string script)
    {
        var arrangement = new Arrangement(source);
        arrangement.Process(MidiScript.Parse(script));
        return new(arrangement.Build(), arrangement.trace);
    }

    private long Beats(double beats) => checked((long)(beats * resolution));

    private long Position(string token)
    {
        if (token.Equals("START", StringComparison.OrdinalIgnoreCase)) return 0;
        if (token.Equals("END", StringComparison.OrdinalIgnoreCase)) return end;
        double beats = MidiScript.Number(token);
        long position = beats < 0 ? end + Beats(beats) : Beats(beats);
        if (position < 0 || position > end) throw new FormatException($"Position {token} is outside the source MIDI.");
        return position;
    }

    private long Duration(string token)
    {
        double number = MidiScript.Number(token);
        if (number < 0) throw new FormatException("Duration must be non-negative.");
        return Beats(number);
    }

    private void Process(IReadOnlyList<ScriptCommand> commands)
    {
        foreach (var command in commands)
        {
            long start = cursor;
            string[] args = command.Arguments;
            try
            {
                switch (command.Name)
                {
                    case "TEMPO":
                        double bpm = MidiScript.Number(args[0]);
                        if (bpm <= 0 || 60_000_000 / bpm > 0xFFFFFF || bpm > 60_000_000)
                            throw new FormatException("Tempo is outside MIDI's supported range.");
                        tempoOverride = (long)Math.Round(60_000_000 / bpm);
                        Add(0, new SetTempoEvent(tempoOverride.Value), cursor);
                        break;
                    case "TRANSPOSE":
                        transpose = checked(transpose + MidiScript.Integer(args[0]));
                        break;
                    case "REST":
                        cursor += Duration(args[0]);
                        break;
                    case "SLICE":
                        Slice(Position(args[0]), Position(args[1]));
                        break;
                    case "CHORD":
                        Chord(Duration(args[0]), Position(args[1]));
                        break;
                    case "REPEAT":
                        int count = MidiScript.Integer(args[0]);
                        if (count < 0) throw new FormatException("Repeat count must be non-negative.");
                        var nested = MidiScript.Parse(args[1]);
                        for (int i = 0; i < count; i++) Process(nested);
                        break;
                }
            }
            catch (Exception ex) when (ex is FormatException or OverflowException)
            {
                throw new FormatException($"Line {command.Line} ({command.Name}): {ex.Message}", ex);
            }
            trace.Add(FormattableString.Invariant($"{command.Name}({string.Join(',', args)})  {start / (double)resolution:0.00} → {cursor / (double)resolution:0.00} beats"));
        }
    }

    private void Slice(long start, long stop)
    {
        if (stop < start) throw new FormatException("Slice end precedes its start.");
        if (stop == start) return;
        CopyNotationMetadata(start, stop);
        if (tempoOverride is null)
        {
            var tempo = events.SelectMany(t => t).Where(e => e.Event is SetTempoEvent && e.Time <= start)
                .OrderBy(e => e.Time).LastOrDefault()?.Event as SetTempoEvent;
            Add(0, new SetTempoEvent(tempo?.MicrosecondsPerQuarterNote ?? 500000), cursor);
        }
        for (int track = 0; track < tracks.Length; track++)
        {
            foreach (var note in notes[track])
            {
                long first = Math.Max(start, note.Time), last = Math.Min(stop, note.EndTime);
                if (first < last) AddNote(track, note, cursor + first - start, last - first);
            }
            // Restore controller state before events at the start of the slice.
            var controllers = events[track].Where(e => e.Time < start && e.Event is ControlChangeEvent)
                .GroupBy(e => { var c = (ControlChangeEvent)e.Event; return (c.Channel, c.ControlNumber); });
            foreach (var group in controllers)
                Add(track, group.Last().Event.Clone(), cursor);
            foreach (var change in events[track])
            {
                if (change.Time < start || change.Time >= stop) continue;
                if (change.Event is NoteOnEvent or NoteOffEvent or ProgramChangeEvent or EndOfTrackEvent) continue;
                if (change.Event is SetTempoEvent && tempoOverride != null) continue;
                if (change.Event is MetaEvent && change.Event is not SetTempoEvent) continue;
                Add(track, change.Event.Clone(), cursor + change.Time - start);
            }
            // Release sustain at the cut so the next segment starts cleanly.
            var channels = notes[track].Where(n => n.Time < stop && n.EndTime > start).Select(n => n.Channel).Distinct();
            foreach (var channel in channels)
                Add(track, new ControlChangeEvent((SevenBitNumber)64, (SevenBitNumber)0) { Channel = channel }, cursor + stop - start);
        }
        cursor += stop - start;
    }

    private void CopyNotationMetadata(long start, long stop)
    {
        var notation = events.SelectMany(t => t)
            .Where(e => e.Event is TimeSignatureEvent or KeySignatureEvent).OrderBy(e => e.Time).ToArray();
        var meter = notation.LastOrDefault(e => e.Time <= start && e.Event is TimeSignatureEvent)?.Event as TimeSignatureEvent;
        var key = notation.LastOrDefault(e => e.Time <= start && e.Event is KeySignatureEvent)?.Event as KeySignatureEvent;
        SetMeter(meter ?? new TimeSignatureEvent(4, 4), cursor);
        if (key != null) SetKey(key, cursor);
        foreach (var item in notation.Where(e => e.Time > start && e.Time < stop))
        {
            long position = cursor + item.Time - start;
            if (item.Event is TimeSignatureEvent signature) SetMeter(signature, position);
            if (item.Event is KeySignatureEvent keySignature) SetKey(keySignature, position);
        }
    }

    private void SetMeter(TimeSignatureEvent meter, long time)
    {
        var value = (meter.Numerator, meter.Denominator);
        if (currentMeter == value) return;
        Add(0, meter.Clone(), time);
        currentMeter = value;
    }

    private void SetKey(KeySignatureEvent key, long time)
    {
        int originalPitchClass = ((key.Key * 7) % 12 + 12) % 12;
        int pitchClass = ((originalPitchClass + transpose % 12) % 12 + 12) % 12;
        sbyte fifths = transpose % 12 == 0 ? key.Key : (sbyte)Enumerable.Range(-7, 15)
            .Where(f => (f * 7 % 12 + 12) % 12 == pitchClass)
            .OrderBy(Math.Abs).ThenBy(f => Math.Abs(f - key.Key)).First();
        var value = (fifths, key.Scale);
        if (currentKey == value) return;
        Add(0, new KeySignatureEvent(fifths, key.Scale), time);
        currentKey = value;
    }

    private void Chord(long duration, long position)
    {
        // END denotes the last sounding chord, rather than the instant after note-off.
        if (position == end)
            position = notes.SelectMany(t => t).Select(n => n.Time).DefaultIfEmpty(0).Max();
        for (int track = 0; track < tracks.Length; track++)
            foreach (var note in notes[track].Where(n => n.Time <= position && position < n.EndTime))
                AddNote(track, note, cursor, duration);
        cursor += duration;
    }

    private void AddNote(int track, Note note, long start, long duration)
    {
        if (duration <= 0) return;
        var pitch = (SevenBitNumber)(byte)Math.Clamp((long)(byte)note.NoteNumber + transpose, 0, 127);
        Add(track, new NoteOnEvent(pitch, note.Velocity) { Channel = note.Channel }, start);
        Add(track, new NoteOffEvent(pitch, note.OffVelocity) { Channel = note.Channel }, start + duration);
    }

    private void Add(int track, MidiEvent midiEvent, long time) => output[track].Add(new(midiEvent, time));

    private MidiFile Build()
    {
        var chunks = new List<TrackChunk>();
        for (int track = 0; track < output.Length; track++)
        {
            var chunk = new TrackChunk();
            foreach (var channel in notes[track].Select(n => n.Channel).Distinct())
                chunk.Events.Add(new ProgramChangeEvent((SevenBitNumber)0) { Channel = channel });
            long last = 0;
            foreach (var timed in output[track].OrderBy(e => e.Time).ThenBy(e => e.Event is NoteOffEvent ? 0 : e.Event is NoteOnEvent ? 2 : 1))
            {
                timed.Event.DeltaTime = timed.Time - last;
                chunk.Events.Add(timed.Event);
                last = timed.Time;
            }
            if (cursor > last)
                chunk.Events.Add(new MarkerEvent("Arrangement end") { DeltaTime = cursor - last });
            chunks.Add(chunk);
        }
        return new MidiFile(chunks) { TimeDivision = source.TimeDivision };
    }
}
