"""Deterministic static site generator for ShutenOishi/jis-degradation GitHub Pages."""
from __future__ import annotations

import argparse
import html
import json
import os
from pathlib import Path
import re
import struct
import sys
import tempfile
import xml.etree.ElementTree as ET
import zlib

ROOT = Path(__file__).resolve().parent.parent
BASE_URL = "https://shutenoishi.github.io/jis-degradation"
REPO_URL = "https://github.com/ShutenOishi/jis-degradation"
OGP_URL = f"{BASE_URL}/ogp.png"
LASTMOD = "2026-12-16"


def read_version() -> str:
    props = ROOT / "Directory.Build.props"
    ver = ET.parse(props).findtext(".//Version")
    if not ver:
        raise RuntimeError("Version not found in Directory.Build.props")
    return ver.strip()


def make_ogp_png(path: Path) -> None:
    """Create a deterministic 1280x640 static OGP PNG without third-party dependencies."""
    w, h = 1280, 640
    # Build scanlines with subtle vertical navy gradient and crisp accent band
    rows = bytearray()
    for y in range(h):
        rows.append(0)  # filter type 0
        t = y / (h - 1)
        r = int(15 + 12 * t)
        g = int(23 + 18 * t)
        b = int(42 + 28 * t)
        if 80 <= y <= 88 or 552 <= y <= 560:
            row = bytes([56, 189, 248]) * w
        elif 96 <= y <= 544:
            left_pad = bytes([r, g, b]) * 80
            mid = bytes([24, 35, 62]) * (w - 160)
            right_pad = bytes([r, g, b]) * 80
            row = left_pad + mid + right_pad
        else:
            row = bytes([r, g, b]) * w
        rows.extend(row)

    def chunk(tag: bytes, data: bytes) -> bytes:
        return struct.pack(">I", len(data)) + tag + data + struct.pack(">I", zlib.crc32(tag + data) & 0xFFFFFFFF)

    ihdr = struct.pack(">IIBBBBB", w, h, 8, 2, 0, 0, 0)
    idat = zlib.compress(bytes(rows), level=9)
    png = b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", ihdr) + chunk(b"IDAT", idat) + chunk(b"IEND", b"")
    path.write_bytes(png)


CSS = """
:root {
  --bg: #f8fafc;
  --fg: #0f172a;
  --muted: #475569;
  --card: #ffffff;
  --border: #cbd5e1;
  --accent: #0369a1;
  --accent-bg: #e0f2fe;
  --code-bg: #0f172a;
  --code-fg: #f8fafc;
}
* { box-sizing: border-box; }
body {
  margin: 0;
  font-family: system-ui, -apple-system, "Segoe UI", Roboto, "Noto Sans JP", "Hiragino Kaku Gothic ProN", "Yu Gothic UI", sans-serif;
  line-height: 1.7;
  color: var(--fg);
  background: var(--bg);
}
header {
  background: #0f172a;
  color: #f8fafc;
  border-bottom: 3px solid #38bdf8;
}
.wrap {
  max-width: 980px;
  margin: 0 auto;
  padding: 0 20px;
}
.topbar {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  padding: 14px 0 8px;
}
.brand {
  font-weight: 700;
  font-size: 1.15rem;
  color: #f8fafc;
  text-decoration: none;
}
.lang-switch {
  display: flex;
  gap: 10px;
  font-size: 0.9rem;
}
.lang-switch a, .lang-switch span {
  color: #bae6fd;
  text-decoration: none;
  padding: 3px 8px;
  border-radius: 4px;
}
.lang-switch .active {
  background: #0369a1;
  color: #ffffff;
  font-weight: 600;
}
nav.primary {
  display: flex;
  flex-wrap: wrap;
  gap: 8px 16px;
  padding: 6px 0 14px;
  font-size: 0.92rem;
}
nav.primary a {
  color: #e2e8f0;
  text-decoration: none;
}
nav.primary a:hover, nav.primary a.current {
  color: #38bdf8;
  text-decoration: underline;
}
main {
  padding: 28px 0 48px;
}
.hero {
  background: var(--card);
  border: 1px solid var(--border);
  border-radius: 10px;
  padding: 24px;
  margin-bottom: 24px;
}
.badge {
  display: inline-block;
  background: var(--accent-bg);
  color: var(--accent);
  font-weight: 600;
  font-size: 0.85rem;
  padding: 2px 10px;
  border-radius: 999px;
  margin-bottom: 8px;
}
h1 { font-size: 1.75rem; margin: 6px 0 12px; line-height: 1.3; }
h2 { font-size: 1.3rem; margin: 28px 0 10px; border-bottom: 1px solid var(--border); padding-bottom: 4px; }
h3 { font-size: 1.08rem; margin: 20px 0 8px; }
.cta-row { display: flex; flex-wrap: wrap; gap: 12px; margin-top: 16px; }
.btn {
  display: inline-block;
  background: var(--accent);
  color: #ffffff;
  text-decoration: none;
  padding: 10px 16px;
  border-radius: 6px;
  font-weight: 600;
}
.btn.secondary {
  background: #ffffff;
  color: var(--accent);
  border: 1px solid var(--accent);
}
.demo-box {
  background: var(--code-bg);
  color: var(--code-fg);
  padding: 14px 16px;
  border-radius: 8px;
  font-family: ui-monospace, SFMono-Regular, Consolas, "Liberation Mono", monospace;
  overflow-x: auto;
  margin: 14px 0;
}
pre {
  background: var(--code-bg);
  color: var(--code-fg);
  padding: 14px 16px;
  border-radius: 8px;
  overflow-x: auto;
  font-size: 0.9rem;
}
code {
  font-family: ui-monospace, SFMono-Regular, Consolas, "Liberation Mono", monospace;
}
table {
  width: 100%;
  border-collapse: collapse;
  background: var(--card);
  margin: 14px 0;
}
th, td {
  border: 1px solid var(--border);
  padding: 10px 12px;
  text-align: left;
  vertical-align: top;
}
th { background: #f1f5f9; }
.grid {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(260px, 1fr));
  gap: 16px;
  margin: 16px 0;
}
.card {
  background: var(--card);
  border: 1px solid var(--border);
  border-radius: 8px;
  padding: 16px;
}
.breadcrumb {
  font-size: 0.88rem;
  color: var(--muted);
  margin-bottom: 12px;
}
.breadcrumb a { color: var(--accent); text-decoration: none; }
footer {
  border-top: 1px solid var(--border);
  padding: 20px 0 32px;
  color: var(--muted);
  font-size: 0.9rem;
}
footer a { color: var(--accent); }
"""


