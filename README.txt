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
- Inspect the item currently hovered in the inventory or stash, including its base ID, rarity, actual implicit/explicit/enchant modifier names, and rolled values. Ground items are also supported through GameHelper2's mouse-over entity.
- Compare live modifier names with ExileData IDs/names when an exact match exists; ambiguous or unmatched names remain visible as raw GameHelper2 data rather than being guessed.
- Search explicit and implicit modifiers independently by text/ID, stat IDs, and groups.
- Filter explicit and implicit pools independently by generation type and domain.
- Filter explicit pool entries by required level.
- Compare explicit and implicit modifier availability between two bases.
- Search modifier availability across every imported base and item class, including
  whether each match is an explicit pool entry, a base implicit, or both.
- Experimental: search imported bases for combinations of modifier requirements. This is
  theoretical availability search, not actual-item inspection or crafting prediction.
- Save, update, load, and delete named search profiles. Profiles preserve the selected
  item class/base, explicit and implicit filters, and multi-modifier combination criteria
  including whether explicit pools and/or base implicits are searched.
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

This is currently a data browser and modifier-availability analysis foundation, not yet a
complete in-game item-highlighting/profile engine. Combination search checks that distinct
modifier definitions are present in the selected sources; it does not yet model affix-slot
limits, spawn weights, level-specific availability, or mutual-exclusion rules. ExileData's exported data and joins determine what can
be discovered; heuristic tablet/Waystone matching is intended to expose candidates and
coverage gaps rather than assert game semantics.


## Stash tab catalogue

See `STASH_TAB_CATALOG.md` for the user-provided preliminary catalogue. Runtime matching currently uses normalized display names only; this is not claimed to be an internal game type identifier. Expected panel counts are metadata for cross-checking discovery and do not fabricate or suppress detected panel paths.
