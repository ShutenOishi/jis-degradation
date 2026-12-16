using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace JisDegradation.Core;

/// <summary>長さ・所属・符号化を独立して検査する。</summary>
public static class CharacterSetValidator
{
    /// <summary>縮退元に許容する最大 Unicode スカラー数。</summary>
    public const int MaxSourceScalars = 8;

    /// <summary>縮退先に許容する最大 Unicode スカラー数。</summary>
    public const int MaxTargetScalars = 8;

    /// <summary>一スカラーまたは規格の複合文字。</summary>
    public static bool IsToken(string s) => !string.IsNullOrEmpty(s) &&
        ((s.Length == 1 && !char.IsSurrogate(s[0])) ||
         (s.Length == 2 && char.IsSurrogatePair(s,0)) || (s.Length <= 4 && CharacterData.Composite(s)));

    /// <summary>縮退マップで空白文字とみなす Unicode スカラーか（TAB・半角空白・NBSP・全角空白等、CR/LF は除く）。</summary>
    public static bool IsMapWhitespace(int scalar) =>
        scalar == 0x0009 || scalar == 0x0020 || scalar == 0x00A0 || scalar == 0x1680 ||
        (scalar >= 0x2000 && scalar <= 0x200A) || scalar == 0x202F || scalar == 0x205F || scalar == 0x3000;

    /// <summary>Unicode スカラー数を返す。空文字列または孤立サロゲートを含む場合は -1。</summary>
    public static int CountScalars(string text)
    {
        if (string.IsNullOrEmpty(text)) return -1;
        int count = 0;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (char.IsHighSurrogate(c))
            {
                if (i + 1 >= text.Length || !char.IsLowSurrogate(text[i + 1])) return -1;
                i++;
            }
            else if (char.IsLowSurrogate(c))
            {
                return -1;
            }
            count++;
        }
        return count;
    }

    /// <summary>有効な縮退元文字列か（1〜MaxSourceScalars スカラー、複数スカラー時の制御文字・前後空白制約を満たす）。</summary>
    public static bool IsMapSource(string s) => ValidateMapSequence(s, MaxSourceScalars) == null;

    /// <summary>有効な縮退先文字列か（1〜MaxTargetScalars スカラー、複数スカラー時の制御文字・前後空白制約を満たす）。</summary>
    public static bool IsMapTarget(string s) => ValidateMapSequence(s, MaxTargetScalars) == null;

    /// <summary>縮退元・縮退先スカラー列の妥当性を検証し、問題があればエラー理由を返す。正常時は null。</summary>
    public static string ValidateMapSequence(string s, int maxScalars)
    {
        if (string.IsNullOrEmpty(s)) return "空文字列は不可";
        int count = 0;
        int first = 0, last = 0;
        bool allWhitespace = true;
        bool hasControl = false;
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            int scalar;
            if (char.IsHighSurrogate(c))
            {
                if (i + 1 >= s.Length || !char.IsLowSurrogate(s[i + 1])) return "孤立サロゲートは不可";
                scalar = char.ConvertToUtf32(c, s[++i]);
            }
            else if (char.IsLowSurrogate(c))
            {
                return "孤立サロゲートは不可";
            }
            else
            {
                scalar = c;
            }
            if (count == 0) first = scalar;
            last = scalar;
            count++;
            if (count > maxScalars) return "最大" + maxScalars + "スカラーまで";
            if (!IsMapWhitespace(scalar)) allWhitespace = false;
            if (scalar <= 0x1F || (scalar >= 0x7F && scalar <= 0x9F)) hasControl = true;
        }
        if (count >= 2 && !allWhitespace)
        {
            if (hasControl) return "複数スカラー列に制御文字・改行は不可";
            if (IsMapWhitespace(first) || IsMapWhitespace(last)) return "複数スカラー列の先頭・末尾空白は不可";
        }
        return null;
    }

    /// <summary>共通許容を含む単一トークンの出力判定。マップを適用しない。</summary>
    public static bool CanOutput(string s,CharacterSet set,TextEncoding encoding)
    {
        if(!Enum.IsDefined(typeof(CharacterSet),set))throw new ArgumentOutOfRangeException(nameof(set));
        if(!Enum.IsDefined(typeof(TextEncoding),encoding))throw new ArgumentOutOfRangeException(nameof(encoding));
        return IsToken(s) && (set==CharacterSet.Unicode || CharacterData.Common(s) || CharacterData.Contains(set,s)) &&
            (encoding!=TextEncoding.Cp932 || TextCodec.CanEncode932(s));
    }

    /// <summary>単一トークンまたは複数スカラー候補（縮退先等）の出力判定。変換エンジンと同じ基準で検査する。</summary>
    public static bool CanOutputCandidate(string s, CharacterSet set, TextEncoding encoding)
    {
        if (!Enum.IsDefined(typeof(CharacterSet), set)) throw new ArgumentOutOfRangeException(nameof(set));
        if (!Enum.IsDefined(typeof(TextEncoding), encoding)) throw new ArgumentOutOfRangeException(nameof(encoding));
        if (CountScalars(s) < 1) return false;
        if (set != CharacterSet.Unicode && !CharacterData.AllTokensInSetOrCommon(s, set)) return false;
        if (encoding == TextEncoding.Cp932 && !TextCodec.CanEncode932(s)) return false;
        return true;
    }

    /// <summary>スカラー列を U+ 表記にする。</summary>
    public static string Points(string text)
    {
        var b=new StringBuilder();
        for (int i=0;i<(text?.Length??0);i++)
        {
            int v=char.ConvertToUtf32(text,i);
            if(i>0)b.Append(' ');
            b.Append("U+").Append(v.ToString("X4"));
            if(v>65535)i++;
        }
        return b.ToString();
    }
}

