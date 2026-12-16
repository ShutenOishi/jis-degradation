"""Run against the actual EXEs in otherwise empty directories."""
import csv
import hashlib
import os
import re
from pathlib import Path
import shutil
import struct
import subprocess as sp
import sys
import tempfile

ROOT = Path(__file__).resolve().parents[1]
APP = "JisDegradation.exe"
CLI = "JisDegradation.Cli.exe"


def check_gui(exe):
    # Exercise the real no-argument entry point and message loop before testing widgets.
    sp.run(["powershell.exe", "-NoProfile", "-NonInteractive", "-Command", """
        $ErrorActionPreference = 'Stop'
        $p = Start-Process -FilePath $env:JIS_TEST_GUI -PassThru
        try {
            # A console subsystem process can detach and start Forms later.
            # Only accept the visible window with the application's title.
            for ($i=0; $i -lt 300; $i++) {
                if ($p.HasExited) { throw 'Application exited before showing the form' }
                if ($p.MainWindowHandle.ToInt64() -and $p.MainWindowTitle -like 'JIS *') { break }
                Start-Sleep -Milliseconds 100
                $p.Refresh()
            }
            if ($i -eq 300 -or !$p.CloseMainWindow() -or !$p.WaitForExit(10000) -or $p.ExitCode) { throw 'GUI failed' }
        } finally { if (!$p.HasExited) { $p.Kill() } }
    """], env=dict(os.environ, JIS_TEST_GUI=str(exe)), check=True, timeout=60)


