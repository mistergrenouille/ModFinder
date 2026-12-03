# ModFinder ExileData importer patch

This patch adds `ExileDataImporter.cs` as a data-only importer/index layer.

## What it does

- Reads ExileData's published `index.json` and selects the latest published PoE2 patch.
- Downloads the dataset ZIP and verifies the byte count and SHA-256 published in the index.
- Extracts `base_items`, `item_classes`, `mods`, `mods_by_base`, `stats`, `tags`, and `tag_details`.
- Builds a base index by joining `base_items.item_class` to `item_classes`, then matching
  `mods_by_base` using the plural item-class name and the exact comma-joined base tags.
- Keeps base implicit modifier IDs separate from the explicit modifier pool.
- Retains raw JSON for bases, modifiers, item classes, stats and tags.
- Does not hard-code Waystone or Tablet item classes; all exported item classes and bases
  are indexed, so newly introduced tablet classes/bases are discovered from the dataset.

## Integration notes

The source is designed for the existing `net10.0-windows` project and uses only BCL APIs.
It intentionally does not modify `ModFinderCore.cs`, `ModFinderSettings.cs`,
`StashScanDiagnostic.cs`, or `.github/workflows/build.yml`.

The next integration step is to add an asynchronous UI action in `ModFinderCore` that calls
`ImportLatestAsync`, displays progress/status, and hands the resulting `ExileDataSnapshot`
to the item-mod search UI.

## Verification limitation

The GitHub App connection returned HTTP 403 (`Resource not accessible by integration`)
when creating a feature branch. Therefore this patch is provided as a local source bundle;
it has not been committed to the repository or built against the GameHelper dependency.
