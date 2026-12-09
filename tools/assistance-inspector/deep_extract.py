#!/usr/bin/env python3
"""Extract embedded PE resources/overlays and inspect them without executing binaries."""
from __future__ import annotations
import hashlib, json, re, struct, sys, zipfile
from pathlib import Path
import pefile

root = Path("research/poe2-assistance/work/extracted")
out = Path("research/poe2-assistance/work/deep")
out.mkdir(parents=True, exist_ok=True)
report = ["# Deep extraction findings", "", "Static extraction only; no executable is launched.", ""]
targets = re.compile(rb"(?i)(PoeMemory|MemoryReader|AobScanner|AobPatterns|AtlasNodePattern|GameStatesPattern|ScanForResolvedAddresses|remoteOffsetsSynced|atlasNodePatterns|offset|signature|pattern)")
found_files = []

def save_blob(label, data):
    digest = hashlib.sha256(data).hexdigest()
    safe = re.sub(r"[^A-Za-z0-9_.-]+", "_", label)[:100]
    path = out / f"{safe}_{digest[:12]}.bin"
    path.write_bytes(data)
    found_files.append((label, path, data))
    return path

for pe_path in sorted(root.rglob("*")):
    if not pe_path.is_file() or pe_path.suffix.lower() not in {".exe", ".dll"}:
        continue
    raw = pe_path.read_bytes()
    try:
        pe = pefile.PE(data=raw, fast_load=False)
    except Exception:
        continue
    rel = pe_path.relative_to(root).as_posix()
    report += [f"## {rel}", ""]
    # CLR header presence is a reliable indicator that the PE advertises a .NET runtime header.
    clr = pe.OPTIONAL_HEADER.DATA_DIRECTORY[14]
    report.append(f"- CLR directory: {'present' if clr.VirtualAddress and clr.Size else 'absent'}")
    # Extract PE resources recursively.
    resource_count = 0
    if hasattr(pe, "DIRECTORY_ENTRY_RESOURCE"):
        def walk(entries, prefix):
            nonlocal_dummy = None
            global resource_count
            for entry in entries:
                name = str(entry.name) if entry.name is not None else str(entry.id)
                label = prefix + "/" + name
                if hasattr(entry, "directory"):
                    walk(entry.directory.entries, label)
                elif hasattr(entry, "data"):
                    size = entry.data.struct.Size
                    if 0 < size <= 64 * 1024 * 1024:
                        blob = pe.get_data(entry.data.struct.OffsetToData, size)
                        save_blob(f"{rel}_resource_{label}", blob)
                        resource_count += 1
        walk(pe.DIRECTORY_ENTRY_RESOURCE.entries, "resource")
    report.append(f"- Extracted resource blobs: {resource_count}")
    # Extract any overlay appended after the last PE section.
    try:
        overlay = pe.get_overlay()
    except Exception:
        overlay = None
    if overlay:
        save_blob(f"{rel}_overlay", overlay)
        report.append(f"- Overlay extracted: {len(overlay):,} bytes")
    else:
        report.append("- No PE overlay detected")
    # Search the raw image for embedded PE and archive signatures.
    markers = []
    for sig, label in [(b"MZ", "possible_embedded_PE"), (b"PK\\x03\\x04", "ZIP_local_header"),
                       (b"7z\\xbc\\xaf\\x27\\x1c", "7z_header"), (b"\\x1f\\x8b", "GZIP_header")]:
        positions = [m.start() for m in re.finditer(re.escape(sig), raw)]
        if positions:
            markers.append(f"{label}: {len(positions)} occurrence(s), first offsets " +
                           ", ".join(hex(x) for x in positions[:12]))
    report.extend([f"- {m}" for m in markers] or ["- No embedded PE/archive magic signatures found"])
    # Preserve candidate strings with their file offsets for targeted manual inspection.
    matches = []
    for m in re.finditer(rb"[ -~]{5,}", raw):
        if targets.search(m.group()):
            matches.append((m.start(), m.group()[:240].decode("ascii", "replace")))
    for m in re.finditer(rb"(?:[ -~]\\x00){5,}", raw):
        s = m.group()[::2]
        if targets.search(s):
            matches.append((m.start(), s[:240].decode("ascii", "replace")))
    if matches:
        report += ["- Targeted strings (file offsets):"]
        report.extend([f"  - `0x{pos:X}`: `{text.replace(chr(96), chr(39))}`" for pos, text in matches[:100]])
    else:
        report.append("- No targeted strings found in this image")
    report.append("")

report += ["## Extracted blob inventory", ""]
for label, path, data in found_files:
    report.append(f"- `{path.as_posix()}` — {len(data):,} bytes — SHA-256 `{hashlib.sha256(data).hexdigest()}`")
    # Identify nested archives without extracting untrusted paths automatically.
    if data.startswith(b"PK\\x03\\x04"):
        try:
            with zipfile.ZipFile(path) as z:
                report.append(f"  - ZIP entries: {len(z.infolist())}; names: " +
                              ", ".join(i.filename for i in z.infolist()[:30]))
        except Exception:
            report.append("  - ZIP signature present but archive parsing failed")
report += ["", "## Interpretation", "",
           "- Resource/overlay extraction is a lead-generation step, not proof that a blob contains offsets.",
           "- File offsets reported above are offsets within the on-disk PE image, not runtime addresses or GH2 offsets.",
           "- AOB candidates still require recovering the actual byte patterns and validating their matches against the target game build.",
           "- Extracted blobs are kept as workflow-local files; this report contains metadata and selected strings only.", ""]
Path("research/poe2-assistance/deep-extraction.md").write_text("\n".join(report), encoding="utf-8")
print(f"Deep extraction inspected PE files and extracted {len(found_files)} resource/overlay blobs.")
