"""Windows x64. Run from the repository root. No third-party Python packages."""
import csv
import ctypes as c
import hashlib
import json
import os
from pathlib import Path
import platform
from statistics import median
import subprocess as sp
import tempfile
import time
import winreg
import xml.etree.ElementTree as ET

REPORT = Path("artifacts/bench")
TRIALS = 3
MIB = 1 << 20


def digest(path):
    with path.open("rb") as f:
        return hashlib.file_digest(f, "sha256").hexdigest()


def build(folder):
    sp.run(["dotnet", "build", "src/JisDegradation.App", "-c", "Release"], check=True)
    app = Path("src/JisDegradation.App/bin/Release/net48/JisDegradation.exe")
    yield "framework", app, {}
    project = ET.parse("src/JisDegradation.Cli/JisDegradation.Cli.csproj")
    is_aot = project.findtext(".//PublishAot") == "true"
    for name in ("default", "r2r", "compressed"):
        target = folder / name
        cmd = ["dotnet", "publish", "src/JisDegradation.Cli", "-c", "Release",
               "-r", "win-x64", "-f", "net10.0", "-o", str(target)]
        if name != "default" or not is_aot:
            cmd += ["-p:PublishAot=false", "--self-contained", "true",
                    "-p:PublishSingleFile=true", f"-p:PublishReadyToRun={name == 'r2r'}",
                    f"-p:EnableCompressionInSingleFile={name == 'compressed'}"]
        sp.run(cmd, check=True)
        exe = target / "JisDegradation.Cli.exe"
        yield name, exe, {}
        if name == "default" and not is_aot:
            if project.findtext(".//TieredPGO") == "true":
                yield "no-pgo", exe, {"DOTNET_TieredPGO": "0"}
            else:
                yield "pgo", exe, {"DOTNET_TieredPGO": "1"}
            yield "no-tier", exe, {"DOTNET_TieredCompilation": "0"}


# PROCESS_MEMORY_COUNTERS contains two DWORD fields followed by eight SIZE_Ts.
class Counters(c.Structure):
    _fields_ = [("size", c.c_uint32), ("faults", c.c_uint32),
                ("peak", c.c_size_t), ("other", c.c_size_t * 7)]


memory_info = c.windll.kernel32.K32GetProcessMemoryInfo
memory_info.argtypes = [c.c_void_p, c.POINTER(Counters), c.c_uint32]


def measure(exe, args, env):
    counters = Counters(c.sizeof(Counters))
    peak = 0
    with tempfile.TemporaryFile() as err:
        start = time.perf_counter()
        with sp.Popen([exe, *args], env=env, stdout=sp.DEVNULL, stderr=err) as proc:
            while proc.poll() is None:
                if memory_info(int(proc._handle), c.byref(counters), counters.size):
                    peak = max(peak, counters.peak)
                try:
                    proc.wait(timeout=.005)
                except sp.TimeoutExpired:
                    pass
            sec = time.perf_counter() - start
            err.seek(0)
            message = err.read().decode("utf8")
            if proc.returncode not in (0, 1) or not peak:
                raise RuntimeError((exe, args, proc.returncode, message, peak))
            return sec, peak, proc.returncode, message


