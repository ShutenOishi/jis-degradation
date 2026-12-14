using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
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

    /// <summary>縮退元として有効な 1〜MaxSourceScalars スカラー列か。</summary>
    public static bool IsMapSource(string s) => ValidateMapSequence(s, MaxSourceScalars) == null;

    /// <summary>縮退先として有効な 1〜MaxTargetScalars スカラー列か。</summary>
    public static bool IsMapTarget(string s) => ValidateMapSequence(s, MaxTargetScalars) == null;

    internal static string ValidateMapSequence(string s, int maxScalars)
    {
        if (string.IsNullOrEmpty(s)) return "空は不可";
        int count = 0, first = -1, last = -1;
        bool allWhitespace = true, hasControl = false;
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            int scalar;
            if (char.IsHighSurrogate(c))
            {
                if (i + 1 >= s.Length || !char.IsLowSurrogate(s[i + 1])) return "不正なサロゲート";
                scalar = char.ConvertToUtf32(c, s[++i]);
            }
            else if (char.IsLowSurrogate(c))
            {
                return "不正なサロゲート";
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

    /// <summary>共通許容を含む出力判定。マップを適用しない。</summary>
    public static bool CanOutput(string s,CharacterSet set,TextEncoding encoding)
    {
        if(!Enum.IsDefined(typeof(CharacterSet),set))throw new ArgumentOutOfRangeException(nameof(set));
        if(!Enum.IsDefined(typeof(TextEncoding),encoding))throw new ArgumentOutOfRangeException(nameof(encoding));
        return IsToken(s) && (set==CharacterSet.Unicode || CharacterData.Common(s) || CharacterData.Contains(set,s)) &&
            (encoding!=TextEncoding.Cp932 || TextCodec.CanEncode932(s));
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

/// <summary>一括検証結果。エラー時は Map を提供しない。</summary>
public sealed class DegradationMapValidationResult
{
    /// <summary>検証済みマップまたは null。</summary>
    public DegradationMap Map { get; internal set; }
    /// <summary>行番号と原因。</summary>
    public List<string> Errors { get; } = new List<string>();
    /// <summary>重複や連鎖等。</summary>
    public List<string> Warnings { get; } = new List<string>();
}

/// <summary>共有可能な不変マップ。</summary>
public sealed partial class DegradationMap
{
    internal sealed class TrieNode
    {
        internal Dictionary<int, TrieNode> Children;
        internal string Key;
    }

    private static readonly Lazy<DegradationMap> Sample=new Lazy<DegradationMap>(() =>
    {
        var result=Validate(BuiltinBytes(),true);
        if(result.Map==null)throw new InvalidDataException(string.Join("\n",result.Errors));
        result.Map.Version="builtin サンプル 1";
        return result.Map;
    });
    /// <summary>内蔵の公開用サンプル。</summary>
    public static DegradationMap Builtin => Sample.Value;
    /// <summary>原本バイト列のコピー。</summary>
    public static byte[] BuiltinBytes()
    {
        using var source=typeof(DegradationMap).Assembly.GetManifestResourceStream("builtin.csv");
        using var ms=new MemoryStream();
        source.CopyTo(ms);
        return ms.ToArray();
    }
    /// <summary>種別と版。外部マップはハッシュで識別。</summary>
    public string Version { get; private set; }="external";
    /// <summary>BOM 込み SHA-256。</summary>
    public string Sha256 { get; }
    /// <summary>元から先への一段階の対応。</summary>
    public IReadOnlyDictionary<string,string> Entries { get; }
    /// <summary>元マップの先出順を保持した対応一覧。</summary>
    public IReadOnlyList<KeyValuePair<string,string>> OrderedEntries { get; }
    /// <summary>登録された縮退元の最大 Unicode スカラー数。</summary>
    public int MaxSourceScalars { get; }
    internal IReadOnlyDictionary<string,int> SourceLines { get; }
    internal int DuplicateCount { get; }
    private readonly HashSet<int> multiPrefixes;
    internal TrieNode Root { get; }
    internal bool HasMultiScalar => Root != null;
    internal bool IsMultiScalarPrefix(int scalar) => multiPrefixes != null && multiPrefixes.Contains(scalar);

    private DegradationMap(Dictionary<string,string> entries,List<KeyValuePair<string,string>> ordered,
        Dictionary<string,int> lines,int duplicates,byte[] data)
    {
        Entries=new ReadOnlyDictionary<string,string>(entries);
        OrderedEntries=Array.AsReadOnly(ordered.ToArray());
        SourceLines=new ReadOnlyDictionary<string,int>(lines);
        DuplicateCount=duplicates;
        int maxScalars = 1;
        TrieNode trieRoot = null;
        HashSet<int> prefixes = null;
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
        MaxSourceScalars = maxScalars;
        Root = trieRoot;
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
    public static DegradationMap LoadCsv(string path,bool hasHeader)
    {
        var result=Validate(File.ReadAllBytes(path),hasHeader);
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
    /// <summary>厳密 UTF-8 BOM と CSV 構造、対応関係を検証。</summary>
    public static DegradationMapValidationResult Validate(byte[] data,bool hasHeader)
    {
        var result=new DegradationMapValidationResult();
        var entries=new Dictionary<string,string>(StringComparer.Ordinal);
        var ordered=new List<KeyValuePair<string,string>>();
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
                    if(!f.SequenceEqual(new[]{"縮退元","縮退先"}))result.Errors.Add(at+"ヘッダー不一致");
                    first=false;
                    continue;
                }
                if(first && !hasHeader && f.SequenceEqual(new[]{"縮退元","縮退先"}))
                {
                    result.Errors.Add(at+"ヘッダー行があります（--map-header を指定してください）");
                    first=false;
                    continue;
                }
                first=false;
                if(f.Count!=2){result.Errors.Add(at+"2列必須");continue;}
                string a=f[0], b=f[1];
                at+=a+" "+CharacterSetValidator.Points(a)+" → "+b+" "+CharacterSetValidator.Points(b)+" ";
                string errA=CharacterSetValidator.ValidateMapSequence(a,CharacterSetValidator.MaxSourceScalars);
                string errB=CharacterSetValidator.ValidateMapSequence(b,CharacterSetValidator.MaxTargetScalars);
                if(errA!=null) result.Errors.Add(at+"縮退元が不正: "+errA);
                else if(errB!=null) result.Errors.Add(at+"縮退先が不正: "+errB);
                else if(entries.TryGetValue(a,out var old))
                {
                    if(old==b){result.Warnings.Add(at+"重複");duplicates++;}
                    else result.Errors.Add(at+"縮退先の競合");
                }
                else
                {
                    entries.Add(a,b);
                    ordered.Add(new KeyValuePair<string,string>(a,b));
                    lines.Add(a,row.Key);
                    if(!CharacterData.AllTokensInJis0213OrCommon(b))
                        result.Warnings.Add(at+"縮退先に JIS X 0213・共通許容外の文字を含む");
                }
            }
            if(entries.Count==0)result.Errors.Add("有効なデータ行がありません");
        }
        catch(ConversionException e)
        {
            int line=1;
            for(int i=0;i<e.Position;i++)if(data[i]==10)line++;
            result.Errors.Add("行 "+line+" "+e.Message);
        }
        catch(FormatException e){ result.Errors.Add(e.Message); }
        var done=new HashSet<string>();
        foreach(string key in entries.Keys)
        {
            string to=entries[key];
            if(!entries.ContainsKey(to)) continue;
            string at="行 "+lines[key]+" "+key+" "+CharacterSetValidator.Points(key)+" ";
            result.Warnings.Add(at+(key==to?"自己参照":"連鎖"));
            if(done.Contains(key))continue;
            string p=key;
            var chain=new HashSet<string>();
            while(!done.Contains(p) && entries.TryGetValue(p,out var next))
            {
                if(!chain.Add(p))
                {
                    if(p!=next) result.Warnings.Add("行 "+lines[p]+" "+p+" "+CharacterSetValidator.Points(p)+" 循環");
                    break;
                }
                p=next;
            }
            done.UnionWith(chain);
        }
        if(result.Errors.Count==0)result.Map=new DegradationMap(entries,ordered,lines,duplicates,data);
        return result;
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
