"""Build the embedded tables from local inputs using Python 3.9+ (no network)."""
import argparse
import hashlib
import json
import struct
from collections import Counter
from pathlib import Path

DATA = Path(__file__).resolve().parents[2] / "data"
UPSTREAM = DATA / "upstream"
TABLES = DATA / "charsets"
SOURCES = json.loads((DATA / "sources.json").read_text(encoding="utf-8"))


def digest(blob):
    return hashlib.sha256(blob).hexdigest()


def jis():
    result = bytearray()
    seen = set()
    positions = set()
    counts = Counter()
    for line in (UPSTREAM / "euc-jis-2004-std.txt").read_text("ascii").splitlines():
        if not line.startswith("0x"):
            continue
        code, value, *_ = line.split("\t")
        raw = bytes.fromhex(code[2:])
        if len(raw) == 1 or raw[0] == 0x8E or not value:
            continue  # single bytes, JIS X 0201 kana and reserved positions
        plane = 2 if raw[0] == 0x8F else 1
        row, cell = (x - 0xA0 for x in raw[-2:])
        legacy = plane == 1 and "[2000]" not in line and "[2004]" not in line
        if plane == 2:
            level = 4
        elif row < 14:
            level = 0
        elif not legacy:
            level = 3
        else:
            level = 1 if row <= 47 else 2
        points = tuple(int(x, 16) for x in value.split("+")[1:])
        assert 1 <= len(points) <= 2
        assert 1 <= row <= 94 and 1 <= cell <= 94
        assert (plane, row, cell) not in positions
        positions.add((plane, row, cell))
        seen.add(points)
        counts["level" + str(level)] += 1
        counts["plane" + str(plane)] += 1
        counts["jis0208"] += legacy
        counts["supplementary"] += points[0] > 0xFFFF
        counts["composites"] += len(points) == 2
        result.extend(struct.pack("<BBBBBII", plane, row, cell, level, legacy,
                                  points[0], points[1] if len(points) == 2 else 0))
    assert [counts["level" + str(i)] for i in range(5)] == [1183, 2965, 3390, 1259, 2436]
    assert counts["jis0208"] == 6879 and counts["composites"] == 25
    assert len(seen) == len(positions) == 11233
    counts.update(jis0213=len(positions), uniqueJis0213=len(seen), uniqueJis0208=counts["jis0208"])
    return result, counts


def cp932():
    # Validate the historical mapping. Add Windows' five extra single bytes and EUDC.
    old = {}
    for line in (UPSTREAM / "CP932.TXT").read_text("ascii").splitlines():
        fields = line.partition("#")[0].split()
        if len(fields) == 2:
            old[int(fields[0], 16)] = int(fields[1], 16)
    raw = (UPSTREAM / "bestfit932.txt").read_text("latin1").split("\n")
    fields = [line.partition(";")[0].split() for line in raw]
    records = iter(row for row in fields if row)

    def section(name):
        tag, count = next(records)
        assert tag == name
        result = {}
        for _ in range(int(count)):
            a, b = next(records)
            result[int(a, 16)] = int(b, 16)
        assert len(result) == int(count)
        return result

    assert next(records) == ["CODEPAGE", "932"]
    assert next(records)[0] == "CPINFO"
    decode = section("MBTABLE")
    tag, ranges = next(records)
    assert tag == "DBCSRANGE"
    for _ in range(int(ranges)):
        low, high = (int(x, 16) for x in next(records))
        for lead in range(low, high + 1):
            trails = section("DBCSTABLE")
            if trails == {0x40: 0x30FB}:  # undefined lead, dummy replacement
                continue
            decode.update({lead * 256 + trail: u for trail, u in trails.items()})
    wide = section("WCTABLE")
    encode = {u: code for u, code in wide.items() if decode.get(code) == u}
    assert old.items() <= decode.items()
    assert set(decode.values()) == set(encode)
    assert (len(old), len(decode), len(encode)) == (7915, 9800, 9402)
    result = bytearray()
    for code, u in sorted(decode.items()):
        result.extend(struct.pack("<HHB", code, u, code == encode[u]))
    return result, dict(cp932Legacy=len(old), cp932Decode=len(decode), cp932Encode=len(encode),
                        cp932BestFitRejected=len(wide) - len(encode))


def unicode_data():
    categories = {}
    first = None
    lines = (UPSTREAM / "UnicodeData.txt").read_text("utf8").splitlines()
    for line in lines:
        key, name, category, *_ = line.split(";")
        point = int(key, 16)
        if name.endswith(", First>"):
            first = point
            continue
        assert (first is not None) == name.endswith(", Last>")
        if category != "Cs":
            for cp in range(first if first is not None else point, point + 1):
                categories[cp] = category
        first = None
    assert first is None
    names = {}
    for line in (UPSTREAM / "DerivedName.txt").read_text("utf8").splitlines():
        if ";" not in line.partition("#")[0]:
            continue
        key, name = line.split(";")
        limits = [int(x, 16) for x in key.split("..")]
        for cp in range(limits[0], limits[-1] + 1):
            assert cp in categories
            names[cp] = name.strip()
    # Compact consecutive ranges with identical Name pattern and General_Category.
    out = bytearray()
    start, end, previous = 0, -1, None
    for cp in [*sorted(categories), 0x110000]:
        current = categories.get(cp), names.get(cp, "")
        if current != previous or cp != end + 1:
            if previous:
                cat, name = previous
                out.extend(struct.pack("<II2sB", start, end, cat.encode(), len(name)))
                out.extend(name.encode("ascii"))
            previous, start = current, cp
        end = cp
    assert len(names) == 159801
    return out, dict(ucdRows=len(lines), named=len(names), assignedScalars=len(categories),
                     privateUse=Counter(categories.values())["Co"], unicodeScalars=0x110000-2048)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--check", action="store_true", help="compare without writing")
    args = parser.parse_args()
    if not __debug__:
        raise SystemExit("Run without -O to enable assertions")
    for source in SOURCES:
        path = UPSTREAM / source["file"]
        if digest(path.read_bytes()) != source["sha256"]:
            raise SystemExit("Input hash mismatch: " + path.name)
    tables, counts = {}, {"common": 95 + 63 + 3}
    for name, produce in [("jis.bin", jis), ("cp932.bin", cp932), ("ucd.bin", unicode_data)]:
        blob, detail = produce()
        tables[name] = blob
        counts.update(detail)
    tables["NOTICES.md"] = (DATA / "NOTICES.md").read_text(encoding="utf8").encode("utf8")
    tables["README.md"] = (DATA.parent / "docs/CHARACTER_SETS.md").read_text(encoding="utf8").encode("utf8")
    manifest = dict(generator="CharacterSetGenerator/1", unicode="17.0.0",
                    jis=["JIS X 0208:1997", "JIS X 0213:2004"], sources=SOURCES,
                    rules="Project X0213 EUC plane entries, 0208 excludes 2000/2004 additions. "
                          "Windows MB/DBCS excluding dummy middle dots, WCTABLE round trips only. "
                          "UCD First/Last expansion excluding Cs. See README.md for columns.",
                    counts=counts, sha256={name: digest(blob) for name, blob in tables.items()})
    tables["manifest.json"] = (json.dumps(manifest, ensure_ascii=False, indent=2) + "\n").encode("utf8")
    TABLES.mkdir(exist_ok=True)
    for name, blob in tables.items():
        path = TABLES / name
        if args.check:
            if path.read_bytes() != blob:
                raise SystemExit("Regenerate " + name)
        else:
            path.write_bytes(blob)
    print(counts)


if __name__ == "__main__":
    main()
