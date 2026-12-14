using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using JisDegradation.Core;

namespace JisDegradation.Reporting
{
    /// <summary>日本語フォントを含む A4 縮退レポートを生成する。</summary>
    public static class PdfReport
    {
        /// <summary>空の書込先の先頭から PDF を出力する。ストリームは閉じない。
        /// 失敗またはキャンセル時は呼び出し側で未完成の出力を破棄すること。</summary>
        public static void Write(Stream output, Report report, CancellationToken cancellationToken = default)
        {
            if (output == null) throw new ArgumentNullException(nameof(output));
            if (report == null) throw new ArgumentNullException(nameof(report));
            if (report.DetailLimit < 0) throw new ArgumentOutOfRangeException(nameof(report.DetailLimit));
            if (!output.CanWrite || (output.CanSeek && output.Length != 0))
                throw new ArgumentException("空の書き込み可能なストリームが必要です", nameof(output));

            cancellationToken.ThrowIfCancellationRequested();
            new Layout(new PdfDocument(output), cancellationToken).Render(report);
        }

        private sealed class Layout
        {
            private const int Left = 38, Width = 518, Bottom = 781;
            private const string Ink = "0.08 0.18 0.28", Muted = "0.26 0.34 0.41", Accent = "0.00 0.39 0.37";
            private const string Pale = "0.93 0.97 0.96", Rule = "0.83 0.88 0.89", Paper = "1 1 1";
            private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

            private readonly PdfDocument pdf;
            private readonly CancellationToken token;
            private readonly string date = DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss zzz", Invariant);
            private int top;
            private int[] widths;
            private string[] headings;
            private string section;

            internal Layout(PdfDocument pdf, CancellationToken token)
            {
                this.pdf = pdf;
                this.token = token;
            }

            private void Text(int x, int y, int size, string color, string label) =>
                pdf.Line(x, y, size, color, pdf.Wrap(label, 2000, size)[0]);

            private void Page()
            {
                if (top > 0) pdf.EndPage();
                pdf.Box(Left, 32, 4, 33, Accent);
                Text(Left + 13, 30, 9, Accent, "JIS DEGRADATION");
                Text(Left + 12, 43, 19, Ink, "文字縮退レポート");
                Text(399, 48, 10, Muted, "作成  " + date);
                pdf.Box(Left, 796, Width, 1, Rule);
                Text(Left, 805, 8, Muted, "文字・ファイル名を含む資料です。取り扱いにご注意ください。");
                Text(495, 804, 9, Muted, "PAGE  " + pdf.Page.ToString("D2", Invariant));
                top = 82;
            }

            private void Section(bool continued)
            {
                Text(Left, top, 12, Accent, section + (continued ? "（続き）" : ""));
                top += 21;
                if (headings == null) return;
                pdf.Box(Left, top, Width, 21, Ink);
                int x = Left;
                for (int i = 0; i < headings.Length; i++)
                {
                    Text(x + 5, top + 5, 9, Paper, headings[i]);
                    x += widths[i];
                }
                top += 21;
            }

            private void Table(string title, int[] columns, params string[] headers)
            {
                widths = columns;
                headings = headers.Length == 0 ? null : headers;
                section = title;
                if (top + 100 > Bottom) Page();
                Section(false);
            }

            private void Row(params string[] cells)
            {
                token.ThrowIfCancellationRequested();
                var rows = new List<string>[cells.Length];
                int count = 0;
                for (int i = 0; i < cells.Length; i++)
                {
                    rows[i] = new List<string>();
                    foreach (string part in (cells[i] ?? "").Split('\n'))
                        rows[i].AddRange(pdf.Wrap(part, widths[i] - 10, 9));
                    count = Math.Max(count, rows[i].Count);
                }
                // Keep ordinary rows intact. Very long paths can span multiple pages.
                if (top + count * 13 + 8 > Bottom && top > 124)
                {
                    Page();
                    Section(true);
                }
                for (int start = 0; start < count;)
                {
                    int lines = Math.Min(count - start, (Bottom - top - 8) / 13);
                    if (lines <= 0)
                    {
                        Page();
                        Section(true);
                        continue;
                    }
                    int height = lines * 13 + 8;
                    if (headings == null) pdf.Box(Left, top, widths[0], height, Pale);
                    int x = Left;
                    for (int i = 0; i < cells.Length; i++)
                    {
                        for (int j = 0; j < lines && start + j < rows[i].Count; j++)
                            pdf.Line(x + 5, top + 4 + j * 13, 9, i == 0 ? Muted : Ink, rows[i][start + j]);
                        x += widths[i];
                    }
                    top += height;
                    start += lines;
                    pdf.Box(Left, top - 1, Width, 1, Rule);
                }
            }

            private void Metric(int index, string title, string value)
            {
                int x = Left + index * 131;
                pdf.Box(x, top, 125, 51, Pale);
                Text(x + 8, top + 7, 9, Muted, title);
                int size = Math.Min(17, 213 / value.Length);
                Text(x + 8, top + 21, size, Ink, value);
            }

            private static string Rate(long part, long total) =>
                total == 0 ? "算出対象なし" : (100m * part / total).ToString("0.00", Invariant) + "%";

            private static string Number(long value) => value.ToString(Invariant);

