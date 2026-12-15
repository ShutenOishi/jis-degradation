"""Create release archives from tested Windows outputs. Run in a fresh checkout."""
import hashlib
import json
import os
from pathlib import Path
import re
import shutil
import struct
import subprocess as sp
import sys
import tempfile
import xml.etree.ElementTree as ET
from zipfile import ZipFile, ZipInfo, ZIP_DEFLATED
import zlib

from smoke import APP, CLI, ROOT

DIST = ROOT / "dist"
STAGE = ROOT / "stage"
VERSION = ET.parse(ROOT / "Directory.Build.props").findtext(".//Version")
PREFIX = "jis-degradation-" + VERSION + "-"
PACKAGE = f"JisDegradation.Core.{VERSION}.nupkg"
TFMS = ("net48", "netstandard2.0", "net10.0")
RUNTIME = "10.0.16"
HOWTO_JA = "使い方.txt"
HOWTO_EN = "HowToUse.txt"
HOWTO = (HOWTO_JA, HOWTO_EN)
HOWTO_COMMANDS = (
    "convert", "convert-text", "validate-map", "filter-map",
    "inspect-char", "export-map", "export-charset", "version", "help",
)


def verify_howtouse(folder=ROOT):
    if not __debug__:
        sys.exit("Assertions required")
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


def write_zip_entry(z, file_path, arcname, create_system=None):
    if arcname.isascii():
        z.write(file_path, arcname)
        return
    zi = ZipInfo.from_file(file_path, arcname)
    zi.compress_type = ZIP_DEFLATED
    if create_system is not None:
        zi.create_system = create_system
    utf8_name = arcname.encode("utf-8")
    payload = b"\x01" + struct.pack("<I", zlib.crc32(utf8_name) & 0xFFFFFFFF) + utf8_name
    zi.extra += struct.pack("<HH", 0x7075, len(payload)) + payload
    z.writestr(zi, file_path.read_bytes(), compress_type=ZIP_DEFLATED, compresslevel=3)


def verify_zip_utf8_member(zip_path, z, member_name, expected_sha256=None):
    info = z.getinfo(member_name)
    if not member_name.isascii():
        assert info.flag_bits & 0x800, f"{zip_path.name}: {member_name} missing UTF-8 flag in central directory"
        expected_raw_name = member_name.encode("utf-8")
        expected_7075 = b"\x01" + struct.pack("<I", zlib.crc32(expected_raw_name) & 0xFFFFFFFF) + expected_raw_name
        expected_extra = struct.pack("<HH", 0x7075, len(expected_7075)) + expected_7075
        assert expected_extra in info.extra, f"{zip_path.name}: {member_name} missing 0x7075 Unicode Path extra field"
        with zip_path.open("rb") as raw:
            raw.seek(info.header_offset)
            sig, _, flags, _, _, _, _, _, _, name_len, _ = struct.unpack("<4sHHHHHIIIHH", raw.read(30))
            assert sig == b"PK\x03\x04", (zip_path.name, member_name, sig)
            assert flags & 0x800, f"{zip_path.name}: {member_name} missing UTF-8 flag in local file header"
            raw_name = raw.read(name_len)
            assert raw_name == expected_raw_name, (zip_path.name, member_name, raw_name)
    with z.open(info) as f:
        actual = hash_stream(f)
    if expected_sha256 is not None:
        assert actual == expected_sha256, (zip_path.name, member_name)
    return actual


