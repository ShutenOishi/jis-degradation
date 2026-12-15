# MJ 縮退マップ専用 ZIP 配布設計提案

- **対象プロジェクト**: `ShutenOishi/jis-degradation`
- **基準バージョン**: `v0.4.0`（`origin/main` `6dce617`）
- **ステータス**: 設計提案（未決事項 U1〜U6 の確認後に実装へ着手）
- **前提方針（ユーザー決定済み）**:
  - 既存の各配布 ZIP へ全 CSV を同梱するのではなく、**MJ 専用 ZIP を 1 点新設**する。
  - リポジトリおよび GitHub Release は分けず、**同一 Release へ追加添付**する（添付資産 13 点 → 14 点）。
  - MJ 専用 ZIP には、処理済みの内蔵マップ CSV に加え、素の最小限 2 列 CSV と情報量の多いメタデータ CSV の **CSV 3 点** を同梱する。

---

## 1. 背景と目的

v0.4.0 で内蔵した `data/mappings/mj-degradation-1.2.0.csv`（21,623 件）は、IPA / 一般社団法人文字情報技術促進協議会の公式「MJ 縮退マップ（一意版）Ver.1.2.0」（`MJSU.1.2.0.json`、2018-01-26 発行）と「MJ 文字情報一覧表 Ver.006.02」（`mji.00602.xlsx`）から決定論的に生成した **変換実行向けの処理済みマップ** である。自己参照（10,054 件）や同一ペアの完全重複（101 件）は除外され、そのまま `builtin` または外部マップとして変換に利用できる。

一方で、業務要件に応じたカスタム縮退マップを設計・監査・再加工したい利用者からは、次の 2 種類のデータ需要がある。

1. **素の最小限 CSV（2 列）**: 自己参照の除外方針や独自フィルタリングを自前で制御しつつ、`filter-map` や `validate-map`、表計算ソフト等でそのまま扱える 2 列形式。
2. **情報量の多い CSV（メタデータ付き）**: 「なぜこの文字が変換対象（または候補なし・除外）になったのか」「どの根拠（JIS 包摂規準、戸籍統一文字情報、法務省告示 582 号等）による縮退か」「MJ 文字図形名・JIS X 0213 面区点・ソース取得項目は何か」を追跡・抽出できる監査・分析用データ。

これらをすべて通常配布 ZIP（`gui-win-x64.zip`、`cli-win-x64.zip`、`sample-mappings.zip` 等）へ入れると ZIP サイズ肥大と「どの CSV を `--map` に渡すべきか」の取り違えを招く。そのため、**MJ 専用 ZIP へ分離**し、用途別の 3 CSV とライセンス・検証レポートを一式で配布する設計とする。

---

## 2. 公式データの件数内訳（実測値）

`MJSU.1.2.0.json`（9,257,108 バイト、SHA-256 `beff70c8d07cd5701af5a64c88acc862982ba4521c6384e8a1694326704022c7`）および `mji.00602.xlsx`（7,290,011 バイト、SHA-256 `f79075bf006b66c5e57a6df60503c5a01679cabbcea2f124eb3758593cf6fd3f`）を突き合わせた実測値は以下のとおり。

- **総 MJ 文字図形数**: **58,862 件**（`MJSU` と `MJI` の結合率 100%）
- **MJSU `備考` 内訳**:
  - `候補なし`: 31,265 件（縮退先なし）
  - `JIS包摂規準・UCS統合規則`: 14,508 件
  - `戸籍統一文字情報 親字・正字`: 10,754 件
  - `法務省告示582号別表第四`: 1,959 件
  - `民一2842号通達別表 誤字俗字・正字一覧表`: 244 件
  - `民二5202号通知別表 正字・俗字等対照表`: 108 件
  - `別紙参照`: 19 件（うち 13 件は縮退先が `U+FF3F` プレースホルダーのため除外、6 件は具体漢字あり）
  - `戸籍統一文字情報/民一2842号通達別表 誤字俗字・正字一覧表`: 5 件
