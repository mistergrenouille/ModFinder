#!/usr/bin/env python3
"""Static inspection of POE-2-Assistance managed and native Windows binaries."""
from __future__ import annotations
import hashlib, math, re, struct, subprocess, sys, zipfile
from collections import Counter
from pathlib import Path

import pefile

archive, manifest = Path(sys.argv[1]), Path(sys.argv[2])
upstream_commit = sys.argv[3]
work = Path("research/poe2-assistance/work")
extract, decompiled = work / "extracted", work / "decompiled"
extract.mkdir(parents=True, exist_ok=True)
decompiled.mkdir(parents=True, exist_ok=True)
with zipfile.ZipFile(archive) as zf:
    zf.extractall(extract)
files = sorted(p for p in extract.rglob("*") if p.is_file())
binaries = [p for p in files if p.suffix.lower() in {".dll", ".exe"}]
digest = hashlib.sha256(archive.read_bytes()).hexdigest()

def run(args):
    return subprocess.run(args, text=True, stdout=subprocess.PIPE, stderr=subprocess.STDOUT)

def entropy(data):
    if not data:
        return 0.0
    counts = Counter(data)
    n = len(data)
    return -sum((c / n) * math.log2(c / n) for c in counts.values())

def extract_strings(data, min_len=5):
    found = []
    for match in re.finditer(rb"[\x20-\x7e]{%d,}" % min_len, data):
        found.append(match.group().decode("ascii", errors="replace"))
    for match in re.finditer(rb"(?:[\x20-\x7e]\x00){%d,}" % min_len, data):
        found.append(match.group()[::2].decode("ascii", errors="replace"))
    return found

def mdcell(value):
    return str(value).replace("|", "\\|").replace("\n", " ")[:350]

report = [
    "# POE-2-Assistance binary inspection", "",
    f"- Upstream commit: \`{upstream_commit}\`",
    f"- Archive SHA-256: \`{digest}\`",
    f"- Archive size: {archive.stat().st_size:,} bytes",
    f"- Extracted files: {len(files)}",
    f"- EXE/DLL candidates: {len(binaries)}", "",
    "## Upstream manifest", "", "\`\`\`text",
    manifest.read_text(encoding="utf-8", errors="replace")[:12000].rstrip(),
    "\`\`\`", "", "## Binary inventory", "",
    "| File | Size (bytes) | SHA-256 | PE type | Machine |",
    "|---|---:|---|---|---|"
]

managed = []
native_summaries = []
for path in binaries:
    raw = path.read_bytes()
    file_hash = hashlib.sha256(raw).hexdigest()
    pe = None
    pe_type, machine = "not PE / unknown", "unknown"
    try:
        pe = pefile.PE(data=raw, fast_load=False)
        machine_value = pe.FILE_HEADER.Machine
        machine = {0x14c:"x86", 0x8664:"x64", 0xaa64:"ARM64"}.get(machine_value, hex(machine_value))
        magic = pe.OPTIONAL_HEADER.Magic
        pe_type = "PE32+" if magic == 0x20b else "PE32" if magic == 0x10b else hex(magic)
    except Exception:
        pass
    report.append(f"| \`{path.relative_to(extract).as_posix()}\` | {len(raw):,} | \`{file_hash[:16]}\` | {pe_type} | {machine} |")
    if pe is not None:
        native_summaries.append((path, raw, pe, machine, pe_type))

# Managed assemblies are decompiled separately; native binaries are never executed.
for path, raw, pe, machine, pe_type in native_summaries:
    probe = run(["ilspycmd", "-l", "c", str(path)])
    if probe.returncode == 0:
        managed.append((path, probe.stdout[:10000]))
        out = decompiled / re.sub(r"[^A-Za-z0-9_.-]", "_", path.name)
        run(["ilspycmd", "-p", "-o", str(out), str(path)])

report += ["", "## Managed .NET assemblies", ""]
if managed:
    for path, listing in managed:
        report += [f"### \`{path.relative_to(extract).as_posix()}\`", "\`\`\`text", listing.rstrip(), "\`\`\`"]
else:
    report.append("No managed .NET assemblies were recognized by ILSpy.")