def verify_zip_extraction(zip_path, expected_hashes, test_shell=False):
    def check_dir(extracted_dir, label):
        names = set(os.listdir(extracted_dir))
        for doc, expected_hash in expected_hashes.items():
            assert doc in names, f"{label} ({zip_path.name}): {doc!r} missing from {sorted(names)}"
            assert digest(extracted_dir / doc) == expected_hash, f"{label} ({zip_path.name}): hash mismatch for {doc}"

    with tempfile.TemporaryDirectory() as temp:
        base = Path(temp)
        py_out = base / "py"
        with ZipFile(zip_path) as z:
            z.extractall(py_out)
        check_dir(py_out, "python zipfile")

        if os.name == "nt":
            ps51_env = {k: v for k, v in os.environ.items() if k.upper() != "PSMODULEPATH"}
            ps51_env.update(JIS_ZIP=str(zip_path), JIS_OUT=str(base / "ps51"))
            sp.run(
                ["powershell.exe", "-NoProfile", "-NonInteractive", "-Command",
                 "$ErrorActionPreference='Stop'; Expand-Archive -LiteralPath $env:JIS_ZIP -DestinationPath $env:JIS_OUT -Force"],
                env=ps51_env,
                check=True,
                timeout=60,
            )
            check_dir(base / "ps51", "Windows PowerShell 5.1 Expand-Archive")

            if shutil.which("pwsh"):
                pwsh_out = base / "pwsh"
                sp.run(
                    ["pwsh", "-NoProfile", "-NonInteractive", "-Command",
                     "$ErrorActionPreference='Stop'; Expand-Archive -LiteralPath $env:JIS_ZIP -DestinationPath $env:JIS_OUT -Force"],
                    env=dict(os.environ, JIS_ZIP=str(zip_path), JIS_OUT=str(pwsh_out)),
                    check=True,
                    timeout=60,
                )
                check_dir(pwsh_out, "PowerShell 7 Expand-Archive")

            if test_shell:
                shell_out = base / "shell"
                shell_out.mkdir()
                shell_env = {k: v for k, v in os.environ.items() if k.upper() != "PSMODULEPATH"}
                shell_env.update(JIS_ZIP=str(zip_path), JIS_OUT=str(shell_out))
                sp.run(
                    ["powershell.exe", "-NoProfile", "-NonInteractive", "-Command", """
                        $ErrorActionPreference = 'Stop'
                        $shell = New-Object -ComObject Shell.Application
                        $zipNs = $shell.NameSpace($env:JIS_ZIP)
                        if ($null -eq $zipNs) { throw 'Shell.Application could not open ZIP' }
                        $items = $zipNs.Items()
                        $destNs = $shell.NameSpace($env:JIS_OUT)
                        if ($null -eq $destNs) { throw 'Shell.Application could not open output dir' }
                        $destNs.CopyHere($items, 0x14)
                        $deadline = (Get-Date).AddSeconds(20)
                        while ((Get-Date) -lt $deadline) {
                            $files = @(Get-ChildItem -LiteralPath $env:JIS_OUT -File)
                            if ($files.Count -ge $items.Count -and ($files | Where-Object { $_.Length -eq 0 }).Count -eq 0) {
                                Start-Sleep -Milliseconds 200
                                break
                            }
                            Start-Sleep -Milliseconds 100
                        }
                    """],
                    env=shell_env,
                    check=True,
                    timeout=60,
                )
                check_dir(shell_out, "Windows Explorer Shell.Application")
        else:
            if shutil.which("unzip"):
                uz_out = base / "unzip"
                uz_out.mkdir()
                sp.run(["unzip", "-q", str(zip_path), "-d", str(uz_out)], check=True, timeout=60)
                check_dir(uz_out, "unzip")


