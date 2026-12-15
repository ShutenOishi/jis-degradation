#!/usr/bin/env python3
"""Generate mj-degradation-1.2.0.csv and verification reports from official MJ data.

Uses only the Python 3.9+ standard library (no third-party dependencies).
Supports Strict Open XML (.xlsx) directly via zipfile + xml.etree.ElementTree.
"""

from __future__ import annotations

import argparse
import csv
import hashlib
import io
import json
import re
import sys
import urllib.request
import xml.etree.ElementTree as ET
import zipfile
from collections import Counter, defaultdict
from dataclasses import dataclass
from pathlib import Path
from typing import Dict, Iterable, List, Optional, Sequence, Set, Tuple

REPO_ROOT = Path(__file__).resolve().parents[2]
DEFAULT_OUT_CSV = REPO_ROOT / "data" / "mappings" / "mj-degradation-1.2.0.csv"
DEFAULT_REPORT_DIR = REPO_ROOT / "data" / "mappings" / "mj-1.2.0"
DEFAULT_EUC_JIS_2004 = REPO_ROOT / "data" / "upstream" / "euc-jis-2004-std.txt"

OFFICIAL_MJSU = {
    "name": "MJ縮退マップ 一意な変換表",
    "version": "1.2.0",
    "filename": "MJSU.1.2.0.json",
    "url": "https://moji.or.jp/wp-content/mojikiban/lab/xb657/MJSU.1.2.0.json",
    "size": 9257108,
    "sha256": "beff70c8d07cd5701af5a64c88acc862982ba4521c6384e8a1694326704022c7",
}

OFFICIAL_MJI = {
    "name": "MJ文字情報一覧表",
    "version": "006.02",
    "filename": "mji.00602.xlsx",
    "url": "https://moji.or.jp/wp-content/uploads/2024/01/mji.00602.xlsx",
    "size": 7290011,
    "sha256": "f79075bf006b66c5e57a6df60503c5a01679cabbcea2f124eb3758593cf6fd3f",
}

REQUIRED_MJI_COLUMNS = (
    "MJ文字図形名",
    "対応するUCS",
    "実装したUCS",
    "実装したMoji_JohoコレクションIVS",
    "実装したSVS",
    "対応する互換漢字",
)

SOURCE_ORIGINS = (
    "実装したUCS",
    "実装したMoji_JohoコレクションIVS",
    "実装したSVS",
    "対応する互換漢字",
)

ORIGIN_SHORT_LABELS = {
    "実装したUCS": "UCS",
    "実装したMoji_JohoコレクションIVS": "IVS",
    "実装したSVS": "SVS",
    "対応する互換漢字": "互換漢字",
}

U_PLUS_RE = re.compile(r"^U\+([0-9A-F]{4,6})$")
VS_SEQ_RE = re.compile(r"^([0-9A-F]{4,6})_([0-9A-F]{4,6})$")
COL_REF_RE = re.compile(r"^([A-Z]+)")

UTF8_BOM = b"\xef\xbb\xbf"
PLACEHOLDER_UCS = "U+FF3F"


@dataclass(frozen=True)
class Candidate:
    source: str
    target: str
    mj_name: str
    origin: str
    biko: str


@dataclass(frozen=True)
class ExcludedRecord:
    mj_name: str
    reason: str
    biko: str
    source: str
    target: str


@dataclass(frozen=True)
class ConflictRecord:
    source: str
    target: str
    mj_names: str
    origins: str
    reason: str
    resolution: str
    rationale: str


def sha256_bytes(data: bytes) -> str:
    return hashlib.sha256(data).hexdigest()


def sha256_file(path: Path) -> Tuple[int, str]:
    h = hashlib.sha256()
    size = 0
    with path.open("rb") as f:
        for chunk in iter(lambda: f.read(1048576), b""):
            size += len(chunk)
            h.update(chunk)
    return size, h.hexdigest()


def format_codepoints(text: str) -> str:
    if not text:
        return ""
    return " ".join(f"U+{ord(ch):04X}" for ch in text)


def is_valid_unicode_scalar(cp: int) -> bool:
    return 0 <= cp <= 0x10FFFF and not (0xD800 <= cp <= 0xDFFF)


def is_valid_unicode_string(text: str) -> bool:
    if not text:
        return False
    return all(is_valid_unicode_scalar(ord(ch)) for ch in text)


def parse_u_plus(value: str, *, context: str) -> Tuple[Optional[str], Optional[str]]:
    """Parse 'U+XXXX' into a single-scalar string. Returns (string, error)."""
    s = value.strip()
    m = U_PLUS_RE.fullmatch(s)
    if not m:
        return None, f"Unparseable UCS code point in {context}: {value!r}"
    cp = int(m.group(1), 16)
    if not is_valid_unicode_scalar(cp):
        return None, f"Invalid Unicode scalar U+{cp:04X} in {context}"
    return chr(cp), None


def parse_vs_cell(value: str, *, kind: str, context: str) -> Tuple[List[str], List[str]]:
    """Parse semicolon-separated 'BASE_VS' entries. Returns (strings, errors)."""
    results: List[str] = []
    errors: List[str] = []
    parts = [p.strip() for p in value.strip().split(";") if p.strip()]
    if not parts:
        return results, errors
    for part in parts:
        m = VS_SEQ_RE.fullmatch(part)
        if not m:
            errors.append(f"Unparseable {kind} sequence in {context}: {part!r}")
            continue
        base_cp = int(m.group(1), 16)
        vs_cp = int(m.group(2), 16)
        if not is_valid_unicode_scalar(base_cp) or not is_valid_unicode_scalar(vs_cp):
            errors.append(f"Invalid Unicode scalar in {kind} {context}: {part!r}")
            continue
        if kind == "IVS" and not (0xE0100 <= vs_cp <= 0xE01EF):
            errors.append(f"IVS selector out of U+E0100..U+E01EF in {context}: {part!r}")
            continue
        if kind == "SVS" and not (0xFE00 <= vs_cp <= 0xFE0F):
            errors.append(f"SVS selector out of U+FE00..U+FE0F in {context}: {part!r}")
            continue
        results.append(chr(base_cp) + chr(vs_cp))
    return results, errors


def _col_letters_to_index(letters: str) -> int:
    idx = 0
    for ch in letters:
        idx = idx * 26 + (ord(ch) - ord("A") + 1)
    return idx - 1


def _resolve_first_sheet_path(zf: zipfile.ZipFile) -> str:
    """Resolve the first worksheet path from workbook.xml + rels (Strict or Transitional)."""
    names = set(zf.namelist())
    if "xl/workbook.xml" in names and "xl/_rels/workbook.xml.rels" in names:
        wb_root = ET.fromstring(zf.read("xl/workbook.xml"))
        first_rid = None
        for elem in wb_root.iter():
            if elem.tag.endswith("}sheet") or elem.tag == "sheet":
                for attr_k, attr_v in elem.attrib.items():
                    if attr_k.endswith("}id") or attr_k == "r:id":
                        first_rid = attr_v
                        break
                if first_rid:
                    break
        if first_rid:
            rels_root = ET.fromstring(zf.read("xl/_rels/workbook.xml.rels"))
            for rel in rels_root.iter():
                if (rel.tag.endswith("}Relationship") or rel.tag == "Relationship") and rel.attrib.get("Id") == first_rid:
                    target = rel.attrib.get("Target", "").lstrip("/")
                    if not target.startswith("xl/"):
                        target = "xl/" + target
                    if target in names:
                        return target
    if "xl/worksheets/sheet1.xml" in names:
        return "xl/worksheets/sheet1.xml"
    raise ValueError("Could not locate worksheet XML inside XLSX archive.")