- **有効縮退先を持つ MJ 図形から抽出したソース候補（`tools/generate-mj-map/generate.py` の 4 項目）**:
  - `実装したUCS`: 22,615 件
  - `実装したMoji_JohoコレクションIVS`: 8,973 件
  - `実装したSVS`: 89 件
  - `対応する互換漢字`: 101 件
  - **抽出候補合計**: **31,778 件**
    - 同一 `(縮退元, 縮退先)` の完全重複: **101 件**（うち 87 件は自己参照の重複、14 件は非自己参照の重複）
    - ユニーク `(縮退元, 縮退先)` ペア: **31,677 件**（競合 `conflicts`: **0 件**）
    - うち自己参照（`縮退元 == 縮退先`）: **10,054 件**（候補行ベースでは 10,141 件）
    - **内蔵マップ採用件数**: **21,623 件**（単一スカラー 12,561 + IVS 8,973 + SVS 89、全件 JIS X 0213 内、連鎖 0・循環 0・自己参照 0・重複 0）

---

## 3. CSV 3 点の役割分担と差分定義

### 3.1 処理済み内蔵マップ CSV（基準）

- **対象データ**: `data/mappings/mj-degradation-1.2.0.csv` と完全同一バイト列（21,623 行、239,978 バイト）。
- **性質**: 変換実行へそのまま渡せるクリーン版。`validate-map --strict` が警告 0・エラー 0・終了コード 0 で通過する。

### 3.2 素の最小限 2 列 CSV（`縮退元,縮退先`）

**「候補なし（31,265 件）」および「別紙参照のうち `U+FF3F` プレースホルダー（13 件）」は含めない**ことを前提とする。これらを含めると縮退先が空または非漢字プレースホルダーになり、`validate-map` / `filter-map` の 2 列マップ検証で終了コード 3（構文エラー）となって加工用途に使えなくなるためである（それらの全レコード追跡は 3.3 の情報量の多い CSV で担う）。

その上で、最小限 CSV の「素の状態」の境界には **2 案** がある（未決事項 **U1**）。

| 比較項目 | 案 M1（推奨）: ユニークペア全件（自己参照含む・完全重複除去） | 案 M2: 抽出候補全件（自己参照＋完全重複 101 件含む） |
| --- | ---: | ---: |
| データ行数 | **31,677 行** | **31,778 行** |
| 非圧縮サイズ | 331,070 バイト（323.3 KiB） | 331,979 バイト（324.2 KiB） |
| 内蔵 CSV との差分 | 自己参照 **+10,054 行** | 自己参照 **+10,141 行**（重複 87 含む）＋非自己参照重複 **+14 行** |
| `validate-map`（既定） | **終了コード 0**（自己参照 10,054 件を自動除外・除外警告あり） | **終了コード 0**（自己参照除外＋**重複警告 101 件**） |
| `validate-map --strict` | 終了コード 1（`--hide-excluded-self-ref` 併用時は **終了コード 0**） | **常に終了コード 1**（重複警告 101 件は抑止不可） |
| `filter-map`（既定） | そのまま加工可能（自己参照を自動除外） | そのまま加工可能（重複は先出 1 件に集約） |
| `filter-map --keep-self-ref` | 自己参照を残したまま範囲絞り込み可能 | 自己参照・重複（先出集約）付きで絞り込み可能 |
| 競合エラー（終了コード 3） | 0 件（発生しない） | 0 件（発生しない） |

**推奨（案 M1）**: `filter-map` / `validate-map` への直接入力と「自己参照を残すか除外するか」の制御を両立でき、`--hide-excluded-self-ref --strict` でもクリーンに通過する。完全重複 101 件の出典（どの MJ 図形のどの項目から重複発生したか）は 3.3 のメタデータ CSV 側で漏れなく確認できるため、2 列 CSV では重複を落とした方が実務上の取り違えが少ない。

> **警告・挙動の明示方法**: いずれの案でも自己参照を含むため、ZIP 内 `README.txt` に「既定の `validate-map` / `filter-map` では自己参照 10,054 件が自動除外されること」「自己参照を残したい場合は `--keep-self-ref`、除外警告を抑えて厳格検証したい場合は `--hide-excluded-self-ref --strict` を使うこと」「案 M2 を選んだ場合は重複警告 101 件により `--strict` が終了コード 1 になること」を明記する。