/// <summary>縮退マップ読込時のオプション。</summary>
public sealed class MapLoadOptions
{
    /// <summary>自己参照 (a → a) を除外するか。既定は true。</summary>
    public bool ExcludeSelfReferences { get; set; } = true;

    /// <summary>非循環連鎖 (a → b, b → c ⇒ a → c) を読込時に静的平坦化するか。既定は true。</summary>
    public bool ResolveChains { get; set; } = true;

    /// <summary>自己参照除外時に、除外された自己参照行の警告・診断（自己参照（除外）およびその行への JIS0213 範囲外）を抑止するか。既定は false（表示する）。</summary>
    public bool SuppressExcludedSelfReferenceDiagnostics { get; set; }

    internal static readonly MapLoadOptions Default = new MapLoadOptions();
}

/// <summary>マップ検証で検出される診断種別。</summary>
public enum MapDiagnosticKind
{
    /// <summary>構文エラー・競合・循環エラーなど。</summary>
    Error,
    /// <summary>自己参照 (a → a)。</summary>
    SelfReference,
    /// <summary>非循環連鎖 (a → b → ... → z)。</summary>
    Chain,
    /// <summary>循環 (サイクル本体: a → b → a)。</summary>
    Cycle,
    /// <summary>循環への合流枝 (x → a → b → a)。</summary>
    CycleEntry,
    /// <summary>同一対応の重複。</summary>
    Duplicate,
    /// <summary>縮退先に JIS X 0213・共通許容外の文字を含む。</summary>
    TargetOutsideJis0213
}

/// <summary>マップ検証の 1 件の構造化診断。</summary>
public sealed class MapDiagnostic
{
    /// <summary>元 CSV での 1 起点行番号（該当なしは 0）。</summary>
    public int Line { get; internal set; }
    /// <summary>診断種別。</summary>
    public MapDiagnosticKind Kind { get; internal set; }
    /// <summary>縮退元。</summary>
    public string Source { get; internal set; } = "";
    /// <summary>元の縮退先。</summary>
    public string Target { get; internal set; } = "";
    /// <summary>非循環連鎖の終端縮退先（非連鎖または循環時は空）。</summary>
    public string ResolvedTarget { get; internal set; } = "";
    /// <summary>非循環連鎖の段数（非連鎖または循環時は 0）。</summary>
    public int ChainDepth { get; internal set; }
    /// <summary>経路やエラー詳細。</summary>
    public string Detail { get; internal set; } = "";
}

/// <summary>一括検証結果。エラー時は Map を提供しない。</summary>
public sealed class DegradationMapValidationResult
{
    /// <summary>検証済みマップまたは null。</summary>
    public DegradationMap Map { get; internal set; }
    /// <summary>行番号と原因。</summary>
    public List<string> Errors { get; } = new List<string>();
    /// <summary>重複や連鎖等。</summary>
    public List<string> Warnings { get; } = new List<string>();
    /// <summary>構造化された診断一覧。</summary>
    public List<MapDiagnostic> Diagnostics { get; } = new List<MapDiagnostic>();
    /// <summary>除外された自己参照の件数。</summary>
    public int ExcludedSelfReferenceCount { get; internal set; }
    /// <summary>静的平坦化された非循環連鎖の件数。</summary>
    public int ResolvedChainCount { get; internal set; }

