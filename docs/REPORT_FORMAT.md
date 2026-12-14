# 変換記録

TXT、CSV は UTF-8 BOM 付き、CRLF。CSV は先頭行が列名。TXT は同じ項目を名前付きで表示し、バックスラッシュと改行・タブをエスケープする。通常は Summary のみ、詳細を指定すると変化した位置や中断箇所を Detail として順次書く。

|列|解釈|
|---|---|
|Time, Runtime, Version, Conditions|UTC、ランタイム、製品版、入出力条件|
|Map, Hash, CharsetVersion|マップ種別と版、原本 SHA-256、データ版|
|Input, Output, Bytes, ElapsedMs, Result|対象と出力、入力ファイルのバイト数（不明なら -1）、経過ミリ秒、OK / DryRun / Skip / Failed とコード|
|Tokens, Scalars|調べた入力トークン、スカラー数。複合文字や複数スカラー縮退元なら 1 対 N（最大 8）|
|Unchanged, Converted, Replaced, Removed, Errors|無変換、正常縮退、代替、削除、エラー。失敗は途中までの参考統計|
|Mapped|マップを引いて登録があった数。変換後の代替・削除・中断を含むので最終分類に加算しない|
|Line, Column, Offset, ByteOffset|1 起点の行と行内トークン列、0 起点の UTF-16 コード単位と BOM 込み入力バイト（文字列は -1）。CRLF は1改行|
|Source, MappedTo, Actual|元、マップ先、実出力。SourceCode, MappedCode, ActualCode は各 U+ 表記（複数スカラー時は空白区切り）|
|Type, Reason, Count|処理、理由、当該位置の件数 1。同じ文字の集計は SourceCode、Type 等でグループ化する|

機械処理用の既定 CSV は引用符内でも式や改行を含み得る。CSV パーサーを使い、表計算ソフトで直接開かない。--excel-safe は式開始文字・空白等の前にアポストロフィを追加し値を変える。取り込み時にも全列をテキスト指定する。--anonymous では入出力を連番で記す。文字や診断の全情報を隠せる保証はない。

[PDF の例と算出式](PDF.md) を参照。PDF 明細は --pdf-limit で 0～100000 件、既定 500 件。全件が必要なら詳細 CSV を選ぶ。PDF の文字セルは、空白のみの文字列を `[U+....]` で表示し、印字可能な複数スカラー列は全グリフが描画可能なときに文字列と符号位置を併記する（未収録字形を含む場合は `[U+....]` 表記）。確定済みのファイルは PDF 作成失敗時も残る。
