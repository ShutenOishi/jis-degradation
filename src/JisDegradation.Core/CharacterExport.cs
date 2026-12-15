using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace JisDegradation.Core
{
    public static partial class CharacterData
    {
        private static readonly string[] Tables =
        {
            "jis-x-0208-1997", "jis-x-0213-2004", "jis-x-0213-plane-1", "jis-x-0213-plane-2",
            "jis-level-1", "jis-level-2", "jis-level-3", "jis-level-4", "jis-non-kanji",
            "jis-x-0213-additional", "common-allowed-characters", "cp932",
            "unicode-assigned", "unicode-scalars", "charset-summary", "charset-comparison"
        };

        private const string Header =
            "character,escape,codepoints,name,category,status,utf8,utf16,cp932_position,cp932_decode," +
            "cp932_encodable,cp932_encode,cp932_roundtrip,jis0208,jis0213,plane_row_cell,level,common," +
            "cp932_only,jis0213_additional";

        /// <summary>単独で CSV 出力できる一覧名（拡張子なし）。</summary>
        public static string[] Names => (string[])Tables.Clone();

        private static string Flag(bool value) => value ? "1" : "0";

        private static string Status(int scalar, string category)
        {
            if ((scalar >= 0xFDD0 && scalar <= 0xFDEF) || (scalar & 0xFFFF) >= 0xFFFE)
                return "noncharacter";
            if (category == "Co") return "private-use";
            if (category == "Cn") return "unassigned";
            if (category == "Cc") return "control";
            return "assigned";
        }

        private static string[] Describe(string token, int code = -1)
        {
            int first = char.ConvertToUtf32(token, 0);
            string hex = first.ToString("X4", Invariant);
            string escape = "\\u{" + hex + "}", points = "U+" + hex;
            string category = Properties.Lookup(first, out string name);
            string status = Status(first, category);
            int canonical = Encode932(first);
            string encode = canonical < 0 ? "" : Hex932(canonical);
            string decode = DecodeCodeMap.Table.TryGetValue(first, out var codes) ? codes : "";
            if (Composite(token))
            {
                int second = char.ConvertToUtf32(token, first > 0xFFFF ? 2 : 1);
                string suffix = second.ToString("X4", Invariant);
                escape += "\\u{" + suffix + "}";
                points += " U+" + suffix;
                string cat2 = Properties.Lookup(second, out string name2);
                category += " " + cat2;
                name += " | " + name2;
                int tail = Encode932(second);
                if (canonical < 0 || tail < 0)
                {
                    encode = decode = "";
                    canonical = -1;
                }
                else
                {
                    encode += " " + Hex932(tail);
                    decode += " " + DecodeCodeMap.Table[second];
                }
            }

            bool jis = Jis.TryGetValue(token, out var position);
            bool old = jis && position.Legacy;
            string utf16 = ((int)token[0]).ToString("X4", Invariant);
            for (int i = 1; i < token.Length; ++i)
                utf16 += " " + ((int)token[i]).ToString("X4", Invariant);
            // Keep unsafe text out of spreadsheet formula cells. Codepoints are authoritative.
            bool hide = category[0] == 'C' || category[0] == 'Z' || "=+-@＝＋－＠".IndexOf(token[0]) >= 0;
            return new[]
            {
                hide ? escape : token, escape, points, name, category, status,
                BitConverter.ToString(Encoding.UTF8.GetBytes(token)).Replace('-', ' '), utf16,
                code < 0 ? "" : Hex932(code), decode, Flag(canonical >= 0), encode,
                Flag(canonical >= 0 && (code < 0 || canonical == code)), Flag(old), Flag(jis),
                jis ? position.Location : "", jis ? position.Level.ToString(Invariant) : "",
                Flag(Common(token)), Flag(canonical >= 0 && !jis && !Common(token)), Flag(jis && !old)
            };
        }

        /// <summary>1トークンの符号、JIS 所属、面区点、水準等を日本語で表示する。</summary>
        public static string Inspect(string token)
        {
            if (!Contains(CharacterSet.Unicode, token))
                throw new ArgumentException("Unicode スカラー1個または JIS 複合文字1個を指定してください。", nameof(token));
            var row = Describe(token);
            return string.Join("\n", new[]
            {
                row[0] + " " + row[2] + " " + row[3] + " (" + row[4] + ", " + row[5] + ")",
                "UTF-8 " + row[6] + " / UTF-16 " + row[7],
                "CP932 " + (row[10] == "1" ? "可 " + row[11] + " (復号位置 " + row[9] + ")" : "不可"),
                "JIS X 0208 " + (row[13] == "1" ? "○" : "×") + " / JIS X 0213 " + (row[14] == "1" ? "○" : "×")
                    + " / 共通許容 " + (row[17] == "1" ? "○" : "×"),
                row[15] == "" ? "面区点なし" : "面区点 " + row[15] + " " + (row[16] == "0" ? "非漢字" : "第" + row[16] + "水準")
            });
        }

        /// <summary>1〜8 スカラー（単一トークンまたは複数スカラー列）の符号・所属・構成スカラー詳細を日本語で表示する。</summary>
        public static string InspectSequence(string text)
        {
            if (CharacterSetValidator.IsToken(text)) return Inspect(text);
            int count = CharacterSetValidator.CountScalars(text);
            if (count < 1 || count > CharacterSetValidator.MaxSourceScalars)
                throw new ArgumentException("Unicode スカラー 1〜" + CharacterSetValidator.MaxSourceScalars + " 個を指定してください。", nameof(text));
            string utf8 = BitConverter.ToString(Encoding.UTF8.GetBytes(text)).Replace('-', ' ');
            var utf16Sb = new StringBuilder();
            for (int i = 0; i < text.Length; i++)
            {
                if (i > 0) utf16Sb.Append(' ');
                utf16Sb.Append(((int)text[i]).ToString("X4", Invariant));
            }
            bool cp932 = TextCodec.CanEncode932(text);
            bool jis0208 = AllConstituentTokensMatch(text, CharacterSet.JisX0208, false);
            bool jis0213 = AllConstituentTokensMatch(text, CharacterSet.JisX0213, false);
            bool jis0213Common = AllTokensInSetOrCommon(text, CharacterSet.JisX0213);
            var displaySb = new StringBuilder();
            var scalars = new List<string>(count);
            for (int i = 0; i < text.Length; )
            {
                int step = char.IsHighSurrogate(text[i]) ? 2 : 1;
                string s = text.Substring(i, step);
                scalars.Add(s);
                int v = char.ConvertToUtf32(s, 0);
                string cat = Properties.Lookup(v, out _);
                bool hide = cat[0] == 'C' || cat[0] == 'Z';
                displaySb.Append(hide ? "\\u{" + v.ToString("X4", Invariant) + "}" : s);
                i += step;
            }
            var lines = new List<string>
            {
                displaySb.ToString() + " " + CharacterSetValidator.Points(text) + " (複数スカラー: " + count + "個)",
                "UTF-8 " + utf8 + " / UTF-16 " + utf16Sb.ToString(),
                "CP932 " + (cp932 ? "可" : "不可") + " / JIS X 0208 " + (jis0208 ? "○" : "×")
                    + " / JIS X 0213 " + (jis0213 ? "○" : "×") + " / 共通許容込みJIS0213 " + (jis0213Common ? "○" : "×")
            };
            for (int i = 0; i < scalars.Count; i++)
            {
                lines.Add("[" + (i + 1) + "/" + scalars.Count + "]");
                lines.Add(Inspect(scalars[i]));
            }
            return string.Join("\n", lines);
        }

        private static bool Include(string table, Position pos)
        {
            switch (table)
            {
                case "jis-x-0208-1997": return pos.Legacy;
                case "jis-x-0213-2004": return true;
                case "jis-x-0213-plane-1": return pos.Plane == 1;
                case "jis-x-0213-plane-2": return pos.Plane == 2;
                case "jis-x-0213-additional": return !pos.Legacy;
                case "jis-non-kanji": return pos.Level == 0;
                default: return pos.Level == table[table.Length - 1] - '0';
            }
        }

        private static IEnumerable<string> CommonTokens()
        {
            for (int i = 0; i < 65536; ++i)
            {
                string token = ((char)i).ToString();
                if (Common(token)) yield return token;
            }
        }

        private static IEnumerable<string> Comparison()
        {
            return Jis.Keys.Concat(CommonTokens()).Concat(DecodeCodeMap.Table.Keys.Select(char.ConvertFromUtf32))
                .Distinct(StringComparer.Ordinal)
                .OrderBy(t => char.ConvertToUtf32(t, 0)).ThenBy(t => t, StringComparer.Ordinal);
        }

        private static void WriteCsv(TextWriter writer, string[] values)
        {
            for (int i = 0; i < values.Length; ++i)
            {
                if (values[i].IndexOf(',') >= 0 || values[i].IndexOf('"') >= 0)
                    values[i] = "\"" + values[i].Replace("\"", "\"\"") + "\"";
            }
            writer.WriteLine(string.Join(",", values));
        }

        private static int Count(string name)
        {
            switch (name)
            {
                case "common-allowed-characters": return CommonTokens().Count();
                case "cp932": return Decode.Count(x => x != 0);
                case "charset-comparison": return Comparison().Count();
                case "unicode-assigned": return Properties.Assigned;
                case "unicode-scalars": return 0x110000 - 2048;
                default: return Jis.Values.Count(p => Include(name, p));
            }
        }

        /// <summary>指定された一覧を UTF-8 BOM 付き CSV で書き出す。ストリームは閉じない。</summary>
        public static void Export(string name, Stream output) => Export(name, output, CancellationToken.None);

        /// <summary>キャンセル可能な CSV 出力。キャンセル時の途中データは呼び出し側で破棄すること。</summary>
        public static void Export(string name, Stream output, CancellationToken cancellation)
        {
            if (name == null) throw new ArgumentNullException(nameof(name));
            if (name.EndsWith(".csv", StringComparison.OrdinalIgnoreCase)) name = name.Substring(0, name.Length - 4);
            switch (name)
            {
                case "jis0208": name = Tables[0]; break;
                case "jis0213": name = Tables[1]; break;
                case "unicode": name = "unicode-scalars"; break;
            }
            if (!Tables.Contains(name)) throw new ArgumentException("未対応の一覧名 " + name, nameof(name));
            cancellation.ThrowIfCancellationRequested();
            using (var writer = new StreamWriter(output, new UTF8Encoding(true, true), 65536, true))
            {
                writer.NewLine = "\r\n";
                if (name == "charset-summary")
                {
                    writer.WriteLine("table,records,unique_tokens");
                    foreach (string table in Tables.Where(t => t != name))
                    {
                        int count = Count(table);
                        int unique = table == "cp932" ? DecodeCodeMap.Table.Count : count;
                        writer.WriteLine(table + "," + count.ToString(Invariant) + "," + unique.ToString(Invariant));
                    }
                    return;
                }

                writer.WriteLine(Header);
                if (name == "cp932")
                {
                    for (int code = 0; code < Decode.Length; ++code)
                    {
                        int scalar = Decode932(code);
                        if (scalar < 0) continue;
                        cancellation.ThrowIfCancellationRequested();
                        WriteCsv(writer, Describe(char.ConvertFromUtf32(scalar), code));
                    }
                }
                else if (name == "unicode-assigned" || name == "unicode-scalars")
                {
                    for (int cp = 0; cp <= 0x10FFFF; ++cp)
                    {
                        cancellation.ThrowIfCancellationRequested();
                        if (cp >= 0xD800 && cp <= 0xDFFF) continue;
                        if (name == "unicode-assigned" && Properties.Lookup(cp, out _) == "Cn") continue;
                        WriteCsv(writer, Describe(char.ConvertFromUtf32(cp)));
                    }
                }
                else
                {
                    IEnumerable<string> tokens;
                    if (name == "common-allowed-characters") tokens = CommonTokens();
                    else if (name == "charset-comparison") tokens = Comparison();
                    else tokens = Jis.Where(x => Include(name, x.Value))
                        .OrderBy(x => x.Value.Location, StringComparer.Ordinal).Select(x => x.Key);
                    foreach (string token in tokens)
                    {
                        cancellation.ThrowIfCancellationRequested();
                        WriteCsv(writer, Describe(token));
                    }
                }
            }
        }

        /// <summary>空のディレクトリへ一覧・マニフェスト・ライセンス等を出力する。</summary>
        public static void ExportAll(string directory) => ExportAll(directory, CancellationToken.None);

        /// <summary>キャンセル可能な一覧出力。完了時に manifest.json を作成する。</summary>
        public static void ExportAll(string directory, CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            directory = BatchPlanner.Safe(directory);
            Directory.CreateDirectory(directory);
            if (Directory.EnumerateFileSystemEntries(directory).Any())
                throw new IOException("一覧出力には空のディレクトリを指定してください。");
            var files = new List<string>();
            foreach (string table in Tables)
            {
                string path = Path.Combine(directory, table + ".csv");
                using (var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write))
                    Export(table, output, cancellation);
                using (var input = File.OpenRead(path))
                using (var sha = SHA256.Create())
                {
                    string hash = BitConverter.ToString(sha.ComputeHash(input)).Replace("-", "").ToLowerInvariant();
                    files.Add("    \"" + table + ".csv\": \"" + hash + "\"");
                }
            }
            foreach (string doc in new[] { "README.md", "NOTICES.md" })
                using (var input = Resource(doc))
                using (var output = new FileStream(Path.Combine(directory, doc), FileMode.CreateNew))
                    input.CopyTo(output);

            cancellation.ThrowIfCancellationRequested();
            using (var input = new StreamReader(Resource("manifest.json"), Encoding.UTF8))
            using (var output = new StreamWriter(new FileStream(Path.Combine(directory, "manifest.json"), FileMode.CreateNew),
                new UTF8Encoding(false)))
            {
                string metadata = input.ReadToEnd();
                output.Write(metadata.Substring(0, metadata.LastIndexOf('}')).TrimEnd());
                output.Write(",\n  \"csvColumns\": \"" + Header + "\",\n  \"csvSha256\": {\n");
                output.Write(string.Join(",\n", files));
                output.Write("\n  }\n}\n");
            }
        }
    }
}