    /// <summary>種別ごとの件数サマリーを 1 行文字列で返す。</summary>
    public string FormatDiagnosticSummary()
    {
        int err = 0, self = 0, chain = 0, cycle = 0, cycleEntry = 0, dup = 0, outside = 0;
        foreach (var d in Diagnostics)
        {
            switch (d.Kind)
            {
                case MapDiagnosticKind.Error: err++; break;
                case MapDiagnosticKind.SelfReference: self++; break;
                case MapDiagnosticKind.Chain: chain++; break;
                case MapDiagnosticKind.Cycle: cycle++; break;
                case MapDiagnosticKind.CycleEntry: cycleEntry++; break;
                case MapDiagnosticKind.Duplicate: dup++; break;
                case MapDiagnosticKind.TargetOutsideJis0213: outside++; break;
            }
        }
        var sb = new StringBuilder();
        sb.Append("診断: エラー ").Append(err)
          .Append(" / 自己参照 ").Append(self)
          .Append(" / 連鎖 ").Append(chain)
          .Append(" / 循環 ").Append(cycle)
          .Append(" / 循環合流 ").Append(cycleEntry)
          .Append(" / 重複 ").Append(dup)
          .Append(" / JIS0213外 ").Append(outside);
        if (ExcludedSelfReferenceCount > 0 || ResolvedChainCount > 0)
        {
            sb.Append(" (");
            if (ExcludedSelfReferenceCount > 0)
                sb.Append("自己参照除外 ").Append(ExcludedSelfReferenceCount).Append("件");
            if (ExcludedSelfReferenceCount > 0 && ResolvedChainCount > 0)
                sb.Append(" / ");
            if (ResolvedChainCount > 0)
                sb.Append("連鎖解決 ").Append(ResolvedChainCount).Append("件");
            sb.Append(')');
        }
        return sb.ToString();
    }

    /// <summary>診断一覧を UTF-8 BOM 付き CRLF CSV として書き出す。ストリームは閉じない。</summary>
    public int WriteDiagnosticsCsv(Stream output, ISet<MapDiagnosticKind> kinds = null, bool excelSafe = false)
    {
        if (output == null) throw new ArgumentNullException(nameof(output));
        using var writer = new StreamWriter(output, new UTF8Encoding(true, true), 65536, true);
        writer.NewLine = "\r\n";
        writer.WriteLine("行番号,種別,縮退元,縮退元コードポイント,縮退先,縮退先コードポイント,終端縮退先,連鎖段数,詳細");
        int count = 0;
        foreach (var d in Diagnostics)
        {
            if (kinds != null && !kinds.Contains(d.Kind)) continue;
            string lineStr = d.Line > 0 ? d.Line.ToString(CultureInfo.InvariantCulture) : "";
            string depthStr = d.ChainDepth > 0 ? d.ChainDepth.ToString(CultureInfo.InvariantCulture) : "";
            writer.WriteLine(string.Join(",",
                lineStr,
                KindLabel(d.Kind),
                FormatCsvCell(d.Source, excelSafe),
                FormatCsvCell(d.Source.Length > 0 ? CharacterSetValidator.Points(d.Source) : "", excelSafe),
                FormatCsvCell(d.Target, excelSafe),
                FormatCsvCell(d.Target.Length > 0 ? CharacterSetValidator.Points(d.Target) : "", excelSafe),
                FormatCsvCell(d.ResolvedTarget, excelSafe),
                depthStr,
                FormatCsvCell(d.Detail, excelSafe)));
            count++;
        }
        return count;
    }

    /// <summary>診断種別の日本語表示名。</summary>
    public static string KindLabel(MapDiagnosticKind kind) => kind switch
    {
        MapDiagnosticKind.Error => "エラー",
        MapDiagnosticKind.SelfReference => "自己参照",
        MapDiagnosticKind.Chain => "連鎖",
        MapDiagnosticKind.Cycle => "循環",
        MapDiagnosticKind.CycleEntry => "循環合流",
        MapDiagnosticKind.Duplicate => "重複",
        MapDiagnosticKind.TargetOutsideJis0213 => "JIS0213範囲外",
        _ => kind.ToString()
    };

    private static string FormatCsvCell(string value, bool excelSafe) => CsvFormatting.FormatCell(value, excelSafe);
}

/// <summary>共有可能な不変マップ。</summary>
public sealed partial class DegradationMap
{
    private const int MaxDisplayedChainSteps = 16;

    internal sealed class TrieNode
    {
        internal Dictionary<int, TrieNode> Children;
        internal string Key;
    }

    /// <summary>内蔵マップの版表記。</summary>
    public const string BuiltinVersion = "builtin MJ縮退マップ 1.2.0";

    private static readonly Lazy<byte[]> BuiltinRawBytes = new Lazy<byte[]>(LoadBuiltinBytes);

    private static byte[] LoadBuiltinBytes()
    {
        var asm = typeof(DegradationMap).Assembly;
        using var compressed = asm.GetManifestResourceStream("builtin.csv.deflate");
        if (compressed != null)
        {
            using var deflate = new DeflateStream(compressed, CompressionMode.Decompress);
            using var ms = new MemoryStream();
            deflate.CopyTo(ms);
            return ms.ToArray();
        }
        using var source = asm.GetManifestResourceStream("builtin.csv");
        if (source == null) throw new InvalidDataException("Missing embedded builtin map resource.");
        using var rawMs = new MemoryStream();
        source.CopyTo(rawMs);
        return rawMs.ToArray();
    }