### 3.3 情報量の多い CSV（メタデータ付き）

公式データ（`MJSU.1.2.0.json` + `mji.00602.xlsx`）のみから決定論的に生成でき、`tools/generate-mj-map/generate.py` へそのまま組み込める構成として **3 案** を比較する（未決事項 **U2**）。

| 比較項目 | 案 R1（推奨）: 全 58,862 図形×ソース候補展開 | 案 R2: 1 MJ 図形＝1 行（全 58,862 図形） | 案 R3: 有効候補行のみ |
| --- | ---: | ---: | ---: |
| データ行数 | **64,200 行** | **58,862 行** | **31,778 行** |
| 列数 | 10 列 | 11 列 | 10 列 |
| 非圧縮サイズ | 7,066,970 バイト（6.74 MiB） | 5,047,709 バイト（4.81 MiB） | 4,111,451 バイト（3.92 MiB） |
| `候補なし` 31,265 件の収録 | 収録（各図形 1 行以上） | 収録（1 図形 1 行） | **未収録** |
| `別紙参照(U+FF3F)` 13 件の収録 | 収録 | 収録 | **未収録** |
| 縮退元の 1 行 1 トークン性 | **あり**（そのまま 2 列抽出可能） | なし（UCS/IVS/SVS/互換漢字が横展開） | **あり**（そのまま 2 列抽出可能） |
| 採用/除外/重複理由の追跡 | 1 行単位で完全追跡可能 | ソース項目別には集計しづらい | 有効候補のみ追跡可能 |

#### 推奨案 R1 の列構成（10 列、UTF-8 BOM 付き CRLF、ヘッダー付き）

| # | 列名 | 内容・形式 | 例 |
| --- | --- | --- | --- |
| 1 | `MJ文字図形名` | MJSU / MJI の主キー | `MJ000001` |
| 2 | `縮退元` | 抽出された縮退元文字（`候補なし` 等で未定義時は空） | `髙` / `芦󠄀` |
| 3 | `縮退元コードポイント` | スペース区切り `U+XXXX` 表記 | `U+9AD9` / `U+82A6 U+E0100` |
| 4 | `縮退元種別` | `UCS` / `IVS` / `SVS` / `互換漢字` / 空 | `UCS` / `IVS` |
| 5 | `縮退先` | MJSU 縮退先漢字（`候補なし` / `U+FF3F` 時は空） | `高` |
| 6 | `縮退先コードポイント` | MJSU `UCS`（`U+XXXX`） | `U+9AD8` |
| 7 | `縮退先JISX0213` | MJSU `JIS X 0213` 面区点 | `1-25-66` |
| 8 | `備考` | MJSU `備考` の原文（根拠分類） | `戸籍統一文字情報 親字・正字` |
| 9 | `採用状態` | `adopted` / `excluded_self_ref` / `excluded_duplicate` / `excluded_no_candidate` / `excluded_placeholder` / `excluded_no_source` | `adopted` |
| 10 | `除外理由` | 日本語での具体的説明（採用時は空） | `自己参照（縮退元と縮退先が同一）` |

- **再生成ツールへの組み込み**: `tools/generate-mj-map/generate.py` に `--raw-output` および `--metadata-output`（または `--out-dir` 一括出力）を追加すれば、既存の `mj-degradation-1.2.0.csv`・`validation-report.md`・`conflicts.csv`・`excluded.csv` と**同一の単一実行**で 3 CSV すべてを決定論的に出力できる。
- **備考**: R1 は `採用状態 == adopted` で絞ると内蔵 CSV の 21,623 行と 1 対 1 で一致し、`採用状態 in (adopted, excluded_self_ref)` で絞ると最小限 CSV（案 M1）の 31,677 行と 1 対 1 で一致する。監査性と加工性の両面で最も整合が高い。

---

## 4. 命名と取り違え防止

### 4.1 ZIP ファイル名・CSV ファイル名案（未決事項 **U3**）

- **MJ 専用 ZIP 名**: `jis-degradation-mj-map-{version}.zip`（例: `jis-degradation-mj-map-0.4.0.zip`）
  - 既存の命名規則（`jis-degradation-sample-mappings-{version}.zip`、`jis-degradation-character-sets-{version}.zip`）と揃える。
