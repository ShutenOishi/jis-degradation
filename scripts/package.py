"""Create release archives from tested Windows outputs. Run in a fresh checkout."""
import hashlib
import json
import os
from pathlib import Path
import re
import shutil
import subprocess as sp
import sys
import tempfile
from datetime import datetime, timezone
import uuid
import xml.etree.ElementTree as ET
from zipfile import ZipFile, ZIP_DEFLATED

from smoke import APP, CLI, ROOT

DIST = ROOT / "dist"
STAGE = ROOT / "stage"
VERSION = ET.parse(ROOT / "Directory.Build.props").findtext(".//Version")
PREFIX = "jis-degradation-" + VERSION + "-"
PACKAGE = f"JisDegradation.Core.{VERSION}.nupkg"
TFMS = ("net48", "netstandard2.0", "net10.0")
RUNTIME = "10.0.16"
HOWTO_JA = "HowToUse.ja.txt"
HOWTO_EN = "HowToUse.en.txt"
HOWTO = (HOWTO_JA, HOWTO_EN)
HOWTO_COMMANDS = (
    "convert", "convert-text", "scan", "validate-map", "filter-map",
    "merge-map", "diff-map", "inspect-char", "export-map", "export-charset",
    "profile", "completion", "version", "help",
)


def verify_howtouse(folder=ROOT):
    if not __debug__:
        sys.exit("Assertions required")
    assert all(name.isascii() for name in HOWTO)
    sections = {}
    for name in HOWTO:
        path = folder / name
        assert path.is_file(), f"Missing {path}"
        raw = path.read_bytes()
        assert raw.startswith(b"\xef\xbb\xbf"), f"{name} must be UTF-8 with BOM"
        assert b"\x00" not in raw, f"{name} contains NUL byte"
        assert b"\r\n" in raw and b"\n" not in raw.replace(b"\r\n", b""), f"{name} must use CRLF line endings"
        text = raw.decode("utf-8-sig")
        header_label = "対象バージョン:" if name == HOWTO_JA else "Target version:"
        assert f"{header_label} v{VERSION}\r\n" in text, f"{name} header version mismatch (expected v{VERSION})"
        other = HOWTO_EN if name == HOWTO_JA else HOWTO_JA
        assert other in text, f"{name} must reference {other}"
        for pattern in (
            r"jis-degradation-(\d+\.\d+\.\d+)-",
            r"JisDegradation\.Core\.(\d+\.\d+\.\d+)\.nupkg",
            r"releases/tag/v(\d+\.\d+\.\d+)",
            r"tree/v(\d+\.\d+\.\d+)/docs",
            r"KNOWN_LIMITATIONS\.md[^\r\n]*v(\d+\.\d+\.\d+)",
        ):
            found = re.findall(pattern, text)
            assert found, f"{name} missing expected version reference for {pattern}"
            assert set(found) == {VERSION}, f"{name} stale version in {pattern}: {found} != {VERSION}"
        for cmd in HOWTO_COMMANDS:
            assert re.search(rf"(?<![A-Za-z0-9-]){re.escape(cmd)}(?![A-Za-z0-9-])", text), (
                f"{name} missing CLI command: {cmd}"
            )
        secs = re.findall(r"^\[(\d+)\] ", text, flags=re.MULTILINE)
        assert secs == [str(i) for i in range(1, len(secs) + 1)] and len(secs) >= 8, (
            f"{name} invalid section numbering: {secs}"
        )
        sections[name] = secs
    assert sections[HOWTO_JA] == sections[HOWTO_EN], (
        f"Section mismatch: {sections}"
    )


def digest(path):
    with path.open("rb") as f:
        return hash_stream(f)


def hash_stream(stream):
    h = hashlib.sha256()
    for block in iter(lambda: stream.read(1048576), b""):
        h.update(block)
    return h.hexdigest()


def library_paths():
    for tfm in TFMS:
        for lib in ("JisDegradation.Core", "JisDegradation.Reporting"):
            if tfm == "netstandard2.0" and lib.endswith("Reporting"):
                continue
            for ext in (".dll", ".xml"):
                yield f"lib/{tfm}/{lib}{ext}", ROOT / "src" / lib / "bin/Release" / tfm / (lib + ext)


