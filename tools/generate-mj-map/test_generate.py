#!/usr/bin/env python3
"""Unit tests for tools/generate-mj-map/generate.py and committed MJ map integrity."""

from __future__ import annotations

import csv
import hashlib
import io
import json
import re
import sys
import tempfile
import unittest
import zipfile
from pathlib import Path
from typing import Dict, List, Sequence

THIS_DIR = Path(__file__).resolve().parent
REPO_ROOT = THIS_DIR.parents[1]
if str(THIS_DIR) not in sys.path:
    sys.path.insert(0, str(THIS_DIR))

import generate as mjgen  # noqa: E402

STRICT_NS = "http://purl.oclc.org/ooxml/spreadsheetml/main"
STRICT_REL_NS = "http://purl.oclc.org/ooxml/officeDocument/relationships"
TRANS_NS = "http://schemas.openxmlformats.org/spreadsheetml/2006/main"
TRANS_REL_NS = "http://schemas.openxmlformats.org/officeDocument/2006/relationships"


def _col_letter(idx: int) -> str:
    letters = []
    n = idx + 1
    while n > 0:
        n, rem = divmod(n - 1, 26)
        letters.append(chr(ord("A") + rem))
    return "".join(reversed(letters))


def _xml_escape(text: str) -> str:
    return (
        text.replace("&", "&amp;")
        .replace("<", "&lt;")
        .replace(">", "&gt;")
        .replace('"', "&quot;")
    )


def _write_minimal_xlsx(path: Path, rows: Sequence[Sequence[str]], *, strict: bool = True) -> None:
    ns = STRICT_NS if strict else TRANS_NS
    rel_ns = STRICT_REL_NS if strict else TRANS_REL_NS

    strings: List[str] = []
    str_to_idx: Dict[str, int] = {}

    def intern_str(s: str) -> int:
        if s not in str_to_idx:
            str_to_idx[s] = len(strings)
            strings.append(s)
        return str_to_idx[s]

    row_xml_parts: List[str] = []
    for r_idx, row in enumerate(rows, start=1):
        cells = []
        for c_idx, val in enumerate(row):
            if val == "":
                continue
            ref = f"{_col_letter(c_idx)}{r_idx}"
            s_idx = intern_str(val)
            cells.append(f'<c r="{ref}" t="s"><v>{s_idx}</v></c>')
        row_xml_parts.append(f'<row r="{r_idx}">{"".join(cells)}</row>')

    si_parts = [f"<si><t>{_xml_escape(s)}</t></si>" for s in strings]
    shared_strings_xml = (
        f'<?xml version="1.0" encoding="UTF-8"?>'
        f'<sst xmlns="{ns}" count="{len(strings)}" uniqueCount="{len(strings)}">'
        f'{"".join(si_parts)}</sst>'
    )
    sheet_xml = (
        f'<?xml version="1.0" encoding="UTF-8"?>'
        f'<worksheet xmlns="{ns}"><sheetData>{"".join(row_xml_parts)}</sheetData></worksheet>'
    )
    workbook_xml = (
        f'<?xml version="1.0" encoding="UTF-8"?>'
        f'<workbook xmlns="{ns}" xmlns:r="{rel_ns}">'
        f'<sheets><sheet name="MJ" sheetId="1" r:id="rId1"/></sheets></workbook>'
    )
    rels_xml = (
        '<?xml version="1.0" encoding="UTF-8"?>'
        '<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">'
        f'<Relationship Id="rId1" Type="{rel_ns}/worksheet" Target="worksheets/sheet1.xml"/>'
        "</Relationships>"
    )

    with zipfile.ZipFile(path, "w", compression=zipfile.ZIP_DEFLATED) as zf:
        zf.writestr("xl/workbook.xml", workbook_xml)
        zf.writestr("xl/_rels/workbook.xml.rels", rels_xml)
        zf.writestr("xl/sharedStrings.xml", shared_strings_xml)
        zf.writestr("xl/worksheets/sheet1.xml", sheet_xml)


def _write_minimal_mjsu(path: Path, entries: Sequence[dict]) -> None:
    payload = {
        "meta": {"dct:title": "Synthetic MJSU", "dct:issued": "2026-01-01"},
        "content": list(entries),
    }
    path.write_text(json.dumps(payload, ensure_ascii=False), encoding="utf-8")