- **ZIP 内 CSV 3 点のファイル名**:
  1. `mj-degradation-1.2.0.csv` — **処理済み内蔵マップ CSV**（21,623 件。リポジトリ内 `data/mappings/mj-degradation-1.2.0.csv` と同名・同内容。そのまま `--map` に指定可能）
  2. `mj-degradation-1.2.0-raw.csv` — **素の最小限 2 列 CSV**（31,677 件または 31,778 件。自己参照を含む加工用 2 列 CSV）
  3. `mj-degradation-1.2.0-metadata.csv` — **情報量の多いメタデータ CSV**（全 10 列または 11 列。監査・分析・独自抽出用。**`--map` へ直接指定不可**）

### 4.2 取り違え防止策

1. **ZIP ルートに `README.txt`（UTF-8 BOM 付き CRLF）を同梱**し、冒頭に 3 CSV の用途・行数・`--map` / `filter-map` 直接指定の可否を表形式で明記する。
2. メタデータ CSV は明確に `-metadata.csv` とし、10 列ヘッダーであるため誤って `--map` に渡しても `DegradationMap.Validate` が即座に「2 列ではありません」（終了コード 3）で拒否する安全設計になっている。
3. 既存 `jis-degradation-sample-mappings-{version}.zip` との役割分担（未決事項 **U4**）:
   - **推奨**: `sample-mappings.zip` は既存互換性維持のため現行どおり（`mj-degradation-1.2.0.csv` + `minimal-jis0213.csv` 等）を残し、MJ の素データ・メタデータ・詳細検証レポート一式は新規 `mj-map-{version}.zip` で配布する。

---

## 5. MJ 専用 ZIP の構成と圧縮サイズ実測

### 5.1 ZIP 同梱ファイル一覧

```text
jis-degradation-mj-map-{version}.zip
├── README.txt                          # 3 CSV の違い・使い分け・コマンド例・出典概要
├── mj-degradation-1.2.0.csv            # [1] 処理済み内蔵マップ CSV（21,623 行）
├── mj-degradation-1.2.0-raw.csv        # [2] 素の最小限 2 列 CSV（31,677 行 / 案 M1）
├── mj-degradation-1.2.0-metadata.csv   # [3] 情報量の多いメタデータ CSV（64,200 行 / 案 R1）
├── validation-report.md                # 公式データ照合・件数検証レポート
├── conflicts.csv                       # 競合一覧（0 件・ヘッダーのみ）
├── excluded.csv                        # 除外一覧（別紙参照プレースホルダー・自己参照・重複等）
├── LICENSE                             # 本プロジェクト本体ライセンス（MIT）
├── THIRD-PARTY-NOTICES.md              # 出典表示（IPA / 一般社団法人文字情報技術促進協議会）
└── licenses/
    └── CC-BY-SA-2.1-JP.txt             # MJ 縮退マップデータのライセンス全文
```

> **CC BY-SA 2.1 JP 適合**: MJ 縮退マップおよび MJ 文字情報一覧表の派生物である 3 CSV・検証レポート・除外一覧を単独 ZIP で再配布する場合も、ZIP 単体で CC BY-SA 2.1 JP 全文と出典表示（`THIRD-PARTY-NOTICES.md`）が完結するよう同梱する。

### 5.2 圧縮後サイズ実測値（`scripts/package.py` と同一設定 `ZIP_DEFLATED`, `compresslevel=3`）

上記ファイル一式（`README.txt` 相当を除く本体 9 ファイル）を公式データから生成して実測した ZIP サイズは以下のとおり。

| メタデータ CSV の案 | 最小限 CSV | メタデータ CSV（非圧縮） | **MJ 専用 ZIP 圧縮後サイズ** |
| --- | --- | ---: | ---: |
| 案 R3（有効候補のみ 31,778 行） | 案 M1（31,677 行） | 4,111,451 バイト（3.92 MiB） | **1,083,920 バイト（1.03 MiB）** |
| 案 R2（1 図形 1 行 58,862 行） | 案 M1（31,677 行） | 5,047,709 バイト（4.81 MiB） | **1,179,956 バイト（1.13 MiB）** |
| **案 R1（全 58,862 図形展開 64,200 行・推奨）** | 案 M1（31,677 行） | 7,066,970 バイト（6.74 MiB） | **1,445,503 バイト（1.38 MiB）** |