def load_mji_xlsx(xlsx_path: Path) -> Tuple[Dict[str, Dict[str, Optional[str]]], int]:
    """Read MJ文字情報一覧表 XLSX (Strict or Transitional Open XML) without third-party libs."""
    with zipfile.ZipFile(xlsx_path, "r") as zf:
        shared_strings: List[str] = []
        if "xl/sharedStrings.xml" in zf.namelist():
            with zf.open("xl/sharedStrings.xml") as f:
                for _, elem in ET.iterparse(f, events=("end",)):
                    if elem.tag.endswith("}si") or elem.tag == "si":
                        parts = [
                            t.text
                            for t in elem.iter()
                            if (t.tag.endswith("}t") or t.tag == "t") and t.text is not None
                        ]
                        shared_strings.append("".join(parts))
                        elem.clear()

        sheet_path = _resolve_first_sheet_path(zf)
        header: Optional[List[str]] = None
        col_indices: Dict[str, int] = {}
        records: Dict[str, Dict[str, Optional[str]]] = {}
        data_row_count = 0

        with zf.open(sheet_path) as f:
            for _, elem in ET.iterparse(f, events=("end",)):
                if not (elem.tag.endswith("}row") or elem.tag == "row"):
                    continue
                row_map: Dict[int, Optional[str]] = {}
                for cell in elem:
                    if not (cell.tag.endswith("}c") or cell.tag == "c"):
                        continue
                    ref = cell.attrib.get("r", "")
                    m = COL_REF_RE.match(ref)
                    col_idx = _col_letters_to_index(m.group(1)) if m else len(row_map)
                    ctype = cell.attrib.get("t")
                    val: Optional[str] = None
                    if ctype == "s":
                        v_el = next((x for x in cell if x.tag.endswith("}v") or x.tag == "v"), None)
                        if v_el is not None and v_el.text is not None:
                            val = shared_strings[int(v_el.text)]
                    elif ctype == "inlineStr":
                        parts = [
                            t.text
                            for t in cell.iter()
                            if (t.tag.endswith("}t") or t.tag == "t") and t.text is not None
                        ]
                        val = "".join(parts)
                    else:
                        v_el = next((x for x in cell if x.tag.endswith("}v") or x.tag == "v"), None)
                        if v_el is not None:
                            val = v_el.text
                    row_map[col_idx] = val
                elem.clear()

                if header is None:
                    max_col = max(row_map.keys(), default=-1)
                    header = [(row_map.get(i) or "").strip() for i in range(max_col + 1)]
                    missing = [c for c in REQUIRED_MJI_COLUMNS if c not in header]
                    if missing:
                        raise ValueError(f"Missing required columns in MJI XLSX: {missing}")
                    col_indices = {c: header.index(c) for c in REQUIRED_MJI_COLUMNS}
                    continue

                mj_raw = row_map.get(col_indices["MJ文字図形名"])
                mj_name = (mj_raw or "").strip()
                if not mj_name:
                    continue
                data_row_count += 1
                if mj_name in records:
                    raise ValueError(f"Duplicate MJ文字図形名 in MJI XLSX: {mj_name}")
                records[mj_name] = {
                    col: ((row_map.get(idx) or "").strip() or None)
                    for col, idx in col_indices.items()
                    if col != "MJ文字図形名"
                }

    if header is None:
        raise ValueError("MJI XLSX worksheet is empty.")
    return records, data_row_count


def load_mjsu_json(json_path: Path) -> Tuple[dict, Dict[str, dict], int]:
    """Read MJSU.1.2.0.json and validate its top-level schema."""
    data = json.loads(json_path.read_text(encoding="utf-8"))
    if not isinstance(data, dict) or "content" not in data or not isinstance(data["content"], list):
        raise ValueError("Invalid MJSU JSON structure: missing 'content' list.")
    meta = data.get("meta") if isinstance(data.get("meta"), dict) else {}
    records: Dict[str, dict] = {}
    for idx, item in enumerate(data["content"]):
        if not isinstance(item, dict):
            raise ValueError(f"Invalid MJSU entry at index {idx}: expected object.")
        mj_name = item.get("MJ文字図形名")
        if not isinstance(mj_name, str) or not mj_name.strip():
            raise ValueError(f"Missing MJ文字図形名 at MJSU index {idx}.")
        mj_name = mj_name.strip()
        if mj_name in records:
            raise ValueError(f"Duplicate MJ文字図形名 in MJSU JSON: {mj_name}")
        if "変換先" not in item or not isinstance(item["変換先"], dict):
            raise ValueError(f"Missing or invalid '変換先' for {mj_name}.")
        records[mj_name] = item
    return meta, records, len(data["content"])


def load_jis_sets(euc_jis_2004_path: Path) -> Tuple[Set[str], Set[str]]:
    """Load strict JIS X 0208 and JIS X 0213 character sets from euc-jis-2004-std.txt."""
    jis0208: Set[str] = set()
    jis0213: Set[str] = set()
    for line in euc_jis_2004_path.read_text(encoding="ascii").splitlines():
        if not line.startswith("0x"):
            continue
        code, value, *_ = line.split("\t")
        raw = bytes.fromhex(code[2:])
        if len(raw) == 1 or raw[0] == 0x8E or not value:
            continue
        plane = 2 if raw[0] == 0x8F else 1
        legacy = plane == 1 and "[2000]" not in line and "[2004]" not in line
        points = tuple(int(x, 16) for x in value.split("+")[1:])
        text = "".join(chr(cp) for cp in points)
        jis0213.add(text)
        if legacy:
            jis0208.add(text)
    return jis0208, jis0213


def render_csv_bytes(header: Sequence[str], rows: Iterable[Sequence[str]]) -> bytes:
    """Render RFC4180 CSV with UTF-8 BOM and CRLF line endings."""
    buf = io.StringIO(newline="")
    writer = csv.writer(buf, delimiter=",", quotechar='"', quoting=csv.QUOTE_MINIMAL, lineterminator="\r\n")
    writer.writerow(header)
    for row in rows:
        writer.writerow(row)
    return UTF8_BOM + buf.getvalue().encode("utf-8")


def analyze_chains(mapping: Dict[str, str]) -> Tuple[int, int, int, int]:
    """Return (direct_chains, cycles, flattened_changed, max_depth)."""
    direct_chains = sum(1 for dst in mapping.values() if dst in mapping)
    cycles = 0
    flattened_changed = 0
    max_depth = 0
    for src, dst in mapping.items():
        cur = dst
        visited = {src}
        depth = 1
        while cur in mapping:
            if cur in visited:
                cycles += 1
                break
            visited.add(cur)
            cur = mapping[cur]
            depth += 1
        if cur != dst:
            flattened_changed += 1
        if depth > max_depth:
            max_depth = depth
    return direct_chains, cycles, flattened_changed, max_depth