class GeneratorUnitTests(unittest.TestCase):
    def setUp(self) -> None:
        self.euc_path = REPO_ROOT / "data" / "upstream" / "euc-jis-2004-std.txt"

    def test_strict_and_transitional_xlsx_and_core_rules(self) -> None:
        header = list(mjgen.REQUIRED_MJI_COLUMNS)
        # MJ000001: 髙 (U+9AD9) -> 高 (U+9AD8), also compat U+9AD9 (exact duplicate collapsed)
        # MJ000002: 高 (U+9AD8) -> 高 (U+9AD8) self-mapping excluded
        # MJ000003: multi-IVS cell "5D0E_E0102;5D0E_E0103" -> 﨑 (U+FA11)
        # MJ000004: SVS "865C_FE00" -> 虜 (U+F936)
        # MJ000005: 候補なし U+FF3F excluded
        # MJ000006: 別紙参照 U+FF3F excluded
        # MJ000007: no source representation excluded
        mji_rows = [
            header,
            ["MJ000001", "U+9AD9", "U+9AD9", "", "", "U+9AD9"],
            ["MJ000002", "U+9AD8", "U+9AD8", "", "", ""],
            ["MJ000003", "U+FA11", "", "FA11_E0102;FA11_E0103", "", ""],
            ["MJ000004", "U+865C", "", "", "865C_FE00", ""],
            ["MJ000005", "U+20000", "U+20000", "", "", ""],
            ["MJ000006", "U+20001", "U+20001", "", "", ""],
            ["MJ000007", "U+9AD9", "", "", "", ""],
        ]
        mjsu_entries = [
            {"MJ文字図形名": "MJ000001", "変換先": {"UCS": "U+9AD8"}, "備考": ""},
            {"MJ文字図形名": "MJ000002", "変換先": {"UCS": "U+9AD8"}, "備考": ""},
            {"MJ文字図形名": "MJ000003", "変換先": {"UCS": "U+FA11"}, "備考": ""},
            {"MJ文字図形名": "MJ000004", "変換先": {"UCS": "U+865C"}, "備考": ""},
            {"MJ文字図形名": "MJ000005", "変換先": {"UCS": "U+FF3F"}, "備考": "候補なし"},
            {"MJ文字図形名": "MJ000006", "変換先": {"UCS": "U+FF3F"}, "備考": "別紙参照"},
            {"MJ文字図形名": "MJ000007", "変換先": {"UCS": "U+9AD8"}, "備考": ""},
        ]

        for strict in (True, False):
            with tempfile.TemporaryDirectory() as td:
                tmp = Path(td)
                mji_p = tmp / "mji.xlsx"
                mjsu_p = tmp / "mjsu.json"
                _write_minimal_xlsx(mji_p, mji_rows, strict=strict)
                _write_minimal_mjsu(mjsu_p, mjsu_entries)

                res = mjgen.generate_all(mjsu_p, mji_p, self.euc_path, verify_official=False)
                st = res["stats"]
                self.assertEqual(st["joined_total"], 7)
                self.assertEqual(st["target_no_candidate"], 1)
                self.assertEqual(st["target_see_appendix_no_candidate"], 1)
                self.assertEqual(st["no_source_count"], 1)
                self.assertEqual(st["duplicate_collapsed_count"], 1)
                self.assertEqual(st["conflict_sources_detected"], 0)
                self.assertEqual(st["self_mapping_count"], 1)
                self.assertEqual(st["final_rows"], 4)
                self.assertEqual(st["final_single_scalar"], 1)
                self.assertEqual(st["final_ivs"], 2)
                self.assertEqual(st["final_svs"], 1)

                raw = res["csv_bytes"]
                self.assertTrue(raw.startswith(mjgen.UTF8_BOM))
                self.assertNotIn(b"\n", raw.replace(b"\r\n", b""))
                rows = list(csv.reader(io.StringIO(raw.decode("utf-8-sig"), newline="")))
                self.assertEqual(rows[0], ["縮退元", "縮退先"])
                # Code point order: U+865C+FE00, U+9AD9, U+FA11+E0102, U+FA11+E0103
                self.assertEqual(
                    rows[1:],
                    [
                        ["\u865c\ufe00", "\u865c"],
                        ["\u9ad9", "\u9ad8"],
                        ["\ufa11\U000e0102", "\ufa11"],
                        ["\ufa11\U000e0103", "\ufa11"],
                    ],
                )

                # Verify raw CSV (4 non-self + 1 self-ref = 5 rows; duplicate collapsed)
                raw_csv = res["raw_csv_bytes"]
                self.assertTrue(raw_csv.startswith(mjgen.UTF8_BOM))
                self.assertNotIn(b"\n", raw_csv.replace(b"\r\n", b""))
                raw_rows = list(csv.reader(io.StringIO(raw_csv.decode("utf-8-sig"), newline="")))
                self.assertEqual(raw_rows[0], ["縮退元", "縮退先"])
                self.assertEqual(len(raw_rows) - 1, 5)
                self.assertIn(["\u9ad8", "\u9ad8"], raw_rows[1:])

                # Verify metadata CSV (10 columns, covers all 7 MJ glyphs, 1 excluded_duplicate)
                meta_csv = res["metadata_csv_bytes"]
                self.assertTrue(meta_csv.startswith(mjgen.UTF8_BOM))
                meta_rows = list(csv.reader(io.StringIO(meta_csv.decode("utf-8-sig"), newline="")))
                self.assertEqual(len(meta_rows[0]), 10)
                meta_statuses = [r[8] for r in meta_rows[1:]]
                self.assertEqual(meta_statuses.count("adopted"), 4)
                self.assertEqual(meta_statuses.count("excluded_self_ref"), 1)
                self.assertEqual(meta_statuses.count("excluded_duplicate"), 1)
                self.assertEqual(meta_statuses.count("excluded_no_candidate"), 1)
                self.assertEqual(meta_statuses.count("excluded_placeholder"), 1)
                self.assertEqual(meta_statuses.count("excluded_no_source"), 1)

                # Verify duplicates-report.md mentions MJ000001 and 1 removed duplicate
                dup_md = res["duplicates_md"]
                self.assertIn("MJ000001", dup_md)
                self.assertIn("U+9AD9", dup_md)

                # Verify README.txt is UTF-8 BOM + CRLF
                readme_bytes = res["zip_readme_bytes"]
                self.assertTrue(readme_bytes.startswith(mjgen.UTF8_BOM))
                self.assertIn(b"\r\n", readme_bytes)
                self.assertNotIn(b"\n", readme_bytes.replace(b"\r\n", b""))

    def test_conflict_detected_before_self_mapping_removal(self) -> None:
        """If source A maps to both A (self) and B (other), it MUST be detected as a conflict and excluded."""
        header = list(mjgen.REQUIRED_MJI_COLUMNS)
        mji_rows = [
            header,
            ["MJ100001", "U+9AD9", "U+9AD9", "", "", ""],
            ["MJ100002", "U+9AD9", "U+9AD9", "", "", ""],
            ["MJ100003", "U+20BB7", "U+20BB7", "", "", ""],
            ["MJ100004", "U+20BB7", "U+20BB7", "", "", ""],
        ]
        mjsu_entries = [
            # Self vs non-self conflict on U+9AD9
            {"MJ文字図形名": "MJ100001", "変換先": {"UCS": "U+9AD9"}, "備考": ""},
            {"MJ文字図形名": "MJ100002", "変換先": {"UCS": "U+9AD8"}, "備考": ""},
            # Two distinct non-self targets on U+20BB7
            {"MJ文字図形名": "MJ100003", "変換先": {"UCS": "U+5409"}, "備考": ""},
            {"MJ文字図形名": "MJ100004", "変換先": {"UCS": "U+540D"}, "備考": ""},
        ]
        with tempfile.TemporaryDirectory() as td:
            tmp = Path(td)
            mji_p = tmp / "mji.xlsx"
            mjsu_p = tmp / "mjsu.json"
            _write_minimal_xlsx(mji_p, mji_rows, strict=True)
            _write_minimal_mjsu(mjsu_p, mjsu_entries)

            res = mjgen.generate_all(mjsu_p, mji_p, self.euc_path, verify_official=False)
            st = res["stats"]
            self.assertEqual(st["conflict_sources_detected"], 2)
            self.assertEqual(st["conflict_resolved_count"], 0)
            self.assertEqual(st["conflict_excluded_sources"], 2)
            self.assertEqual(st["conflict_excluded_pairs"], 4)
            self.assertEqual(st["self_mapping_count"], 0)
            self.assertEqual(st["final_rows"], 0)
            self.assertEqual(st["conflicts_rows"], 4)

            conflict_rows = list(csv.reader(io.StringIO(res["conflicts_bytes"].decode("utf-8-sig"), newline="")))
            reasons = {r[6] for r in conflict_rows[1:]}
            self.assertEqual(reasons, {"self_and_other_target_conflict", "multiple_distinct_targets"})

    def test_invalid_unicode_rejected(self) -> None:
        header = list(mjgen.REQUIRED_MJI_COLUMNS)
        mji_rows = [header, ["MJ200001", "U+D800", "U+D800", "", "", ""]]
        mjsu_entries = [{"MJ文字図形名": "MJ200001", "変換先": {"UCS": "U+9AD8"}, "備考": ""}]
        with tempfile.TemporaryDirectory() as td:
            tmp = Path(td)
            mji_p = tmp / "mji.xlsx"
            mjsu_p = tmp / "mjsu.json"
            _write_minimal_xlsx(mji_p, mji_rows, strict=True)
            _write_minimal_mjsu(mjsu_p, mjsu_entries)
            with self.assertRaises(ValueError):
                mjgen.generate_all(mjsu_p, mji_p, self.euc_path, verify_official=False)

    def test_check_mode_reproducibility(self) -> None:
        header = list(mjgen.REQUIRED_MJI_COLUMNS)
        mji_rows = [header, ["MJ000001", "U+9AD9", "U+9AD9", "", "", ""]]
        mjsu_entries = [{"MJ文字図形名": "MJ000001", "変換先": {"UCS": "U+9AD8"}, "備考": ""}]
        with tempfile.TemporaryDirectory() as td:
            tmp = Path(td)
            mji_p = tmp / "mji.xlsx"
            mjsu_p = tmp / "mjsu.json"
            out_csv = tmp / "out.csv"
            rep_dir = tmp / "rep"
            _write_minimal_xlsx(mji_p, mji_rows, strict=True)
            _write_minimal_mjsu(mjsu_p, mjsu_entries)

            rc1 = mjgen.main(
                [
                    "--mjsu", str(mjsu_p),
                    "--mji", str(mji_p),
                    "--out-csv", str(out_csv),
                    "--report-dir", str(rep_dir),
                    "--allow-unverified",
                ]
            )
            self.assertEqual(rc1, 0)

            rc2 = mjgen.main(
                [
                    "--mjsu", str(mjsu_p),
                    "--mji", str(mji_p),
                    "--out-csv", str(out_csv),
                    "--report-dir", str(rep_dir),
                    "--allow-unverified",
                    "--check",
                ]
            )
            self.assertEqual(rc2, 0)

            # Mutating one byte must fail --check
            out_csv.write_bytes(out_csv.read_bytes() + b" ")
            rc3 = mjgen.main(
                [
                    "--mjsu", str(mjsu_p),
                    "--mji", str(mji_p),
                    "--out-csv", str(out_csv),
                    "--report-dir", str(rep_dir),
                    "--allow-unverified",
                    "--check",
                ]
            )
            self.assertEqual(rc3, 1)