    private static readonly Lazy<DegradationMap> Sample=new Lazy<DegradationMap>(() =>
    {
        var result=Validate(BuiltinRawBytes.Value,true);
        if(result.Map==null)throw new InvalidDataException(string.Join("\n",result.Errors));
        result.Map.Version=BuiltinVersion;
        return result.Map;
    });
    /// <summary>内蔵の MJ 縮退マップ 1.2.0。</summary>
    public static DegradationMap Builtin => Sample.Value;
    /// <summary>原本バイト列のコピー。</summary>
    public static byte[] BuiltinBytes() => (byte[])BuiltinRawBytes.Value.Clone();
    /// <summary>種別と版。外部マップはハッシュで識別。</summary>
    public string Version { get; private set; }="external";
    /// <summary>BOM 込み SHA-256。</summary>
    public string Sha256 { get; }
    /// <summary>元から先への対応（連鎖解決有効時は終端へ平坦化済み）。</summary>
    public IReadOnlyDictionary<string,string> Entries { get; }
    /// <summary>元マップの先出順を保持した対応一覧。</summary>
    public IReadOnlyList<KeyValuePair<string,string>> OrderedEntries { get; }
    /// <summary>登録された縮退元の最大 Unicode スカラー数。</summary>
    public int MaxSourceScalars { get; }
    /// <summary>除外された自己参照の件数。</summary>
    public int ExcludedSelfReferenceCount { get; }
    /// <summary>静的平坦化された非循環連鎖の件数。</summary>
    public int ResolvedChainCount { get; }
    /// <summary>連鎖解決された縮退元キーと経路表示（例: 甲 → 乙 → 丙）。</summary>
    public IReadOnlyDictionary<string,string> ChainPaths { get; }
    internal IReadOnlyDictionary<string,int> SourceLines { get; }
    internal int DuplicateCount { get; }
    private readonly HashSet<int> multiPrefixes;
    internal TrieNode Root { get; }
    internal bool HasMultiScalar => Root != null;
    internal bool MultiScalarSecondIsOnlyVariationSelector { get; }
    internal bool IsMultiScalarPrefix(int scalar) => multiPrefixes != null && multiPrefixes.Contains(scalar);

    private DegradationMap(Dictionary<string,string> entries,List<KeyValuePair<string,string>> ordered,
        Dictionary<string,int> lines,int duplicates,int excludedSelfRefs,int resolvedChains,
        Dictionary<string,string> chainPaths,byte[] data)
    {
        Entries=new ReadOnlyDictionary<string,string>(entries);
        OrderedEntries=Array.AsReadOnly(ordered.ToArray());
        SourceLines=new ReadOnlyDictionary<string,int>(lines);
        DuplicateCount=duplicates;
        ExcludedSelfReferenceCount=excludedSelfRefs;
        ResolvedChainCount=resolvedChains;
        ChainPaths=new ReadOnlyDictionary<string,string>(chainPaths);
        int maxScalars = 1;
        TrieNode trieRoot = null;
        HashSet<int> prefixes = null;
        bool multiOnlyVs = true;
        foreach (var pair in ordered)
        {
            int count = CharacterSetValidator.CountScalars(pair.Key);
            if (count > maxScalars) maxScalars = count;
            if (count >= 2)
            {
                trieRoot ??= new TrieNode();
                prefixes ??= new HashSet<int>();
                var node = trieRoot;
                bool firstScalar = true;
                for (int i = 0; i < pair.Key.Length; i++)
                {
                    int v = char.ConvertToUtf32(pair.Key, i);
                    if (v > 65535) i++;
                    if (firstScalar) { prefixes.Add(v); firstScalar = false; }
                    node.Children ??= new Dictionary<int, TrieNode>();
                    if (!node.Children.TryGetValue(v, out var next))
                    {
                        next = new TrieNode();
                        node.Children.Add(v, next);
                    }
                    node = next;
                }
                node.Key = pair.Key;
            }
        }
        if (trieRoot != null)
        {
            foreach (var pair in ordered)
            {
                if (CharacterSetValidator.CountScalars(pair.Key) < 2) continue;
                int first = char.ConvertToUtf32(pair.Key, 0);
                int firstLen = first > 0xFFFF ? 2 : 1;
                int second = char.ConvertToUtf32(pair.Key, firstLen);
                int secondLen = second > 0xFFFF ? 2 : 1;
                bool firstIsVs = (first >= 0xFE00 && first <= 0xFE0F) || (first >= 0xE0100 && first <= 0xE01EF);
                bool secondIsVs = (second >= 0xFE00 && second <= 0xFE0F) || (second >= 0xE0100 && second <= 0xE01EF);
                if (firstIsVs || firstLen + secondLen != pair.Key.Length || !secondIsVs)
                {
                    multiOnlyVs = false;
                    break;
                }
            }
        }
        else
        {
            multiOnlyVs = false;
        }
        MaxSourceScalars = maxScalars;
        Root = trieRoot;
        MultiScalarSecondIsOnlyVariationSelector = multiOnlyVs;
        multiPrefixes = prefixes;
        using var sha=SHA256.Create();
        Sha256=BitConverter.ToString(sha.ComputeHash(data)).Replace("-","").ToLowerInvariant();
    }