def page_definitions(version: str) -> list[dict]:
    tag = f"v{version}"
    rel_url = f"{REPO_URL}/releases/tag/{tag}"
    return [
        {
            "key": "home",
            "ja_path": "/",
            "en_path": "/en/",
            "ja_nav": "トップ",
            "en_nav": "Home",
            "ja_title": f"jis-degradation v{version} | JIS X 0208 / JIS X 0213 縮退・CP932 事前チェックツール",
            "en_title": f"jis-degradation v{version} | Deterministic JIS X 0208 / JIS X 0213 & CP932 Degradation Tool",
            "ja_desc": "オフライン動作の Windows GUI / Native AOT CLI / .NET SDK。MJ 縮退マップ 1.2.0（21,623 件）で Unicode 文字を JIS X 0208・JIS X 0213・CP932 へ決定論的に縮退し、事前検査や PDF レポート出力を行います。",
            "en_desc": "Offline Windows GUI, Native AOT CLI, and .NET SDK for deterministic Japanese character degradation across UTF-8, JIS X 0208, JIS X 0213, and Windows-31J/CP932 using MJ Degradation Map 1.2.0.",
            "ja_body": f"""
<div class="hero">
  <span class="badge">v{version} · 完全オフライン · MIT / CC BY-SA 2.1 JP</span>
  <h1>JIS X 0208 / JIS X 0213 縮退 &amp; CP932 文字化け事前チェック</h1>
  <p><strong>jis-degradation</strong> は、UTF-8・JIS X 0208・JIS X 0213・Windows-31J（CP932）間の文字集合判定と決定論的な縮退変換を行うオープンソースの Windows GUI / Native AOT CLI / .NET SDK です。内蔵の <strong>MJ 縮退マップ 1.2.0（21,623 件）</strong> と厳密な 1 パス・非再帰エンジンにより、暗黙の Unicode 正規化や無断上書きを行わずに変換・監査できます。</p>
  <div class="demo-box">入力: 髙﨑𠮷😀か゚<br>出力: 高﨑吉〓か゚   (JIS X 0213 / UTF-8-BOM / 既定置換 〓)</div>
  <div class="cta-row">
    <a class="btn" href="{rel_url}">v{version} をダウンロード (GitHub Releases)</a>
    <a class="btn secondary" href="{BASE_URL}/cli-ci/">CI 事前チェック (scan) を見る</a>
  </div>
</div>

<h2>用途別の選び方（GUI / CLI / SDK / データパック）</h2>
<table>
  <thead>
    <tr><th>配布形態</th><th>主な対象ユーザー</th><th>特徴と実行要件</th></tr>
  </thead>
  <tbody>
    <tr><td><strong>Windows GUI (<code>JisDegradation.exe</code>)</strong></td><td>事務・データ確認担当者</td><td>引数なしで起動。テキスト・複数ファイル・フォルダー変換、文字検索、プロファイル管理に対応（.NET Framework 4.8）。</td></tr>
    <tr><td><strong>Native AOT CLI (<code>JisDegradation.Cli.exe</code>)</strong></td><td>CI / バッチ運用担当者</td><td>単一 EXE でランタイム導入不要。<code>scan --fail-on-changes</code>、<code>--summary-json</code>、<code>--rerun-failed</code>、PDF 出力に対応。</td></tr>
    <tr><td><strong>.NET SDK (<code>JisDegradation.Core</code>)</strong></td><td>.NET 開発者</td><td><code>net48</code> / <code>netstandard2.0</code> / <code>net10.0</code> 対応ライブラリ。<code>JisDegradation.Reporting</code> で A4 日本語 PDF 生成も可能。</td></tr>
    <tr><td><strong>MJ 縮退マップパック (<code>mj-map.zip</code>)</strong></td><td>辞書・変換表の再利用者</td><td>最小 CSV（21,623 件）・生 CSV（31,677 件）・メタデータ CSV・重複/検証レポートを同梱（CC BY-SA 2.1 JP）。</td></tr>
  </tbody>
</table>

<h2>主な機能ハイライト</h2>
<div class="grid">
  <div class="card"><h3><a href="{BASE_URL}/mj-map/">MJ 縮退マップ 1.2.0 内蔵</a></h3><p>単一スカラー・IVS・SVS を含む 21,623 件の公式縮退ルールを同梱し、外部 CSV の検証・絞り込み・統合・比較も備えます。</p></div>
  <div class="card"><h3><a href="{BASE_URL}/cli-ci/">CI ゲート &amp; 再試行ワークフロー</a></h3><p><code>scan --fail-on-changes</code> で非互換文字を事前検出し、<code>--suggest-map-csv</code> や <code>--rerun-failed</code> で運用を自動化できます。</p></div>
  <div class="card"><h3><a href="{BASE_URL}/specs/">厳密所属と 2 スカラー非分断</a></h3><p>厳密所属と共通許容 161 文字を分離し、JIS X 0213 の「か゚」等 2 スカラー複合文字を分断せず 1 トークンで扱います。</p></div>
</div>
""",
            "en_body": f"""
<div class="hero">
  <span class="badge">v{version} · 100% Offline · MIT / CC BY-SA 2.1 JP</span>
  <h1>Deterministic JIS X 0208 / JIS X 0213 Degradation &amp; CP932 Pre-Check</h1>
  <p><strong>jis-degradation</strong> is an open-source Windows GUI, Native AOT CLI, and .NET SDK for deterministic Japanese character set validation and degradation across UTF-8, JIS X 0208, JIS X 0213, and Windows-31J (CP932). Powered by the built-in <strong>MJ Degradation Map 1.2.0 (21,623 entries)</strong>, it runs in a single non-recursive pass with zero silent normalization or unrequested file overwrites.</p>
  <div class="demo-box">Input : 髙﨑𠮷😀か゚<br>Output: 高﨑吉〓か゚   (JIS X 0213 / UTF-8-BOM / default replacement 〓)</div>
  <div class="cta-row">
    <a class="btn" href="{rel_url}">Download v{version} (GitHub Releases)</a>
    <a class="btn secondary" href="{BASE_URL}/en/cli-ci/">Explore CI Pre-Check (scan)</a>
  </div>
</div>

<h2>Choosing the Right Package</h2>
<table>
  <thead>
    <tr><th>Distribution</th><th>Best For</th><th>Highlights &amp; Runtime</th></tr>
  </thead>
  <tbody>
    <tr><td><strong>Windows GUI (<code>JisDegradation.exe</code>)</strong></td><td>Interactive file &amp; text workflows</td><td>Launch without arguments for GUI tabs: Text, Files, Folder, Map Tools, Character Inspect, and CLI builder (.NET Framework 4.8).</td></tr>
    <tr><td><strong>Native AOT CLI (<code>JisDegradation.Cli.exe</code>)</strong></td><td>CI pipelines &amp; batch scripts</td><td>Self-contained single EXE with no runtime install. Supports <code>scan --fail-on-changes</code>, <code>--summary-json</code>, <code>--rerun-failed</code>, and PDF reports.</td></tr>
    <tr><td><strong>.NET SDK (<code>JisDegradation.Core</code>)</strong></td><td>.NET application developers</td><td>Targets <code>net48</code>, <code>netstandard2.0</code>, and <code>net10.0</code>, paired with <code>JisDegradation.Reporting</code> for Japanese A4 PDF output.</td></tr>
    <tr><td><strong>MJ Map Pack (<code>mj-map.zip</code>)</strong></td><td>Standalone mapping reuse</td><td>Includes minimal CSV (21,623 entries), raw CSV (31,677 entries), full metadata CSV, and validation reports (CC BY-SA 2.1 JP).</td></tr>
  </tbody>
</table>

<h2>Core Capabilities</h2>
<div class="grid">
  <div class="card"><h3><a href="{BASE_URL}/en/mj-map/">Built-in MJ Degradation Map 1.2.0</a></h3><p>Bundles 21,623 single-scalar, IVS, and SVS entries with built-in tools to validate, filter, merge, and diff external CSV maps.</p></div>
  <div class="card"><h3><a href="{BASE_URL}/en/cli-ci/">CI Gate &amp; Rerun Workflows</a></h3><p>Detect unmappable characters before release with <code>scan --fail-on-changes</code>, generate stub CSVs, and rerun failed items cleanly.</p></div>
  <div class="card"><h3><a href="{BASE_URL}/en/specs/">Strict Repertoires &amp; Composites</a></h3><p>Separates strict JIS membership from the 161 common allowed characters and keeps 2-scalar JIS X 0213 composites like か゚ intact.</p></div>
</div>
""",
        },
        {
            "key": "mj-map",
            "ja_path": "/mj-map/",
            "en_path": "/en/mj-map/",
            "ja_nav": "MJ縮退マップ",
            "en_nav": "MJ Map",
            "ja_title": "MJ縮退マップ 1.2.0 CSV・IVS縮退変換表 | jis-degradation",
            "en_title": "MJ Degradation Map 1.2.0 CSV & IVS Mapping Pack | jis-degradation",
            "ja_desc": "IPA 文字情報基盤の MJ 縮退マップ 1.2.0 を単一・IVS・SVS を含む 21,623 件の決定論的 CSV として収録。mj-map.zip の構成と CC BY-SA 2.1 JP ライセンス境界を解説します。",
            "en_desc": "Deterministic MJ Degradation Map 1.2.0 CSV (21,623 single, IVS, and SVS entries) derived from IPA Character Information Infrastructure, with CC BY-SA 2.1 JP licensing details.",
            "ja_body": f"""
<h1>MJ 縮退マップ 1.2.0（内蔵 21,623 件・単体再利用パック）</h1>
<p><code>jis-degradation</code> は独立行政法人情報処理推進機構（IPA）の文字情報基盤に基づく <strong>MJ 縮退マップ 1.2.0</strong> を内蔵しています。自己参照の除外と非循環連鎖の解決を経て <strong>21,623 件</strong>（単一スカラー・IVS・SVS を含む）を決定論的に収録しています。</p>

<h2>配布パック（<code>jis-degradation-{version}-mj-map.zip</code>）の内容</h2>
<table>
  <thead><tr><th>ファイル</th><th>内容</th></tr></thead>
  <tbody>
    <tr><td><code>mj-degradation-1.2.0.csv</code></td><td>本体内蔵と同一の最小限 CSV（UTF-8 BOM 付き CRLF、21,623 件）</td></tr>
    <tr><td><code>mj-degradation-1.2.0-raw.csv</code></td><td>自己参照を含む生データ CSV（31,677 件）</td></tr>
    <tr><td><code>mj-degradation-1.2.0-metadata.csv</code></td><td>58,862 MJ 文字図形・64,200 行の全件メタデータ CSV</td></tr>
    <tr><td><code>validation-report.md</code> / <code>duplicates-report.md</code></td><td>重複ペア・競合（<code>conflicts.csv</code>）・除外（<code>excluded.csv</code>）の検証レポート</td></tr>
  </tbody>
</table>

<h2>ライセンス境界（MIT と CC BY-SA 2.1 JP）</h2>
<p>プログラム本体・自作サンプル・生成スクリプト（<code>tools/generate-mj-map</code>）は <strong>MIT ライセンス</strong>です。一方、MJ 縮退マップデータ（内蔵 <code>builtin.csv.deflate</code>・CSV・検証レポート）は別著作物として <strong>CC BY-SA 2.1 JP</strong> が適用されます（再配布時は著作権通知を保持し、データ改変時のみ継承義務が発生します）。</p>
<div class="cta-row"><a class="btn" href="{rel_url}">mj-map.zip をダウンロード (v{version})</a></div>
""",
            "en_body": f"""
<h1>MJ Degradation Map 1.2.0 (21,623 Built-in Entries)</h1>
<p><strong>jis-degradation</strong> embeds the official <strong>MJ Degradation Map 1.2.0</strong> derived from IPA's Character Information Infrastructure. After deterministic self-reference removal and non-cyclic chain resolution via <code>tools/generate-mj-map</code>, the built-in map provides <strong>21,623 entries</strong> covering single scalars, IVS, and SVS sequences.</p>

<h2>Contents of <code>jis-degradation-{version}-mj-map.zip</code></h2>
<table>
  <thead><tr><th>File</th><th>Description</th></tr></thead>
  <tbody>
    <tr><td><code>mj-degradation-1.2.0.csv</code></td><td>Minimal UTF-8 BOM CRLF CSV matching the embedded map (21,623 entries)</td></tr>
    <tr><td><code>mj-degradation-1.2.0-raw.csv</code></td><td>Raw mapping CSV including self-references (31,677 entries)</td></tr>
    <tr><td><code>mj-degradation-1.2.0-metadata.csv</code></td><td>Full metadata CSV (64,200 rows across 58,862 MJ glyphs)</td></tr>
    <tr><td><code>validation-report.md</code> / <code>duplicates-report.md</code></td><td>Verification reports with <code>conflicts.csv</code> and <code>excluded.csv</code></td></tr>
  </tbody>
</table>

<h2>License Boundary (MIT vs. CC BY-SA 2.1 JP)</h2>
<p>The software code, samples, and generator scripts are licensed under <strong>MIT</strong>. The MJ Degradation Map data (<code>builtin.csv.deflate</code>, CSVs, and derived validation reports) is a separate work licensed under <strong>CC BY-SA 2.1 JP</strong> (retain attribution on redistribution; share-alike applies only if you modify the map data).</p>
<div class="cta-row"><a class="btn" href="{rel_url}">Download mj-map.zip (v{version})</a></div>
""",
        },
        {
            "key": "cli-ci",
            "ja_path": "/cli-ci/",
            "en_path": "/en/cli-ci/",
            "ja_nav": "CLI・CI連携",
            "en_nav": "CLI & CI",
            "ja_title": "Shift_JIS / CP932 事前チェック CLI & GitHub Actions | jis-degradation",
            "en_title": "Shift_JIS / CP932 Pre-Check CLI & GitHub Actions | jis-degradation",
            "ja_desc": "jis-degradation scan --fail-on-changes を使った GitHub Actions での Shift_JIS / JIS X 0213 事前検査、--suggest-map-csv による追加マップ雛形出力、--rerun-failed 再試行ワークフロー。",
            "en_desc": "Run Shift_JIS / JIS X 0213 pre-checks in GitHub Actions with scan --fail-on-changes, export stub maps with --suggest-map-csv, and rerun failed files cleanly.",
            "ja_body": f"""
<h1>CLI と GitHub Actions による事前チェック（scan）</h1>
<p>Native AOT 版 <code>JisDegradation.Cli.exe</code> はランタイム不要の単一実行ファイルです。<code>scan</code> サブコマンドは出力ファイルを一切作成せずに非互換文字や代替・削除対象を検査し、<code>--fail-on-changes</code> 指定時は終了コード <code>1</code> で CI を停止できます。</p>

<h2>よく使う CI / 運用コマンド例</h2>
<pre><code># 1. 事前検査（変更・代替検出で終了コード 1、未登録文字の追加マップ雛形とサマリー出力）
.\\JisDegradation.Cli.exe scan --input-dir .\\src --recursive --charset jis0213 --output-encoding cp932 --fail-on-changes --summary-json scan.json --suggest-map-csv suggest.csv

# 2. 追加マップを内蔵マップへ統合して検証
.\\JisDegradation.Cli.exe merge-map --base builtin --override suggest.csv --output custom.csv
.\\JisDegradation.Cli.exe validate-map --map custom.csv --strict

# 3. 失敗したファイルのみサブフォルダー階層を維持したまま再実行
.\\JisDegradation.Cli.exe convert --rerun-failed scan.json --output-dir .\\fixed --on-unmappable replace</code></pre>

<h2>GitHub Actions テンプレート</h2>
<p>リポジトリの <a href="{REPO_URL}/blob/main/docs/ci/jis-degradation-scan.yml"><code>docs/ci/jis-degradation-scan.yml</code></a> に、SHA-256 検証付きの最小権限テンプレート（<code>permissions: contents: read</code>）を同梱しています。</p>
""",
            "en_body": f"""
<h1>CLI &amp; GitHub Actions Pre-Check (scan)</h1>
<p>The Native AOT binary <code>JisDegradation.Cli.exe</code> runs as a single self-contained executable with no .NET runtime prerequisite. The <code>scan</code> command inspects files without creating outputs and returns exit code <code>1</code> with <code>--fail-on-changes</code> when unmappable or degraded characters are found.</p>

<h2>Core CI &amp; Automation Workflow</h2>
<pre><code># 1. Pre-check with JSON summary and stub map export
.\\JisDegradation.Cli.exe scan --input-dir .\\src --recursive --charset jis0213 --output-encoding cp932 --fail-on-changes --summary-json scan.json --suggest-map-csv suggest.csv

# 2. Merge custom overrides onto the built-in map and validate strictly
.\\JisDegradation.Cli.exe merge-map --base builtin --override suggest.csv --output custom.csv
.\\JisDegradation.Cli.exe validate-map --map custom.csv --strict

# 3. Rerun only failed files while preserving subdirectory structure
.\\JisDegradation.Cli.exe convert --rerun-failed scan.json --output-dir .\\fixed --on-unmappable replace</code></pre>

<h2>GitHub Actions Template</h2>
<p>A ready-to-use, least-privilege workflow template (<code>permissions: contents: read</code> with SHA-256 verification) is included at <a href="{REPO_URL}/blob/main/docs/ci/jis-degradation-scan.yml"><code>docs/ci/jis-degradation-scan.yml</code></a>.</p>
""",
        },
        {
            "key": "gui-guide",
            "ja_path": "/gui-guide/",
            "en_path": "/en/gui-guide/",
            "ja_nav": "GUIガイド",
            "en_nav": "GUI Guide",
            "ja_title": "Windows オフライン GUI 使い方・プロファイル共有 | jis-degradation",
            "en_title": "Offline Windows GUI Guide & Profile Sharing | jis-degradation",
            "ja_desc": "ネットワーク不要の Windows 向け外字・JIS 縮退 GUI（JisDegradation.exe）。ドラッグ＆ドロップ、CLI 共通プロファイル（version: 2）、非上書き・自動バックアップの安全設計。",
            "en_desc": "Offline Windows GUI (JisDegradation.exe) with drag-and-drop support, shared version 2 JSON profiles, safe non-overwrite defaults, and automatic backups.",
            "ja_body": f"""
<h1>オフライン Windows GUI ガイド（<code>JisDegradation.exe</code>）</h1>
<p><code>JisDegradation.exe</code> は引数なしで起動すると Windows Forms 画面を開きます（引数付きでは互換 CLI として動作）。ネットワーク接続や管理者権限は一切不要で、機密文書を外部へ送信せずローカルで安全に処理できます。</p>

<h2>安全設計と主なタブ機能</h2>
<ul>
  <li><strong>非上書き既定・原子保存</strong>: 既存ファイルの上書きは明示指定時のみ実行し、置換時は一時ファイル（<code>.jis-tmp</code>）と既定有効のバックアップ（<code>.bak</code>）を作成します。</li>
  <li><strong>プロファイル共有（<code>JisDegradation.profile.json</code>）</strong>: 変換設定・マップ設定を CLI と同一形式の JSON（<code>version: 2</code>）で保存し、EXE 同階層に配置してチームで共有できます。</li>
  <li><strong>表示フィルタと失敗再試行</strong>: 「処理結果」タブで「すべて表示／変更・注意のみ／警告・エラーのみ」を切り替えられ、失敗ファイルのみを「失敗分を再試行」からサブフォルダー階層を維持したまま再実行できます。</li>
  <li><strong>CLI コマンド生成</strong>: 現在の GUI 設定から PowerShell / cmd.exe 用コマンドや <code>--profile</code> を使った短いコマンドを生成・保存できます。</li>
</ul>
""",
            "en_body": f"""
<h1>Offline Windows GUI Guide (<code>JisDegradation.exe</code>)</h1>
<p>Launching <code>JisDegradation.exe</code> without arguments opens the Windows Forms desktop interface (passing arguments runs it as a compatible CLI). It operates 100% offline without administrator privileges, keeping sensitive documents strictly on your machine.</p>

<h2>Safety Invariants &amp; Key Features</h2>
<ul>
  <li><strong>Non-overwrite by default</strong>: Separate output paths are required unless overwrite is explicitly chosen; replacements write atomically via <code>.jis-tmp</code> with <code>.bak</code> backups enabled by default.</li>
  <li><strong>Shared JSON profiles (<code>JisDegradation.profile.json</code>)</strong>: Save and load <code>version: 2</code> profiles shared identically between GUI and CLI.</li>
  <li><strong>Results filtering &amp; Retry Failed</strong>: Filter diagnostics by All, Changes &amp; Issues, or Warnings &amp; Errors, and reload failed files with subdirectory hierarchy preserved.</li>
  <li><strong>CLI command builder</strong>: Export ready-to-run PowerShell or cmd.exe commands (including concise <code>--profile</code> overrides) directly from GUI settings.</li>
</ul>
""",
        },
        {
            "key": "dotnet-sdk",
            "ja_path": "/dotnet-sdk/",
            "en_path": "/en/dotnet-sdk/",
            "ja_nav": ".NET SDK",
            "en_nav": ".NET SDK",
            "ja_title": ".NET SDK (JisDegradation.Core / Reporting) C# 利用例 | jis-degradation",
            "en_title": ".NET SDK (JisDegradation.Core / Reporting) C# Guide | jis-degradation",
            "ja_desc": "net48 / netstandard2.0 / net10.0 対応の JisDegradation.Core による C# 厳密 CP932 / JIS X 0213 縮退判定と、JisDegradation.Reporting による日本語 PDF 生成。",
            "en_desc": "Use JisDegradation.Core (net48, netstandard2.0, net10.0) for strict C# CP932 / JIS X 0213 degradation and JisDegradation.Reporting for Japanese PDF reports.",
            "ja_body": f"""
<h1>.NET SDK（<code>JisDegradation.Core</code> / <code>JisDegradation.Reporting</code>）</h1>
<p><code>JisDegradation.Core</code> は <code>net48</code>・<code>netstandard2.0</code>・<code>net10.0</code> に対応し、<code>JisDegradation.Reporting</code> は <code>BIZ UDGothic Regular 1.05</code>（SIL OFL 1.1）を圧縮埋め込みして A4 日本語 PDF レポートを生成します。</p>

<h2>C# サンプルコード</h2>
<pre><code>using JisDegradation.Core;

var map = DegradationMap.Builtin;
var options = new DegradationOptions
{{
    TargetCharacterSet = CharacterSet.JisX0208,
    UnmappableAction = UnmappableAction.Replace,
    Replacement = "〓"
}};
var engine = new DegradationEngine(map);
var result = engine.Convert("髙﨑𠮷か゚𠀋", options);
// result.Text, result.Statistics を参照</code></pre>

<p>詳細は <a href="{REPO_URL}/blob/main/docs/API_REFERENCE.md">API リファレンス</a> および <a href="{REPO_URL}/blob/main/docs/PDF.md">PDF レポート仕様</a> を参照してください。</p>
""",
            "en_body": f"""
<h1>.NET SDK (<code>JisDegradation.Core</code> / <code>JisDegradation.Reporting</code>)</h1>
<p><code>JisDegradation.Core</code> targets <code>net48</code>, <code>netstandard2.0</code>, and <code>net10.0</code>. Paired with <code>JisDegradation.Reporting</code>, it also generates self-contained A4 Japanese PDF reports with compressed <code>BIZ UDGothic Regular 1.05</code> (SIL OFL 1.1).</p>

<h2>C# Usage Example</h2>
<pre><code>using JisDegradation.Core;

var map = DegradationMap.Builtin;
var options = new DegradationOptions
{{
    TargetCharacterSet = CharacterSet.JisX0208,
    UnmappableAction = UnmappableAction.Replace,
    Replacement = "〓"
}};
var engine = new DegradationEngine(map);
var result = engine.Convert("髙﨑𠮷か゚𠀋", options);
// Inspect result.Text and result.Statistics</code></pre>

<p>See <a href="{REPO_URL}/blob/main/docs/API_REFERENCE.md">API_REFERENCE.md</a> and <a href="{REPO_URL}/blob/main/docs/PDF.md">PDF.md</a> for full details.</p>
""",
        },
        {
            "key": "specs",
            "ja_path": "/specs/",
            "en_path": "/en/specs/",
            "ja_nav": "技術仕様",
            "en_nav": "Specs",
            "ja_title": "JIS X 0208 / JIS X 0213 違い・CP932 波ダッシュ・2スカラー複合文字仕様 | jis-degradation",
            "en_title": "JIS X 0208 / JIS X 0213, CP932 Wave Dash & 2-Scalar Composite Specs | jis-degradation",
            "ja_desc": "厳密所属（6,879 / 11,233 位置）と共通許容 161 文字の分離、CP932 の波ダッシュ（〜/～）と重複符号位置、JIS X 0213 の 2 スカラー複合文字（か゚）、最長一致 1 パス仕様を解説。",
            "en_desc": "Technical specification of strict JIS X 0208/0213 repertoires vs. 161 common allowed chars, CP932 wave dash handling, 2-scalar composites like か゚, and 1-pass longest-match conversion.",
            "ja_body": f"""
<h1>文字集合・符号化・変換エンジンの技術仕様</h1>
<h2>1. 厳密所属と共通許容 161 文字の分離</h2>
<p>JIS X 0208:1997（6,879 位置）および JIS X 0213:2004（11,233 位置）に対し、出力判定時のみ ASCII 印字文字・半角カタカナ・TAB・LF・CR の <strong>共通許容 161 文字</strong> を許可します。一方、<code>filter-map</code> の JIS 範囲指定では既定で「厳密所属」のみを判定し、<code>--include-common</code> 指定時のみ共通許容を含めます。</p>

<h2>2. CP932（Windows-31J）の重複符号位置と波ダッシュ問題</h2>
<p><code>〜</code>（U+301C）や <code>～</code>（U+FF5E）を含む暗黙の互換置換・Unicode 正規化（NFC/NFKC）は一切行いません。CP932 への符号化可否と JIS 文字集合への所属を独立して評価するため、<code>jis0213</code> かつ <code>utf8</code> で有効でも <code>cp932</code> では出力不能となる文字を正確に切り分けられます。</p>

<h2>3. JIS X 0213 の 2 スカラー複合文字と最長一致 1 パス</h2>
<p>「か゚」（<code>U+304B U+309A</code>）などの JIS X 0213 複合文字 25 種は結合記号で分断せず 1 トークンとして扱います。変換エンジンは 1〜8 スカラーまでの最長一致トライ探索を 1 パス・非再帰で実行し、IVS/SVS も未登録時に勝手に基底文字へ落とさず 2 スカラー単位で出力可否を判定します。</p>
""",
            "en_body": f"""
<h1>Technical Specification: Repertoires, Encodings &amp; 1-Pass Engine</h1>
<h2>1. Strict Repertoires vs. 161 Common Allowed Characters</h2>
<p>JIS X 0208:1997 (6,879 code positions) and JIS X 0213:2004 (11,233 code positions) are checked strictly. During output validation, the <strong>161 common allowed characters</strong> (ASCII printable, half-width katakana, TAB, LF, CR) are permitted alongside the target JIS set, whereas <code>filter-map</code> uses strict membership by default unless <code>--include-common</code> is specified.</p>

<h2>2. CP932 Wave Dash &amp; No Silent Normalization</h2>
<p>The engine never performs implicit Unicode normalization (NFC/NFKC) or silent wave-dash substitution (<code>〜</code> U+301C vs. <code>～</code> U+FF5E). Target repertoire membership and output encoding (such as CP932/Windows-31J) are evaluated independently.</p>

<h2>3. 2-Scalar JIS X 0213 Composites &amp; Longest-Match 1-Pass</h2>
<p>All 25 two-scalar JIS X 0213 composites (such as <code>か゚</code>, <code>U+304B U+309A</code>) are processed as indivisible tokens. The trie engine performs a single non-recursive longest-match pass (1–8 scalars) and preserves unmapped IVS/SVS pairs rather than silently stripping variation selectors.</p>
""",
        },
    ]


