using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using JisDegradation.Core;
using static JisDegradation.Core.CharacterSetValidator;

namespace JisDegradation.CommandLine;

/// <summary>両ホスト共通の引数解析と処理。</summary>
public static class Runner
{
    public static readonly string Version=typeof(Runner).Assembly.GetName().Version.ToString(3);
#if NETFRAMEWORK
    public const string Runtime=".NET Framework 4.8";
#else
    public static readonly string Runtime=".NET "+Environment.Version;
#endif
    public const string Help=@"JisDegradation  Windows 文字縮退・検査
convert [--input FILE ... | --input-dir DIR] [--output FILE | --output-dir DIR | --overwrite]
  [--input-encoding utf8|utf8-bom|cp932] [--recursive] [--pattern GLOB ...] [--exclude GLOB ...]
  [--flatten] [--continue-on-error] [--list]    標準入力・出力は - で指定
convert-text --text TEXT [--output FILE]
変換共通
  [--charset jis0213|jis0208|unicode] [--output-encoding utf8-bom|utf8|cp932]
  [--map builtin|CSV] [--map-header|--map-no-header] 内蔵はサンプル、外部は既定ヘッダーあり
  [--on-unmappable replace|abort|remove] [--replacement 〓] [--dry-run]
  [--collision fail|skip|replace] [--backup|--no-backup] [--warnings-as-success]
  [--log TXT] [--csv-log CSV] [--details] [--excel-safe] [--anonymous] [--pdf PDF] [--pdf-limit 500]
validate-map --map builtin|CSV [--map-header|--map-no-header] [--search TEXT]
inspect-char (--char TEXT | --codepoint U+20BB7) [--map CSV] [--charset SET] [--output-encoding ENC]
export-map --output FILE
export-charset --charset jis0208|jis0213|unicode|一覧名|all --output FILE_OR_DIR
version | --version | help | --help    [--quiet | --verbose]
--packed BASE64 | --args-file PATH   GUI で生成した引数を使用";
    public static int Run(string[] args,Stream input,Stream output,TextWriter error,CancellationToken cancel=default,IProgress<string> progress=null)
    {
        Arguments a=null;
        try
        {
            cancel.ThrowIfCancellationRequested();
            a=new Arguments(args);
            void Print(string line)
            {
                var bytes=Encoding.UTF8.GetBytes(line+"\r\n");
                output.Write(bytes,0,bytes.Length);
            }
            switch(a.Command)
            {
                case "help":Print(Help+"\r\n"+string.Join(" ",CharacterData.Names));return 0;
                case "version":Print("JisDegradation "+Version+" / "+Runtime+" / "+CharacterData.Version+" / "+DegradationMap.Builtin.Version);return 0;
                case "export-map":
                case "export-charset":
                    string path=a.Need("output");
                    if(a.Get("charset")=="all")
                    {
                        if(Directory.Exists(path)||File.Exists(path))throw new IOException("新規フォルダが必要です");
                        string target=BatchPlanner.Safe(path).TrimEnd(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar);
                        string stage=target+"."+Guid.NewGuid().ToString("N");
                        try {CharacterData.ExportAll(stage,cancel);Directory.Move(stage,target);}
                        finally {if(Directory.Exists(stage))Directory.Delete(stage,true);}
                        return 0;
                    }
                    using(var save=new AtomicFile(path))
                    {
                        if(a.Command=="export-map")
                        {
                            var bytes=DegradationMap.BuiltinBytes();
                            save.Stream.Write(bytes,0,bytes.Length);
                        }
                        else CharacterData.Export(a.Need("charset"),save.Stream,cancel);
                        save.Commit(cancel);
                    }
                    return 0;
            }
            string mapping=a.Get("map","builtin");
            DegradationMap map;
            if(mapping=="builtin")map=DegradationMap.Builtin;
            else
            {
                byte[] bytes;
                try {bytes=File.ReadAllBytes(BatchPlanner.Safe(mapping));}
                catch(Exception e) when(e is IOException||e is UnauthorizedAccessException)
                {error.WriteLine("マップ読込失敗");return 3;}
                var result=DegradationMap.Validate(bytes,!a.Has("map-no-header"));
                if(!a.Has("quiet"))foreach(string warning in result.Warnings)error.WriteLine(warning);
                foreach(string fault in result.Errors)error.WriteLine(fault);
                if(result.Map==null)return 3;
                map=result.Map;
            }
            string desc=map.Version+" "+map.Entries.Count+"件 SHA-256 "+map.Sha256;
            if(a.Command=="validate-map")
            {
                Print(desc);
                foreach(var pair in map.Entries)
                {
                    cancel.ThrowIfCancellationRequested();
                    if(!a.Has("search")||pair.Key.Contains(a.Get("search"))||pair.Value.Contains(a.Get("search")))
                        Print(Display(pair.Key)+" "+Points(pair.Key)+" → "+Display(pair.Value)+" "+Points(pair.Value));
                }
                return 0;
            }
            if(!a.Has("quiet"))error.WriteLine(desc);
            if(a.Command=="inspect-char")
            {
                if(a.Has("char")==a.Has("codepoint"))throw new ArgumentException("文字またはコードポイント列を指定");
                string token=a.Get("char")??string.Concat(a.Need("codepoint").Split(new[]{' ',',',';'},StringSplitOptions.RemoveEmptyEntries)
                    .Select(v=>char.ConvertFromUtf32(Convert.ToInt32(v.StartsWith("U+",StringComparison.OrdinalIgnoreCase)?v.Substring(2):v,16))));
                if(!IsToken(token))throw new ArgumentException("1文字必要です");
                Print(CharacterData.Inspect(token));
                map.Entries.TryGetValue(token,out var to);
                var opt=a.Options();
                Print("マップ "+(to??"未登録")+" 候補出力可 "+CanOutput(to??token,opt.TargetCharacterSet,opt.OutputEncoding));
                return 0;
            }
            return new Conversion(a,map,input,output,error,cancel,progress).Run();
        }
        catch(Exception e)
        {
            int code=Code(e);
            error.WriteLine(code+" "+(a?.Has("anonymous")==true && !(e is ConversionException)?e.GetType().Name:e.Message));
            return code;
        }
    }

    internal static string Display(string token) =>
        token.Any(char.IsControl) ? "[" + Points(token) + "]" : token;

    internal static int Code(Exception e)=>e switch
    {
        ConversionException c=>c.Code,
        OperationCanceledException=>9,
        FormatException or OverflowException or ArgumentException or NotSupportedException=>2,
        System.Text.RegularExpressions.RegexMatchTimeoutException=>2,
        IOException or UnauthorizedAccessException=>6,
        _=>99
    };
}