            internal void Render(Report report)
            {
                long input = 0, scalars = 0, hits = 0, converted = 0, unchanged = 0, replaced = 0, removed = 0, errors = 0;
                int good = 0;
                double milliseconds = 0;
                foreach (var file in report.Files)
                {
                    token.ThrowIfCancellationRequested();
                    if (file.Success) good++;
                    milliseconds += file.Elapsed.TotalMilliseconds;
                    var stats = file.Statistics;
                    if (stats == null) continue;
                    checked
                    {
                        input += stats.Tokens;
                        scalars += stats.Scalars;
                        hits += stats.Mapped;
                        converted += stats.Converted;
                        unchanged += stats.Unchanged;
                        replaced += stats.Replaced;
                        removed += stats.Removed;
                        errors += stats.Errors;
                    }
                }

                Page();
                Metric(0, "入力トークン", Number(input));
                Metric(1, "正常縮退", Number(converted));
                Metric(2, "変換率", Rate(converted, input));
                Metric(3, "縮退不能率", Rate(input - converted - unchanged, input));
                top += 58;
                Text(Left, top, 9, Muted, "分母は入力トークン数。変換率は正常縮退、縮退不能率は置換・削除・中断の割合です。");
                Text(Left, top + 13, 9, Muted, "失敗した入力の統計は中断時点までの参考値で、集計に含めています。");
                top += 39;

                Table("01   処理結果", new[] { 104, 414 });
                Row("入力別の成否", "全 " + Number(report.Files.Count) + " 件    成功 " + Number(good) +
                    " 件    失敗 " + Number(report.Files.Count - good) + " 件    合計時間 " +
                    milliseconds.ToString("0.00", Invariant) + " ms");
                Row("入力とマップ", "スカラー数 " + Number(scalars) + "    無変換 " + Number(unchanged) +
                    "    マップ適用 " + Number(hits) + "（最終結果と別に計数）");
                Row("置換・削除と失敗", "置換 " + Number(replaced) + "    削除 " + Number(removed) +
                    "    エラー " + Number(errors));
                top += 15;

                Table("02   処理条件", new[] { 104, 414 });
                Row("アプリケーション", "v" + report.Version + "    " + report.Runtime);
                Row("変換設定", report.Conditions);
                Row("文字集合データ", report.CharsetVersion);
                Row("縮退マップ", report.Map);
                Row("SHA-256", report.MapHash);
                top += 15;

                Table("03   ファイル別の結果", new[] { 137, 77, 50, 50, 45, 45, 45, 69 },
                    "入力", "結果", "入力数", "縮退", "置換", "削除", "エラー", "時間 (ms)");
                foreach (var file in report.Files)
                {
                    var s = file.Statistics;
                    Row(file.Path, (file.Success ? "成功" : "失敗") + " " + file.Result,
                        Number(s?.Tokens ?? 0), Number(s?.Converted ?? 0), Number(s?.Replaced ?? 0),
                        Number(s?.Removed ?? 0), Number(s?.Errors ?? 0), file.Elapsed.TotalMilliseconds.ToString("0.00", Invariant));
                }
                top += 15;
                if (top + 160 > Bottom) Page();
                Text(Left, top, 9, Muted,
                    "位置別明細  " + Number(report.Details.Count) + " 件    省略 " + Number(report.Omitted) +
                    " 件    上限 " + Number(report.DetailLimit) + " 件    各行は 1 件です。");
                Text(Left, top + 13, 9, Muted, "空欄相当は「-」、表示できない字形や制御文字は [U+...] で示します。行・列は 1 起点です。");
                top += 33;
                Table("04   位置別明細", new[] { 112, 84, 84, 84, 154 },
                    "入力・行・列", "縮退元", "マップ先", "実際の出力", "処理種別・理由");
                foreach (var entry in report.Details)
                {
                    var e = entry.Value;
                    Row(entry.Key + "\n" + Number(e.Line) + " 行  " + Number(e.Column) + " 列",
                        Cell(e.Source), Cell(e.MappedTo), Cell(e.Output), Label(e.Type) + " " + e.Reason);
                }
                token.ThrowIfCancellationRequested();
                pdf.Finish();
            }

            private static string Label(DegradationEventType type)
            {
                switch (type)
                {
                    case DegradationEventType.Converted: return "正常縮退";
                    case DegradationEventType.Replaced: return "置換";
                    case DegradationEventType.Removed: return "削除";
                    case DegradationEventType.Aborted: return "中断";
                    default: return type.ToString();
                }
            }

            private static string Cell(string value)
            {
                if (string.IsNullOrEmpty(value)) return "-";
                string points = CharacterSetValidator.Points(value);
                bool allWhitespace = true;
                for (int i = 0; i < value.Length; i++)
                {
                    int scalar = char.ConvertToUtf32(value, i);
                    if (scalar > 65535) i++;
                    if (!CharacterSetValidator.IsMapWhitespace(scalar)) { allWhitespace = false; break; }
                }
                if (allWhitespace) return "[" + points + "]";
                var shaped = new System.Text.StringBuilder(value.Length);
                foreach (var glyph in EmbeddedFont.Instance.Shape(value))
                    shaped.Append(glyph.Key);
                if (shaped.ToString() == value) return value + "\n" + points;
                return "[" + points + "]";
            }
        }
    }
}
