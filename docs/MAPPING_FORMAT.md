# 縮退マップを作る

配布物の data/mappings/builtin.csv はサンプル第1版、no-header.csv は先頭行なし。同じ3組を収録する。公的な表ではない。原本の SHA-256 は `b9832ca059abd873ebdfb0af86cdef4a8224e15fbbb452e992b017b03e5a6db9`。

1. UTF-8 BOM 付きで保存。先頭行は「縮退元,縮退先」。改行は CRLF または LF。各行2列、両列とも1スカラーまたは採用表の複合文字。カンマや改行を含む欄は二重引用符で囲み、内部の二重引用符を二つに重ねる。空白も値。正規化・前後空白の除去なし。
2. 先は厳密な JIS X 0213:2004 所属が必要。ASCII 等の共通許容は使えない。同一登録の重複は警告で集約、矛盾する先はエラー。自己参照、連鎖、循環は警告で、適用は一段階だけ。不正行を含む表は全体を拒否する。
3. `JisDegradation.Cli.exe validate-map --map data/mappings/no-header.csv --map-no-header` で検査する。ヘッダーありなら `--map-header`。変換時も同じ指定を加える。外部指定は内蔵と混ぜない。例として `JisDegradation.exe convert-text --text 髙 --map data/mappings/builtin.csv --map-header --output test.txt`。
4. `filter-map` を使うと、元の縮退マップから縮退元（`--source-range`）と縮退先（`--target-range`）のそれぞれを `unicode` / `jis0213` / `jis0208` / `cp932` で絞り込んだマップ CSV と除去レポート CSV（`--report`）を生成できる。例: JIS X 0208 範囲内の変換用マップは `filter-map --source-range jis0208 --target-range jis0208 --map source.csv --output map-0208.csv`（共通許容 161 文字を縮退元に含める場合は `--include-common` を併用）、SJIS（CP932）入力向けは `filter-map --input-encoding cp932 --map source.csv --output cp932-map.csv --report removed.csv`（v0.1.1 互換）。CP932 入力向けの縮退元絞り込みは CP932 入力に対して元マップと等価だが、**UTF-8 入力へ流用したり縮退先を `jis0208` / `cp932` へ絞り込んだりすると変換結果・統計が元マップと変わり得る**ため注意すること。絞り込み後に 0 件となる場合は出力せずエラー（終了コード 3）になる。詳細は [SJIS 絞り込み設計書](MAP_FILTER_DESIGN.md) および [入出力範囲指定設計書](MAP_FILTER_RANGE_DESIGN.md) を参照。
5. 内蔵表を正式版へ変更するときは、公開・再配布権と出典を記録し、検証結果と SHA-256 を確認する。data/mappings/builtin.csv を更新し、Core/Map.cs の版、GUI、テスト、ドキュメント、配布物・SBOM のサンプル表記を改訂。両ホストを再ビルドして同等性を検査する。非公開表は外部ファイルのまま使う。
