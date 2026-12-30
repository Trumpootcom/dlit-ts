# Desktop Liturgist (dlit_ts) Design

## Purpose

Desktop Liturgist is a portable church service planning application based on the Liturgist implementation in `template_ts`. It runs from a USB thumb drive, maintains a hymnal collection and service history, prepares MIDI playlists for a Yamaha CLP piano, and exports sheet music for distribution.

Desktop Liturgist is planned as a suite of compiled .NET desktop tools. The existing `dnd-ts` tools are a reference for file-based libraries, packaging, and desktop application organization.

## Desktop tools

The tools share the portable hymnal library and application database.

### Service builder

- Browse and select MIDI and sheet music resources from the hymnals.
- Assemble an ordered service, using a saved service template when appropriate.
- Save the service definition and generate its MIDI playlist and sheet music export.

### MIDI editor

- Open and edit MIDI files to prepare arrangements for church services and playback on the Yamaha CLP.
- Add prepared MIDI resources to the appropriate hymn in the hymnal library.

The first tool is SweetMidiToolSuite (SMTS), a .NET port of the Python MIDI arrangement application in `../PythonProjects/Midi`. It uses a shared core for beat-based scripting, MIDI playback, analysis, and export, with CLI and Avalonia desktop entry points. See [SMTS documentation](tools/smts/README.md).

SMTS also provides a read-only sheet music view for source and arranged MIDI. The shared core generates quantized MusicXML, and the desktop score viewer renders treble and bass staves offline using AlphaTab.

### Image editor

- Import and manipulate sheet music images to prepare them for service exports.
- Add prepared image resources to the appropriate hymn in the hymnal library.

The MIDI and image editors may be combined into a single resource editor application with separate MIDI and image tabs. The service builder and resource editors use the same hymnal catalog and resource folders.

## PC and thumb drive layout

```text
LITURGIST/
  RunLitTS.bat
  RunSMTS.bat
  APP/
    LitTS/
      litts.exe
    SMTS/
      Smts.Desktop.exe
    DATA/
      email.json
      hymn_usage.json
      services.json
      services.json.bak
      templates.json
      SONGS/
        hymn-arrangement.json
    LIBRARY/
      GloryToGod/
        index.json
      HymnsOfFaith/
      PresbyterianHymnal/
      WhiteFolder/
      Liturgy/
      Template/
    EXPORT/
      2027_01_03_img/
  2027_01_03/
    01 song.mid
    03 song.mid
  OLD/
    2026_12_24/
```

On both PC and thumb drive, `RunLitTS.bat` and `RunSMTS.bat` start the compiled applications relative to the launchers. Source code, Git files, documentation and migration archives stay on the PC.

### Building and updating

- Close the tool being updated. On the development PC, use the .NET 10 SDK and run `tools\litts\PublishLitTS.bat` or `tools\smts\PublishSMTS.bat`. Each builds a self-contained Windows x64 release directly into its own application folder. Rebuild after source changes to update the root launcher’s executable.
- To run directly from source, use `tools\litts\RunLitTS.bat` or `tools\smts\RunSMTS.bat`. Both use the same working folders as the compiled apps.
- For a new drive, copy the two root launchers, `APP/` and `OLD/`, along with any current dated playlists. For software updates, copy only the launchers and the updated `APP/LitTS/` or `APP/SMTS/` program folders. Keep working data, library resources, exports and playlists on the destination. Changes to working files on separate drives do not synchronize automatically.
- The LitTS build includes the Google desktop client when `tools/litts/gmail-client.json` is present. Gmail authorization is stored per Windows user on each computer.

## Application and database

- `APP/` contains the compiled desktop tools, their runtime, and application resources. The executable and launcher names in the directory example are provisional.
- Application settings, saved service definitions, and reusable service templates are stored as JSON in `APP/DATA/`.
- SMTS song arrangement projects are stored in `APP/DATA/SONGS/`, named after their output MIDI. They retain original and output MIDI references, manual intro and verse ranges, repeat count, global tempo, transposition, and an optional custom script. References inside the portable installation are relative to the project so the USB drive letter can change.
- The application resolves the portable directory paths relative to its own location so the USB drive letter can change.

## Hymnals

- Each book in `APP/LIBRARY/` keeps its catalog, MIDI files and images together.
- Each hymnal's catalog is stored in an `index.json` within its folder, following the existing `template_ts` convention.
- Hymnal resources can be maintained independently of application releases.

## Service playlists

- One-time migration: moved all 64 dated folders from `SERVICES/` into `OLD/`, preserving their names and contents. The obsolete `SERVICES/template/` was removed separately. The `Template` library book remains in use.
- Every export, including email and re-export of an archived date, writes the MIDI playlist to `YYYY_MM_DD/` at the root. The user manually moves used playlists to `OLD/`. LitTS never scans or updates the archive.
- MIDI filenames use the worship position and a space, such as `01 song.mid`. Positions without MIDI leave gaps.
- `APP/DATA/services.json` stores the latest saved state of each service in a version 1 document with a `services` array. LitTS updates by ID, allows one service per date and uses the order of `items` for the MIDI playlist.
- Saving replaces the validated file and retains the previous version as `services.json.bak`. Close LitTS before restoring a backup. The original dated files under `APP/DATA/SERVICES/` are migration backups only. Undo and redo are session-only.
- `APP/DATA/templates.json` holds a version 1 document with a `templates` array. Each template has a unique ID and name. New services copy its ordered items and service name and get their own date and ID. The original files in `APP/DATA/TEMPLATES/` are migration backups only.

## Exports

- Sheet music goes in `APP/EXPORT/YYYY_MM_DD_img/`. Email packages both dated folders in `APP/EXPORT/YYYY_MM_DD_liturgy.zip` and removes the ZIP after Gmail confirms the send.

## Open design details

- Desktop framework and project organization. Avalonia and a shared .NET core are candidates based on `dnd-ts`.
- Whether the MIDI and image editors are separate applications or tabs in a combined resource editor, and the specific editing features each requires.
- Exact JSON schemas and migration from the existing Liturgist service and hymnal data.
- Filename conventions for multiple services on a single date.
- Image and MIDI selection when a hymn has multiple resources.
