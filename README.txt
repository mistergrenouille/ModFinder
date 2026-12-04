# ModFinder — PoE2 ExileData browser

ModFinder imports the published ExileData dataset and provides an in-plugin browser for
PoE2 item bases, explicit modifier pools, and base implicit modifiers.

## Data import

- Reads ExileData's published index and selects the latest published PoE2 dataset.
- Downloads the dataset ZIP and verifies the published byte count and SHA-256.
- Extracts base items, item classes, modifiers, modifier pools, stats, tags, tag details,
  keywords, stat translations, and stat value handlers.
- Joins base items to item classes and resolves explicit pools using the dataset's
  item-class and base-tag keys.
- Keeps explicit modifier pools separate from base implicit modifier references.
- Retains raw JSON for data inspection and stat rendering.
- Uses a local cache; invalid or incomplete newest cache entries are skipped in favour
  of older valid entries. New imports are validated before being committed to cache.
- Loads/imports asynchronously so the settings UI remains responsive.

## Browser

- Browse bases by item class, then select an individual base.
- Search explicit and implicit modifiers independently by text/ID, stat IDs, and groups.
- Filter explicit and implicit pools independently by generation type and domain.
- Filter explicit pool entries by required level.
- Compare explicit and implicit modifier availability between two bases.
- Search modifier availability across every imported base and item class, including
  whether each match is an explicit pool entry, a base implicit, or both.
- Save, update, load, and delete named search profiles. Profiles preserve the selected
  item class/base plus explicit and implicit text, stat-ID, group, generation, domain,
  match-all, and explicit required-level criteria.
- Render translated stat descriptions where ExileData provides the required data;
  unresolved translations and modifier IDs remain visible for diagnosis.
- Discover tablet-like and Waystone-like candidates heuristically from the imported
  item-class names, IDs, and tags. These are diagnostics, not hard-coded item lists.

## Build

Search profiles are persisted in `Plugins/ModFinder/config/settings.json` beside the
plugin DLL. The settings file is created on first profile save; the plugin remains usable
without any saved profiles.

The GitHub Actions workflow builds against GameHelper v1.5.11 with .NET 10 and uploads
the compiled plugin DLL as a workflow artifact. Pushes to `main` and `feature/**`
branches and pull requests targeting `main` trigger the build; manual dispatch is
also available.

## Scope and limitations

This is currently a data browser and diagnostic foundation, not yet a complete in-game
item-highlighting/profile engine. ExileData's exported data and joins determine what can
be discovered; heuristic tablet/Waystone matching is intended to expose candidates and
coverage gaps rather than assert game semantics.
