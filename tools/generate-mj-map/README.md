# MJ縮退マップ再生成ツール (`tools/generate-mj-map`)

公式の **MJ縮退マップ 一意な変換表** (`MJSU.1.2.0.json`) と **MJ文字情報一覧表** (`mji.00602.xlsx`) から、`jis-degradation` 互換の縮退マップ CSV (`data/mappings/mj-degradation-1.2.0.csv`) および検証レポート (`data/mappings/mj-1.2.0/`) を決定論的に再生成するツールです。

## 動作要件

- Python 3.9 以上（標準ライブラリのみ使用・追加パッケージ不要）
- Strict Open XML 形式の `mji.00602.xlsx` を標準ライブラリ (`zipfile` + `xml.etree.ElementTree`) で直接読み込みます。

## 公式入力データ

| データ | バージョン | 公式URL | サイズ (bytes) | SHA-256 |
| --- | --- | --- | ---: | --- |
| MJ縮退マップ 一意な変換表 (`MJSU.1.2.0.json`) | 1.2.0 | https://moji.or.jp/wp-content/mojikiban/lab/xb657/MJSU.1.2.0.json | 9,257,108 | `beff70c8d07cd5701af5a64c88acc862982ba4521c6384e8a1694326704022c7` |
| MJ文字情報一覧表 (`mji.00602.xlsx`) | 006.02 | https://moji.or.jp/wp-content/uploads/2024/01/mji.00602.xlsx | 7,290,011 | `f79075bf006b66c5e57a6df60503c5a01679cabbcea2f124eb3758593cf6fd3f` |

既定では入力ファイルのバイトサイズと SHA-256 を検証し、一致しない場合はエラーで停止します。公式原本ファイルはサイズが大きいためリポジトリにはコミットしません。

## 使い方

### 1. ローカルに取得済みの公式ファイルから生成

```bash
python3 tools/generate-mj-map/generate.py \
  --mjsu /path/to/MJSU.1.2.0.json \
  --mji /path/to/mji.00602.xlsx
```

### 2. 公式URLから自動取得して生成

```bash
python3 tools/generate-mj-map/generate.py --download --cache-dir .cache/mj-official
```

### 3. バイト一致の再現性チェック（書き込みなし）

```bash
python3 tools/generate-mj-map/generate.py \
  --mjsu /path/to/MJSU.1.2.0.json \
  --mji /path/to/mji.00602.xlsx \
  --check
```

出力先の既存ファイル（`data/mappings/mj-degradation-1.2.0.csv` および `data/mappings/mj-1.2.0/` 配下の全 7 ファイル）と 1 バイトでも異なれば終了コード 1 を返します。

## 出力ファイル

- `data/mappings/mj-degradation-1.2.0.csv`: 縮退マップ本体・最小限 CSV（21,623 件、UTF-8 BOM / CRLF / RFC 4180 / 2列 / ヘッダー `縮退元,縮退先` / 符号位置列昇順）
- `data/mappings/mj-1.2.0/mj-degradation-1.2.0-raw.csv`: 自己変換 10,054 件も含む 2 列 CSV（31,677 件、完全重複 101 件は集約済み）
- `data/mappings/mj-1.2.0/mj-degradation-1.2.0-metadata.csv`: 全 58,862 MJ 文字図形を網羅した 10 列メタデータ CSV（64,200 行、`採用状態`・`除外理由` 付き）
- `data/mappings/mj-1.2.0/duplicates-report.md`: 最小限 CSV・Raw CSV から除去した完全重複 101 件（89 ペア）の件数・出典（MJ 文字図形名・縮退元種別）およびメタデータ CSV `excluded_duplicate` 行との 1 対 1 対応一覧
- `data/mappings/mj-1.2.0/validation-report.md`: 件数内訳・JIS規格範囲・連鎖検証・SHA-256 レポート
- `data/mappings/mj-1.2.0/conflicts.csv`: 競合候補ログ（自己変換除外より前に検証）
- `data/mappings/mj-1.2.0/excluded.csv`: 除外された候補の全件ログ
- `data/mappings/mj-1.2.0/README.txt`: MJ 専用 ZIP（`jis-degradation-<version>-mj-map.zip`）ルート同梱の利用案内（UTF-8 BOM / CRLF）

## テスト実行

```bash
python3 -m unittest discover -s tools/generate-mj-map -p "test_*.py" -v
```

単体テストは合成フィクスチャ（Strict / Transitional Open XML、競合検出、自己変換除外、重複集約、不正 Unicode 拒否）およびコミット済み CSV・レポートの整合性検査を行うため、外部ダウンロードなしでオフライン実行できます。

## ライセンス

- 本生成スクリプトおよびテストコード: MIT License（`LICENSE`）
- 生成された MJ 縮退マップ CSV および検証レポートの派生データ部分: クリエイティブ・コモンズ 表示 - 継承 2.1 日本（CC BY-SA 2.1 JP、`licenses/CC-BY-SA-2.1-JP.txt`）