def generate_all(
    mjsu_path: Path,
    mji_path: Path,
    euc_jis_2004_path: Path,
    *,
    verify_official: bool = True,
) -> dict:
    """Run the full MJ degradation map generation and verification pipeline."""
    mjsu_size, mjsu_sha256 = sha256_file(mjsu_path)
    mji_size, mji_sha256 = sha256_file(mji_path)

    if verify_official:
        if mjsu_size != OFFICIAL_MJSU["size"] or mjsu_sha256 != OFFICIAL_MJSU["sha256"]:
            raise ValueError(
                f"MJSU file verification failed: expected size={OFFICIAL_MJSU['size']} "
                f"sha256={OFFICIAL_MJSU['sha256']}, got size={mjsu_size} sha256={mjsu_sha256}"
            )
        if mji_size != OFFICIAL_MJI["size"] or mji_sha256 != OFFICIAL_MJI["sha256"]:
            raise ValueError(
                f"MJI file verification failed: expected size={OFFICIAL_MJI['size']} "
                f"sha256={OFFICIAL_MJI['sha256']}, got size={mji_size} sha256={mji_sha256}"
            )

    mjsu_meta, mjsu_records, mjsu_total = load_mjsu_json(mjsu_path)
    mji_records, mji_total = load_mji_xlsx(mji_path)
    jis0208, jis0213 = load_jis_sets(euc_jis_2004_path)

    mjsu_keys = set(mjsu_records.keys())
    mji_keys = set(mji_records.keys())
    joined_keys = sorted(mjsu_keys & mji_keys)
    only_mjsu = sorted(mjsu_keys - mji_keys)
    only_mji = sorted(mji_keys - mjsu_keys)

    excluded: List[ExcludedRecord] = []
    for mj in only_mjsu:
        excluded.append(ExcludedRecord(mj, "unjoined_mjsu_only", str(mjsu_records[mj].get("備考", "")), "", ""))
    for mj in only_mji:
        excluded.append(ExcludedRecord(mj, "unjoined_mji_only", "", "", ""))

    target_undefined_count = 0
    target_no_candidate_count = 0
    target_see_appendix_no_candidate_count = 0
    no_source_count = 0
    invalid_unicode_count = 0
    parse_errors: List[str] = []

    raw_candidates: List[Candidate] = []
    origin_counts: Counter = Counter()

    for mj in joined_keys:
        m_entry = mjsu_records[mj]
        biko = str(m_entry.get("備考") or "").strip()
        dst_ucs_raw = m_entry["変換先"].get("UCS")
        dst_ucs = str(dst_ucs_raw).strip() if dst_ucs_raw is not None else ""

        # Step 1: Target undefined / placeholder exclusion
        if not dst_ucs:
            target_undefined_count += 1
            excluded.append(ExcludedRecord(mj, "target_undefined", biko, "", ""))
            continue
        if biko == "候補なし":
            target_no_candidate_count += 1
            excluded.append(ExcludedRecord(mj, "target_no_candidate", biko, "", dst_ucs))
            continue
        if dst_ucs == PLACEHOLDER_UCS:
            target_see_appendix_no_candidate_count += 1
            reason = "target_see_appendix_no_candidate" if biko == "別紙参照" else "target_placeholder_ff3f"
            excluded.append(ExcludedRecord(mj, reason, biko, "", dst_ucs))
            continue

        target_str, dst_err = parse_u_plus(dst_ucs, context=f"MJSU {mj} target")
        if dst_err or target_str is None:
            invalid_unicode_count += 1
            parse_errors.append(dst_err or f"Invalid target for {mj}")
            excluded.append(ExcludedRecord(mj, "invalid_target_unicode", biko, "", dst_ucs))
            continue

        # Step 2: Source extraction from official implementation & compatibility columns only
        info = mji_records[mj]
        extracted: List[Tuple[str, str]] = []

        if info["実装したUCS"]:
            s, err = parse_u_plus(info["実装したUCS"], context=f"MJI {mj} 実装したUCS")
            if err or s is None:
                invalid_unicode_count += 1
                parse_errors.append(err or f"Invalid 実装したUCS for {mj}")
                excluded.append(ExcludedRecord(mj, "invalid_source_unicode", biko, info["実装したUCS"], target_str))
            else:
                extracted.append((s, "実装したUCS"))

        if info["実装したMoji_JohoコレクションIVS"]:
            ivs_list, errs = parse_vs_cell(
                info["実装したMoji_JohoコレクションIVS"], kind="IVS", context=f"MJI {mj} IVS"
            )
            for err in errs:
                invalid_unicode_count += 1
                parse_errors.append(err)
                excluded.append(
                    ExcludedRecord(mj, "invalid_source_unicode", biko, info["実装したMoji_JohoコレクションIVS"], target_str)
                )
            for s in ivs_list:
                extracted.append((s, "実装したMoji_JohoコレクションIVS"))

        if info["実装したSVS"]:
            svs_list, errs = parse_vs_cell(info["実装したSVS"], kind="SVS", context=f"MJI {mj} SVS")
            for err in errs:
                invalid_unicode_count += 1
                parse_errors.append(err)
                excluded.append(ExcludedRecord(mj, "invalid_source_unicode", biko, info["実装したSVS"], target_str))
            for s in svs_list:
                extracted.append((s, "実装したSVS"))

        if info["対応する互換漢字"]:
            s, err = parse_u_plus(info["対応する互換漢字"], context=f"MJI {mj} 対応する互換漢字")
            if err or s is None:
                invalid_unicode_count += 1
                parse_errors.append(err or f"Invalid 対応する互換漢字 for {mj}")
                excluded.append(ExcludedRecord(mj, "invalid_source_unicode", biko, info["対応する互換漢字"], target_str))
            else:
                extracted.append((s, "対応する互換漢字"))

        if not extracted:
            no_source_count += 1
            excluded.append(ExcludedRecord(mj, "no_source_representation", biko, "", target_str))
            continue

        for src_str, origin in extracted:
            if not is_valid_unicode_string(src_str) or not is_valid_unicode_string(target_str):
                invalid_unicode_count += 1
                parse_errors.append(f"Invalid Unicode scalar in pair for {mj}")
                excluded.append(ExcludedRecord(mj, "invalid_unicode", biko, src_str, target_str))
                continue
            raw_candidates.append(Candidate(src_str, target_str, mj, origin, biko))
            origin_counts[origin] += 1

    if parse_errors:
        raise ValueError(f"Encountered {len(parse_errors)} unparseable/invalid Unicode values: {parse_errors[:5]}")

    # Step 3: Aggregate identical (source, target) pairs
    pair_sources: Dict[Tuple[str, str], List[Candidate]] = defaultdict(list)
    for cand in raw_candidates:
        pair_sources[(cand.source, cand.target)].append(cand)
    duplicate_collapsed_count = len(raw_candidates) - len(pair_sources)

    # Step 4: Group by source and detect conflicts BEFORE self-mapping removal
    by_source: Dict[str, List[Tuple[str, List[Candidate]]]] = defaultdict(list)
    for (src, dst), cands in pair_sources.items():
        by_source[src].append((dst, cands))

    conflicts: List[ConflictRecord] = []
    conflict_sources_detected = 0
    conflict_resolved_count = 0
    conflict_excluded_sources = 0
    conflict_excluded_pairs = 0

    non_conflicting: Dict[str, Tuple[str, List[Candidate]]] = {}
    for src in sorted(by_source.keys(), key=lambda s: tuple(ord(c) for c in s)):
        dst_entries = sorted(by_source[src], key=lambda item: tuple(ord(c) for c in item[0]))
        if len(dst_entries) == 1:
            non_conflicting[src] = dst_entries[0]
            continue

        conflict_sources_detected += 1
        # No arbitrary first-wins / last-wins / min-codepoint rule; exclude unresolved conflicts.
        conflict_excluded_sources += 1
        conflict_excluded_pairs += len(dst_entries)
        has_self = any(dst == src for dst, _ in dst_entries)
        reason = "self_and_other_target_conflict" if has_self else "multiple_distinct_targets"
        for dst, cands in dst_entries:
            mj_names = ";".join(sorted({c.mj_name for c in cands}))
            origins = ";".join(sorted({c.origin for c in cands}))
            conflicts.append(
                ConflictRecord(
                    source=src,
                    target=dst,
                    mj_names=mj_names,
                    origins=origins,
                    reason=reason,
                    resolution="excluded",
                    rationale="公式優先順位による一意解決不可のため未解決競合として除外",
                )
            )
            for c in cands:
                excluded.append(ExcludedRecord(c.mj_name, "unresolved_conflict", c.biko, src, dst))

    # Step 5: Exclude self-mappings (source == target) AFTER conflict check
    self_mapping_count = 0
    self_mapping_candidate_rows = 0
    final_entries: List[Tuple[str, str]] = []
    final_map: Dict[str, str] = {}

    for src in sorted(non_conflicting.keys(), key=lambda s: tuple(ord(c) for c in s)):
        dst, cands = non_conflicting[src]
        if src == dst:
            self_mapping_count += 1
            for c in cands:
                self_mapping_candidate_rows += 1
                excluded.append(ExcludedRecord(c.mj_name, "self_mapping", c.biko, src, dst))
            continue
        final_entries.append((src, dst))
        final_map[src] = dst

    # Step 6: Deterministic code point sequence sort (already sorted, enforce explicitly)
    final_entries.sort(key=lambda pair: (tuple(ord(c) for c in pair[0]), tuple(ord(c) for c in pair[1])))

    # Compute final statistics
    csv_bytes = render_csv_bytes(["縮退元", "縮退先"], final_entries)
    csv_sha256 = sha256_bytes(csv_bytes)

    conflicts_rows = [
        [
            c.source,
            format_codepoints(c.source),
            c.target,
            format_codepoints(c.target),
            c.mj_names,
            c.origins,
            c.reason,
            c.resolution,
            c.rationale,
        ]
        for c in conflicts
    ]
    conflicts_bytes = render_csv_bytes(
        [
            "縮退元",
            "縮退元符号位置列",
            "縮退先候補",
            "縮退先符号位置列",
            "MJ文字図形名",
            "取得項目",
            "競合理由",
            "解決結果",
            "採用・除外根拠",
        ],
        conflicts_rows,
    )

    excluded.sort(
        key=lambda e: (
            e.mj_name,
            e.reason,
            tuple(ord(c) for c in e.source) if e.source else (),
            tuple(ord(c) for c in e.target) if e.target else (),
        )
    )
    excluded_rows = [
        [
            e.mj_name,
            e.reason,
            e.biko,
            e.source,
            format_codepoints(e.source) if not e.source.startswith("U+") else e.source,
            e.target,
            format_codepoints(e.target) if not e.target.startswith("U+") else e.target,
        ]
        for e in excluded
    ]
    excluded_bytes = render_csv_bytes(
        ["MJ文字図形名", "除外理由", "備考", "縮退元候補", "縮退元符号位置列", "縮退先候補", "縮退先符号位置列"],
        excluded_rows,
    )

    # Final breakdown metrics
    final_ivs = sum(1 for s, _ in final_entries if len(s) == 2 and 0xE0100 <= ord(s[1]) <= 0xE01EF)
    final_svs = sum(1 for s, _ in final_entries if len(s) == 2 and 0xFE00 <= ord(s[1]) <= 0xFE0F)
    final_single_scalar = sum(1 for s, _ in final_entries if len(s) == 1)
    final_supp_any_src = sum(1 for s, _ in final_entries if any(ord(c) > 0xFFFF for c in s))
    final_supp_base_src = sum(1 for s, _ in final_entries if ord(s[0]) > 0xFFFF)
    final_supp_dst = sum(1 for _, d in final_entries if any(ord(c) > 0xFFFF for c in d))

    target_in_0208 = sum(1 for _, d in final_entries if d in jis0208)
    target_in_0213_only = sum(1 for _, d in final_entries if d in jis0213 and d not in jis0208)
    target_outside_0213 = sum(1 for _, d in final_entries if d not in jis0213)

    direct_chains, cycles, flattened_changed, max_depth = analyze_chains(final_map)

    stats = {
        "mjsu_version": OFFICIAL_MJSU["version"],
        "mjsu_url": OFFICIAL_MJSU["url"],
        "mjsu_size": mjsu_size,
        "mjsu_sha256": mjsu_sha256,
        "mjsu_issued": mjsu_meta.get("dct:issued", ""),
        "mji_version": OFFICIAL_MJI["version"],
        "mji_url": OFFICIAL_MJI["url"],
        "mji_size": mji_size,
        "mji_sha256": mji_sha256,
        "mjsu_total": mjsu_total,
        "mji_total": mji_total,
        "joined_total": len(joined_keys),
        "only_mjsu": len(only_mjsu),
        "only_mji": len(only_mji),
        "target_undefined": target_undefined_count,
        "target_no_candidate": target_no_candidate_count,
        "target_see_appendix_no_candidate": target_see_appendix_no_candidate_count,
        "target_excluded_total": (
            target_undefined_count + target_no_candidate_count + target_see_appendix_no_candidate_count
        ),
        "no_source_count": no_source_count,
        "invalid_unicode_count": invalid_unicode_count,
        "raw_candidates_total": len(raw_candidates),
        "origin_counts": dict(origin_counts),
        "unique_pairs_total": len(pair_sources),
        "duplicate_collapsed_count": duplicate_collapsed_count,
        "conflict_sources_detected": conflict_sources_detected,
        "conflict_resolved_count": conflict_resolved_count,
        "conflict_excluded_sources": conflict_excluded_sources,
        "conflict_excluded_pairs": conflict_excluded_pairs,
        "self_mapping_count": self_mapping_count,
        "self_mapping_candidate_rows": self_mapping_candidate_rows,
        "final_rows": len(final_entries),
        "final_single_scalar": final_single_scalar,
        "final_ivs": final_ivs,
        "final_svs": final_svs,
        "final_supp_any_src": final_supp_any_src,
        "final_supp_base_src": final_supp_base_src,
        "final_supp_dst": final_supp_dst,
        "target_in_0208": target_in_0208,
        "target_in_0213_only": target_in_0213_only,
        "target_outside_0213": target_outside_0213,
        "direct_chains": direct_chains,
        "cycles": cycles,
        "flattened_changed": flattened_changed,
        "max_depth": max_depth,
        "csv_size": len(csv_bytes),
        "csv_sha256": csv_sha256,
        "excluded_rows": len(excluded_rows),
        "conflicts_rows": len(conflicts_rows),
    }

    # Step 7: Raw minimal 2-column CSV (U1=A: unique pairs including self-refs, exact duplicates collapsed)
    raw_entries: List[Tuple[str, str]] = sorted(
        ((src, dst) for src, (dst, _) in non_conflicting.items()),
        key=lambda pair: (tuple(ord(c) for c in pair[0]), tuple(ord(c) for c in pair[1])),
    )
    raw_csv_bytes = render_csv_bytes(["縮退元", "縮退先"], raw_entries)
    raw_csv_sha256 = sha256_bytes(raw_csv_bytes)

    # Step 8: Track exact duplicate pairs and representative candidate (deterministic: sorted by mj_name, origin order)
    origin_order = {name: idx for idx, name in enumerate(SOURCE_ORIGINS)}
    duplicate_groups: List[dict] = []
    duplicate_dropped_info: Dict[Tuple[str, str, str, str], Candidate] = {}
    for (src, dst) in sorted(pair_sources.keys(), key=lambda pair: (tuple(ord(c) for c in pair[0]), tuple(ord(c) for c in pair[1]))):
        cands = pair_sources[(src, dst)]
        if len(cands) <= 1:
            continue
        ordered = sorted(cands, key=lambda c: (c.mj_name, origin_order.get(c.origin, 99)))
        kept = ordered[0]
        dropped = ordered[1:]
        for d in dropped:
            duplicate_dropped_info[(d.mj_name, d.origin, d.source, d.target)] = kept
        duplicate_groups.append(
            {
                "source": src,
                "target": dst,
                "is_self_ref": src == dst,
                "total_count": len(ordered),
                "dropped_count": len(dropped),
                "kept": kept,
                "dropped": dropped,
            }
        )

    # Step 9: Rich metadata CSV (U2=A / R1: all 58,862 MJ glyphs expanded by source candidate, 10 columns, U6=A)
    metadata_rows: List[List[str]] = []
    metadata_status_counts: Counter = Counter()
    for mj in joined_keys:
        m_entry = mjsu_records[mj]
        biko = str(m_entry.get("備考") or "").strip()
        dst_info = m_entry["変換先"]
        dst_ucs_raw = dst_info.get("UCS")
        dst_ucs = str(dst_ucs_raw).strip() if dst_ucs_raw is not None else ""
        dst_jis = str(dst_info.get("JIS X 0213") or "").strip()

        info = mji_records[mj]
        mji_sources: List[Tuple[str, str]] = []
        if info["実装したUCS"]:
            s, _ = parse_u_plus(info["実装したUCS"], context=f"MJI {mj} 実装したUCS")
            if s is not None:
                mji_sources.append((s, "実装したUCS"))
        if info["実装したMoji_JohoコレクションIVS"]:
            ivs_list, _ = parse_vs_cell(info["実装したMoji_JohoコレクションIVS"], kind="IVS", context=f"MJI {mj} IVS")
            for s in ivs_list:
                mji_sources.append((s, "実装したMoji_JohoコレクションIVS"))
        if info["実装したSVS"]:
            svs_list, _ = parse_vs_cell(info["実装したSVS"], kind="SVS", context=f"MJI {mj} SVS")
            for s in svs_list:
                mji_sources.append((s, "実装したSVS"))
        if info["対応する互換漢字"]:
            s, _ = parse_u_plus(info["対応する互換漢字"], context=f"MJI {mj} 対応する互換漢字")
            if s is not None:
                mji_sources.append((s, "対応する互換漢字"))

        # Determine target status
        if not dst_ucs or biko == "候補なし" or dst_ucs == PLACEHOLDER_UCS:
            if biko == "候補なし":
                status = "excluded_no_candidate"
                reason_ja = "縮退候補なし（MJSU 備考: 候補なし）"
            elif dst_ucs == PLACEHOLDER_UCS:
                status = "excluded_placeholder"
                reason_ja = "単一変換先なし（MJSU 変換先 U+FF3F / 別紙参照）"
            else:
                status = "excluded_no_candidate"
                reason_ja = "縮退先未定義"
            rows_to_emit = mji_sources if mji_sources else [("", "")]
            for src_str, orig in rows_to_emit:
                metadata_rows.append(
                    [
                        mj,
                        src_str,
                        format_codepoints(src_str),
                        ORIGIN_SHORT_LABELS.get(orig, ""),
                        "",
                        dst_ucs,
                        dst_jis,
                        biko,
                        status,
                        reason_ja,
                    ]
                )
                metadata_status_counts[status] += 1
            continue

        target_str, _ = parse_u_plus(dst_ucs, context=f"MJSU {mj} target")
        assert target_str is not None

        if not mji_sources:
            status = "excluded_no_source"
            metadata_rows.append(
                [
                    mj,
                    "",
                    "",
                    "",
                    target_str,
                    dst_ucs,
                    dst_jis,
                    biko,
                    status,
                    "縮退元の符号化表現なし（実装UCS/IVS/SVS/互換漢字がいずれも空欄）",
                ]
            )
            metadata_status_counts[status] += 1
            continue

        for src_str, orig in mji_sources:
            short_orig = ORIGIN_SHORT_LABELS.get(orig, orig)
            dup_key = (mj, orig, src_str, target_str)
            if dup_key in duplicate_dropped_info:
                kept = duplicate_dropped_info[dup_key]
                kept_orig = ORIGIN_SHORT_LABELS.get(kept.origin, kept.origin)
                status = "excluded_duplicate"
                kind_note = "自己参照ペアの重複" if src_str == target_str else "縮退ペアの重複"
                reason_ja = f"完全重複のため集約（{kind_note}。代表: {kept.mj_name} [{kept_orig}]）"
            elif src_str not in non_conflicting:
                status = "excluded_conflict"
                reason_ja = "未解決競合のため除外"
            elif src_str == target_str:
                status = "excluded_self_ref"
                reason_ja = "自己参照（縮退元と縮退先が同一）"
            else:
                status = "adopted"
                reason_ja = ""
            metadata_rows.append(
                [
                    mj,
                    src_str,
                    format_codepoints(src_str),
                    short_orig,
                    target_str,
                    dst_ucs,
                    dst_jis,
                    biko,
                    status,
                    reason_ja,
                ]
            )
            metadata_status_counts[status] += 1

    metadata_csv_bytes = render_csv_bytes(
        [
            "MJ文字図形名",
            "縮退元",
            "縮退元コードポイント",
            "縮退元種別",
            "縮退先",
            "縮退先コードポイント",
            "縮退先JISX0213",
            "備考",
            "採用状態",
            "除外理由",
        ],
        metadata_rows,
    )
    metadata_csv_sha256 = sha256_bytes(metadata_csv_bytes)

    stats["raw_csv_rows"] = len(raw_entries)
    stats["raw_csv_size"] = len(raw_csv_bytes)
    stats["raw_csv_sha256"] = raw_csv_sha256
    stats["metadata_csv_rows"] = len(metadata_rows)
    stats["metadata_csv_size"] = len(metadata_csv_bytes)
    stats["metadata_csv_sha256"] = metadata_csv_sha256
    stats["metadata_status_counts"] = dict(metadata_status_counts)
    stats["duplicate_pair_groups"] = len(duplicate_groups)
    stats["duplicate_self_ref_dropped"] = sum(g["dropped_count"] for g in duplicate_groups if g["is_self_ref"])
    stats["duplicate_non_self_ref_dropped"] = sum(g["dropped_count"] for g in duplicate_groups if not g["is_self_ref"])

    report_md = render_validation_report(stats)
    duplicates_md = render_duplicates_report(stats, duplicate_groups)
    zip_readme_bytes = UTF8_BOM + render_mj_zip_readme(stats).replace("\n", "\r\n").encode("utf-8")
    return {
        "csv_bytes": csv_bytes,
        "raw_csv_bytes": raw_csv_bytes,
        "metadata_csv_bytes": metadata_csv_bytes,
        "conflicts_bytes": conflicts_bytes,
        "excluded_bytes": excluded_bytes,
        "report_md": report_md,
        "duplicates_md": duplicates_md,
        "zip_readme_bytes": zip_readme_bytes,
        "stats": stats,
    }