    /// <summary>変換優先順（Unicode スカラー数降順 → Unicode スカラー列の辞書式昇順）で 2 つの縮退元を比較する。</summary>
    public static int CompareConversionOrder(string left, string right)
    {
        if (ReferenceEquals(left, right)) return 0;
        if (left == null) return -1;
        if (right == null) return 1;
        int lc = CharacterSetValidator.CountScalars(left);
        int rc = CharacterSetValidator.CountScalars(right);
        int lenCmp = rc.CompareTo(lc);
        if (lenCmp != 0) return lenCmp;
        int i = 0, j = 0;
        while (i < left.Length && j < right.Length)
        {
            int lv = char.ConvertToUtf32(left, i);
            int rv = char.ConvertToUtf32(right, j);
            if (lv != rv) return lv.CompareTo(rv);
            i += lv > 65535 ? 2 : 1;
            j += rv > 65535 ? 2 : 1;
        }
        return left.Length.CompareTo(right.Length);
    }

    /// <summary>不正な CSV は InvalidDataException。</summary>
    public static DegradationMap LoadCsv(string path,bool hasHeader) =>
        LoadCsv(path, hasHeader, MapLoadOptions.Default);

    /// <summary>オプション付きで CSV を読み込む。不正な CSV は InvalidDataException。</summary>
    public static DegradationMap LoadCsv(string path,bool hasHeader,MapLoadOptions options)
    {
        var result=Validate(File.ReadAllBytes(path),hasHeader,options);
        return result.Map ?? throw new InvalidDataException(string.Join("\n",result.Errors));
    }
    /// <summary>UTF-8 BOM 付き CRLF CSV として書き出す。ストリームは閉じない。</summary>
    public void WriteCsv(Stream output,bool includeHeader)
    {
        if(output==null)throw new ArgumentNullException(nameof(output));
        WriteCsvRows(output,OrderedEntries,includeHeader);
    }
    internal static void WriteCsvRows(Stream output,IEnumerable<KeyValuePair<string,string>> rows,bool includeHeader)
    {
        using var writer=new StreamWriter(output,new UTF8Encoding(true,true),65536,true);
        writer.NewLine="\r\n";
        if(includeHeader)writer.WriteLine("縮退元,縮退先");
        foreach(var pair in rows)
            writer.WriteLine(EscapeCsvField(pair.Key)+","+EscapeCsvField(pair.Value));
    }
    internal static string EscapeCsvField(string value)
    {
        if(value==null)return "";
        return value.IndexOfAny(new[]{',','"','\r','\n'})>=0
            ? "\""+value.Replace("\"","\"\"")+"\""
            : value;
    }

    /// <summary>厳密 UTF-8 BOM と CSV 構造、対応関係を検証（既定オプション: 自己参照除外 ON・非循環連鎖解決 ON）。</summary>
    public static DegradationMapValidationResult Validate(byte[] data,bool hasHeader) =>
        Validate(data, hasHeader, MapLoadOptions.Default);