def verify_howtouse_zip_roundtrip(folder=ROOT):
    with tempfile.TemporaryDirectory() as temp:
        sample_zip = Path(temp) / (PREFIX + "howtouse.zip")
        expected_hashes = {doc: digest(folder / doc) for doc in HOWTO}
        with ZipFile(sample_zip, "x", ZIP_DEFLATED, compresslevel=3) as z:
            for doc in sorted(HOWTO):
                # Force create_system=0 to also exercise Windows-created ZIP extraction under Linux unzip.
                write_zip_entry(z, folder / doc, doc, create_system=0)
        with ZipFile(sample_zip) as z:
            for doc in HOWTO:
                verify_zip_utf8_member(sample_zip, z, doc, expected_hashes[doc])
        verify_zip_extraction(sample_zip, expected_hashes, test_shell=True)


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
            component["licenses"] = [{"license": {"id": license_id}}]
        components.append(component)
        deps.append({"ref": ref, "dependsOn": list(needs)})

    add("framework", ".NET Framework (OS prerequisite)", "framework", "4.8")
    add("runtime", "Microsoft.NETCore.App.Runtime.NativeAOT.win-x64", "framework", RUNTIME, license_id="MIT")
    components[-1]["purl"] = "pkg:nuget/Microsoft.NETCore.App.Runtime.NativeAOT.win-x64@" + RUNTIME
    add("font", "BIZ UDGothic Regular", "file", "1.05", file=ROOT / "fonts/Report.ttf", license_id="OFL-1.1")
    add("map", "Builtin sample", "file", "1", file=ROOT / "data/mappings/builtin.csv", license_id="MIT")
    sources = json.loads((ROOT / "data/charsets/manifest.json").read_text("utf8"))["sources"]
    for src in sources:
        add(src["file"], src["name"], "file", src["retrievedUtc"], file=ROOT / "data/upstream" / src["file"])
        components[-1]["licenses"] = [{"license": {"name": src["license"]}}]
    add("core", "JisDegradation.Core", "library", VERSION, ["map"] + [s["file"] for s in sources], DIST / PACKAGE)
    add("report", "JisDegradation.Reporting", "library", VERSION, ["core", "font"])
    add("commands", "JisDegradation.CommandLine", "library", VERSION, ["core", "report"])
    add("app", APP, "application", VERSION, ["framework", "commands"], DIST / APP)
    add("cli", CLI, "application", VERSION, ["runtime", "commands"], DIST / CLI)
    add("sdk", "SDK net48, netstandard2.0, net10.0", "library", VERSION, ["core", "report"])
    return dict(bomFormat="CycloneDX", specVersion="1.5", version=1, components=components, dependencies=deps)


def package():
    if not __debug__:
        sys.exit("Assertions required")
    verify_howtouse(ROOT)
    files = dict(library_paths())
    common = {p: ROOT / p for p in ("LICENSE", "README.md", "README.en.md", *HOWTO, "CHANGELOG.md", "THIRD-PARTY-NOTICES.md",
                                     "data/NOTICES.md", "data/sources.json", "data/charsets/manifest.json",
                                     "fonts/OFL.txt", "fonts/NOTICES.md")}
    for folder, mask in [("docs", "*.md"), ("benchmarks", "*.json"), ("licenses", "*.TXT"), ("data/mappings", "*.csv")]:
        for f in (ROOT / folder).glob(mask):
            common[f.relative_to(ROOT).as_posix()] = f
    runtime = Path(os.environ.get("NUGET_PACKAGES", Path.home() / ".nuget/packages"))
    for f in (ROOT / "licenses").glob("*.TXT"):
        assert digest(f) == digest(runtime / "microsoft.netcore.app.runtime.nativeaot.win-x64" / RUNTIME / f.name)
    for f in (STAGE / "character-sets").iterdir():
        common["character-sets/" + f.name] = f
    samples = {p: ROOT / p for p in ("samples/input.txt", "samples/convert.ps1")}
    sdk = {p: ROOT / p for p in ("samples/Consumer/Consumer.csproj", "samples/Consumer/Program.cs")}

    def archive(suffix, contents):
        with ZipFile(DIST / (PREFIX + suffix + ".zip"), "x", ZIP_DEFLATED, compresslevel=3) as z:
            for name, file in sorted(contents.items()):
                write_zip_entry(z, file, name)

    archive("windows", {**common, **samples, APP: DIST / APP, CLI: DIST / CLI})
    archive("cli-win-x64", {**common, **samples, CLI: DIST / CLI})
    archive("sdk", {**common, **sdk, **files})
    archive("howtouse", {p: ROOT / p for p in HOWTO})
    archive("character-sets", {n: p for n, p in common.items() if n.startswith("character-sets/") or
                               n in ("LICENSE", "docs/CHARACTER_SETS.md", "docs/DATA_PROVENANCE.md", "data/sources.json", "data/NOTICES.md")})
    archive("sample-mappings", {n: p for n, p in common.items() if n.startswith("data/mappings/") or
                                n in ("LICENSE", "docs/MAPPING_FORMAT.md")})
    (DIST / "sbom.cdx.json").write_text(json.dumps(sbom(), indent=2, ensure_ascii=False), "utf8")
    with (DIST / "SHA256SUMS.txt").open("x", encoding="ascii", newline="\n") as sums:
        for f in sorted(DIST.iterdir()):
            if f.name != "SHA256SUMS.txt":
                assert f.name.isascii(), f"Release asset name must be ASCII: {f.name}"
                print(digest(f), " " + f.name, file=sums)
    verify(DIST)
    with ZipFile(DIST / (PREFIX + "howtouse.zip")) as z:
        for doc in HOWTO:
            with z.open(doc) as f:
                assert hash_stream(f) == digest(ROOT / doc), doc
    sdk_check()


