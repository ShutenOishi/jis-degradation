# 再配布物の権利表示

プロジェクトの MIT は自作ソース（`JisDegradation.Core` 等のコード本体）、自作サンプル、および再生成ツール（`tools/generate-mj-map/` 等）に適用する。DLL 等に同梱される内蔵 MJ 縮退マップデータ（`builtin.csv.deflate`）は下記 CC BY-SA 2.1 JP の別著作物であり、バイナリ再配布時は本通知および `licenses/CC-BY-SA-2.1-JP.txt` の保持が必要（マップデータ自体を改変・派生配布する場合のみ CC BY-SA 2.1 JP の継承条項が適用される）。次の資料は各提供元の条件に従う。再配布時には該当する通知と許諾文を保持する。

- 文字集合表は Project X0213 の使用・変更・配布許諾、Microsoft 対応表と UCD 17.0.0 は Unicode License v3 による。全文は data/NOTICES.md（Core パッケージでは NOTICES.md）。来歴は docs/DATA_PROVENANCE.md 参照。
- MJ 縮退マップ CSV（`data/mappings/mj-degradation-1.2.0.csv`）および検証レポート群（`data/mappings/mj-1.2.0/`）は、独立行政法人情報処理推進機構（IPA）が作成し一般社団法人文字情報技術促進協議会が提供する「MJ縮退マップ 一意な変換表 Ver.1.2.0」および「MJ文字情報一覧表 Ver.006.02」から生成した派生著作物であり、**クリエイティブ・コモンズ 表示 - 継承 2.1 日本（CC BY-SA 2.1 JP）**に従う。原著作物の出典・改変内容・免責・ライセンス条件の詳細は `licenses/CC-BY-SA-2.1-JP.txt` を参照。
- Reporting と両 EXE の BIZ UDGothic Regular 1.05 は SIL Open Font License 1.1。fonts/NOTICES.md と fonts/OFL.txt を参照。PDF 出力は自作。
- 自己完結版に Microsoft.NETCore.App.Runtime.NativeAOT.win-x64 10.0.16 を同梱。MIT および個別の権利表示は配布パック原本の licenses/LICENSE.TXT、licenses/THIRD-PARTY-NOTICES.TXT を参照。https://github.com/dotnet/runtime
- Framework 4.8 は OS 側で用意する。SDK・参照アセンブリ・xUnit・VSTest・Coverlet・Python・GitHub Actions はビルドや検証に使用し、製品の実行依存物には含めない。