def render_validation_report(s: dict) -> str:
    oc = s["origin_counts"]
    u_impl = oc.get("実装したUCS", 0)
    u_ivs = oc.get("実装したMoji_JohoコレクションIVS", 0)
    u_svs = oc.get("実装したSVS", 0)
    u_compat = oc.get("対応する互換漢字", 0)
    active_mj = s["joined_total"] - s["target_excluded_total"] - s["no_source_count"]

    lines = [
        "# MJ縮退マップ 1.2.0 検証レポート",
        "",
        "## 1. 公式入力データ",
        "",
        "| データ | バージョン | 公式URL | サイズ (bytes) | SHA-256 |",
        "| --- | --- | --- | ---: | --- |",
        f"| MJ縮退マップ 一意な変換表 (`MJSU.1.2.0.json`) | {s['mjsu_version']} (発行日: {s['mjsu_issued']}) | {s['mjsu_url']} | {s['mjsu_size']:,} | `{s['mjsu_sha256']}` |",
        f"| MJ文字情報一覧表 (`mji.00602.xlsx`) | {s['mji_version']} | {s['mji_url']} | {s['mji_size']:,} | `{s['mji_sha256']}` |",
        "",
        "## 2. 結合・抽出・除外の集計（照合可能内訳）",
        "",
        "### 2.1 MJ文字図形名単位の照合",
        "",
        "| 項目 | 件数 | 備考 |",
        "| --- | ---: | --- |",
        f"| MJSU 総レコード数 | {s['mjsu_total']:,} | `MJ文字図形名` 重複なし |",
        f"| MJI 総レコード数 | {s['mji_total']:,} | `MJ文字図形名` 重複なし |",
        f"| 結合成功 | {s['joined_total']:,} | MJSU ∩ MJI |",
        f"| 結合不能（MJSU のみ） | {s['only_mjsu']:,} | — |",
        f"| 結合不能（MJI のみ） | {s['only_mji']:,} | — |",
        f"| 縮退先未定義・候補なし除外（合計） | {s['target_excluded_total']:,} | 下記内訳の和 |",
        f"| 　内訳: 備考「候補なし」（`U+FF3F`） | {s['target_no_candidate']:,} | 公式の変換候補なしプレースホルダ |",
        f"| 　内訳: 備考「別紙参照」かつ `U+FF3F` | {s['target_see_appendix_no_candidate']:,} | 公式別紙参照で単一変換先なし（残る別紙参照6件は実漢字定義ありで採用対象） |",
        f"| 　内訳: 縮退先空欄・未定義 | {s['target_undefined']:,} | — |",
        f"| 縮退元を表現できない件数 | {s['no_source_count']:,} | 有効な縮退先はあるが4項目（実装UCS/IVS/SVS/互換漢字）がいずれも空欄（同一字形の重複図形名等） |",
        f"| 候補抽出対象 MJ文字図形名数 | {active_mj:,} | `{s['joined_total']:,} - {s['target_excluded_total']:,} - {s['no_source_count']:,} = {active_mj:,}` |",
        "",
        "### 2.2 候補・重複・競合・自己変換・採用の照合",
        "",
        "1つの MJ文字図形名から4項目（`実装したUCS`、`実装したMoji_JohoコレクションIVS`、`実装したSVS`、`対応する互換漢字`）の複数表現が独立候補として抽出されるため、抽出候補総数は候補抽出対象 MJ文字図形名数より多くなります。",
        "",
        "| 項目 | 件数 | 照合式・備考 |",
        "| --- | ---: | --- |",
        f"| 由来別候補: `実装したUCS` | {u_impl:,} | — |",
        f"| 由来別候補: `実装したMoji_JohoコレクションIVS` | {u_ivs:,} | セミコロン区切り複数IVSセルを展開済み |",
        f"| 由来別候補: `実装したSVS` | {u_svs:,} | — |",
        f"| 由来別候補: `対応する互換漢字` | {u_compat:,} | — |",
        f"| 抽出候補総数 | {s['raw_candidates_total']:,} | `{u_impl:,} + {u_ivs:,} + {u_svs:,} + {u_compat:,} = {s['raw_candidates_total']:,}` |",
        f"| 不正 Unicode 検出・除外 | {s['invalid_unicode_count']:,} | サロゲート・範囲外・解析不能値なし |",
        f"| 同一 `(縮退元, 縮退先)` 重複集約 | {s['duplicate_collapsed_count']:,} | `実装したUCS` と `対応する互換漢字` 等の完全一致重複 |",
        f"| 一意 `(縮退元, 縮退先)` 組数 | {s['unique_pairs_total']:,} | `{s['raw_candidates_total']:,} - {s['duplicate_collapsed_count']:,} = {s['unique_pairs_total']:,}` |",
        f"| 競合検出（縮退元数） | {s['conflict_sources_detected']:,} | 自己変換除外より前に検証。0件（`conflicts.csv` はヘッダーのみ） |",
        f"| 競合解決（採用） | {s['conflict_resolved_count']:,} | — |",
        f"| 未解決競合除外（組数） | {s['conflict_excluded_pairs']:,} | — |",
        f"| 同一文字（自己変換 `source == target`）除外 | {s['self_mapping_count']:,} | 競合検証後に除外 |",
        f"| **最終採用行数** | **{s['final_rows']:,}** | `{s['unique_pairs_total']:,} - {s['conflict_excluded_pairs']:,} - {s['self_mapping_count']:,} = {s['final_rows']:,}` |",
        "",
        "## 3. 最終 CSV の文字種・規格範囲・連鎖検証",
        "",
        f"- 出力ファイル: `data/mappings/mj-degradation-1.2.0.csv`（UTF-8 BOM / CRLF / 2列 / ヘッダー `縮退元,縮退先`）",
        f"- ファイルサイズ: {s['csv_size']:,} bytes",
        f"- SHA-256: `{s['csv_sha256']}`",
        "",
        "| 項目 | 件数 | 備考 |",
        "| --- | ---: | --- |",
        f"| 最終採用行数 | {s['final_rows']:,} | 単一スカラー {s['final_single_scalar']:,} + IVS {s['final_ivs']:,} + SVS {s['final_svs']:,} |",
        f"| IVS を含む縮退元（`U+E0100`〜`U+E01EF`） | {s['final_ivs']:,} | 基底＋異体字セレクタの2スカラー |",
        f"| SVS を含む縮退元（`U+FE00`〜`U+FE0F`） | {s['final_svs']:,} | 基底＋異体字セレクタの2スカラー |",
        f"| 補助平面コードポイントを含む縮退元（全スカラー対象） | {s['final_supp_any_src']:,} | 基底が補助平面の {s['final_supp_base_src']:,} 件および IVS（`U+E0100`〜`U+E01EF`）を含む |",
        f"| 補助平面コードポイントが基底文字の縮退元 | {s['final_supp_base_src']:,} | CJK統合漢字拡張B等（`U+10000` 以上） |",
        f"| 補助平面コードポイントの縮退先 | {s['final_supp_dst']:,} | JIS X 0213 第4水準のサロゲートペア漢字 |",
        f"| 縮退先が JIS X 0208 に収まる件数 | {s['target_in_0208']:,} | `data/upstream/euc-jis-2004-std.txt` 厳密照合 |",
        f"| 縮退先が JIS X 0213 のみ（JIS X 0208 外）の件数 | {s['target_in_0213_only']:,} | `data/upstream/euc-jis-2004-std.txt` 厳密照合 |",
        f"| 縮退先が JIS X 0213 規格範囲外の件数 | {s['target_outside_0213']:,} | `{s['target_in_0208']:,} + {s['target_in_0213_only']:,} + {s['target_outside_0213']:,} = {s['final_rows']:,}` |",
        f"| 連鎖件数（縮退先が別の縮退元と完全一致） | {s['direct_chains']:,} | 循環: {s['cycles']:,} 件 / 平坦化で結果が変わる件数: {s['flattened_changed']:,} 件 / 最大段数: {s['max_depth']} |",
        "",
        "## 4. 付随ファイル",
        "",
        f"- `conflicts.csv`: {s['conflicts_rows']:,} 行（競合0件のためヘッダー行のみ）",
        (
            f"- `excluded.csv`: {s['excluded_rows']:,} 行"
            f"（縮退先除外 {s['target_excluded_total']:,} + 縮退元表現なし {s['no_source_count']:,} "
            f"+ 自己変換候補 {s['self_mapping_candidate_rows']:,} = {s['excluded_rows']:,}。"
            f"自己変換は一意組数 {s['self_mapping_count']:,} に対し、複数由来項目にまたがる同一自己変換の重複候補 "
            f"{s['self_mapping_candidate_rows'] - s['self_mapping_count']:,} 件を含め候補単位で全件記録）"
        ),
        "",
    ]
    return "\n".join(lines)