    /// <summary>厳密 UTF-8 BOM と CSV 構造、対応関係を指定オプションで検証。</summary>
    public static DegradationMapValidationResult Validate(byte[] data,bool hasHeader,MapLoadOptions options)
    {
        options ??= MapLoadOptions.Default;
        var result=new DegradationMapValidationResult();
        var rawEntries=new Dictionary<string,string>(StringComparer.Ordinal);
        var rawOrdered=new List<KeyValuePair<string,string>>();
        var lines=new Dictionary<string,int>(StringComparer.Ordinal);
        int duplicates=0;
        try
        {
            string csv=TextCodec.Read(new MemoryStream(data),TextEncoding.Utf8Bom);
            bool first=true;
            foreach(var row in Rows(csv))
            {
                var f=row.Value;
                string at="行 "+row.Key+" ";
                if(first && hasHeader)
                {
                    if(!f.SequenceEqual(new[]{"縮退元","縮退先"}))
                    {
                        result.Errors.Add(at+"ヘッダー不一致");
                        result.Diagnostics.Add(new MapDiagnostic{ Line=row.Key, Kind=MapDiagnosticKind.Error, Detail="ヘッダー不一致" });
                    }
                    first=false;
                    continue;
                }
                if(first && !hasHeader && f.SequenceEqual(new[]{"縮退元","縮退先"}))
                {
                    result.Errors.Add(at+"ヘッダー行があります（--map-header を指定してください）");
                    result.Diagnostics.Add(new MapDiagnostic{ Line=row.Key, Kind=MapDiagnosticKind.Error, Detail="ヘッダー行があります（--map-header を指定してください）" });
                    first=false;
                    continue;
                }
                first=false;
                if(f.Count!=2)
                {
                    result.Errors.Add(at+"2列必須");
                    result.Diagnostics.Add(new MapDiagnostic{ Line=row.Key, Kind=MapDiagnosticKind.Error, Detail="2列必須" });
                    continue;
                }
                string a=f[0], b=f[1];
                at+=a+" "+CharacterSetValidator.Points(a)+" → "+b+" "+CharacterSetValidator.Points(b)+" ";
                string errA=CharacterSetValidator.ValidateMapSequence(a,CharacterSetValidator.MaxSourceScalars);
                string errB=CharacterSetValidator.ValidateMapSequence(b,CharacterSetValidator.MaxTargetScalars);
                if(errA!=null)
                {
                    result.Errors.Add(at+"縮退元が不正: "+errA);
                    result.Diagnostics.Add(new MapDiagnostic{ Line=row.Key, Kind=MapDiagnosticKind.Error, Source=a, Target=b, Detail="縮退元が不正: "+errA });
                }
                else if(errB!=null)
                {
                    result.Errors.Add(at+"縮退先が不正: "+errB);
                    result.Diagnostics.Add(new MapDiagnostic{ Line=row.Key, Kind=MapDiagnosticKind.Error, Source=a, Target=b, Detail="縮退先が不正: "+errB });
                }
                else if(rawEntries.TryGetValue(a,out var old))
                {
                    if(old==b)
                    {
                        result.Warnings.Add(at+"重複");
                        result.Diagnostics.Add(new MapDiagnostic{ Line=row.Key, Kind=MapDiagnosticKind.Duplicate, Source=a, Target=b, Detail="重複" });
                        duplicates++;
                    }
                    else
                    {
                        result.Errors.Add(at+"縮退先の競合");
                        result.Diagnostics.Add(new MapDiagnostic{ Line=row.Key, Kind=MapDiagnosticKind.Error, Source=a, Target=b, Detail="縮退先の競合" });
                    }
                }
                else
                {
                    rawEntries.Add(a,b);
                    rawOrdered.Add(new KeyValuePair<string,string>(a,b));
                    lines.Add(a,row.Key);
                    bool suppressSelfRefOutside = a == b && options.ExcludeSelfReferences && options.SuppressExcludedSelfReferenceDiagnostics;
                    if(!suppressSelfRefOutside && !CharacterData.AllTokensInJis0213OrCommon(b))
                    {
                        result.Warnings.Add(at+"縮退先に JIS X 0213・共通許容外の文字を含む");
                        result.Diagnostics.Add(new MapDiagnostic{ Line=row.Key, Kind=MapDiagnosticKind.TargetOutsideJis0213, Source=a, Target=b, Detail="縮退先に JIS X 0213・共通許容外の文字を含む" });
                    }
                }
            }
            if(rawEntries.Count==0)
            {
                result.Errors.Add("有効なデータ行がありません");
                result.Diagnostics.Add(new MapDiagnostic{ Line=0, Kind=MapDiagnosticKind.Error, Detail="有効なデータ行がありません" });
            }
        }
        catch(ConversionException e)
        {
            int line=1;
            for(int i=0;i<e.Position;i++)if(data[i]==10)line++;
            result.Errors.Add("行 "+line+" "+e.Message);
            result.Diagnostics.Add(new MapDiagnostic{ Line=line, Kind=MapDiagnosticKind.Error, Detail=e.Message });
        }
        catch(FormatException e)
        {
            result.Errors.Add(e.Message);
            result.Diagnostics.Add(new MapDiagnostic{ Line=0, Kind=MapDiagnosticKind.Error, Detail=e.Message });
        }

        // Step A: Self-reference detection & optional exclusion
        var workingEntries=new Dictionary<string,string>(StringComparer.Ordinal);
        var workingOrdered=new List<KeyValuePair<string,string>>(rawOrdered.Count);
        int excludedSelfRefs=0;
        foreach(var pair in rawOrdered)
        {
            if(pair.Key==pair.Value)
            {
                if(!(options.ExcludeSelfReferences && options.SuppressExcludedSelfReferenceDiagnostics))
                {
                    string detail=options.ExcludeSelfReferences ? "自己参照（除外）" : "自己参照";
                    result.Warnings.Add("行 "+lines[pair.Key]+" "+pair.Key+" "+CharacterSetValidator.Points(pair.Key)+" "+detail);
                    result.Diagnostics.Add(new MapDiagnostic
                    {
                        Line=lines[pair.Key], Kind=MapDiagnosticKind.SelfReference,
                        Source=pair.Key, Target=pair.Value, Detail=detail
                    });
                }
                if(options.ExcludeSelfReferences)
                {
                    excludedSelfRefs++;
                    continue;
                }
            }
            workingEntries.Add(pair.Key,pair.Value);
            workingOrdered.Add(pair);
        }
        result.ExcludedSelfReferenceCount=excludedSelfRefs;
        if(rawEntries.Count>0 && workingEntries.Count==0 && result.Errors.Count==0)
        {
            result.Errors.Add("有効なデータ行がありません");
            result.Diagnostics.Add(new MapDiagnostic{ Line=0, Kind=MapDiagnosticKind.Error, Detail="有効なデータ行がありません" });
        }

        // Step B: 3-color iterative DFS for chain, cycle, and cycle-entry classification
        // state: 0=unvisited, 1=visiting, 2=visited
        // nodeKind: 0=normal/chain, 1=self-ref (kept), 2=cycle, 3=cycle-entry
        var color=new Dictionary<string,byte>(workingEntries.Count,StringComparer.Ordinal);
        var nodeKind=new Dictionary<string,byte>(workingEntries.Count,StringComparer.Ordinal);
        var terminal=new Dictionary<string,string>(workingEntries.Count,StringComparer.Ordinal);
        var depth=new Dictionary<string,int>(workingEntries.Count,StringComparer.Ordinal);
        var path=new List<string>();
        var indexInPath=new Dictionary<string,int>(StringComparer.Ordinal);

        foreach(var pair in workingOrdered)
        {
            string start=pair.Key;
            if(color.TryGetValue(start,out byte st) && st==2)continue;
            path.Clear();
            indexInPath.Clear();
            string cur=start;
            while(true)
            {
                if(!workingEntries.TryGetValue(cur,out string next))
                {
                    for(int i=path.Count-1;i>=0;i--)
                    {
                        string k=path[i];
                        color[k]=2;
                        nodeKind[k]=0;
                        terminal[k]=cur;
                        depth[k]=path.Count-i;
                    }
                    break;
                }
                if(next==cur)
                {
                    // Kept self-reference: itself is depth 0; predecessors stop at cur.
                    color[cur]=2;
                    nodeKind[cur]=1;
                    terminal[cur]=cur;
                    depth[cur]=0;
                    for(int i=path.Count-1;i>=0;i--)
                    {
                        string k=path[i];
                        color[k]=2;
                        nodeKind[k]=0;
                        terminal[k]=cur;
                        depth[k]=path.Count-i;
                    }
                    break;
                }
                if(color.TryGetValue(cur,out byte cState))
                {
                    if(cState==1)
                    {
                        int cycleStart=indexInPath[cur];
                        for(int i=cycleStart;i<path.Count;i++)
                        {
                            string k=path[i];
                            color[k]=2;
                            nodeKind[k]=2;
                        }
                        for(int i=0;i<cycleStart;i++)
                        {
                            string k=path[i];
                            color[k]=2;
                            nodeKind[k]=3;
                        }
                        break;
                    }
                    if(cState==2)
                    {
                        byte targetKind=nodeKind[cur];
                        if(targetKind==2 || targetKind==3)
                        {
                            for(int i=0;i<path.Count;i++)
                            {
                                string k=path[i];
                                color[k]=2;
                                nodeKind[k]=3;
                            }
                        }
                        else
                        {
                            string term=terminal[cur];
                            int baseDepth=depth[cur];
                            for(int i=path.Count-1;i>=0;i--)
                            {
                                string k=path[i];
                                color[k]=2;
                                nodeKind[k]=0;
                                terminal[k]=term;
                                depth[k]=baseDepth+(path.Count-i);
                            }
                        }
                        break;
                    }
                }
                color[cur]=1;
                indexInPath[cur]=path.Count;
                path.Add(cur);
                cur=next;
            }
        }

        var finalEntries=new Dictionary<string,string>(workingEntries.Count,StringComparer.Ordinal);
        var finalOrdered=new List<KeyValuePair<string,string>>(workingOrdered.Count);
        var chainPaths=new Dictionary<string,string>(StringComparer.Ordinal);
        int resolvedChains=0;

        foreach(var pair in workingOrdered)
        {
            string key=pair.Key;
            string origTo=pair.Value;
            byte kind=nodeKind[key];
            if(kind==2)
            {
                string cyclePath=BuildCyclePath(key,workingEntries);
                result.Diagnostics.Add(new MapDiagnostic
                {
                    Line=lines[key], Kind=MapDiagnosticKind.Cycle,
                    Source=key, Target=origTo, Detail=cyclePath
                });
                string msg="行 "+lines[key]+" "+key+" "+CharacterSetValidator.Points(key)+" 循環 ("+cyclePath+")";
                if(options.ResolveChains) result.Errors.Add(msg);
                else result.Warnings.Add(msg);
                finalEntries.Add(key,origTo);
                finalOrdered.Add(pair);
            }
            else if(kind==3)
            {
                string entryPath=BuildCycleEntryPath(key,workingEntries,nodeKind);
                result.Diagnostics.Add(new MapDiagnostic
                {
                    Line=lines[key], Kind=MapDiagnosticKind.CycleEntry,
                    Source=key, Target=origTo, Detail=entryPath
                });
                string msg="行 "+lines[key]+" "+key+" "+CharacterSetValidator.Points(key)+" 循環合流 ("+entryPath+")";
                if(options.ResolveChains) result.Errors.Add(msg);
                else result.Warnings.Add(msg);
                finalEntries.Add(key,origTo);
                finalOrdered.Add(pair);
            }
            else if(kind==0 && workingEntries.ContainsKey(origTo))
            {
                string finalTo=terminal[key];
                int d=depth[key];
                bool endsAtKeptSelfRef=nodeKind.TryGetValue(finalTo,out byte tk) && tk==1;
                string chainPath=BuildChainPath(key,finalTo,d,workingEntries)+(endsAtKeptSelfRef?"（自己参照）":"");
                bool flattened=options.ResolveChains && finalTo!=origTo;
                result.Diagnostics.Add(new MapDiagnostic
                {
                    Line=lines[key], Kind=MapDiagnosticKind.Chain,
                    Source=key, Target=origTo, ResolvedTarget=finalTo, ChainDepth=d, Detail=chainPath
                });
                string label=flattened ? " 連鎖解決 ("+chainPath+")" : " 連鎖 ("+chainPath+")";
                result.Warnings.Add("行 "+lines[key]+" "+key+" "+CharacterSetValidator.Points(key)+label);
                if(flattened)
                {
                    finalEntries.Add(key,finalTo);
                    finalOrdered.Add(new KeyValuePair<string,string>(key,finalTo));
                    chainPaths.Add(key,chainPath);
                    resolvedChains++;
                }
                else
                {
                    finalEntries.Add(key,origTo);
                    finalOrdered.Add(pair);
                }
            }
            else
            {
                finalEntries.Add(key,origTo);
                finalOrdered.Add(pair);
            }
        }
        result.ResolvedChainCount=resolvedChains;
        if(result.Errors.Count==0)
            result.Map=new DegradationMap(finalEntries,finalOrdered,lines,duplicates,excludedSelfRefs,resolvedChains,chainPaths,data);
        return result;
    }