class CommittedMjMapIntegrityTests(unittest.TestCase):
    """Verify committed data/mappings/mj-degradation-1.2.0.csv and reports without external inputs."""

    def test_committed_csv_and_reports_integrity(self) -> None:
        csv_path = REPO_ROOT / "data" / "mappings" / "mj-degradation-1.2.0.csv"
        report_dir = REPO_ROOT / "data" / "mappings" / "mj-1.2.0"
        conflicts_path = report_dir / "conflicts.csv"
        excluded_path = report_dir / "excluded.csv"
        report_path = report_dir / "validation-report.md"

        for p in (csv_path, conflicts_path, excluded_path, report_path):
            self.assertTrue(p.is_file(), f"Missing committed file: {p}")

        raw = csv_path.read_bytes()
        self.assertTrue(raw.startswith(mjgen.UTF8_BOM), "CSV must start with UTF-8 BOM")
        self.assertIn(b"\r\n", raw, "CSV must use CRLF")
        self.assertNotIn(b"\n", raw.replace(b"\r\n", b""), "CSV must not contain bare LF")
        self.assertNotIn(b"\r", raw.replace(b"\r\n", b""), "CSV must not contain bare CR")

        rows = list(csv.reader(io.StringIO(raw.decode("utf-8-sig"), newline="")))
        self.assertEqual(rows[0], ["縮退元", "縮退先"])
        data_rows = rows[1:]
        self.assertEqual(len(data_rows), 21623)

        jis0208, jis0213 = mjgen.load_jis_sets(REPO_ROOT / "data" / "upstream" / "euc-jis-2004-std.txt")
        seen_sources = set()
        mapping: Dict[str, str] = {}
        prev_key = None
        ivs_count = 0
        svs_count = 0
        supp_src_count = 0
        supp_dst_count = 0

        for idx, row in enumerate(data_rows, start=2):
            self.assertEqual(len(row), 2, f"Row {idx} does not have 2 columns")
            src, dst = row
            self.assertTrue(mjgen.is_valid_unicode_string(src), f"Row {idx} invalid source")
            self.assertTrue(mjgen.is_valid_unicode_string(dst), f"Row {idx} invalid target")
            self.assertNotEqual(src, dst, f"Row {idx} is a self-mapping")
            self.assertNotIn(src, seen_sources, f"Row {idx} duplicate source")
            seen_sources.add(src)
            mapping[src] = dst
            self.assertIn(dst, jis0213, f"Row {idx} target outside JIS X 0213")

            sort_key = (tuple(ord(c) for c in src), tuple(ord(c) for c in dst))
            if prev_key is not None:
                self.assertLess(prev_key, sort_key, f"Row {idx} out of code point order")
            prev_key = sort_key

            if len(src) == 2 and 0xE0100 <= ord(src[1]) <= 0xE01EF:
                ivs_count += 1
            if len(src) == 2 and 0xFE00 <= ord(src[1]) <= 0xFE0F:
                svs_count += 1
            if any(ord(c) > 0xFFFF for c in src):
                supp_src_count += 1
            if any(ord(c) > 0xFFFF for c in dst):
                supp_dst_count += 1

        self.assertEqual(ivs_count, 8973)
        self.assertEqual(svs_count, 89)
        self.assertEqual(supp_src_count, 17316)
        self.assertEqual(supp_dst_count, 142)

        # Official expected entries & no synthetic 﨑->崎 sample
        self.assertEqual(mapping.get("髙"), "高")
        self.assertEqual(mapping.get("𠮷"), "吉")
        self.assertNotIn("﨑", mapping)
        self.assertEqual(mapping.get("﨑\U000e0102"), "﨑")
        self.assertEqual(mapping.get("﨑\U000e0103"), "﨑")

        # Zero chains / cycles
        direct_chains, cycles, flattened_changed, max_depth = mjgen.analyze_chains(mapping)
        self.assertEqual(direct_chains, 0)
        self.assertEqual(cycles, 0)
        self.assertEqual(flattened_changed, 0)
        self.assertEqual(max_depth, 1)

        # Verify SHA-256 matches validation-report.md
        actual_sha = hashlib.sha256(raw).hexdigest()
        report_text = report_path.read_text(encoding="utf-8")
        m = re.search(r"SHA-256: `([0-9a-f]{64})`", report_text)
        self.assertIsNotNone(m, "validation-report.md missing CSV SHA-256")
        self.assertEqual(actual_sha, m.group(1))

        # Verify conflicts.csv has header only (0 data rows)
        conflicts_rows = list(csv.reader(io.StringIO(conflicts_path.read_text(encoding="utf-8-sig"), newline="")))
        self.assertEqual(len(conflicts_rows), 1)

        # Verify excluded.csv row count
        excluded_rows = list(csv.reader(io.StringIO(excluded_path.read_text(encoding="utf-8-sig"), newline="")))
        self.assertEqual(len(excluded_rows) - 1, 41427)

    def test_committed_mj_dedicated_pack_artifacts(self) -> None:
        report_dir = REPO_ROOT / "data" / "mappings" / "mj-1.2.0"
        csv_path = REPO_ROOT / "data" / "mappings" / "mj-degradation-1.2.0.csv"
        raw_path = report_dir / "mj-degradation-1.2.0-raw.csv"
        meta_path = report_dir / "mj-degradation-1.2.0-metadata.csv"
        dup_path = report_dir / "duplicates-report.md"
        readme_path = report_dir / "README.txt"

        for p in (raw_path, meta_path, dup_path, readme_path):
            self.assertTrue(p.is_file(), f"Missing dedicated pack file: {p}")

        # 1. Raw CSV: UTF-8 BOM + CRLF, 31,677 rows (21,623 non-self + 10,054 self-ref), unique sources
        raw_bytes = raw_path.read_bytes()
        self.assertTrue(raw_bytes.startswith(mjgen.UTF8_BOM))
        self.assertNotIn(b"\n", raw_bytes.replace(b"\r\n", b""))
        raw_rows = list(csv.reader(io.StringIO(raw_bytes.decode("utf-8-sig"), newline="")))
        self.assertEqual(raw_rows[0], ["縮退元", "縮退先"])
        self.assertEqual(len(raw_rows) - 1, 31677)
        raw_sources = [r[0] for r in raw_rows[1:]]
        self.assertEqual(len(raw_sources), len(set(raw_sources)))
        non_self = [(r[0], r[1]) for r in raw_rows[1:] if r[0] != r[1]]
        self_refs = [(r[0], r[1]) for r in raw_rows[1:] if r[0] == r[1]]
        self.assertEqual(len(non_self), 21623)
        self.assertEqual(len(self_refs), 10054)

        # Minimal CSV equals non-self rows of raw CSV
        min_rows = list(csv.reader(io.StringIO(csv_path.read_text(encoding="utf-8-sig"), newline="")))
        self.assertEqual([(r[0], r[1]) for r in min_rows[1:]], non_self)

        # 2. Metadata CSV: UTF-8 BOM + CRLF, 10 cols, 64,200 rows, covers all 58,862 MJ glyphs
        meta_bytes = meta_path.read_bytes()
        self.assertTrue(meta_bytes.startswith(mjgen.UTF8_BOM))
        self.assertNotIn(b"\n", meta_bytes.replace(b"\r\n", b""))
        meta_rows = list(csv.reader(io.StringIO(meta_bytes.decode("utf-8-sig"), newline="")))
        self.assertEqual(len(meta_rows[0]), 10)
        self.assertEqual(len(meta_rows) - 1, 64200)
        distinct_mj = {r[0] for r in meta_rows[1:]}
        self.assertEqual(len(distinct_mj), 58862)
        adopted_rows = [(r[1], r[4]) for r in meta_rows[1:] if r[8] == "adopted"]
        self.assertEqual(len(adopted_rows), 21623)
        self.assertEqual(set(adopted_rows), set(non_self))
        self_ref_meta = [r for r in meta_rows[1:] if r[8] == "excluded_self_ref"]
        self.assertEqual(len(self_ref_meta), 10054)
        dup_meta = [r for r in meta_rows[1:] if r[8] == "excluded_duplicate"]
        self.assertEqual(len(dup_meta), 101)

        # 3. duplicates-report.md matches excluded_duplicate rows 1-to-1 (101 items across 89 pairs)
        dup_text = dup_path.read_text(encoding="utf-8")
        self.assertIn("101 件", dup_text)
        self.assertIn("89 個", dup_text)
        table_lines = [ln for ln in dup_text.splitlines() if re.match(r"^\|\s*\d+\s*\|", ln)]
        self.assertEqual(len(table_lines), 89)
        for row in dup_meta:
            mj_id, _, _, origin_type = row[0], row[1], row[2], row[3]
            self.assertIn(f"`{mj_id}` ({origin_type}", dup_text)

        # 4. README.txt: UTF-8 BOM + CRLF, documents all 3 CSVs and duplicates-report.md
        readme_bytes = readme_path.read_bytes()
        self.assertTrue(readme_bytes.startswith(mjgen.UTF8_BOM))
        self.assertIn(b"\r\n", readme_bytes)
        self.assertNotIn(b"\n", readme_bytes.replace(b"\r\n", b""))
        readme_text = readme_bytes.decode("utf-8-sig")
        for token in (
            "mj-degradation-1.2.0.csv",
            "mj-degradation-1.2.0-raw.csv",
            "mj-degradation-1.2.0-metadata.csv",
            "duplicates-report.md",
            "CC BY-SA 2.1 JP",
        ):
            self.assertIn(token, readme_text)


if __name__ == "__main__":
    unittest.main()