def input_files(folder, line, mib, n, encoding):
    block = line.encode(encoding)
    chunk = block * (MIB // len(block))
    files = []
    for index in range(n):
        path = folder / f"{index}.txt"
        with path.open("wb") as stream:
            for _ in range(mib):
                stream.write(chunk)
        files.append(path)
    return files


def comparable_log(path):
    h = hashlib.sha256()
    with path.open(encoding="utf-8-sig", newline="") as f:
        for row in csv.DictReader(f):
            for key in ("Time", "Runtime", "ElapsedMs"):
                del row[key]
            h.update(json.dumps(row).encode())
    return h.hexdigest()


def trial(folder, host, inputs, encoding, mode):
    name, exe, env = host
    env = dict(os.environ, **env)
    files = []
    logfile = folder / "report.csv"
    if not inputs:
        args = ["version"]
    else:
        args = ["convert", "--anonymous", "--input-encoding", encoding,
                "--output-encoding", encoding, "--charset", "jis0213", "--map", "builtin"]
        if len(inputs) > 1:
            args += ["--input-dir", inputs[0].parent, "--output-dir", folder]
        else:
            args += ["--input", inputs[0], "--output", folder / inputs[0].name]
        if mode != "none":
            args += ["--csv-log", logfile]
        if mode == "details":
            args += ["--details"]
    sec, peak, code, message = measure(exe, args, env)
    for path in inputs:
        out = folder / path.name
        files.append(digest(out))
        out.unlink()
    log = None
    if mode != "none":
        log = comparable_log(logfile)
        logfile.unlink()
    return sec, peak, dict(exit=code, stderr=message, outputs=files, csv=log)


def benchmark(work, hosts, result, name, text="", mib=0, n=1, encoding="utf8", mode="none"):
    folder = work / name
    folder.mkdir()
    source, dest = folder / "input", folder / "output"
    source.mkdir()
    dest.mkdir()
    files = input_files(source, text, mib, n, encoding) if text else []
    total = sum(path.stat().st_size for path in files)
    case = result["cases"][name] = dict(bytes=total, inputs=list(map(digest, files)), runs={})
    for i in range(TRIALS):
        for host in hosts[i:] + hosts[:i]:
            label = host[0]
            sec, peak, signature = trial(dest, host, files, encoding, mode)
            if case.setdefault("signature", signature) != signature:
                raise RuntimeError(f"{name} {label} {i} output/statistics mismatch: {signature}")
            case["runs"].setdefault(label, []).append(dict(seconds=sec, peak=peak))
            print(name, i, label, round(sec, 3), flush=True)
    for label, runs in case["runs"].items():
        seconds = median(run["seconds"] for run in runs)
        rss = median(run["peak"] for run in runs)
        row = f"{name},{label},{seconds:.4f},{total / seconds / 1e6:.2f},{rss / MIB:.2f}"
        print(row, flush=True)
        with (REPORT / "median.csv").open("a", encoding="utf8") as f:
            print(row, file=f)
    (REPORT / "measurements.json").write_text(json.dumps(result, ensure_ascii=False, indent=2), encoding="utf8")
    for path in files:
        path.unlink()


def main():
    REPORT.mkdir(exist_ok=True, parents=True)
    (REPORT / "median.csv").write_text("case,host,seconds,MB_per_s,peak_MiB\n", encoding="utf8")
    with tempfile.TemporaryDirectory() as temp:
        work = Path(temp)
        hosts = list(build(work))
        with winreg.OpenKey(winreg.HKEY_LOCAL_MACHINE, r"SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full") as key:
            framework = winreg.QueryValueEx(key, "Version")[0]
        result = dict(commit=sp.check_output(["git", "rev-parse", "HEAD"], text=True).strip(),
                      os=platform.platform(), cpu=platform.processor(), logical=os.cpu_count(),
                      sdk=sp.check_output(["dotnet", "--version"], text=True).strip(), framework=framework,
                      map=digest(Path("data/mappings/builtin.csv")), hosts={}, cases={})
        for name, exe, overrides in hosts:
            version = sp.check_output([exe, "version"]).decode("utf8").strip()
            result["hosts"][name] = dict(version=version, size=exe.stat().st_size,
                                         sha256=digest(exe), env=overrides)
        primary = hosts[:2]
        benchmark(work, hosts, result, "startup")
        benchmark(work, hosts, result, "ascii", "a,b,c,1,2,3\r\n", 1)
        line = "日本語の文字集合を検査します。" * 6 + "髙﨑𠮷か゚😀\r\n"
        for mode in ("none", "summary", "details"):
            benchmark(work, hosts, result, mode, line, 1, mode=mode)
        benchmark(work, primary, result, "batch", line, 1, n=8)
        benchmark(work, primary, result, "cp932", "東京髙﨑大阪\r\n", 100, encoding="cp932")
        benchmark(work, hosts, result, "mapped", "髙﨑𠮷か゚😀\r\n", 100)
        benchmark(work, primary, result, "large", line, 1024)


if __name__ == "__main__":
    main()