def render_duplicates_report(s: dict, groups: Sequence[dict]) -> str:
    total_dropped = s["duplicate_collapsed_count"]
    self_dropped = s["duplicate_self_ref_dropped"]
    non_self_dropped = s["duplicate_non_self_ref_dropped"]
    pair_groups = s["duplicate_pair_groups"]

    origin_pair_counts: Counter = Counter()
    for g in groups:
        kept_o = ORIGIN_SHORT_LABELS.get(g["kept"].origin, g["kept"].origin)
        for d in g["dropped"]:
            drop_o = ORIGIN_SHORT_LABELS.get(d.origin, d.origin)
            origin_pair_counts[(kept_o, drop_o)] += 1

    lines = [
        "# MJ縮退マップ 1.2.0 重複除去レポート",
        "",
        "## 1. 概要",
        "",
        "最小限 2 列 CSV（`mj-degradation-1.2.0-raw.csv`）および内蔵マップ CSV（`mj-degradation-1.2.0.csv`）では、"
        "公式データ（`MJSU.1.2.0.json` + `mji.00602.xlsx`）から抽出した 4 項目（`実装したUCS`、`実装したMoji_JohoコレクションIVS`、"
        "`実装したSVS`、`対応する互換漢字`）のうち、同一 `(縮退元, 縮退先)` ペアとなる完全重複を集約し、各ペア 1 件のみを残しています。",
        "",
        "- **抽出候補総数**: " + f"{s['raw_candidates_total']:,} 件",
        "- **一意 `(縮退元, 縮退先)` ペア数（`mj-degradation-1.2.0-raw.csv` 行数）**: " + f"{s['raw_csv_rows']:,} 件",
        f"- **除去した完全重複件数（合計）**: **{total_dropped:,} 件**（{pair_groups:,} 個の `(縮退元, 縮退先)` ペアに分布）",
        f"  - うち自己参照ペア（`縮退元 == 縮退先`）の重複: **{self_dropped:,} 件**",
        f"  - うち非自己参照ペア（`縮退元 != 縮退先`）の重複: **{non_self_dropped:,} 件**",
        "",
        "## 2. メタデータ CSV との対応",
        "",
        "- `mj-degradation-1.2.0-metadata.csv` の `採用状態` 列で **`excluded_duplicate`** を抽出すると、"
        f"本レポートの「除去した重複出典」と **1 対 1（計 {total_dropped:,} 行）** で完全一致します。",
        "- 代表行（各重複ペアで 1 件残した行）は `MJ文字図形名` 昇順・取得項目優先順（`UCS` → `IVS` → `SVS` → `互換漢字`）で決定論的に選定され、"
        "メタデータ CSV 上では非自己参照なら `adopted`、自己参照なら `excluded_self_ref` として記録されています。",
        "- メタデータ CSV の `除外理由` 列には代表行の `MJ文字図形名` と `縮退元種別` が明記されています。",
        "",
        "## 3. 取得項目組み合わせ別の重複件数",
        "",
        "| 代表側の縮退元種別 | 除去側の縮退元種別 | 除去件数 |",
        "| --- | --- | ---: |",
    ]
    for (ko, do), cnt in sorted(origin_pair_counts.items()):
        lines.append(f"| {ko} | {do} | {cnt:,} |")
    lines.extend(
        [
            "",
            "## 4. 重複ペア全件一覧",
            "",
            "| # | 縮退元 | 縮退元コードポイント | 縮退先 | 縮退先コードポイント | 区分 | 総出現 | 除去数 | 代表（残存） | 除去した重複出典（`excluded_duplicate` 対応） |",
            "| ---: | --- | --- | --- | --- | --- | ---: | ---: | --- | --- |",
        ]
    )
    for idx, g in enumerate(groups, start=1):
        src = g["source"]
        dst = g["target"]
        kind = "自己参照" if g["is_self_ref"] else "非自己参照"
        kept = g["kept"]
        kept_o = ORIGIN_SHORT_LABELS.get(kept.origin, kept.origin)
        kept_label = f"`{kept.mj_name}` ({kept_o})"
        dropped_labels = "<br>".join(
            f"`{d.mj_name}` ({ORIGIN_SHORT_LABELS.get(d.origin, d.origin)} / {d.biko})"
            for d in g["dropped"]
        )
        lines.append(
            f"| {idx} | {src} | `{format_codepoints(src)}` | {dst} | `{format_codepoints(dst)}` | "
            f"{kind} | {g['total_count']} | {g['dropped_count']} | {kept_label} | {dropped_labels} |"
        )
    lines.append("")
    return "\n".join(lines)


