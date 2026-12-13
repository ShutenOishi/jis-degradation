# 文字集合データの来歴

配布 CSV は [Releases](https://github.com/ShutenOishi/jis-degradation/releases) の同一バージョンの character-sets ZIP にある。入力のファイル名・URL・版・取得日時（UTC）・SHA-256・再配布条件を [sources.json](../data/sources.json) に固定した。[内蔵 manifest](../data/charsets/manifest.json) にも同じ情報と件数、生成版、内部表のハッシュを記録し、一覧配布用 manifest には列名と全 CSV のハッシュを加える。以下の資料はプロジェクトの MIT ライセンスの対象外。[データの権利表示](../data/NOTICES.md) を参照。

## JIS

[Project X0213 の公開表](https://x0213.org/codetable/)のうち、2009-05-03 版 [EUC-JIS-2004](https://x0213.org/codetable/euc-jis-2004-std.txt) は表の冒頭で使用・変更・配布が明示的に許されている。JIS X 0213:2004 の Unicode 対応にはこの表の主対応列のみを使う。Unicode 版は表全体には明記されていない。収録スカラーの属性は別途 UCD 17.0.0 に固定。Windows 対応注記は取り込まない。7ビット表では ASCII と英数字が重なるため、全角を分けている EUC 表を選んだ。EUC-JIS-2004 の入出力機能は提供しない。

1バイト、8E 前置の半角カナ類、予約領域を除く。8F 前置を第2面、それ以外を第1面として末尾2バイトから各 A0 を引いて区点に戻す。第1面の [2000]・[2004] 追加以外を 0208 既存区点とする。1997 年改正時の文字数と各水準を [規格の変遷に関する解説](https://www.ogis-ri.co.jp/otc/hiroba/technical/program_standards/part1.html) と照合した。規格票そのものは同梱しない。

- 0208 は定義済み 6,879 位置、対応 6,879 レコード、異なる表現 6,879。0213 は定義済み 11,233 位置、対応 11,233 レコード、異なる表現 11,233。UTF-16 長や結合の有無によらず1区点を1レコードとする。追加許容 161 は両方の集計から除く。
- 第1面 1–13 区は非漢字。以降は既存の 16–47 区が第1水準、48–84 区が第2水準、追加分が第3水準。第2面は第4水準。
- 圧縮用の置換・正規化をせず、面区点・水準・既存フラグと最大2スカラーをリトルエンディアンで保存する。

## Windows-31J

[Microsoft CP932 2.01 / Unicode 2.0](https://www.unicode.org/Public/MAPPINGS/VENDORS/MICSFT/WINDOWS/CP932.TXT) の全 7,915 対応を [Windows の対応表](https://www.unicode.org/Public/MAPPINGS/VENDORS/MICSFT/WindowsBestFit/bestfit932.txt) と照合する。[表の形式](https://www.unicode.org/Public/MAPPINGS/VENDORS/MICSFT/WindowsBestFit/readme.txt) に従い MBTABLE と DBCSTABLE を復号用に使う。後者で未使用の 85, 86, EB, EC, EF に対する単独ダミー 40 → U+30FB を除外。80, A0, FD–FF の単バイト追加 5 と外字 F040–F9FC の追加 1,880 を合わせて 9,800 位置。WCTABLE は復号結果と同じ Unicode に戻る 9,402 件のみ採用し、84 件の近似変換を捨てる。U+00A5 を 5C に変換する近似も禁止。

SDK 10.0.405 の Linux 上で .NET 10 の例外フォールバックによる CP932 復号と照合すると、非正準の重複符号 398 件をランタイムが拒否した。このため変換には両ランタイム共通の内蔵表を用いる。全登録位置の復号、正準形式への再符号化、厳密な往復をテスト対象とする。

## Unicode と再現性

[Unicode 17.0.0](https://www.unicode.org/versions/Unicode17.0.0/) の [UnicodeData.txt](https://www.unicode.org/Public/17.0.0/ucd/UnicodeData.txt) 40,575 行から First と Last の範囲を両端含めて展開し Cs を除いた 297,334 スカラーを割当済みとした。未掲載箇所は Cn。全スカラーは 1,112,064。[DerivedName.txt](https://www.unicode.org/Public/17.0.0/ucd/extracted/DerivedName.txt) の Name パターンは星印に16進符号を挿入して展開する。名前ありは 159,801。General_Category と Name パターンが同じ連続範囲をまとめて保持する。

[Unicode の利用条件](https://www.unicode.org/copyright.html) で Public 配下の機械可読データは個別指定がない限り [Unicode License v3](https://www.unicode.org/license.txt) の対象。上記 Microsoft 表と UCD は通知文を保持して配布する。フォントや規格票の利用にはこの許諾を適用しない。

[生成器](../tools/CharacterSetGenerator/generate.py) はローカル入力の SHA-256 検証から開始し、時刻・OS の Unicode バージョンに依存しない。配布一覧と照会用 API はどちらも同じ Core の固定表を使う。更新時は取得元と条件を再確認し、sources.json、生成器の期待値、表の版と文書、テストの期待値を一緒に更新する。[列定義・再生成手順](CHARACTER_SETS.md) も参照。