def sdk_check():
    # Keep the consumer independent of the repository's props, projects and NuGet cache.
    with tempfile.TemporaryDirectory() as temp:
        target = Path(temp)
        with ZipFile(DIST / (PREFIX + "sdk.zip")) as z:
            for name in z.namelist():
                if name.startswith(("samples/Consumer/", "lib/")):
                    z.extract(name, target)
        shutil.copy(ROOT / "global.json", target)
        for tfm in TFMS:
            if tfm == "net48" and os.name != "nt":
                continue
            host = "net10.0" if tfm == "netstandard2.0" else tfm
            for package in ([False] if tfm == "netstandard2.0" else [False, True]):
                project = target / "samples/Consumer"
                # A separate build tree ensures the direct reference cannot mask a missing package.
                build = target / (tfm + str(package)) / "Consumer"
                shutil.copytree(project, build)
                params = [f"-p:TargetFrameworks={host}", f"-p:LibraryTarget={tfm}",
                          "-p:UsePackage=" + str(package).lower(), "-p:RestoreSources=" + str(DIST),
                          "-p:RestorePackagesPath=" + str(target / "packages")]
                sp.run(["dotnet", "build", "-c", "Release", "-warnaserror", *params], cwd=build, check=True)
                program = build / "bin/Release" / host / "Consumer"
                cmd = [program.with_suffix(".exe")] if host == "net48" else ["dotnet", program.with_suffix(".dll")]
                sp.run(cmd, cwd=build, check=True)
                assert digest(program.parent / "JisDegradation.Core.dll") == digest(
                    target / "lib" / tfm / "JisDegradation.Core.dll")