いずれの案でも **1.0〜1.4 MiB 程度**に収まり、GitHub Release の添付資産として十分軽量である。なお、`mj-degradation-1.2.0-raw.csv` と `mj-degradation-1.2.0-metadata.csv` をリポジトリ内（`data/mappings/mj-1.2.0/`）へコミットするか、リリース生成物として扱うかは未決事項 **U5** で整理する。

---

## 6. パッケージング・検証・リリース手順への影響（13 点 → 14 点）

MJ 専用 ZIP を同一 Release へ追加する場合、以下の箇所を連動更新する必要がある。

| ファイル | 変更内容 |
| --- | --- |
| `scripts/package.py` | `archive(f"jis-degradation-mj-map-{version}.zip", ...)` を追加。`verify()` の期待ファイル集合（`names`）に `jis-degradation-mj-map-{version}.zip` を追加し、ZIP 内必須メンバー（3 CSV・`README.txt`・`CC-BY-SA-2.1-JP.txt` 等）の検査を追加。`sbom()` の CycloneDX コンポーネント一覧（`sbom.cdx.json`）へ MJ 専用 ZIP を追加。`SHA256SUMS.txt` は `package.py` が自動生成するため 14 点（本体 13 + SBOM、SHA256SUMS 除く 13 点のハッシュ列挙）へ自動追従。 |
| `scripts/check-assets.py` | 12 行目・21 行目の固定件数チェック（`13`）を **`14`** へ更新。 |
| `docs/RELEASE.md` | 6〜7 行目の「添付 13 点」「添付 12 点」を「添付 14 点」「添付 13 点」へ更新。 |
| `docs/RELEASE_NOTES.md` | 該当バージョンのリリースノートへ MJ 専用 ZIP 追加と 3 CSV の説明を追記。 |
| `.github/workflows/ci.yml` | `delivery` ジョブは `scripts/package.py` と `scripts/check-assets.py` を呼び出しているため、上記 2 スクリプトの更新で自動整合する（必要に応じ生成物アップロード対象の確認を実施）。 |

---

## 7. README（日英）・HowToUse（日英）への記載範囲

- **`README.md` / `README.en.md`**:
  - 配布物一覧表に `jis-degradation-mj-map-{version}.zip` の 1 行を追加（用途: MJ 縮退マップの加工・監査・調査向け 3 CSV 一式）。
  - 3 CSV の使い分けを 2〜3 行で簡潔に明記（「通常変換は内蔵 `builtin` または `mj-degradation-1.2.0.csv`、自己参照を含む加工は `-raw.csv`、出典・除外理由の確認は `-metadata.csv`」）。
- **`HowToUse.ja.txt` / `HowToUse.en.txt`**:
  - `[1] 配布物の選び方` の一覧に `jis-degradation-mj-map-{version}.zip` を追加。
  - `[5]` またはマップ関連節に、`-raw.csv` を `filter-map` へ渡す際の基本例（自己参照を除外する場合／`--keep-self-ref` で残す場合）を 1 例追記。
  - 既存文字コード（UTF-8 BOM 付き CRLF）および `python3 scripts/package.py --check-howtouse` の整合を維持。

---

## 8. テスト計画

実装 PR で以下の自動テストおよび検査を追加する。

1. **生成データ形式・件数検証テスト（`tests/`）**:
   - `mj-degradation-1.2.0-raw.csv`: UTF-8 BOM 付き CRLF、ヘッダー `縮退元,縮退先`、行数（M1 なら 31,677 行）、`DegradationMap.Validate` でエラー 0・自己参照 10,054 件（既定で除外後 21,623 件が内蔵 CSV と完全一致）。
   - `mj-degradation-1.2.0-metadata.csv`: UTF-8 BOM 付き CRLF、列数（10 列）、行数（R1 なら 64,200 行）、`採用状態 == adopted` の件数が 21,623 件で内蔵 CSV と一致、全 58,862 MJ 文字図形名を網羅。