def build_json_ld(page: dict, lang: str, version: str) -> list[dict]:
    url = f"{BASE_URL}{page['ja_path'] if lang == 'ja' else page['en_path']}"
    title = page["ja_title"] if lang == "ja" else page["en_title"]
    desc = page["ja_desc"] if lang == "ja" else page["en_desc"]
    if page["key"] == "home":
        return [
            {
                "@context": "https://schema.org",
                "@type": "SoftwareApplication",
                "name": "jis-degradation",
                "applicationCategory": "DeveloperApplication",
                "operatingSystem": "Windows x64",
                "softwareVersion": version,
                "license": f"{REPO_URL}/blob/main/LICENSE",
                "codeRepository": REPO_URL,
                "downloadUrl": f"{REPO_URL}/releases/tag/v{version}",
                "url": url,
                "description": desc,
                "offers": {"@type": "Offer", "price": "0", "priceCurrency": "JPY"},
            },
            {
                "@context": "https://schema.org",
                "@type": "WebSite",
                "name": "jis-degradation",
                "url": f"{BASE_URL}/",
                "inLanguage": ["ja", "en"],
            },
        ]
    home_url = f"{BASE_URL}/" if lang == "ja" else f"{BASE_URL}/en/"
    home_name = "トップ" if lang == "ja" else "Home"
    nav_name = page["ja_nav"] if lang == "ja" else page["en_nav"]
    return [
        {
            "@context": "https://schema.org",
            "@type": "TechArticle",
            "headline": title,
            "description": desc,
            "url": url,
            "inLanguage": lang,
            "dateModified": LASTMOD,
            "author": {"@type": "Person", "name": "ShutenOishi"},
        },
        {
            "@context": "https://schema.org",
            "@type": "BreadcrumbList",
            "itemListElement": [
                {"@type": "ListItem", "position": 1, "name": home_name, "item": home_url},
                {"@type": "ListItem", "position": 2, "name": nav_name, "item": url},
            ],
        },
    ]