def verify(folder):
    if not __debug__:
        sys.exit("Assertions required")
    names = {APP, CLI, PACKAGE, "sample-report.pdf", "sbom.cdx.json"}
    names.update(PREFIX + s + ".zip" for s in ("windows", "cli-win-x64", "sdk", "howtouse", "character-sets", "sample-mappings"))
    assert all(n.isascii() for n in names)
    sums = (folder / "SHA256SUMS.txt").read_text("ascii").splitlines()
    expected = {s[66:]: s[:64] for s in sums}
    assert len(sums) == len(names) and names == expected.keys()
    assert {p.name for p in folder.iterdir()} == names | {"SHA256SUMS.txt"}
    libraries = {}
    howto_hashes = {}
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
                if name == PACKAGE:
                    assert ET.fromstring(z.read("JisDegradation.Core.nuspec")).findtext(".//{*}version") == VERSION
                    assert {"LICENSE", "NOTICES.md", "data/manifest.json", "README.md"} <= members
                    assert not any(n.endswith(".dll") and not n.endswith("/JisDegradation.Core.dll") for n in members)
                if name == PACKAGE or name.endswith("-sdk.zip"):
                    for lib, _ in library_paths():
                        if name == PACKAGE and "Reporting" in lib:
                            continue
                        h = hashlib.sha256(z.read(lib)).hexdigest()
                        assert libraries.setdefault(lib, h) == h
                if name.endswith("howtouse.zip"):
                    assert members == set(HOWTO), members
                elif name.endswith("sample-mappings.zip"):
                    assert {"data/mappings/builtin.csv", "data/mappings/no-header.csv", "docs/MAPPING_FORMAT.md"} <= members
                elif name != PACKAGE:
                    manifest = json.loads(z.read("character-sets/manifest.json"))
                    assert len(manifest["csvSha256"]) == 16
                    for table, checksum in manifest["csvSha256"].items():
                        with z.open("character-sets/" + table) as csv:
                            assert hash_stream(csv) == checksum
                if name.endswith(("howtouse.zip", "windows.zip", "cli-win-x64.zip", "sdk.zip")):
                    for doc in HOWTO:
                        h = verify_zip_utf8_member(path, z, doc, howto_hashes.get(doc))
                        howto_hashes.setdefault(doc, h)
                if name.endswith(("windows.zip", "cli-win-x64.zip")):
                    for exe in ([APP, CLI] if name.endswith("windows.zip") else [CLI]):
                        with z.open(exe) as f:
                            assert hash_stream(f) == expected[exe]
            if name.endswith("howtouse.zip"):
                with tempfile.TemporaryDirectory() as temp:
                    extracted = Path(temp)
                    with ZipFile(path) as z:
                        z.extractall(extracted)
                    verify_howtouse(extracted)
                verify_zip_extraction(path, howto_hashes, test_shell=True)
            elif name.endswith("windows.zip"):
                verify_zip_extraction(path, howto_hashes, test_shell=False)
    assert set(howto_hashes) == set(HOWTO)
    bom = json.loads((folder / "sbom.cdx.json").read_text("utf8"))
    refs = {c["bom-ref"] for c in bom["components"]}
    assert {"app", "cli", "runtime", "sdk", "framework"} <= refs
    assert all(set(d["dependsOn"]) <= refs for d in bom["dependencies"])


if __name__ == "__main__":
    if len(sys.argv) == 2 and sys.argv[1] == "--check-howtouse":
        verify_howtouse(ROOT)
        verify_howtouse_zip_roundtrip(ROOT)
        print(f"Verified {', '.join(HOWTO)} (including ZIP UTF-8 encoding and extraction) for v{VERSION}")
    elif len(sys.argv) == 2:
        verify(Path(sys.argv[1]))
    else:
        package()