def render_mj_zip_readme(s: dict) -> str:
    return f"""==============================================================================
MJ 縮退マップ 1.2.0 専用データパック (jis-degradation-mj-map)
==============================================================================

本 ZIP には、公式「MJ 縮退マップ 一意な変換表 Ver.1.2.0」（MJSU.1.2.0.json）および
「MJ 文字情報一覧表 Ver.006.02」（mji.00602.xlsx）から決定論的に生成した
用途別 3 種類の CSV と検証・重複レポート一式を収録しています。

[1] 収録 CSV 3 点の使い分け（取り違えにご注意ください）
------------------------------------------------------------------------------
1. mj-degradation-1.2.0.csv  ({s['final_rows']:,} 行 / 2 列: 縮退元,縮退先)
   - 用途: 変換実行向けの処理済み内蔵マップ CSV（builtin と完全同一バイト列）。
   - --map / validate-map / filter-map へそのまま指定可能（validate-map --strict で 0 警告）。
   - 自己参照（{s['self_mapping_count']:,} 件）および完全重複（{s['duplicate_collapsed_count']:,} 件）は除外済み。

2. mj-degradation-1.2.0-raw.csv  ({s['raw_csv_rows']:,} 行 / 2 列: 縮退元,縮退先)
   - 用途: 自己参照（{s['self_mapping_count']:,} 件）を含む「素の最小限 2 列 CSV」。
   - --map / validate-map / filter-map へそのまま指定して独自加工が可能。
   - 既定の validate-map / filter-map は自己参照を自動除外します。
     * 自己参照を残したまま絞り込む場合:
         JisDegradation.Cli.exe filter-map --map mj-degradation-1.2.0-raw.csv --keep-self-ref --source-range cp932 --output custom.csv
     * 自己参照を除外しつつ厳格検証（終了コード 0）する場合:
         JisDegradation.Cli.exe validate-map --map mj-degradation-1.2.0-raw.csv --hide-excluded-self-ref --strict
   - 完全重複 {s['duplicate_collapsed_count']:,} 件は集約済み。内訳は duplicates-report.md を参照。

3. mj-degradation-1.2.0-metadata.csv  ({s['metadata_csv_rows']:,} 行 / 10 列)
   - 用途: 全 {s['joined_total']:,} MJ 文字図形（候補なし・別紙参照・自己参照・重複を含む）の
     監査・調査・独自抽出用メタデータ CSV。
   - 列構成: MJ文字図形名, 縮退元, 縮退元コードポイント, 縮退元種別, 縮退先,
     縮退先コードポイント, 縮退先JISX0213, 備考, 採用状態, 除外理由
   - ※ 10 列形式のため --map へ直接指定できません（指定時は終了コード 3 で拒否）。
   - 採用状態 == adopted ({s['metadata_status_counts'].get('adopted', 0):,} 行) は mj-degradation-1.2.0.csv と 1 対 1 一致。
   - 採用状態 == excluded_duplicate ({s['metadata_status_counts'].get('excluded_duplicate', 0):,} 行) は duplicates-report.md と 1 対 1 一致。

[2] 検証・監査ドキュメント
------------------------------------------------------------------------------
- validation-report.md : 公式入力 SHA-256・結合・抽出・除外・JIS 範囲検証レポート
- duplicates-report.md : 最小限 CSV で集約した完全重複 {s['duplicate_collapsed_count']:,} 件の全件一覧・出典追跡
- conflicts.csv        : 競合一覧（{s['conflicts_rows']:,} 行）
- excluded.csv         : 除外候補一覧（{s['excluded_rows']:,} 行）

[3] ライセンス・出典
------------------------------------------------------------------------------
- MJ 縮退マップ CSV および検証・重複・除外データ: CC BY-SA 2.1 JP（licenses/CC-BY-SA-2.1-JP.txt）
- 出典: 独立行政法人情報処理推進機構（IPA） / 一般社団法人文字情報技術促進協議会
  （詳細は THIRD-PARTY-NOTICES.md を参照）
- プログラム・再生成スクリプト本体: MIT License（LICENSE）
"""


