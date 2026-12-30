# SweetMidiToolSuite changelog

## 0.3.0

- Added source and arranged MIDI sheet music viewers with grand-staff notation, scroll, zoom, and adjustable rhythmic quantization.
- Added in-memory MusicXML transcription with measures, rests, chords, ties, and multiple voices, rendered offline by AlphaTab.
- Preserved source time signatures and transposed key signatures in arrangements for notation display.

## 0.2.0

- Save and reopen song projects named for the output MIDI. Projects retain source and output paths, arrangement settings, and custom scripts when used.
- Choose independent manual verse and intro ranges, including negative beat offsets from the end to trim trailing silence.
- Rebuild the arrangement script automatically when its settings change, using one global tempo and transposition. Export saves the project and can replace a previously generated MIDI after confirmation.

## 0.1.0

- Initial .NET port with a shared MIDI arrangement engine, CLI, and Avalonia desktop application.
- Source and arrangement playback, script editing, MIDI export, and note and chord reports.
- Beat-based slicing, repeats, rests, chord holds, tempo changes, and transposition.
