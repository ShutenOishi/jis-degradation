using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace JisDegradation.Core
{
    /// <summary>埋め込み表を使う文字集合照会と一覧出力。各メソッドは並行呼び出し可能。</summary>
    public static partial class CharacterData
    {
        /// <summary>使用している文字集合とデータ版。</summary>
        public const string Version = "JIS X 0208:1997 / X 0213:2004 (Project X0213 2009-05-03), Windows-31J, Unicode 17.0.0";

        private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
        private static readonly Dictionary<string, Position> Jis = new Dictionary<string, Position>(StringComparer.Ordinal);
        private static readonly HashSet<string> Prefixes = new HashSet<string>(StringComparer.Ordinal);
        private static readonly HashSet<string> Composites = new HashSet<string>(StringComparer.Ordinal);
        // Store code + 1 to distinguish NUL from an unmapped entry.
        private static readonly int[] Decode = new int[65536];
        private static readonly int[] Encode = new int[65536];
        private static readonly bool[] CanDecode932Bmp = new bool[65536];

        private readonly struct Position
        {
            internal readonly byte Plane, Row, Cell, Level;
            internal readonly bool Legacy;
            internal string Location => string.Format(Invariant, "{0}-{1:00}-{2:00}", Plane, Row, Cell);

            internal Position(BinaryReader input)
            {
                Plane = input.ReadByte();
                Row = input.ReadByte();
                Cell = input.ReadByte();
                Level = input.ReadByte();
                Legacy = input.ReadBoolean();
            }
        }

        private static class DecodeCodeMap
        {
            internal static readonly Dictionary<int, string> Table = Load();
            private static Dictionary<int, string> Load()
            {
                var map = new Dictionary<int, string>(9800);
                using (var input = new BinaryReader(Resource("cp932.bin")))
                {
                    while (input.BaseStream.Position < input.BaseStream.Length)
                    {
                        int code = input.ReadUInt16(), scalar = input.ReadUInt16();
                        input.ReadBoolean();
                        string hex = Hex932(code);
                        map[scalar] = map.TryGetValue(scalar, out var previous) ? previous + "/" + hex : hex;
                    }
                }
                return map;
            }
        }

        private static Stream Resource(string name)
        {
            var asm = typeof(CharacterData).Assembly;
            var compressed = asm.GetManifestResourceStream("Data." + name + ".deflate");
            if (compressed != null)
            {
                using (compressed)
                using (var deflate = new DeflateStream(compressed, CompressionMode.Decompress))
                {
                    var buffer = new MemoryStream();
                    deflate.CopyTo(buffer);
                    buffer.Position = 0;
                    return buffer;
                }
            }
            return asm.GetManifestResourceStream("Data." + name)
                ?? throw new InvalidDataException("内蔵文字集合データがありません " + name);
        }

        static CharacterData()
        {
            using (var input = new BinaryReader(Resource("jis.bin")))
            {
                while (input.BaseStream.Position < input.BaseStream.Length)
                {
                    var position = new Position(input);
                    string token = char.ConvertFromUtf32(input.ReadInt32());
                    int second = input.ReadInt32();
                    if (second != 0)
                    {
                        Prefixes.Add(token);
                        token += char.ConvertFromUtf32(second);
                        Composites.Add(token);
                    }
                    Jis.Add(token, position);
                }
            }
            using (var input = new BinaryReader(Resource("cp932.bin")))
            {
                while (input.BaseStream.Position < input.BaseStream.Length)
                {
                    int code = input.ReadUInt16(), scalar = input.ReadUInt16();
                    Decode[code] = scalar + 1;
                    CanDecode932Bmp[scalar] = true;
                    if (input.ReadBoolean()) Encode[scalar] = code + 1;
                }
            }
        }

        private static string Hex932(int code) => code.ToString(code <= 0xFF ? "X2" : "X4", Invariant);

        /// <summary>共通許容による拡張を含めず、1トークンの厳密な所属を判定する。</summary>
        public static bool Contains(CharacterSet set, string token)
        {
            if (string.IsNullOrEmpty(token)) return false;
            switch (set)
            {
                case CharacterSet.JisX0208: return Jis.TryGetValue(token, out var entry) && entry.Legacy;
                case CharacterSet.JisX0213: return Jis.ContainsKey(token);
                case CharacterSet.Unicode:
                    return (token.Length == 1 && !char.IsSurrogate(token[0]))
                        || (token.Length == 2 && char.IsSurrogatePair(token, 0)) || Composite(token);
                default: throw new ArgumentOutOfRangeException(nameof(set));
            }
        }

        /// <summary>JIS 指定時に出力用に追加する ASCII 印字文字、半角カナ類、TAB/LF/CR か。</summary>
        public static bool Common(string token)
        {
            if (token == null || token.Length != 1) return false;
            char c = token[0];
            return (c >= ' ' && c <= '~') || (c >= '\uFF61' && c <= '\uFF9F')
                || c == '\t' || c == '\n' || c == '\r';
        }

        /// <summary>JIS X 0213 の1符号位置に対応する複合文字か。</summary>
        public static bool Composite(string token) => Composites.Contains(token);

        /// <summary>JIS X 0213 複合文字の先頭スカラーか。</summary>
        public static bool Prefix(string scalar) => Prefixes.Contains(scalar);

        /// <summary>Windows-31J の正準符号を上位バイト先頭の整数で返す。厳密な往復不可なら -1。</summary>
        public static int Encode932(int scalar) => (uint)scalar < 65536 ? Encode[scalar] - 1 : -1;

        /// <summary>Windows-31J の符号を上位バイト先頭の整数として受け取る。未定義なら -1。</summary>
        public static int Decode932(int code) => (uint)code < 65536 ? Decode[code] - 1 : -1;

        /// <summary>1トークンが Windows-31J (CP932) の復号で到達可能か。</summary>
        public static bool CanDecode932(string token)
        {
            if (string.IsNullOrEmpty(token) || token.Length != 1) return false;
            char c = token[0];
            return !char.IsSurrogate(c) && CanDecode932Bmp[c];
        }

        /// <summary>1トークンが指定の入力符号化の復号・トークン化で到達可能か。</summary>
        public static bool CanReachFrom(TextEncoding inputEncoding, string token)
        {
            if (!Enum.IsDefined(typeof(TextEncoding), inputEncoding))
                throw new ArgumentOutOfRangeException(nameof(inputEncoding));
            if (!CharacterSetValidator.IsToken(token)) return false;
            return inputEncoding == TextEncoding.Cp932 ? CanDecode932(token) : true;
        }

        internal static bool AllTokensInSetOrCommon(string text, CharacterSet set)
        {
            if (string.IsNullOrEmpty(text)) return false;
            if (set == CharacterSet.Unicode) return true;
            if (CharacterSetValidator.IsToken(text)) return Common(text) || Contains(set, text);
            return AllConstituentTokensMatch(text, set, true);
        }

        internal static bool AllTokensInJis0213OrCommon(string text) => AllTokensInSetOrCommon(text, CharacterSet.JisX0213);

        private static bool AllConstituentTokensMatch(string text, CharacterSet set, bool includeCommon)
        {
            for (int i = 0; i < text.Length; )
            {
                int len1 = char.IsHighSurrogate(text[i]) ? 2 : 1;
                string first = text.Substring(i, len1);
                if (Prefix(first) && i + len1 < text.Length)
                {
                    int len2 = char.IsHighSurrogate(text[i + len1]) ? 2 : 1;
                    string pair = text.Substring(i, len1 + len2);
                    if (Composite(pair))
                    {
                        if (!Contains(set, pair)) return false;
                        i += len1 + len2;
                        continue;
                    }
                }
                if (!(Contains(set, first) || (includeCommon && Common(first)))) return false;
                i += len1;
            }
            return true;
        }

        private static bool AllScalarsCanDecode932(string text)
        {
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (char.IsSurrogate(c) || !CanDecode932Bmp[c]) return false;
            }
            return true;
        }

        /// <summary>縮退元（1トークンまたは複数スカラー列）が指定の範囲に含まれるか判定する。</summary>
        public static bool MatchesSourceRange(MapTokenRange range, string token, bool includeCommon = false)
        {
            if (!Enum.IsDefined(typeof(MapTokenRange), range))
                throw new ArgumentOutOfRangeException(nameof(range));
            if (string.IsNullOrEmpty(token)) return false;
            bool single = CharacterSetValidator.IsToken(token);
            if (!single && !CharacterSetValidator.IsMapSource(token)) return false;
            switch (range)
            {
                case MapTokenRange.Unicode: return true;
                case MapTokenRange.JisX0213:
                    return single
                        ? (Contains(CharacterSet.JisX0213, token) || (includeCommon && Common(token)))
                        : AllConstituentTokensMatch(token, CharacterSet.JisX0213, includeCommon);
                case MapTokenRange.JisX0208:
                    return single
                        ? (Contains(CharacterSet.JisX0208, token) || (includeCommon && Common(token)))
                        : AllConstituentTokensMatch(token, CharacterSet.JisX0208, includeCommon);
                case MapTokenRange.Cp932:
                    return single ? CanDecode932(token) : AllScalarsCanDecode932(token);
                default: throw new ArgumentOutOfRangeException(nameof(range));
            }
        }

        /// <summary>縮退先（1トークンまたは複数スカラー列）が指定の範囲に含まれるか判定する。</summary>
        public static bool MatchesTargetRange(MapTokenRange range, string token) =>
            MatchesTargetRange(range, token, false);

        /// <summary>縮退先（1トークンまたは複数スカラー列）が指定の範囲に含まれるか判定する（共通許容の包含指定付き）。</summary>
        public static bool MatchesTargetRange(MapTokenRange range, string token, bool includeCommon)
        {
            if (!Enum.IsDefined(typeof(MapTokenRange), range))
                throw new ArgumentOutOfRangeException(nameof(range));
            if (string.IsNullOrEmpty(token)) return false;
            bool single = CharacterSetValidator.IsToken(token);
            if (!single && !CharacterSetValidator.IsMapTarget(token)) return false;
            switch (range)
            {
                case MapTokenRange.Unicode: return true;
                case MapTokenRange.JisX0213:
                    return single
                        ? (Contains(CharacterSet.JisX0213, token) || (includeCommon && Common(token)))
                        : AllConstituentTokensMatch(token, CharacterSet.JisX0213, includeCommon);
                case MapTokenRange.JisX0208:
                    return single
                        ? (Contains(CharacterSet.JisX0208, token) || (includeCommon && Common(token)))
                        : AllConstituentTokensMatch(token, CharacterSet.JisX0208, includeCommon);
                case MapTokenRange.Cp932:
                    return TextCodec.CanEncode932(token);
                default: throw new ArgumentOutOfRangeException(nameof(range));
            }
        }

        // Only the inspector and exporter need Unicode properties.
        private static class Properties
        {
            private static readonly List<Range> Ranges = new List<Range>();
            internal static readonly int Assigned;

            private sealed class Range
            {
                internal int First, Last;
                internal string Category, Name;
            }

            static Properties()
            {
                using (var input = new BinaryReader(Resource("ucd.bin")))
                {
                    while (input.BaseStream.Position < input.BaseStream.Length)
                    {
                        Ranges.Add(new Range
                        {
                            First = input.ReadInt32(),
                            Last = input.ReadInt32(),
                            Category = Encoding.ASCII.GetString(input.ReadBytes(2)),
                            Name = Encoding.ASCII.GetString(input.ReadBytes(input.ReadByte()))
                        });
                        Range last = Ranges[Ranges.Count - 1];
                        Assigned += last.Last - last.First + 1;
                    }
                }
            }

            internal static string Lookup(int scalar, out string name)
            {
                int start = 0, end = Ranges.Count - 1;
                while (start <= end)
                {
                    int mid = (start + end) >> 1;
                    Range range = Ranges[mid];
                    if (scalar < range.First) end = mid - 1;
                    else if (scalar > range.Last) start = mid + 1;
                    else
                    {
                        name = range.Name;
                        if (name.EndsWith("*", StringComparison.Ordinal))
                            name = name.Substring(0, name.Length - 1) + scalar.ToString("X4", Invariant);
                        return range.Category;
                    }
                }
                name = "";
                return "Cn";
            }
        }
    }
}