    private static string BuildChainPath(string start,string finalTo,int totalSteps,Dictionary<string,string> entries)
    {
        var sb=new StringBuilder();
        sb.Append(start);
        string cur=start;
        if(totalSteps<=MaxDisplayedChainSteps)
        {
            for(int i=0;i<totalSteps;i++)
            {
                cur=entries[cur];
                sb.Append(" → ").Append(cur);
            }
        }
        else
        {
            for(int i=0;i<2;i++)
            {
                cur=entries[cur];
                sb.Append(" → ").Append(cur);
            }
            sb.Append(" → ... → ").Append(finalTo).Append("（全").Append(totalSteps).Append("段）");
        }
        return sb.ToString();
    }

    private static string BuildCyclePath(string start,Dictionary<string,string> entries)
    {
        var sb=new StringBuilder();
        sb.Append(start);
        string cur=entries[start];
        int steps=1;
        while(cur!=start && steps<MaxDisplayedChainSteps)
        {
            sb.Append(" → ").Append(cur);
            cur=entries[cur];
            steps++;
        }
        if(cur==start) sb.Append(" → ").Append(start);
        else sb.Append(" → ... → ").Append(start);
        return sb.ToString();
    }

    private static string BuildCycleEntryPath(string start,Dictionary<string,string> entries,Dictionary<string,byte> nodeKind)
    {
        var sb=new StringBuilder();
        sb.Append(start);
        string cur=entries[start];
        int steps=1;
        while(nodeKind.TryGetValue(cur,out byte k) && k==3 && steps<MaxDisplayedChainSteps)
        {
            sb.Append(" → ").Append(cur);
            cur=entries[cur];
            steps++;
        }
        sb.Append(" → ").Append(cur).Append("（循環）");
        return sb.ToString();
    }

