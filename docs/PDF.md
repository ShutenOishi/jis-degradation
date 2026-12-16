# 日本語 PDF レポート

両 CLI の `--pdf 結果.pdf` と GUI の PDF 指定で、A4 縦のレポートを出力する。PDF を閲覧する人が処理を再現できるよう、作成日時と UTC オフセット、版、ランタイム、符号化や出力集合などの条件、文字集合データ版、マップ名と SHA-256 を掲載する。内蔵マップは MJ 縮退マップ 1.2.0（CC BY-SA 2.1 JP）である。

## 読み方

- ファイル別の時間はミリ秒。合計時間は各入力の処理時間の和。標準入力や文字列も 1 入力と数える。
- 入力は最長一致後のトークン数。スカラー数とは異なる。正常縮退は、マップ適用後の候補をそのまま出力した数。マップ適用数には候補が出力できず置換などになった件数も入る。
- 変換率は正常縮退数を入力トークン数で割った百分率。縮退不能率の分子は入力数から無変換数と正常縮退数を引いた値。置換・削除・縮退不能による中断を含む。デコードや保存の失敗は縮退不能文字として数えない。分母がゼロなら「算出対象なし」と記す。
- 失敗入力の統計は中断までに調べた分で、全体集計にも含む。出力ファイルの確定は各行の成否を確認する。Dry Run で変換可能と判定してもファイルは更新されない。
- 位置別明細は各行 1 件。行・トークン列とも 1 起点。元、マップ先、実際の出力、コードポイント列、処理種別、理由を参照できる。無変換は集計のみ。表がページをまたぐ場合は見出しを再掲する。通常の行は途中で分割せず、1 ページに収まらない長いパスなどは続きのページに折り返す。
- `--pdf-limit 100` なら先頭 100 件を収録し、省略件数を示す。全件を残す場合は `--details --csv-log 結果.csv` を併用する。パスを隠す場合は `--anonymous` を指定する。PDF 自体に暗号化はない。匿名化後も文字やコードポイント、設定を含むため機密情報として管理する。

## フォントと検索

組み込みの [BIZ UDGothic Regular 1.05](../fonts/NOTICES.md) 全体を PDF に埋め込む。ライセンスは [SIL OFL 1.1](../fonts/OFL.txt)。フォントのインストールや外部サービスは不要。ファイルサイズには圧縮済みのフォント約 3 MiB が加わる。第三者 PDF ライブラリを使わず、Reporting の共通コードが PDF 1.7 の本文・表・フォント・相互参照表を出力する。PDF/A、タグ付き PDF、電子署名には対応しない。

フォントの cmap 形式 12 で補助平面を含む文字を、GSUB の合字表で JIS X 0213 複合文字を引く。例えば「か゚」は字形 1 個で、ToUnicode は U+304B U+309A の 2 スカラーに戻す。収録字形のある「𠀋」は検索・コピー可能な形で出力する。「𠮷」などの未収録文字は `[U+20BB7]`、制御文字や単独の結合記号もコードポイントで表示する。閲覧ソフトによって抽出順や検索の扱いが異なるため機械集計には CSV を使う。フォント変更時は埋込資源、ライセンス、SHA-256、EmbeddedFont の読み込み条件、フォント寸法と PDF 検証を一緒に見直す。

## DLL での使用

Core と同じ TFM の Reporting を参照する（net48 または net10.0）。変換ごとに Report を作成し、処理中の明細を AddDetail に渡してから、入力ごとの ReportFile を Files に追加する。インスタンスの並行変更は避ける。

```csharp
using JisDegradation.Core;
using JisDegradation.Reporting;

var map = DegradationMap.Builtin;
var options = new DegradationOptions { TargetCharacterSet = CharacterSet.JisX0208 };
var report = new Report {
    Version = "0.6.2", Runtime = System.Environment.Version.ToString(),
    Conditions = "文字列 / jis0208 / utf8-bom / replace 〓",
    CharsetVersion = CharacterData.Version,
    Map = map.Version, MapHash = map.Sha256, DetailLimit = 100
};
var timer = System.Diagnostics.Stopwatch.StartNew();
var result = new DegradationEngine(map).Convert("髙𠮷か゚𠀋", options,
    item => report.AddDetail("#1", item));
report.Files.Add(new ReportFile {
    Path = "#1", Result = "文字列変換", Success = true,
    Statistics = result.Statistics, Elapsed = timer.Elapsed
});
using (var pdf = new System.IO.MemoryStream())
{
    PdfReport.Write(pdf, report);
    // 生成が成功した時点で pdf.ToArray() を取得できる。
}
```

空の書き込み可能なストリームを指定する。Write はストリームを閉じず、書き込み例外を呼び出し側へ伝える。ファイル保存時は一時出力を使い、例外やキャンセル時には破棄する。PDF 失敗時も先に確定した変換データを保持する。

## 検証

`python scripts/test-pdf.py sample-report.pdf` で相互参照表、A4、ページ番号、フォントのハッシュ、グリフ割当、文字列抽出、ページ内の座標を検査する。`--min-pages 2` と `--expect か゚` のような条件を追加できる。生成コード専用の検査であり、任意の PDF の適合性を検証するものではない。画面確認時はページまたぎ、補助平面、濁点・半濁点の位置、省略件数、文字の選択とコピーを確認する。
