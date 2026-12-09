#!/usr/bin/env python3
"""Inspect the public POE-2-Assistance distribution for managed assemblies and offset clues."""
from __future__ import annotations
import hashlib, re, subprocess, sys, zipfile
from pathlib import Path

archive, manifest = Path(sys.argv[1]), Path(sys.argv[2])
upstream_commit = sys.argv[3]
work = Path("research/poe2-assistance/work")
extract, decompiled = work / "extracted", work / "decompiled"
extract.mkdir(parents=True, exist_ok=True)
decompiled.mkdir(parents=True, exist_ok=True)
with zipfile.ZipFile(archive) as zf:
    zf.extractall(extract)
files = sorted(p for p in extract.rglob("*") if p.is_file())
assemblies = [p for p in files if p.suffix.lower() in {".dll", ".exe"}]
digest = hashlib.sha256(archive.read_bytes()).hexdigest()

def run(args):
    return subprocess.run(args, text=True, stdout=subprocess.PIPE, stderr=subprocess.STDOUT)

report = [
    "# POE-2-Assistance binary inspection", "",
    f"- Upstream commit: \`{upstream_commit}\`",
    f"- Archive SHA-256: \`{digest}\`",
    f"- Archive size: {archive.stat().st_size:,} bytes",
    f"- Files extracted: {len(files)}",
    f"- DLL/EXE candidates: {len(assemblies)}", "",
    "## Upstream manifest", "", " \`\`\`text".strip(),
    manifest.read_text(encoding="utf-8", errors="replace")[:12000].rstrip(),
    "\`\`\`", "", "## Archive inventory", "",
    "| File | Size (bytes) |", "|---|---:|"
]
for p in files:
    report.append(f"| \`{p.relative_to(extract).as_posix()}\` | {p.stat().st_size:,} |")

managed, class_listing = [], []
for assembly in assemblies:
    probe = run(["ilspycmd", "-l", "c", str(assembly)])
    if probe.returncode == 0:
        managed.append(assembly)
        class_listing.append((assembly, probe.stdout[:12000]))
        out = decompiled / re.sub(r"[^A-Za-z0-9_.-]", "_", assembly.name)
        result = run(["ilspycmd", "-p", "-o", str(out), str(assembly)])
        if result.returncode != 0:
            class_listing.append((assembly, "DECOMPILATION ERROR:\n" + result.stdout[:3000]))

report += ["", "## .NET / managed assembly assessment", ""]
if not managed:
    report.append("No DLL/EXE was successfully recognized by \`ilspycmd\` as a managed .NET assembly. The distribution may be native, packed, or use another format; this is not proof that no offsets are present.")
else:
    report.append(f"\`ilspycmd\` recognized **{len(managed)} managed assembly candidate(s)**:")
    for p in managed:
        report.append(f"- \`{p.relative_to(extract).as_posix()}\`")
    report += ["", "### Type/class listings", ""]
    for p, listing in class_listing:
        report += [f"#### \`{p.name}\`", "\`\`\`text", listing.rstrip()[:12000], "\`\`\`"]

terms = re.compile(r"(?i)\b(offset|pointer|pattern|signature|aob|memory|component|atlas|hideout|entity|address|struct|worldarea|poememory)\b|0x[0-9a-f]{2,}")
matches = []
for p in decompiled.rglob("*.cs"):
    lines = p.read_text(encoding="utf-8", errors="replace").splitlines()
    for n, line in enumerate(lines, 1):
        if terms.search(line):
            matches.append((p.relative_to(decompiled).as_posix(), n, line.strip()))
            if len(matches) >= 500: break
    if len(matches) >= 500: break

report += ["", "## Offset / memory-related source matches", ""]
if matches:
    report.append(f"Showing {len(matches)} matching source lines (maximum 500):")
    report += ["", "| Decompiled file | Line | Match |", "|---|---:|---|"]
    for path, line_no, line in matches:
        safe = line.replace("|", "\\|").replace("\`", "'")[:500]
        report.append(f"| \`{path}\` | {line_no} | \`{safe}\` |")
else:
    report.append("No matching source lines were found in successfully decompiled C# output.")
report += [
    "", "## Interpretation notes", "",
    "- Successful decompilation proves only that the selected assembly is readable as managed .NET; it does not prove that its offsets are static or directly exposed.",
    "- No match is not proof that offsets are absent: values may be generated, encrypted, compressed, native, or resolved dynamically.",
    "- This report deliberately publishes findings and inventory, not the complete decompiled source.", ""
]
Path("research/poe2-assistance").mkdir(parents=True, exist_ok=True)
Path("research/poe2-assistance/latest.md").write_text("\n".join(report), encoding="utf-8")
Path("research/poe2-assistance/latest.sha256").write_text(digest + "\n", encoding="ascii")
print(f"Inspected {len(files)} files; managed assemblies: {len(managed)}; source matches: {len(matches)}")