def render_page(page: dict, all_pages: list[dict], lang: str, version: str) -> str:
    ja_abs = f"{BASE_URL}{page['ja_path']}"
    en_abs = f"{BASE_URL}{page['en_path']}"
    canonical = ja_abs if lang == "ja" else en_abs
    title = page["ja_title"] if lang == "ja" else page["en_title"]
    desc = page["ja_desc"] if lang == "ja" else page["en_desc"]
    body = page["ja_body"] if lang == "ja" else page["en_body"]
    og_locale = "ja_JP" if lang == "ja" else "en_US"

    nav_links = []
    for p in all_pages:
        href = f"{BASE_URL}{p['ja_path'] if lang == 'ja' else p['en_path']}"
        label = p["ja_nav"] if lang == "ja" else p["en_nav"]
        cls = ' class="current"' if p["key"] == page["key"] else ""
        nav_links.append(f'<a href="{href}"{cls}>{html.escape(label)}</a>')

    if lang == "ja":
        lang_html = f'<span class="active">日本語</span><a href="{en_abs}" hreflang="en">English</a>'
        breadcrumb = (
            ""
            if page["key"] == "home"
            else f'<div class="breadcrumb"><a href="{BASE_URL}/">トップ</a> &gt; {html.escape(page["ja_nav"])}</div>'
        )
        footer_html = f'jis-degradation v{version} · <a href="{REPO_URL}">GitHub</a> · <a href="{REPO_URL}/releases/tag/v{version}">Releases</a> · <a href="{REPO_URL}/blob/main/THIRD-PARTY-NOTICES.md">ライセンス・第三者通知</a>'
    else:
        lang_html = f'<a href="{ja_abs}" hreflang="ja">日本語</a><span class="active">English</span>'
        breadcrumb = (
            ""
            if page["key"] == "home"
            else f'<div class="breadcrumb"><a href="{BASE_URL}/en/">Home</a> &gt; {html.escape(page["en_nav"])}</div>'
        )
        footer_html = f'jis-degradation v{version} · <a href="{REPO_URL}">GitHub</a> · <a href="{REPO_URL}/releases/tag/v{version}">Releases</a> · <a href="{REPO_URL}/blob/main/THIRD-PARTY-NOTICES.md">Third-Party Notices</a>'

    ld_scripts = "\n".join(
        f'<script type="application/ld+json">{json.dumps(obj, ensure_ascii=False)}</script>'
        for obj in build_json_ld(page, lang, version)
    )

    home_href = f"{BASE_URL}/" if lang == "ja" else f"{BASE_URL}/en/"
    return f"""<!DOCTYPE html>
<html lang="{lang}">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<title>{html.escape(title)}</title>
<meta name="description" content="{html.escape(desc)}">
<link rel="canonical" href="{canonical}">
<link rel="alternate" hreflang="ja" href="{ja_abs}">
<link rel="alternate" hreflang="en" href="{en_abs}">
<link rel="alternate" hreflang="x-default" href="{ja_abs}">
<meta property="og:type" content="{'website' if page['key'] == 'home' else 'article'}">
<meta property="og:title" content="{html.escape(title)}">
<meta property="og:description" content="{html.escape(desc)}">
<meta property="og:url" content="{canonical}">
<meta property="og:image" content="{OGP_URL}">
<meta property="og:locale" content="{og_locale}">
<meta name="twitter:card" content="summary_large_image">
<style>{CSS}</style>
{ld_scripts}
</head>
<body>
<header>
  <div class="wrap">
    <div class="topbar">
      <a class="brand" href="{home_href}">jis-degradation</a>
      <div class="lang-switch">{lang_html}</div>
    </div>
    <nav class="primary" aria-label="Primary">
      {" ".join(nav_links)}
      <a href="{REPO_URL}">GitHub</a>
    </nav>
  </div>
</header>
<main>
  <div class="wrap">
    {breadcrumb}
    {body.strip()}
  </div>
</main>
<footer>
  <div class="wrap">{footer_html}</div>
</footer>
</body>
</html>
"""


