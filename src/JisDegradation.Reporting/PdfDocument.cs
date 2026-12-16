using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace JisDegradation.Reporting
{
    // Small PDF 1.7 writer for this one report format. Each page is flushed
    // independently. User text reaches content streams as hexadecimal CIDs only.
    internal sealed class PdfDocument
    {
        private const int FirstPage = 9;
        private readonly Stream output;
        private long written;
        private readonly List<long> offsets = new List<long>(new long[FirstPage]);
        private readonly StringBuilder canvas = new StringBuilder();
        private readonly EmbeddedFont font = EmbeddedFont.Instance;
        private readonly Dictionary<string, int> cids = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly List<KeyValuePair<string, int>> used = new List<KeyValuePair<string, int>>();

        internal PdfDocument(Stream output)
        {
            this.output = output;
            Ascii("%PDF-1.7\n%");
            Raw(new byte[] { 0xe2, 0xe3, 0xcf, 0xd3, 10 });
        }

        internal int Page => (offsets.Count - FirstPage) / 2 + 1;
        private static string Hex(int number) => number.ToString("X4", CultureInfo.InvariantCulture);

        internal List<string> Wrap(string text, int width, int size)
        {
            var lines = new List<string>();
            var row = new StringBuilder();
            int length = 0;
            foreach (var glyph in font.Shape(text ?? ""))
            {
                if (!cids.TryGetValue(glyph.Key, out int cid))
                {
                    used.Add(glyph);
                    cid = used.Count;
                    cids.Add(glyph.Key, cid);
                }
                int advance = size * font.Width(glyph.Value);
                if (length + advance > width * 1000 && row.Length > 0)
                {
                    lines.Add(row.ToString());
                    row.Clear();
                    length = 0;
                }
                row.Append(Hex(cid));
                length += advance;
            }
            lines.Add(row.ToString());
            return lines;
        }

        internal void Box(int x, int top, int width, int height, string color)
        {
            canvas.Append(FormattableString.Invariant($"{color} rg {x} {842 - top - height} {width} {height} re f\n"));
        }

        internal void Line(int x, int top, int size, string color, string encoded)
        {
            canvas.Append(FormattableString.Invariant($"BT {color} rg /F {size} Tf {x} {842 - top - size} Td <{encoded}> Tj ET\n"));
        }

        private void Raw(byte[] bytes)
        {
            output.Write(bytes, 0, bytes.Length);
            written += bytes.Length;
        }

        private void Ascii(string text) => Raw(Encoding.ASCII.GetBytes(text));

        private void Begin(int id)
        {
            if (id == offsets.Count) offsets.Add(written);
            else offsets[id] = written;
            Ascii(id + " 0 obj\n");
        }

        private void Object(int id, string dictionary)
        {
            Begin(id);
            Ascii("<< " + dictionary + " >>\nendobj\n");
        }

        private void StreamObject(int id, byte[] bytes, string properties = "")
        {
            Begin(id);
            Ascii("<< " + properties + " /Length " + bytes.Length + " >>\nstream\n");
            Raw(bytes);
            Ascii("\nendstream\nendobj\n");
        }

        internal void EndPage()
        {
            int id = offsets.Count;
            Object(id, "/Type /Page /Parent 2 0 R /Contents " + (id + 1) + " 0 R");
            StreamObject(id + 1, Encoding.ASCII.GetBytes(canvas.ToString()));
            canvas.Clear();
        }

        private void WriteFont()
        {
            const string identity = "/CIDSystemInfo << /Registry (Adobe) /Ordering (Identity) /Supplement 0 >>";
            const string name = "/BaseFont /BIZUDGothic-Regular ";
            var glyphMap = new byte[(used.Count + 1) * 2];
            var widths = new StringBuilder();
            var unicode = new StringBuilder(
                "/CIDInit /ProcSet findresource begin\n12 dict begin\nbegincmap\n" +
                "/CIDSystemInfo << /Registry (Adobe) /Ordering (UCS) /Supplement 0 >> def\n" +
                "/CMapName /ReportUnicode def\n/CMapType 2 def\n" +
                "1 begincodespacerange\n<0000> <FFFF>\nendcodespacerange\n");
            for (int i = 0; i < used.Count; i++)
            {
                int cid = i + 1;
                int glyph = used[i].Value;
                glyphMap[cid * 2] = (byte)(glyph >> 8);
                glyphMap[cid * 2 + 1] = (byte)(glyph & 255);
                widths.Append(font.Width(glyph)).Append(' ');

                if (i % 100 == 0)
                    unicode.Append(Math.Min(100, used.Count - i)).Append(" beginbfchar\n");
                unicode.Append('<').Append(Hex(cid)).Append("> <");
                foreach (char unit in used[i].Key) unicode.Append(Hex(unit));
                unicode.Append(">\n");
                if (cid % 100 == 0 || cid == used.Count) unicode.Append("endbfchar\n");
            }
            unicode.Append("endcmap\nCMapName currentdict /CMap defineresource pop\nend\nend\n");
            Object(3, "/Type /Font /Subtype /Type0 " + name +
                "/Encoding /Identity-H /DescendantFonts [4 0 R] /ToUnicode 8 0 R");
            Object(4, "/Type /Font /Subtype /CIDFontType2 " + name + identity +
                " /FontDescriptor 5 0 R /CIDToGIDMap 7 0 R /W [1 [" + widths + "]]");
            Object(5, "/Type /FontDescriptor /FontName /BIZUDGothic-Regular /Flags 4 " +
                "/FontBBox [0 -121 1000 880] /ItalicAngle 0 /Ascent 880 /Descent -121 " +
                "/CapHeight 765 /StemV 80 /FontFile2 6 0 R");
            StreamObject(6, ZlibCompress(font.Bytes), "/Filter /FlateDecode /Length1 " + font.Bytes.Length);
            StreamObject(7, glyphMap);
            StreamObject(8, Encoding.ASCII.GetBytes(unicode.ToString()));
        }


        private static byte[] ZlibCompress(byte[] raw)
        {
            using var ms = new MemoryStream();
            ms.WriteByte(0x78);
            ms.WriteByte(0x9C);
            using (var ds = new DeflateStream(ms, CompressionLevel.Optimal, leaveOpen: true))
                ds.Write(raw, 0, raw.Length);
            uint s1 = 1, s2 = 0;
            foreach (byte b in raw)
            {
                s1 = (s1 + b) % 65521;
                s2 = (s2 + s1) % 65521;
            }
            uint adler = (s2 << 16) | s1;
            ms.WriteByte((byte)(adler >> 24));
            ms.WriteByte((byte)(adler >> 16));
            ms.WriteByte((byte)(adler >> 8));
            ms.WriteByte((byte)adler);
            return ms.ToArray();
        }

        internal void Finish()
        {
            EndPage();
            WriteFont();
            Object(1, "/Type /Catalog /Pages 2 0 R /Lang (ja-JP)");
            Begin(2);
            Ascii("<< /Type /Pages /MediaBox [0 0 595 842] /Resources << /Font << /F 3 0 R >> >> " +
                  "/Count " + (Page - 1) + " /Kids [");
            for (int i = FirstPage; i < offsets.Count; i += 2) Ascii(i + " 0 R ");
            Ascii("] >>\nendobj\n");
            long start = written;
            Ascii("xref\n0 " + offsets.Count + "\n0000000000 65535 f \n");
            for (int i = 1; i < offsets.Count; i++)
            {
                if (offsets[i] > 9999999999L) throw new IOException("PDF がサイズ上限を超えました");
                Ascii(offsets[i].ToString("D10", CultureInfo.InvariantCulture) + " 00000 n \n");
            }
            Ascii("trailer\n<< /Size " + offsets.Count + " /Root 1 0 R >>\nstartxref\n" + start + "\n%%EOF\n");
        }
    }
}
