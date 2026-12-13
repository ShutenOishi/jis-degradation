"""Independently check an exported character-sets directory. Python 3.9+."""
import csv
import hashlib
import json
import struct
import sys
from collections import Counter, defaultdict
from pathlib import Path

if not __debug__:
    raise SystemExit("Run without -O to enable assertions")
root = Path(sys.argv[1])
data = Path(__file__).resolve().parents[2] / "data" / "charsets"
manifest = json.loads((root / "manifest.json").read_text("utf8"))
original = json.loads((data / "manifest.json").read_text("utf8"))
assert all(manifest[k] == v for k, v in original.items())
for doc in ("README.md", "NOTICES.md"):
    assert (root / doc).read_bytes() == (data / doc).read_bytes()
for name, checksum in manifest["csvSha256"].items():
    h = hashlib.sha256()
    with (root / name).open("rb") as f:
        assert f.read(3) == b"\xef\xbb\xbf", name
        f.seek(0)
        for chunk in iter(lambda: f.read(1 << 20), b""):
            h.update(chunk)
    assert h.hexdigest() == checksum, name


def rows(name):
    with (root / (name + ".csv")).open(encoding="utf-8-sig", newline="") as f:
        reader = csv.reader(f)
        header = next(reader)
        if name != "charset-summary":
            assert header == manifest["csvColumns"].split(",")
        yield from reader


def cp(s):
    return tuple(int(part[2:], 16) for part in s.split())


jis = {}
for plane, row, cell, level, legacy, a, b in struct.iter_unpack("<BBBBBII", (data / "jis.bin").read_bytes()):
    jis[(a, b) if b else (a,)] = (f"{plane}-{row:02}-{cell:02}", str(level), str(legacy))
decode, encode = {}, {}
options = defaultdict(list)
for code, point, canonical in struct.iter_unpack("<HHB", (data / "cp932.bin").read_bytes()):
    key = f"{code:02X}"
    decode[key] = point
    options[point].append(key)
    if canonical:
        encode[point] = key
common = {(x,) for x in [9, 10, 13, *range(32, 127), *range(0xFF61, 0xFFA0)]}
summary = {n: (int(count), int(unique)) for n, count, unique in rows("charset-summary")}
assert len(summary) == 15 and len(manifest["csvSha256"]) == 16
compared = {}
for row in rows("charset-comparison"):
    token = cp(row[2])
    assert len(row) == 20 and token not in compared
    compared[token] = row
    loc, level, old = jis.get(token, ("", "", "0"))
    assert row[13:18] == [old, str(int(token in jis)), loc, level, str(int(token in common))]
    assert row[19] == str(int(token in jis and old == "0"))
    if len(token) == 1:
        assert row[11] == encode.get(token[0], "")
        assert row[9] == "/".join(options.get(token[0], []))
assert compared.keys() == set(jis) | common | {(p,) for p in encode}
assert len(compared) == 13401
for name, (count, unique) in summary.items():
    if name.startswith("unicode-"):
        continue
    keys, tokens = set(), set()
    for row in rows(name):
        token = cp(row[2])
        if name == "cp932":
            key = row[8]
            assert (decode[key],) == token
            assert row[12] == str(int(key == row[11]))
            row[8], row[12] = "", "1"
        else:
            key = token
        assert row == compared[token] and key not in keys, name
        if name.startswith("jis-level-"):
            assert row[16] == name[-1]
        if name.startswith("jis-x-0213-plane-"):
            assert row[15][0] == name[-1]
        if name == "jis-x-0208-1997":
            assert row[13] == "1"
        if name == "jis-x-0213-additional":
            assert row[19] == "1"
        keys.add(key)
        tokens.add(token)
    assert (len(keys), len(tokens)) == (count, unique), name

assigned = rows("unicode-assigned")
scalars = rows("unicode-scalars")
statuses = Counter()
for scalar in range(0x110000):
    if 0xD800 <= scalar <= 0xDFFF:
        continue
    row = next(scalars)
    assert len(row) == 20 and row[2] == f"U+{scalar:04X}", scalar
    assert row[6] == chr(scalar).encode("utf8").hex(" ").upper()
    assert row[0][0] not in "=+-@＝＋－＠\t\r\n"
    if row[4] != "Cn":
        assert row == next(assigned)
    if (scalar,) in compared:
        assert row == compared[(scalar,)]
    statuses[row[5]] += 1
assert next(scalars, None) is None and next(assigned, None) is None
assert statuses == {"assigned": 159801, "control": 65, "private-use": 137468,
                    "noncharacter": 66, "unassigned": 1112064 - 297334 - 66}
assert summary["unicode-scalars"] == (1112064, 1112064)
assert summary["unicode-assigned"] == (297334, 297334)
print("Verified 16 CSV files, all Unicode scalars, CP932 and JIS positions.", statuses)
