# SweetMidiToolSuite (SMTS)

SweetMidiToolSuite is Desktop Liturgist's MIDI arrangement tool, ported from the Python SMTS application. Its .NET 10 core is shared by the Avalonia desktop application and command-line tool.

## Desktop workflow

1. Browse for a source MIDI file.
2. Review the header, voice statistics, or note and chord report.
3. Set the global tempo, transposition, verse count, and manual verse start/end positions. Enable the optional intro and set its independent range. Beat positions can be decimal numbers, `START`, `END`, or negative offsets from the end (e.g. `-1` removes one trailing beat). The script updates as settings change.
4. Enable **Edit script manually** to customize the script, or load a saved script file. Select **Generate script** to return to the arrangement controls.
5. Select a MIDI output device and play the source or arrangement. Use **Stop** to cancel playback.
6. Choose **Save As** for the output MIDI, including the book folder under `APP/LIBRARY/` when preparing library resources. Select **Save project** to preserve the arrangement, or **Export** to save the project and generate its MIDI.
7. Use **Open project** to reopen an arrangement later. Change its tempo or other settings and export again. Existing output MIDI files are replaced only after confirmation.

Song projects are JSON files named after their output MIDI (for example, `P475-arranged.json`). Source and compiled builds in this layout store projects in `APP/DATA/SONGS/`, with relative references to MIDI files in the same installation. Custom scripts are saved alongside the original generator settings. A generated script uses one tempo and transposition for the whole arrangement. The source MIDI remains protected from replacement.

## Sheet music

Select **Sheet Music** in either the source or arranged MIDI pane to open a separate scrollable grand-staff score. Choose eighth-, sixteenth-, or thirty-second-note quantization and a zoom level, then select **Render**. The arranged score reflects the current script, including cuts, transposition and repeats.

SMTS generates MusicXML in memory and renders it offline with AlphaTab and AlphaSkia. Source MIDI timing and time signatures are used to create measures and place quantized notes, rests, and ties. This is a read-only transcription, intended for visual inspection of clean hymnal MIDI files. Exact engraving, pickup measure identification, lyrics and non-binary rhythms such as triplets require additional notation handling.

## Script language

Commands can be separated by newlines or semicolons. Positions are absolute quarter-note beats, negative offsets from the end, `START`, or `END`.

```text
TEMPO(90)
TRANSPOSE(-2)
SLICE(-8,END)
REST(2)
REPEAT(4,SLICE(START,END))
CHORD(4,END)
```

- `TEMPO(bpm)` sets tempo from the current arrangement position onward.
- `TRANSPOSE(semitones)` adjusts the cumulative transposition for following segments.
- `SLICE(start,end)` copies a source interval and clips notes crossing its boundaries.
- `REST(beats)` advances the arrangement without playing notes.
- `REPEAT(count,script)` executes a nested script repeatedly.
- `CHORD(beats,position)` holds the active notes at a source position. `END` selects the last sounding chord.

The generated file uses acoustic grand piano programs, like the Python tool. Source tempo changes are retained until a script applies an explicit tempo. Source inspection and arranged output inspection are available independently.

## Build and launch

From the repository root, use the .NET 10 SDK:

```powershell
dotnet build tools/smts/src/Smts.Desktop
dotnet build tools/smts/src/Smts.Cli
```

Use `tools\smts\RunSMTS.bat` to run from source. Run `tools\smts\PublishSMTS.bat` to build the self-contained Windows x64 application directly into `APP\SMTS`. The root `RunSMTS.bat` launches that build on the PC or portable drive. Both modes use `APP\LIBRARY` for browsing and `APP\DATA\SONGS` for arrangement projects.

## CLI

```powershell
dotnet run --project tools/smts/src/Smts.Cli -- --help
dotnet run --project tools/smts/src/Smts.Cli -- export input.mid arranged.mid -s 'TEMPO(90);REPEAT(3,SLICE(START,END))'
```

Commands include `export`, `play`, `header`, `list`, `debug`, `devices`, and `--version`. Use `--script-file` to supply a script from a text file. MIDI playback uses a selected system MIDI output device. MIDI file handling and playback are provided by DryWetMIDI.