    private static IEnumerable<KeyValuePair<int,List<string>>> Rows(string csv)
    {
        int line=1,i=0;
        while(i<csv.Length)
        {
            int start=line;
            var fields=new List<string>();
            while(true)
            {
                var value=new StringBuilder();
                bool quoted=i<csv.Length && csv[i]=='"';
                if(quoted)i++;
                while(i<csv.Length)
                {
                    char c=csv[i];
                    if(!quoted && (c==','||c=='\r'||c=='\n'))break;
                    i++;
                    if(c=='"')
                    {
                        if(!quoted)throw new FormatException("行 "+line+" 引用符の位置が不正");
                        if(i==csv.Length || csv[i]!='"'){quoted=false;break;}
                        i++;
                    }
                    if(c=='\n')line++;
                    value.Append(c);
                }
                if(quoted)throw new FormatException("行 "+start+" 引用符未終了");
                fields.Add(value.ToString());
                if(i==csv.Length)break;
                char end=csv[i++];
                if(end==',')continue;
                if(end=='\r' && i<csv.Length && csv[i]=='\n'){i++;end='\n';}
                if(end!='\n')throw new FormatException("行 "+line+" 不正な区切り");
                line++; break;
            }
            yield return new KeyValuePair<int,List<string>>(start,fields);
        }
    }
}