def test(exe, work):
    work.mkdir()
    env = dict(os.environ)
    if os.name == "nt":
        env.update(DOTNET_ROOT=str(work / "absent"), DOTNET_ROOT_X64=str(work / "absent"),
                   DOTNET_MULTILEVEL_LOOKUP="0", PATH=os.environ["SystemRoot"] + r"\System32",
                   DOTNET_BUNDLE_EXTRACT_BASE_DIR=str(work / "bundle"))
    observed = []

    def run(*args, data=b"", code=0):
        p = sp.run([exe, *args], input=data, capture_output=True, cwd=work, env=env, timeout=180)
        assert p.returncode == code, (args, p.returncode, p.stderr.decode("utf8", "replace"))
        if args and args[0] != "version":
            observed.append((code, hashlib.sha256(p.stdout).hexdigest()))
        return p.stdout

    version = run("version").decode()
    assert "0.6.2" in version and "MJ縮退マップ 1.2.0" in version
    help_text = run("help")
    if exe.name == CLI:
        assert "10.0.16" in version and run() == help_text
    flags = set(re.findall(r"--[a-z-]+", help_text.decode()))
    manual = (ROOT / "docs/CLI_REFERENCE.md").read_text("utf8")
    assert all(flag in manual for flag in flags), flags
    help_lines = help_text.decode().splitlines()
    commands = set()
    for line in help_lines:
        m = re.match(r"^([a-z][a-z-]+)\s", line)
        if m:
            commands.add(m.group(1))
            for extra in re.findall(r"\s\|\s+([a-z][a-z-]+)(?=\s|$)", line):
                commands.add(extra)
    assert commands, "No commands extracted from help"
    for guide in ("HowToUse.ja.txt", "HowToUse.en.txt"):
        body = (ROOT / guide).read_text("utf-8-sig")
        assert all(re.search(rf"(?<![A-Za-z0-9-]){re.escape(c)}(?![A-Za-z0-9-])", body) for c in commands), (guide, commands)
    run("export-map", "--output", "map.csv")
    assert (work / "map.csv").read_bytes() == (ROOT / "data/mappings/mj-degradation-1.2.0.csv").read_bytes()
    val_out = run("validate-map", "--map", "map.csv", "--map-header", "--strict").decode()
    assert "髙" in val_out and "診断: エラー 0 / 自己参照 0 / 連鎖 0 / 循環 0 / 循環合流 0 / 重複 0 / JIS0213外 0" in val_out
    builtin_val = run("validate-map", "--map", "builtin", "--strict").decode()
    assert "21623件" in builtin_val and "診断: エラー 0 / 自己参照 0 / 連鎖 0 / 循環 0 / 循環合流 0 / 重複 0 / JIS0213外 0" in builtin_val
    run("filter-map", "--input-encoding", "cp932", "--map", "map.csv",
        "--output", "map-cp932.csv", "--report", "removed.csv", "--verbose")
    observed.append((work / "map-cp932.csv").read_bytes())
    observed.append((work / "removed.csv").read_bytes())
    filtered_listing = run("validate-map", "--map", "map-cp932.csv", "--map-header").decode()
    assert "髙" in filtered_listing and "﨑" not in filtered_listing and "𠮷" not in filtered_listing
    assert run("convert", "--input-encoding", "cp932", "--output-encoding", "cp932",
               "--map", "map-cp932.csv", data=bytes.fromhex("EEE0FBFC")) == "高高".encode("cp932")
    run("filter-map", "--input-encoding", "cp932", "--output", "map-cp932.csv", code=6)
    (work / "range-src.csv").write_bytes(b"\xef\xbb\xbf" + "縮退元,縮退先\r\n亜,阿\r\nA,Ａ\r\n髙,高\r\n伊,𠂉\r\n".encode("utf8"))
    run("filter-map", "--source-range", "jis0208", "--target-range", "jis0208", "--include-common",
        "--map", "range-src.csv", "--output", "map-0208.csv", "--report", "removed-0208.csv")
    observed.append((work / "map-0208.csv").read_bytes())
    observed.append((work / "removed-0208.csv").read_bytes())
    assert "亜" in (work / "map-0208.csv").read_text("utf-8-sig") and "A" in (work / "map-0208.csv").read_text("utf-8-sig")
    assert "髙" not in (work / "map-0208.csv").read_text("utf-8-sig") and "伊" not in (work / "map-0208.csv").read_text("utf-8-sig")
    run("filter-map", "--input-encoding", "cp932", "--source-range", "jis0208", "--dry-run", code=2)
    # Multi-scalar source/target, whitespace-to-whitespace, and conversion-order sort.
    multi_csv = "縮退元,縮退先\r\nｶ,カ\r\nｶﾞ,ガ\r\n㈱,(株)\r\n　, \r\nカ\u3099,ガ\r\n"
    (work / "multi-src.csv").write_bytes(b"\xef\xbb\xbf" + multi_csv.encode("utf8"))
    multi_valid = run("validate-map", "--map", "multi-src.csv", "--map-header").decode()
    assert "ｶﾞ" in multi_valid and "(株)" in multi_valid
    run("filter-map", "--source-range", "cp932", "--sort", "conversion",
        "--map", "multi-src.csv", "--output", "multi-cp932.csv", "--report", "multi-removed.csv")
    observed.append((work / "multi-cp932.csv").read_bytes())
    observed.append((work / "multi-removed.csv").read_bytes())
    multi_lines = (work / "multi-cp932.csv").read_text("utf-8-sig").splitlines()
    assert multi_lines == ["縮退元,縮退先", "ｶﾞ,ガ", "　, ", "㈱,(株)", "ｶ,カ"], multi_lines
    assert run("convert", "--map", "multi-cp932.csv", "--map-header", "--output-encoding", "utf8",
               data="ｶﾞｶ㈱　".encode("utf8")) == "ガカ(株) ".encode("utf8")
    assert run("convert", "--map", "multi-cp932.csv", "--map-header",
               "--input-encoding", "cp932", "--output-encoding", "cp932",
               data="ｶﾞｶ㈱　".encode("cp932")) == "ガカ(株) ".encode("cp932")
    assert b"U+304B" in run("inspect-char", "--codepoint", "U+304B U+309A")
    run("export-charset", "--charset", "all", "--output", "character-sets")
    observed.append((work / "character-sets/manifest.json").read_bytes())
    assert run("convert-text", "--text", "髙𠮷😀", code=1) == "高吉〓".encode("utf-8-sig")
    assert run("convert", "--input-encoding", "cp932", "--output-encoding", "cp932",
               data=bytes.fromhex("EEE0FBFC")) == "高高".encode("cp932")
    assert not run("convert", "--on-unmappable", "abort", data="前😀".encode(), code=5)
    assert not run("convert", data=b"valid\xff", code=4)
    run("convert", "--bad", code=2)
    run("validate-map", "--map", "missing", code=3)
    run("export-map", "--output", "map.csv", code=6)
    if os.name == "nt":
        # Deny creation only inside this new disposable test directory.
        denied = work / "denied"
        denied.mkdir()
        sp.run(["icacls", denied, "/deny", "*S-1-1-0:(WD)"], check=True)
        try:
            run("convert-text", "--text", "髙", "--output", denied / "output.txt", code=6)
            assert not list(denied.iterdir())
        finally:
            sp.run(["icacls", denied, "/remove:d", "*S-1-1-0"], check=True)
    (work / "bad").write_bytes(b"\xff")
    (work / "日本 語.txt").write_bytes(("髙﨑𠮷😀か゚𠀋\r\n" * 15).encode())
    run("convert", "--input", "日本 語.txt", "--input", "bad", "--output-dir", "out",
        "--continue-on-error", code=7)
    assert not (work / "out/bad").exists()
    run("convert", "--input", "日本 語.txt", "--charset", "jis0208", "--output", "result",
        "--csv-log", "log.csv", "--log", "log.txt", "--pdf", "report.pdf", "--anonymous", "--details", code=1)
    assert (work / "result").read_bytes() == ("高〓吉〓〓〓\r\n" * 15).encode("utf-8-sig")
    assert "Tokens=120" in (work / "log.txt").read_text("utf-8-sig")
    with (work / "log.csv").open(encoding="utf-8-sig", newline="") as f:
        rows = list(csv.DictReader(f))
    for row in rows:
        for key in ("Runtime", "Time", "ElapsedMs"):
            del row[key]
    assert len(rows) == 91 and rows[-1]["Replaced"] == "60" and rows[-1]["Mapped"] == "30"
    observed.append(rows)
    sp.run([sys.executable, ROOT / "scripts/test-pdf.py", work / "report.pdf",
            "--min-pages", "2", "--expect", "か゚", "--expect", "𠀋", "--expect", "U+20BB7"], check=True)
    run("convert-text", "--text", "髙", "--output", "kept", "--pdf", "report.pdf", code=8)
    assert (work / "kept").read_bytes() == "高".encode("utf-8-sig")
    # Full Unicode input, plus all encoded CP932 positions including aliases.
    scalars = "".join(chr(x) for x in range(0x110000) if not 0xd800 <= x <= 0xdfff)
    run("convert", "--charset", "unicode", "--output-encoding", "utf8", data=scalars.encode())
    cp = b"".join(n.to_bytes(1 if n < 256 else 2, "big") for n, _, _ in
                  struct.iter_unpack("<HHB", (ROOT / "data/charsets/cp932.bin").read_bytes()))
    run("convert", "--charset", "unicode", "--input-encoding", "cp932", data=cp)
    # Smoke test matching docs/ci/jis-degradation-scan.yml workflow command
    scan_src = work / "scan-src"
    scan_src.mkdir()
    (scan_src / "check.txt").write_text("𠂉", encoding="utf-8")
    run("scan", "--input-dir", "scan-src", "--recursive", "--pattern", "*.txt", "--pattern", "*.csv",
        "--charset", "jis0213", "--output-encoding", "cp932", "--fail-on-changes",
        "--summary-json", "scan-summary.json", "--suggest-map-csv", "scan-suggest-map.csv", code=1)
    assert (work / "scan-suggest-map.csv").read_bytes().startswith(b"\xef\xbb\xbf" + "縮退元,縮退先\r\n".encode("utf-8"))
    return observed


if __name__ == "__main__":
    if not __debug__:
        sys.exit("Assertions required")
    with tempfile.TemporaryDirectory() as temp:
        root = Path(temp)
        signatures = []
        for name in (APP, CLI):
            directory = root / name[:-4]
            directory.mkdir()
            exe = directory / name
            shutil.copyfile(ROOT / "dist" / name, exe)
            if name == APP:
                check_gui(exe)
            work = root / (name + "-data")
            signatures.append(test(exe, work))
            assert list(directory.iterdir()) == [exe]
        assert signatures[0] == signatures[1], "CLI parity failed"
        sp.run([sys.executable, ROOT / "tools/CharacterSetGenerator/verify.py", work / "character-sets"], check=True)
        shutil.copytree(work / "character-sets", ROOT / "stage/character-sets")
        shutil.copyfile(work / "report.pdf", ROOT / "dist/sample-report.pdf")
        print("Both standalone hosts and complete reference exports verified")