def build_sitemap(pages: list[dict]) -> str:
    lines = [
        '<?xml version="1.0" encoding="UTF-8"?>',
        '<urlset xmlns="http://www.sitemaps.org/schemas/sitemap/0.9" xmlns:xhtml="http://www.w3.org/1999/xhtml">',
    ]
    for p in pages:
        ja_abs = f"{BASE_URL}{p['ja_path']}"
        en_abs = f"{BASE_URL}{p['en_path']}"
        for loc in (ja_abs, en_abs):
            lines.extend(
                [
                    "  <url>",
                    f"    <loc>{loc}</loc>",
                    f"    <lastmod>{LASTMOD}</lastmod>",
                    f'    <xhtml:link rel="alternate" hreflang="ja" href="{ja_abs}"/>',
                    f'    <xhtml:link rel="alternate" hreflang="en" href="{en_abs}"/>',
                    f'    <xhtml:link rel="alternate" hreflang="x-default" href="{ja_abs}"/>',
                    "  </url>",
                ]
            )
    lines.append("</urlset>\n")
    return "\n".join(lines)


def build_site(out_dir: Path) -> None:
    version = read_version()
    pages = page_definitions(version)
    out_dir.mkdir(parents=True, exist_ok=True)
    (out_dir / ".nojekyll").write_text("", "utf-8")
    (out_dir / "robots.txt").write_text(f"User-agent: *\nAllow: /\nSitemap: {BASE_URL}/sitemap.xml\n", "utf-8")
    (out_dir / "sitemap.xml").write_text(build_sitemap(pages), "utf-8")
    make_ogp_png(out_dir / "ogp.png")

    for p in pages:
        for lang, rel_path in (("ja", p["ja_path"]), ("en", p["en_path"])):
            sub = rel_path.strip("/")
            dest = (out_dir / sub / "index.html") if sub else (out_dir / "index.html")
            dest.parent.mkdir(parents=True, exist_ok=True)
            dest.write_text(render_page(p, pages, lang, version), "utf-8")


