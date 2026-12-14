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
    /// <summary>一スカラーまたは規格の複合文字。</summary>
    public static bool IsToken(string s) => !string.IsNullOrEmpty(s) &&
        ((s.Length == 1 && !char.IsSurrogate(s[0])) ||
         (s.Length == 2 && char.IsSurrogatePair(s,0)) || (s.Length <= 4 && CharacterData.Composite(s)));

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
    internal IReadOnlyDictionary<string,int> SourceLines { get; }
    internal int DuplicateCount { get; }
    private DegradationMap(Dictionary<string,string> entries,List<KeyValuePair<string,string>> ordered,
        Dictionary<string,int> lines,int duplicates,byte[] data)
    {
        Entries=new ReadOnlyDictionary<string,string>(entries);
        OrderedEntries=Array.AsReadOnly(ordered.ToArray());
        SourceLines=new ReadOnlyDictionary<string,int>(lines);
        DuplicateCount=duplicates;
        using var sha=SHA256.Create();
        Sha256=BitConverter.ToString(sha.ComputeHash(data)).Replace("-","").ToLowerInvariant();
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
                first=false;
                if(f.Count!=2){result.Errors.Add(at+"2列必須");continue;}
                string a=f[0], b=f[1];
                at+=a+" "+CharacterSetValidator.Points(a)+" → "+b+" "+CharacterSetValidator.Points(b)+" ";
                if(!CharacterSetValidator.IsToken(a)||!CharacterSetValidator.IsToken(b))
                    result.Errors.Add(at+"各列に1文字必須");
                else if(!CharacterData.Contains(CharacterSet.JisX0213,b))result.Errors.Add(at+"縮退先が JIS X 0213 外");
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