2. **CLI 疎通テスト**:
   - `validate-map --map mj-degradation-1.2.0-raw.csv --hide-excluded-self-ref --strict` が終了コード 0（案 M1 時）。
   - `filter-map --map mj-degradation-1.2.0-raw.csv --source-range cp932 --dry-run` が正常終了。
   - `validate-map --map mj-degradation-1.2.0-metadata.csv` が終了コード 3（2 列でないため誤用防止）で拒否。
3. **再生成決定論テスト**:
   - 公式データがある環境で `tools/generate-mj-map/generate.py` を再実行した出力とリポジトリ（または生成物）の SHA-256 完全一致を確認。
4. **パッケージング・資産検査**:
   - `python3 scripts/package.py --check-howtouse`
   - `python3 scripts/package.py`（ZIP 14 点生成・`verify()`・`sbom.cdx.json`・`SHA256SUMS.txt`）
   - `python3 scripts/check-assets.py`（14 点検証）

---

## 9. 未決事項（ユーザー判断が必要な項目）

実装に着手する前に、以下の **U1〜U6** を確定してください。

| ID | 論点 | 選択肢 | 推奨 |
| --- | --- | --- | --- |
| **U1** | 最小限 2 列 CSV（`-raw.csv`）の重複 101 件の扱い | **A**: 完全重複 101 件を除去（31,677 行、自己参照 10,054 件は保持）<br>**B**: 完全重複 101 件もそのまま残す（31,778 行。`validate-map --strict` は常に終了コード 1） | **A**（重複の出典はメタデータ CSV で追跡でき、2 列 CSV は `--hide-excluded-self-ref --strict` でクリーン検証できるため） |
| **U2** | 情報量の多い CSV（`-metadata.csv`）の粒度 | **A（R1）**: 全 58,862 MJ 図形×ソース展開（64,200 行・10 列、ZIP 約 1.38 MiB）<br>**B（R2）**: 1 MJ 図形＝1 行（58,862 行・11 列、ZIP 約 1.13 MiB）<br>**C（R3）**: 有効候補のみ（31,778 行・10 列、ZIP 約 1.03 MiB、`候補なし` 未収録） | **A（R1）**（`候補なし` を含む全 58,862 図形を網羅し、1 行 1 縮退元でフィルタ・監査しやすい） |
| **U3** | ZIP 名および 3 CSV のファイル名 | **A**: `jis-degradation-mj-map-{ver}.zip` 内に `mj-degradation-1.2.0.csv` / `mj-degradation-1.2.0-raw.csv` / `mj-degradation-1.2.0-metadata.csv`<br>**B**: 別命名（例: `-full.csv`, `-detail.csv`, `-processed.csv` 等） | **A**（内蔵 CSV と同名一致させつつ `-raw` / `-metadata` で役割が一目瞭然） |
| **U4** | 既存 `sample-mappings.zip` との関係 | **A**: 既存 `sample-mappings.zip` は互換維持で変更せず、MJ 専用 ZIP を追加<br>**B**: `sample-mappings.zip` から `mj-degradation-1.2.0.csv` を外して MJ 専用 ZIP へ一本化 | **A**（既存手順・利用者の参照先を壊さない） |
| **U5** | `-raw.csv` / `-metadata.csv` のリポジトリ格納方針 | **A**: `data/mappings/mj-1.2.0/` にコミットし、オフラインの `scripts/package.py` がそのまま同梱（リポジトリ約 +7.4 MiB、CI で公式ファイル不要）<br>**B**: リポジトリにはコミットせず、リリース時のみ公式ファイルから生成して ZIP 化 | **A**（本リポジトリのオフライン完結・CI 自動パッケージ検証 `delivery` ジョブと整合する） |
| **U6** | `-metadata.csv` の `採用状態` 列の表記言語 | **A**: 機械処理しやすい英語コード（`adopted`, `excluded_self_ref` 等）＋日本語の `除外理由` 列<br>**B**: `採用状態` 列も日本語表記（`採用`, `除外（自己参照）` 等） | **A**（フィルタ・スクリプト処理の安定性と人間可読性を両立） |