def check_site() -> None:
    with tempfile.TemporaryDirectory() as tmp:
        out = Path(tmp) / "site"
        build_site(out)
        assert (out / ".nojekyll").is_file()
        assert (out / "robots.txt").is_file()
        assert (out / "ogp.png").read_bytes().startswith(b"\x89PNG\r\n\x1a\n")
        sm = ET.fromstring((out / "sitemap.xml").read_text("utf-8"))
        urls = sm.findall("{http://www.sitemaps.org/schemas/sitemap/0.9}url")
        assert len(urls) == 12, f"Expected 12 URLs in sitemap.xml, got {len(urls)}"

        version = read_version()
        pages = page_definitions(version)
        for p in pages:
            ja_abs = f"{BASE_URL}{p['ja_path']}"
            en_abs = f"{BASE_URL}{p['en_path']}"
            for lang, rel_path in (("ja", p["ja_path"]), ("en", p["en_path"])):
                sub = rel_path.strip("/")
                html_path = (out / sub / "index.html") if sub else (out / "index.html")
                assert html_path.is_file(), f"Missing {html_path}"
                content = html_path.read_text("utf-8")
                expected_canonical = ja_abs if lang == "ja" else en_abs
                assert f'<link rel="canonical" href="{expected_canonical}">' in content
                assert f'<link rel="alternate" hreflang="ja" href="{ja_abs}">' in content
                assert f'<link rel="alternate" hreflang="en" href="{en_abs}">' in content
                assert f'<link rel="alternate" hreflang="x-default" href="{ja_abs}">' in content
                assert "FAQPage" not in content and "HowTo" not in content
                assert "fonts.googleapis.com" not in content
                for m in re.findall(r'<script type="application/ld\+json">(.*?)</script>', content, re.S):
                    json.loads(m)
        print(f"Verified 12 bilingual SEO pages, sitemap.xml, ogp.png, canonicals, hreflang, and JSON-LD for v{version}")


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument("--out", default="site")
    parser.add_argument("--check", action="store_true")
    args = parser.parse_args()
    if args.check:
        check_site()
    else:
        build_site(Path(args.out))


if __name__ == "__main__":
    main()