api_terms = re.compile(r"(?i)(OpenProcess|ReadProcessMemory|WriteProcessMemory|NtReadVirtualMemory|VirtualQueryEx|CreateToolhelp32Snapshot|Process32First|Process32Next|GetProcAddress|LoadLibrary|DeviceIoControl|NtQueryInformationProcess|VirtualProtect|CreateRemoteThread)")
string_terms = re.compile(r"(?i)(offset|pointer|pattern|signature|aob|memory|component|atlas|hideout|entity|address|struct|worldarea|poememory|pathofexile|path of exile|readprocessmemory|openprocess|processid|game.exe|client.exe|metadata|baseaddress|module|scanner|wildcard|0x[0-9a-f]{3,})")
report += ["", "## Native PE inspection", ""]
if not native_summaries:
    report.append("No valid Windows PE files were parsed from the EXE/DLL candidates.")
for path, raw, pe, machine, pe_type in native_summaries:
    relative = path.relative_to(extract).as_posix()
    sections = []
    for section in pe.sections:
        name = section.Name.rstrip(b"\x00").decode("ascii", errors="replace")
        data = section.get_data()
        sections.append((name, section.Misc_VirtualSize, section.SizeOfRawData, entropy(data)))
    imports = []
    api_hits = []
    try:
        pe.parse_data_directories(directories=[pefile.DIRECTORY_ENTRY["IMAGE_DIRECTORY_ENTRY_IMPORT"]])
        for entry in getattr(pe, "DIRECTORY_ENTRY_IMPORT", []):
            dll = entry.dll.decode("ascii", errors="replace")
            imports.append(dll)
            for imp in entry.imports:
                if imp.name:
                    name = imp.name.decode("ascii", errors="replace")
                    if api_terms.search(name):
                        api_hits.append(f"{dll}!{name}")
    except Exception:
        pass
    strings = extract_strings(raw)
    matches = [s for s in strings if string_terms.search(s)]
    report += [
        f"### \`{relative}\`",
        f"- Type: {pe_type}, machine: {machine}, image base: \`0x{pe.OPTIONAL_HEADER.ImageBase:X}\`",
        f"- Entry point RVA: \`0x{pe.OPTIONAL_HEADER.AddressOfEntryPoint:X}\`",
        f"- Sections: {len(sections)}, imported DLLs: {len(imports)}, extracted strings: {len(strings)}",
        "", "**Sections and entropy**", "",
        "| Section | Virtual size | Raw size | Shannon entropy (bits) |",
        "|---|---:|---:|---:|"
    ]
    for name, vsize, rawsize, ent in sections:
        report.append(f"| \`{name}\` | {vsize:,} | {rawsize:,} | {ent:.2f} |")
    report += ["", "**Imports of interest**", ""]
    report.extend([f"- \`{x}\`" for x in api_hits[:80]] or ["- No obvious process-memory API imports found in the PE import table."])
    report += ["", "**Memory / PoE / offset-related strings**", ""]
    report.extend([f"- \`{mdcell(x)}\`" for x in matches[:160]] or ["- No matching strings found."])
    if len(matches) > 160:
        report.append(f"- (truncated; {len(matches)-160} additional matching strings omitted)")
    if any(ent > 7.2 for _, _, _, ent in sections):
        report.append("- **Packing/compression clue:** at least one section has entropy above 7.2 bits/byte. This is only a heuristic, not proof of packing.")

report += [
    "", "## Interpretation and limits", "",
    "- PE headers, import tables, section entropy and strings are static indicators; no executable was launched.",
    "- A missing memory API import does not rule out memory access: calls can be dynamically resolved, wrapped, delegated to a driver, or hidden in another module.",
    "- High section entropy can indicate compression, encryption or simply dense binary data; it is not conclusive evidence of packing.",
    "- Static string matches are leads, not confirmed offsets. Any candidate offset must be validated against the game and cross-checked with GH2.",
    "- This report publishes concise findings, not the complete decompiled source.", ""
]
Path("research/poe2-assistance").mkdir(parents=True, exist_ok=True)
Path("research/poe2-assistance/latest.md").write_text("\n".join(report), encoding="utf-8")
analyzer_hash = hashlib.sha256(Path(__file__).read_bytes()).hexdigest()
Path("research/poe2-assistance/latest.sha256").write_text(digest + "\n" + analyzer_hash + "\n", encoding="ascii")
print(f"Inspected {len(files)} files; valid PE binaries: {len(native_summaries)}; managed assemblies: {len(managed)}")
