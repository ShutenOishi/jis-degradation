==============================================================================
MJ 縮退マップ 1.2.0 専用データパック (jis-degradation-mj-map)
==============================================================================

本 ZIP には、公式「MJ 縮退マップ 一意な変換表 Ver.1.2.0」（MJSU.1.2.0.json）および
「MJ 文字情報一覧表 Ver.006.02」（mji.00602.xlsx）から決定論的に生成した
用途別 3 種類の CSV と検証・重複レポート一式を収録しています。

[1] 収録 CSV 3 点の使い分け（取り違えにご注意ください）
------------------------------------------------------------------------------
1. mj-degradation-1.2.0.csv  (21,623 行 / 2 列: 縮退元,縮退先)
   - 用途: 変換実行向けの処理済み内蔵マップ CSV（builtin と完全同一バイト列）。
   - --map / validate-map / filter-map へそのまま指定可能（validate-map --strict で 0 警告）。
   - 自己参照（10,054 件）および完全重複（101 件）は除外済み。

2. mj-degradation-1.2.0-raw.csv  (31,677 行 / 2 列: 縮退元,縮退先)
   - 用途: 自己参照（10,054 件）を含む「素の最小限 2 列 CSV」。
   - --map / validate-map / filter-map へそのまま指定して独自加工が可能。
   - 既定の validate-map / filter-map は自己参照を自動除外します。
     * 自己参照を残したまま絞り込む場合:
         JisDegradation.Cli.exe filter-map --map mj-degradation-1.2.0-raw.csv --keep-self-ref --source-range cp932 --output custom.csv
     * 自己参照を除外しつつ厳格検証（終了コード 0）する場合:
         JisDegradation.Cli.exe validate-map --map mj-degradation-1.2.0-raw.csv --hide-excluded-self-ref --strict
   - 完全重複 101 件は集約済み。内訳は duplicates-report.md を参照。

3. mj-degradation-1.2.0-metadata.csv  (64,200 行 / 10 列)
   - 用途: 全 58,862 MJ 文字図形（候補なし・別紙参照・自己参照・重複を含む）の
     監査・調査・独自抽出用メタデータ CSV。
   - 列構成: MJ文字図形名, 縮退元, 縮退元コードポイント, 縮退元種別, 縮退先,
     縮退先コードポイント, 縮退先JISX0213, 備考, 採用状態, 除外理由
   - ※ 10 列形式のため --map へ直接指定できません（指定時は終了コード 3 で拒否）。
   - 採用状態 == adopted (21,623 行) は mj-degradation-1.2.0.csv と 1 対 1 一致。
   - 採用状態 == excluded_duplicate (101 行) は duplicates-report.md と 1 対 1 一致。

[2] 検証・監査ドキュメント
------------------------------------------------------------------------------
- validation-report.md : 公式入力 SHA-256・結合・抽出・除外・JIS 範囲検証レポート
- duplicates-report.md : 最小限 CSV で集約した完全重複 101 件の全件一覧・出典追跡
- conflicts.csv        : 競合一覧（0 行）
- excluded.csv         : 除外候補一覧（41,427 行）

[3] ライセンス・出典
------------------------------------------------------------------------------
- MJ 縮退マップ CSV および検証・重複・除外データ: CC BY-SA 2.1 JP（licenses/CC-BY-SA-2.1-JP.txt）
- 出典: 独立行政法人情報処理推進機構（IPA） / 一般社団法人文字情報技術促進協議会
  （詳細は THIRD-PARTY-NOTICES.md を参照）
- プログラム・再生成スクリプト本体: MIT License（LICENSE）