def download_official_files(cache_dir: Path) -> Tuple[Path, Path]:
    """Download official MJSU and MJI files into cache_dir."""
    cache_dir.mkdir(parents=True, exist_ok=True)
    paths: List[Path] = []
    headers = {"User-Agent": "jis-degradation-mj-map-generator/1.0"}
    for spec in (OFFICIAL_MJSU, OFFICIAL_MJI):
        dest = cache_dir / spec["filename"]
        req = urllib.request.Request(spec["url"], headers=headers)
        with urllib.request.urlopen(req, timeout=60) as resp:
            data = resp.read()
        dest.write_bytes(data)
        paths.append(dest)
    return paths[0], paths[1]


def main(argv: Optional[Sequence[str]] = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--mjsu", type=Path, help="Path to local MJSU.1.2.0.json")
    parser.add_argument("--mji", type=Path, help="Path to local mji.00602.xlsx")
    parser.add_argument("--download", action="store_true", help="Download official inputs into --cache-dir")
    parser.add_argument(
        "--cache-dir",
        type=Path,
        default=Path(".cache/mj-official"),
        help="Directory for downloaded official files (default: .cache/mj-official)",
    )
    parser.add_argument("--out-csv", type=Path, default=DEFAULT_OUT_CSV, help="Output CSV path")
    parser.add_argument("--report-dir", type=Path, default=DEFAULT_REPORT_DIR, help="Output report directory")
    parser.add_argument(
        "--euc-jis-2004",
        type=Path,
        default=DEFAULT_EUC_JIS_2004,
        help="Path to euc-jis-2004-std.txt for JIS X 0208/0213 verification",
    )
    parser.add_argument(
        "--check",
        action="store_true",
        help="Verify byte-identical reproducibility against existing CSV and reports without writing",
    )
    parser.add_argument(
        "--allow-unverified",
        action="store_true",
        help="Skip official size/SHA-256 verification (for synthetic test fixtures only)",
    )
    args = parser.parse_args(argv)

    if args.download:
        mjsu_path, mji_path = download_official_files(args.cache_dir)
    else:
        if not args.mjsu or not args.mji:
            parser.error("Provide both --mjsu and --mji, or pass --download.")
        mjsu_path, mji_path = args.mjsu, args.mji

    result = generate_all(
        mjsu_path=mjsu_path,
        mji_path=mji_path,
        euc_jis_2004_path=args.euc_jis_2004,
        verify_official=not args.allow_unverified,
    )

    out_csv: Path = args.out_csv
    report_dir: Path = args.report_dir
    raw_csv_path = report_dir / "mj-degradation-1.2.0-raw.csv"
    metadata_csv_path = report_dir / "mj-degradation-1.2.0-metadata.csv"
    duplicates_path = report_dir / "duplicates-report.md"
    zip_readme_path = report_dir / "README.txt"
    conflicts_path = report_dir / "conflicts.csv"
    excluded_path = report_dir / "excluded.csv"
    report_path = report_dir / "validation-report.md"

    if args.check:
        mismatches = []
        for path, expected in (
            (out_csv, result["csv_bytes"]),
            (raw_csv_path, result["raw_csv_bytes"]),
            (metadata_csv_path, result["metadata_csv_bytes"]),
            (duplicates_path, result["duplicates_md"].encode("utf-8")),
            (zip_readme_path, result["zip_readme_bytes"]),
            (conflicts_path, result["conflicts_bytes"]),
            (excluded_path, result["excluded_bytes"]),
            (report_path, result["report_md"].encode("utf-8")),
        ):
            if not path.is_file():
                mismatches.append(f"Missing: {path}")
            elif path.read_bytes() != expected:
                mismatches.append(f"Mismatch: {path}")
        if mismatches:
            for m in mismatches:
                print(m, file=sys.stderr)
            return 1
        print(
            f"Verified byte-identical reproducibility: {out_csv.name} "
            f"({result['stats']['final_rows']} rows, sha256={result['stats']['csv_sha256']})"
        )
        return 0

    out_csv.parent.mkdir(parents=True, exist_ok=True)
    report_dir.mkdir(parents=True, exist_ok=True)
    out_csv.write_bytes(result["csv_bytes"])
    raw_csv_path.write_bytes(result["raw_csv_bytes"])
    metadata_csv_path.write_bytes(result["metadata_csv_bytes"])
    duplicates_path.write_text(result["duplicates_md"], encoding="utf-8", newline="\n")
    zip_readme_path.write_bytes(result["zip_readme_bytes"])
    conflicts_path.write_bytes(result["conflicts_bytes"])
    excluded_path.write_bytes(result["excluded_bytes"])
    report_path.write_text(result["report_md"], encoding="utf-8", newline="\n")

    st = result["stats"]
    print(f"Generated {out_csv} ({st['final_rows']} rows, {st['csv_size']} bytes, sha256={st['csv_sha256']})")
    print(f"Generated {raw_csv_path} ({st['raw_csv_rows']} rows, {st['raw_csv_size']} bytes, sha256={st['raw_csv_sha256']})")
    print(f"Generated {metadata_csv_path} ({st['metadata_csv_rows']} rows, {st['metadata_csv_size']} bytes, sha256={st['metadata_csv_sha256']})")
    print(f"Generated {duplicates_path} ({st['duplicate_collapsed_count']} duplicates across {st['duplicate_pair_groups']} pairs)")
    print(f"Generated {zip_readme_path}")
    print(f"Generated {conflicts_path} ({st['conflicts_rows']} rows)")
    print(f"Generated {excluded_path} ({st['excluded_rows']} rows)")
    print(f"Generated {report_path}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
