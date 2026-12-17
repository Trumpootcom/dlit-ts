# Desktop Liturgist (dlit_ts) Design

## Purpose

Desktop Liturgist is a portable church service planning application based on the Liturgist implementation in `template_ts`. It runs from a USB thumb drive, maintains a hymnal collection and service history, prepares MIDI playlists for a Yamaha CLP piano, and exports sheet music for distribution.

The application is planned as a compiled .NET desktop application. The existing `dnd-ts` tools are a reference for file-based libraries, packaging, and desktop application organization.

## Directory structure

```text
LITURGIST/
  RunLiturgist.bat
  APP/
    Liturgist.exe
    DATA/
      settings.json
      SERVICES/
        2026-10-31.json
      TEMPLATES/
        Sunday Morning.json
  HYMNALS/
    hymnals.json
    GloryToGod/
      index.json
      MIDI/
      IMG/
    HymnsOfFaith/
      index.json
      MIDI/
      IMG/
    PresbyterianHymnal/
    WhiteFolder/
    Liturgy/
    Template/
  SERVICES/
    2026-10-31/
      01-song.mid
      02-song.mid
      03-song.mid
  EXPORT/
    2026-10-31.zip
```

Every hymnal follows the same structure as `GloryToGod` in the example.

## Application and database

- `APP/` contains the compiled application, runtime, and application resources.
- Application settings, saved service definitions, and reusable service templates are stored as JSON in `APP/DATA/`.
- The application resolves the portable directory paths relative to its own location so the USB drive letter can change.
- The launcher is proposed as a convenient entry point at the root of the drive.

## Hymnals

- `HYMNALS/hymnals.json` is the directory of available hymnals.
- Each hymnal has its own folder with `MIDI/` and `IMG/` subfolders for its master MIDI arrangements and sheet music images.
- Each hymnal's catalog is stored in an `index.json` within its folder, following the existing `template_ts` convention.
- Hymnal resources can be maintained independently of application releases.

## Service playlists

- `SERVICES/` is the folder browsed directly on the Yamaha CLP piano.
- Each prepared service has a date-named folder containing only MIDI files.
- MIDI filenames use a numeric prefix to reflect the order of worship, such as `01-song.mid`.
- The saved service definition resides in `APP/DATA/SERVICES/` and is the source for generating the MIDI playlist.

## Exports

- `EXPORT/` contains generated ZIP archives for distributing service sheet music images.
- Images follow the order of the service.
- MIDI inclusion in export archives remains an open decision. The piano's MIDI playlists already reside in `SERVICES/`.

## Open design details

- Desktop framework and project organization. Avalonia and a shared .NET core are candidates based on `dnd-ts`.
- Exact JSON schemas and migration from the existing Liturgist service and hymnal data.
- Filename conventions for multiple services on a single date.
- Image and MIDI selection when a hymn has multiple resources.
