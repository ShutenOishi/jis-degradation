using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace JisDegradation.Reporting
{
    // This reads only the fixed, embedded BIZ UDGothic 1.05 font.
    // It is not an API for reading user-supplied fonts.
    internal sealed class EmbeddedFont
    {
        internal static readonly EmbeddedFont Instance = new EmbeddedFont();
        internal readonly byte[] Bytes;
        private readonly Dictionary<int, int> glyphs = new Dictionary<int, int>();
        private readonly Dictionary<int, int> ligatures = new Dictionary<int, int>();
        private readonly int metrics;
        private readonly int lastMetric;

        private int U16(int index) => Bytes[index] * 256 + Bytes[index + 1];
        private int U32(int index) => (U16(index) << 16) + U16(index + 2);

        private int Table(string tag)
        {
            for (int row = 12; row < 12 + 16 * U16(4); row += 16)
                if (Encoding.ASCII.GetString(Bytes, row, 4) == tag)
                    return U32(row + 8);
            throw new InvalidDataException("フォントに必要なテーブルがありません " + tag);
        }

        private EmbeddedFont()
        {
            var asm = typeof(EmbeddedFont).Assembly;
            var compressed = asm.GetManifestResourceStream("Report.ttf.deflate");
            using (var buffer = new MemoryStream())
            {
                if (compressed != null)
                {
                    using (compressed)
                    using (var deflate = new DeflateStream(compressed, CompressionMode.Decompress))
                        deflate.CopyTo(buffer);
                }
                else
                {
                    using (var input = asm.GetManifestResourceStream("Report.ttf"))
                    {
                        if (input == null) throw new InvalidDataException("日本語フォントがありません");
                        input.CopyTo(buffer);
                    }
                }
                Bytes = buffer.ToArray();
            }

            metrics = Table("hmtx");
            lastMetric = U16(Table("hhea") + 34) - 1;
            if (U16(Table("head") + 18) != 2048)
                throw new InvalidDataException("フォントの座標系が想定と異なります");

            // Windows full Unicode cmap, format 12. Includes supplementary scalars.
            int cmap = Table("cmap");
            for (int i = 0; i < U16(cmap + 2); i++)
            {
                int row = cmap + 4 + i * 8;
                if (U16(row) != 3 || U16(row + 2) != 10) continue;
                int table = cmap + U32(row + 4);
                if (U16(table) != 12) continue;
                for (int j = 0; j < U32(table + 12); j++)
                {
                    int group = table + 16 + j * 12;
                    int glyph = U32(group + 8);
                    for (int cp = U32(group); cp <= U32(group + 4); cp++) glyphs.Add(cp, glyph++);
                }
            }
            if (glyphs.Count != 11741) throw new InvalidDataException("日本語フォントの cmap が不正です");

            // GSUB lookup 2, ccmp ligatures, format 1 and coverage 1.
            // All 25 JIS X 0213 composites have a glyph here.
            int gsub = Table("GSUB");
            int list = gsub + U16(gsub + 8);
            int lookup = list + U16(list + 6);
            int sub = lookup + U16(lookup + 6);
            int coverage = sub + U16(sub + 2);
            if (U16(lookup) != 4 || U16(sub) != 1 || U16(coverage) != 1)
                throw new InvalidDataException("日本語フォントの GSUB が不正です");
            for (int i = 0; i < U16(sub + 4); i++)
            {
                int first = U16(coverage + 4 + 2 * i);
                int set = sub + U16(sub + 6 + 2 * i);
                for (int j = 0; j < U16(set); j++)
                {
                    int pair = set + U16(set + 2 + 2 * j);
                    if (U16(pair + 2) == 2)
                        ligatures.Add((first << 16) | U16(pair + 4), U16(pair));
                }
            }
        }

        internal int Width(int glyph) => (U16(metrics + 4 * Math.Min(glyph, lastMetric)) * 1000 + 1024) / 2048;

        internal static string Point(int cp) => "U+" + cp.ToString("X4", CultureInfo.InvariantCulture);

        // The Unicode sequence is kept intact for the PDF ToUnicode CMap.
        internal IEnumerable<KeyValuePair<string, int>> Shape(string text)
        {
            for (int i = 0; i < text.Length;)
            {
                int start = i;
                bool pair = char.IsSurrogatePair(text, i);
                int cp = pair ? char.ConvertToUtf32(text, i) : text[i];
                i += pair ? 2 : 1;
                if (glyphs.TryGetValue(cp, out int glyph) && glyph != 0)
                {
                    if (i < text.Length && glyphs.TryGetValue(text[i], out int second) &&
                        ligatures.TryGetValue((glyph << 16) | second, out int ligature))
                    {
                        i++;
                        yield return new KeyValuePair<string, int>(text.Substring(start, i - start), ligature);
                        continue;
                    }

                    switch (CharUnicodeInfo.GetUnicodeCategory(text, start))
                    {
                        case UnicodeCategory.Control:
                        case UnicodeCategory.Format:
                        case UnicodeCategory.NonSpacingMark:
                        case UnicodeCategory.EnclosingMark:
                        case UnicodeCategory.LineSeparator:
                        case UnicodeCategory.ParagraphSeparator:
                            break;
                        default:
                            yield return new KeyValuePair<string, int>(text.Substring(start, i - start), glyph);
                            continue;
                    }
                }
                foreach (char literal in "[" + Point(cp) + "]")
                    yield return new KeyValuePair<string, int>(literal.ToString(), glyphs[literal]);
            }
        }
    }
}