def sbom():
    components, deps = [], []

    def add(ref, name, kind, ver, needs=(), file=None, license_id=None):
        component = {"bom-ref": ref, "name": name, "type": kind, "version": ver}
        if file:
            component["hashes"] = [{"alg": "SHA-256", "content": digest(file)}]
        if license_id:
            if " AND " in license_id or " OR " in license_id:
                component["licenses"] = [{"expression": license_id}]
            else:
                component["licenses"] = [{"license": {"id": license_id}}]
        components.append(component)
        deps.append({"ref": ref, "dependsOn": list(needs)})

    add("framework", ".NET Framework (OS prerequisite)", "framework", "4.8")
    add("runtime", "Microsoft.NETCore.App.Runtime.NativeAOT.win-x64", "framework", RUNTIME, license_id="MIT")
    components[-1]["purl"] = "pkg:nuget/Microsoft.NETCore.App.Runtime.NativeAOT.win-x64@" + RUNTIME
    add("font", "BIZ UDGothic Regular", "file", "1.05", file=ROOT / "fonts/Report.ttf", license_id="OFL-1.1")
    add("map", "MJ Degradation Map 1.2.0", "file", "1.2.0", file=ROOT / "data/mappings/mj-degradation-1.2.0.csv", license_id="CC-BY-SA-2.1-JP")
    sources = json.loads((ROOT / "data/charsets/manifest.json").read_text("utf8"))["sources"]
    for src in sources:
        add(src["file"], src["name"], "file", src["retrievedUtc"], file=ROOT / "data/upstream" / src["file"])
        components[-1]["licenses"] = [{"license": {"name": src["license"]}}]
    add("core", "JisDegradation.Core", "library", VERSION, ["map"] + [s["file"] for s in sources], DIST / PACKAGE, license_id="MIT AND CC-BY-SA-2.1-JP")
    add("report", "JisDegradation.Reporting", "library", VERSION, ["core", "font"], license_id="MIT AND OFL-1.1")
    add("commands", "JisDegradation.CommandLine", "library", VERSION, ["core", "report"], license_id="MIT AND CC-BY-SA-2.1-JP AND OFL-1.1")
    add("app", APP, "application", VERSION, ["framework", "commands"], DIST / APP, license_id="MIT AND CC-BY-SA-2.1-JP AND OFL-1.1")
    add("cli", CLI, "application", VERSION, ["runtime", "commands"], DIST / CLI, license_id="MIT AND CC-BY-SA-2.1-JP AND OFL-1.1")
    add("sdk", "SDK net48, netstandard2.0, net10.0", "library", VERSION, ["core", "report"], license_id="MIT AND CC-BY-SA-2.1-JP AND OFL-1.1")
    add("windows-pack", PREFIX + "windows.zip", "application", VERSION, ["app", "cli", "map"], DIST / (PREFIX + "windows.zip"), license_id="MIT AND CC-BY-SA-2.1-JP AND OFL-1.1")
    add("cli-pack", PREFIX + "cli-win-x64.zip", "application", VERSION, ["cli", "map"], DIST / (PREFIX + "cli-win-x64.zip"), license_id="MIT AND CC-BY-SA-2.1-JP AND OFL-1.1")
    add("sdk-pack", PREFIX + "sdk.zip", "library", VERSION, ["sdk"], DIST / (PREFIX + "sdk.zip"), license_id="MIT AND CC-BY-SA-2.1-JP AND OFL-1.1")
    add("charsets-pack", PREFIX + "character-sets.zip", "data", VERSION, [s["file"] for s in sources], DIST / (PREFIX + "character-sets.zip"), license_id="MIT")
    add("sample-mappings-pack", PREFIX + "sample-mappings.zip", "data", VERSION, ["map"], DIST / (PREFIX + "sample-mappings.zip"), license_id="MIT AND CC-BY-SA-2.1-JP")
    add("mj-map-pack", PREFIX + "mj-map.zip", "data", VERSION, ["map"], DIST / (PREFIX + "mj-map.zip"), license_id="MIT AND CC-BY-SA-2.1-JP")
    serial = "urn:uuid:" + str(uuid.uuid5(uuid.NAMESPACE_URL, f"https://github.com/ShutenOishi/jis-degradation/releases/tag/v{VERSION}"))
    metadata = {
        "timestamp": datetime.now(timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ"),
        "tools": {"components": [{"type": "application", "group": "ShutenOishi", "name": "scripts/package.py", "version": VERSION}]},
        "component": {
            "bom-ref": "release",
            "type": "application",
            "name": "jis-degradation",
            "version": VERSION,
            "licenses": [{"expression": "MIT AND CC-BY-SA-2.1-JP AND OFL-1.1"}],
        },
    }
    return dict(bomFormat="CycloneDX", specVersion="1.5", serialNumber=serial, version=1, metadata=metadata, components=components, dependencies=deps)


def package():
    if not __debug__:
        sys.exit("Assertions required")
    verify_howtouse(ROOT)
    files = dict(library_paths())
    common = {p: ROOT / p for p in ("LICENSE", "README.md", "README.en.md", *HOWTO, "CHANGELOG.md", "THIRD-PARTY-NOTICES.md",
                                     "data/NOTICES.md", "data/sources.json", "data/charsets/manifest.json",
                                     "fonts/OFL.txt", "fonts/NOTICES.md", "licenses/CC-BY-SA-2.1-JP.txt")}
    for folder, mask in [("docs", "*.md"), ("benchmarks", "*.json"), ("licenses", "*.TXT"), ("data/mappings", "*.csv")]:
        for f in (ROOT / folder).glob(mask):
            common[f.relative_to(ROOT).as_posix()] = f
    runtime = Path(os.environ.get("NUGET_PACKAGES", Path.home() / ".nuget/packages"))
    for name in ("LICENSE.TXT", "THIRD-PARTY-NOTICES.TXT"):
        f = ROOT / "licenses" / name
        assert digest(f) == digest(runtime / "microsoft.netcore.app.runtime.nativeaot.win-x64" / RUNTIME / f.name)
    for f in (STAGE / "character-sets").iterdir():
        common["character-sets/" + f.name] = f
    samples = {p: ROOT / p for p in ("samples/input.txt", "samples/convert.ps1")}
    sdk = {p: ROOT / p for p in ("samples/Consumer/Consumer.csproj", "samples/Consumer/Program.cs")}

    def archive(suffix, contents):
        with ZipFile(DIST / (PREFIX + suffix + ".zip"), "x", ZIP_DEFLATED, compresslevel=3) as z:
            for name, file in sorted(contents.items()):
                assert name.isascii(), f"ZIP entry name must be ASCII: {name}"
                z.write(file, name)

    for doc in HOWTO:
        shutil.copyfile(ROOT / doc, DIST / doc)
    extras = {
        "scripts/verify-checksums.ps1": ROOT / "scripts/verify-checksums.ps1",
        "docs/ci/jis-degradation-scan.yml": ROOT / "docs/ci/jis-degradation-scan.yml",
    }
    archive("windows", {**common, **samples, **extras, APP: DIST / APP, CLI: DIST / CLI})
    archive("cli-win-x64", {**common, **samples, **extras, CLI: DIST / CLI})
    archive("sdk", {**common, **sdk, **files})
    archive("character-sets", {n: p for n, p in common.items() if n.startswith("character-sets/") or
                               n in ("LICENSE", "docs/CHARACTER_SETS.md", "docs/DATA_PROVENANCE.md", "data/sources.json", "data/NOTICES.md")})
    archive("sample-mappings", {n: p for n, p in common.items() if n.startswith("data/mappings/") or
                                n in ("LICENSE", "THIRD-PARTY-NOTICES.md",
                                      "licenses/CC-BY-SA-2.1-JP.txt", "docs/MAPPING_FORMAT.md")})
    mj_dir = ROOT / "data/mappings/mj-1.2.0"
    archive("mj-map", {
        "README.txt": mj_dir / "README.txt",
        "mj-degradation-1.2.0.csv": ROOT / "data/mappings/mj-degradation-1.2.0.csv",
        "mj-degradation-1.2.0-raw.csv": mj_dir / "mj-degradation-1.2.0-raw.csv",
        "mj-degradation-1.2.0-metadata.csv": mj_dir / "mj-degradation-1.2.0-metadata.csv",
        "duplicates-report.md": mj_dir / "duplicates-report.md",
        "validation-report.md": mj_dir / "validation-report.md",
        "conflicts.csv": mj_dir / "conflicts.csv",
        "excluded.csv": mj_dir / "excluded.csv",
        "LICENSE": ROOT / "LICENSE",
        "THIRD-PARTY-NOTICES.md": ROOT / "THIRD-PARTY-NOTICES.md",
        "licenses/CC-BY-SA-2.1-JP.txt": ROOT / "licenses/CC-BY-SA-2.1-JP.txt",
    })
    (DIST / "sbom.cdx.json").write_text(json.dumps(sbom(), indent=2, ensure_ascii=False), "utf8")
    with (DIST / "SHA256SUMS.txt").open("x", encoding="ascii", newline="\n") as sums:
        for f in sorted(DIST.iterdir()):
            if f.name != "SHA256SUMS.txt":
                assert f.name.isascii(), f"Release asset name must be ASCII: {f.name}"
                print(digest(f), " " + f.name, file=sums)
    verify(DIST)
    for doc in HOWTO:
        assert digest(DIST / doc) == digest(ROOT / doc), doc
    sdk_check()


def verify(folder):
    if not __debug__:
        sys.exit("Assertions required")
    names = {APP, CLI, PACKAGE, *HOWTO, "sample-report.pdf", "sbom.cdx.json"}
    names.update(PREFIX + s + ".zip" for s in ("windows", "cli-win-x64", "sdk", "character-sets", "sample-mappings", "mj-map"))
    assert all(n.isascii() for n in names)
    sums = (folder / "SHA256SUMS.txt").read_text("ascii").splitlines()
    expected = {s[66:]: s[:64] for s in sums}
    assert len(sums) == len(names) and names == expected.keys()
    assert {p.name for p in folder.iterdir()} == names | {"SHA256SUMS.txt"}
    verify_howtouse(folder)
    libraries = {}
    for name in sorted(names):
        path = folder / name
        assert digest(path) == expected[name], name
        print(name, path.stat().st_size, expected[name])
        if name.endswith(".exe"):
            with path.open("rb") as f:
                f.seek(60)
                f.seek(int.from_bytes(f.read(4), "little"))
                assert f.read(6) == b"PE\0\0d\x86"
        if name.endswith((".zip", ".nupkg")):
            with ZipFile(path) as z:
                assert z.testzip() is None and len(set(z.namelist())) == len(z.namelist())
                members = set(z.namelist())
                assert all(m.isascii() for m in members), f"{name} contains non-ASCII member"
                if name == PACKAGE:
                    assert ET.fromstring(z.read("JisDegradation.Core.nuspec")).findtext(".//{*}version") == VERSION
                    assert {"LICENSE", "NOTICES.md", "THIRD-PARTY-NOTICES.md", "CC-BY-SA-2.1-JP.txt", "data/manifest.json", "README.md"} <= members
                    assert not any(n.endswith(".dll") and not n.endswith("/JisDegradation.Core.dll") for n in members)
                if name == PACKAGE or name.endswith("-sdk.zip"):
                    for lib, _ in library_paths():
                        if name == PACKAGE and "Reporting" in lib:
                            continue
                        h = hashlib.sha256(z.read(lib)).hexdigest()
                        assert libraries.setdefault(lib, h) == h
                if name.endswith("sample-mappings.zip"):
                    assert {
                        "data/mappings/no-header.csv",
                        "data/mappings/mj-degradation-1.2.0.csv",
                        "licenses/CC-BY-SA-2.1-JP.txt",
                        "THIRD-PARTY-NOTICES.md",
                        "docs/MAPPING_FORMAT.md",
                    } <= members
                elif name.endswith("mj-map.zip"):
                    assert {
                        "README.txt",
                        "mj-degradation-1.2.0.csv",
                        "mj-degradation-1.2.0-raw.csv",
                        "mj-degradation-1.2.0-metadata.csv",
                        "duplicates-report.md",
                        "validation-report.md",
                        "conflicts.csv",
                        "excluded.csv",
                        "LICENSE",
                        "THIRD-PARTY-NOTICES.md",
                        "licenses/CC-BY-SA-2.1-JP.txt",
                    } == members
                    assert hashlib.sha256(z.read("mj-degradation-1.2.0.csv")).hexdigest() == digest(ROOT / "data/mappings/mj-degradation-1.2.0.csv")
                elif name != PACKAGE:
                    manifest = json.loads(z.read("character-sets/manifest.json"))
                    assert len(manifest["csvSha256"]) == 16
                    for table, checksum in manifest["csvSha256"].items():
                        with z.open("character-sets/" + table) as csv:
                            assert hash_stream(csv) == checksum
                if name.endswith(("windows.zip", "cli-win-x64.zip", "sdk.zip")):
                    for doc in HOWTO:
                        with z.open(doc) as f:
                            assert hash_stream(f) == expected[doc], (name, doc)
                if name.endswith(("windows.zip", "cli-win-x64.zip")):
                    assert {"scripts/verify-checksums.ps1", "docs/ci/jis-degradation-scan.yml"} <= members, name
                    for exe in ([APP, CLI] if name.endswith("windows.zip") else [CLI]):
                        with z.open(exe) as f:
                            assert hash_stream(f) == expected[exe]
    bom = json.loads((folder / "sbom.cdx.json").read_text("utf8"))
    assert bom.get("serialNumber", "").startswith("urn:uuid:")
    assert "timestamp" in bom.get("metadata", {}) and bom["metadata"].get("component", {}).get("version") == VERSION
    assert isinstance(bom["metadata"].get("tools"), dict) and bom["metadata"]["tools"].get("components")
    comp_map = {c["bom-ref"]: c for c in bom["components"]}
    assert comp_map["core"]["licenses"] == [{"expression": "MIT AND CC-BY-SA-2.1-JP"}]
    refs = {c["bom-ref"] for c in bom["components"]}
    assert {"app", "cli", "runtime", "sdk", "framework", "windows-pack", "cli-pack", "sdk-pack", "charsets-pack", "sample-mappings-pack", "mj-map-pack"} <= refs
    assert all(set(d["dependsOn"]) <= refs for d in bom["dependencies"])


if __name__ == "__main__":
    if len(sys.argv) == 2 and sys.argv[1] == "--check-howtouse":
        verify_howtouse(ROOT)
        print(f"Verified {', '.join(HOWTO)} for v{VERSION}")
    elif len(sys.argv) == 2:
        verify(Path(sys.argv[1]))
    else:
        package()
