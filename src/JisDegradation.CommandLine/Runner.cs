using System;
using System.Collections.Generic;
using System.Globalization;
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
  [--flatten] [--continue-on-error] [--jobs 1..64] [--list]    標準入力・出力は - で指定
convert-text --text TEXT [--output FILE]
scan [--text TEXT | --input FILE ... | --input-dir DIR] [--fail-on-changes]（出力ファイルを書かず事前チェックのみ）
変換共通
  [--charset jis0213|jis0208|unicode] [--output-encoding utf8-bom|utf8|cp932]
  [--map builtin|CSV] [--map-header|--map-no-header] 内蔵は MJ縮退マップ 1.2.0、外部は既定ヘッダーあり
  [--exclude-self-ref|--keep-self-ref] [--show-excluded-self-ref|--hide-excluded-self-ref]
  [--resolve-chains|--no-resolve-chains] 既定は自己参照除外（診断表示）・非循環連鎖解決
  [--on-unmappable replace|abort|remove] [--replacement 〓] [--dry-run]
  [--collision fail|skip|replace] [--backup|--no-backup] [--warnings-as-success|--no-warnings-as-success]
  [--overwrite|--no-overwrite] [--continue-on-error|--no-continue-on-error]
  [--log TXT] [--csv-log CSV] [--details|--no-details] [--excel-safe|--no-excel-safe]
  [--anonymous|--no-anonymous] [--pdf PDF] [--pdf-limit 500]
設定ファイル（convert / convert-text / validate-map / filter-map / inspect-char 共通）
  [--profile JSON | --no-profile] 優先順位: 既定値 < EXE同階層 JisDegradation.profile.json < --profile < CLI明示指定
profile init [--output FILE] [--minimal] [--overwrite]
profile validate FILE
profile show [--profile JSON | --no-profile] [--minimal]
validate-map [--map builtin|CSV] [--map-header|--map-no-header] [--exclude-self-ref|--keep-self-ref]
  [--show-excluded-self-ref|--hide-excluded-self-ref] [--resolve-chains|--no-resolve-chains]
  [--search TEXT] [--diagnostics-csv CSV] [--diagnostics-kind KIND] [--excel-safe|--no-excel-safe] [--strict|--no-strict]
filter-map [--source-range unicode|jis0213|jis0208|cp932] [--target-range unicode|jis0213|jis0208|cp932]
  [--include-common|--no-include-common] [--sort preserve|conversion] [--input-encoding cp932|utf8|utf8-bom] [--map builtin|CSV] [--map-header|--map-no-header]
  [--exclude-self-ref|--keep-self-ref] [--show-excluded-self-ref|--hide-excluded-self-ref] [--resolve-chains|--no-resolve-chains]
  [--output FILE] [--output-header|--output-no-header] [--report CSV] [--excel-safe|--no-excel-safe] [--dry-run]
inspect-char (--char TEXT | --codepoint U+20BB7) [--map CSV] [--map-header|--map-no-header]
  [--exclude-self-ref|--keep-self-ref] [--show-excluded-self-ref|--hide-excluded-self-ref]
  [--resolve-chains|--no-resolve-chains] [--charset SET] [--output-encoding ENC]
export-map --output FILE
export-charset --charset jis0208|jis0213|unicode|一覧名|all --output FILE_OR_DIR
version | --version | help | --help    [--quiet | --summary | --verbose]
--packed BASE64 | --args-file PATH   GUI でのシェル退避用引数一式";
    public static int Run(string[] args,Stream input,Stream output,TextWriter error,CancellationToken cancel=default,IProgress<string> progress=null,string baseDirectory=null)
    {
        Arguments a=null;
        try
        {
            cancel.ThrowIfCancellationRequested();
            a=new Arguments(args);
            a.LoadProfiles(baseDirectory);
            if(!a.IsQuiet && a.LoadedProfilePaths.Count>0)
            {
                for(int pi=0;pi<a.LoadedProfilePaths.Count;pi++)
                {
                    string tag=pi==0 && a.DefaultProfileLoaded ? " (既定)" : "";
                    error.WriteLine("プロファイル読込: "+(a.IsAnonymous?Path.GetFileName(a.LoadedProfilePaths[pi]):a.LoadedProfilePaths[pi])+tag);
                }
            }
            void Print(string line)
            {
                var bytes=Encoding.UTF8.GetBytes(line+"\r\n");
                output.Write(bytes,0,bytes.Length);
            }
            switch(a.Command)
            {
                case "help":Print(Help+"\r\n"+string.Join(" ",CharacterData.Names));return 0;
                case "version":Print("JisDegradation "+Version+" / "+Runtime+" / "+CharacterData.Version+" / "+DegradationMap.BuiltinVersion);return 0;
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
                case "filter-map":
                    return FilterMap(a,error,cancel);
                case "inspect-char":
                    return InspectChar(a,Print,cancel);
                case "validate-map":
                    return ValidateMap(a,Print,error,cancel);
                case "profile":
                    return ProfileCommand(a,output,error,cancel);
            }
            Conversion.ValidateArguments(a);
            string mapping=a.MapPath();
            var mapOptions=a.MapLoadOptions();
            DegradationMap map;
            if(mapping=="builtin")map=DegradationMap.Builtin;
            else
            {
                byte[] bytes;
                try {bytes=File.ReadAllBytes(BatchPlanner.Safe(mapping));}
                catch(Exception e) when(e is IOException||e is UnauthorizedAccessException)
                {error.WriteLine("マップ読込失敗");return 3;}
                var result=DegradationMap.Validate(bytes,a.MapHasHeader(false),mapOptions);
                if(!a.IsQuiet)foreach(string warning in result.Warnings)error.WriteLine(warning);
                foreach(string fault in result.Errors)error.WriteLine(fault);
                if(result.Map==null)return 3;
                map=result.Map;
            }
            string desc=FormatMapDesc(map,mapping=="builtin"?DegradationMap.Builtin.Version:map.Version);
            if(!a.IsQuiet)error.WriteLine(desc);
            return new Conversion(a,map,input,output,error,cancel,progress).Run();
        }
        catch(Exception e)
        {
            int code=Code(e);
            error.WriteLine(code+" "+(a?.IsAnonymous==true && !(e is ConversionException)?e.GetType().Name:e.Message));
            return code;
        }
    }

    private static string FormatMapDesc(DegradationMap map,string version)
    {
        var sb=new StringBuilder();
        sb.Append(version).Append(' ').Append(map.Entries.Count).Append("件 SHA-256 ").Append(map.Sha256);
        if(map.ExcludedSelfReferenceCount>0 || map.ResolvedChainCount>0)
        {
            sb.Append(" (");
            if(map.ExcludedSelfReferenceCount>0)
                sb.Append("自己参照除外 ").Append(map.ExcludedSelfReferenceCount).Append("件");
            if(map.ExcludedSelfReferenceCount>0 && map.ResolvedChainCount>0)
                sb.Append(" / ");
            if(map.ResolvedChainCount>0)
                sb.Append("連鎖解決 ").Append(map.ResolvedChainCount).Append("件");
            sb.Append(')');
        }
        return sb.ToString();
    }

    private static int ValidateMap(Arguments a,Action<string> print,TextWriter error,CancellationToken cancel)
    {
        string mapping=a.MapPath();
        bool isBuiltin=mapping=="builtin";
        var mapOptions=a.MapLoadOptions();
        string diagPath=a.Get("diagnostics-csv");
        var diagKinds=a.DiagnosticKinds();
        if(diagPath!=null)
        {
            var reserved=new[]{a.ArgumentFile,isBuiltin?null:mapping}.Concat(a.LoadedProfilePaths).Where(x=>x!=null).ToArray();
            BatchPlanner.ValidateOutputPaths(new[]{diagPath},reserved);
            if(File.Exists(BatchPlanner.Safe(diagPath)))throw new IOException("出力先が既に存在します");
        }
        byte[] bytes;
        if(isBuiltin)bytes=DegradationMap.BuiltinBytes();
        else
        {
            try {bytes=File.ReadAllBytes(BatchPlanner.Safe(mapping));}
            catch(Exception e) when(e is IOException||e is UnauthorizedAccessException)
            {error.WriteLine("マップ読込失敗");return 3;}
        }
        var result=DegradationMap.Validate(bytes,a.MapHasHeader(isBuiltin),mapOptions);
        if(diagPath!=null)
        {
            int written;
            using(var save=new AtomicFile(diagPath))
            {
                written=result.WriteDiagnosticsCsv(save.Stream,diagKinds,a.IsExcelSafe);
                save.Commit(cancel);
            }
            if(!a.IsQuiet)error.WriteLine("診断CSV "+written+"件保存 "+diagPath);
        }
        if(!a.IsQuiet)foreach(string warning in result.Warnings)error.WriteLine(warning);
        foreach(string fault in result.Errors)error.WriteLine(fault);
        if(result.Map==null)return 3;
        var map=result.Map;
        string desc=FormatMapDesc(map,isBuiltin?DegradationMap.BuiltinVersion:map.Version);
        print(desc);
        print(result.FormatDiagnosticSummary());
        string q=a.Get("search");
        int matches=0;
        foreach(var pair in map.OrderedEntries)
        {
            cancel.ThrowIfCancellationRequested();
            if(q==null || MatchesSearch(pair.Key,pair.Value,q))
            {
                print(Display(pair.Key)+" "+Points(pair.Key)+" → "+Display(pair.Value)+" "+Points(pair.Value));
                matches++;
            }
        }
        if(q!=null)print("検索 \""+q+"\" 一致 "+matches+"件");
        return a.IsStrict && result.Warnings.Count>0 ? 1 : 0;
    }

    private static bool MatchesSearch(string key,string value,string query) =>
        key.Contains(query) || value.Contains(query) ||
        Points(key).IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0 ||
        Points(value).IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0;

    private static int InspectChar(Arguments a,Action<string> print,CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        if(a.Has("char")==a.Has("codepoint"))throw new ArgumentException("文字またはコードポイント列を指定");
        string token=a.Has("char") ? a.Get("char") : ParseCodepoints(a.Need("codepoint"));
        int scalarCount=CountScalars(token);
        if(scalarCount<1 || scalarCount>MaxSourceScalars)
            throw new ArgumentException("1〜"+MaxSourceScalars+"文字（Unicodeスカラー）を指定してください");
        var opt=a.Options();
        print(CharacterData.InspectSequence(token));

        string mapping=a.MapPath();
        var mapOptions=a.MapLoadOptions();
        DegradationMap map=null;
        bool mapFailed=false;
        if(mapping=="builtin") map=DegradationMap.Builtin;
        else
        {
            try
            {
                byte[] bytes=File.ReadAllBytes(BatchPlanner.Safe(mapping));
                var result=DegradationMap.Validate(bytes,a.MapHasHeader(false),mapOptions);
                map=result.Map;
                if(map==null)mapFailed=true;
            }
            catch(Exception e) when(e is IOException||e is UnauthorizedAccessException||e is ArgumentException||e is NotSupportedException)
            {
                mapFailed=true;
            }
        }
        if(mapFailed)
        {
            bool canOut=CanOutputCandidate(token,opt.TargetCharacterSet,opt.OutputEncoding);
            print("マップ 読込エラー（マップタブまたは validate-map で詳細を確認） 候補出力可 "+canOut);
            return 0;
        }
        map.Entries.TryGetValue(token,out var to);
        string mapLabel;
        if(to!=null && map.ChainPaths.TryGetValue(token,out var chainPath))
            mapLabel=to+" (連鎖解決: "+chainPath+")";
        else
            mapLabel=to??"未登録";
        bool ok=CanOutputCandidate(to??token,opt.TargetCharacterSet,opt.OutputEncoding);
        print("マップ "+mapLabel+" 候補出力可 "+ok);
        return 0;
    }

    private static string ParseCodepoints(string raw)
    {
        var parts=raw.Split(new[]{' ',',',';'},StringSplitOptions.RemoveEmptyEntries);
        if(parts.Length==0)throw new ArgumentException("コードポイントを指定してください");
        var sb=new StringBuilder();
        foreach(string part in parts)
        {
            string hex=part.Trim();
            if(hex.StartsWith("U+",StringComparison.OrdinalIgnoreCase) ||
               hex.StartsWith("0x",StringComparison.OrdinalIgnoreCase))
                hex=hex.Substring(2);
            if(hex.Length==0 || !int.TryParse(hex,NumberStyles.AllowHexSpecifier,CultureInfo.InvariantCulture,out int cp))
                throw new ArgumentException("コードポイントが不正です: "+part);
            if(cp<0 || cp>0x10FFFF || (cp>=0xD800 && cp<=0xDFFF))
                throw new ArgumentException("有効な Unicode スカラー範囲外です（0x0000〜0x10FFFF、サロゲート不可）: "+part);
            sb.Append(char.ConvertFromUtf32(cp));
        }
        return sb.ToString();
    }

    private static int FilterMap(Arguments a,TextWriter error,CancellationToken cancel)
    {
        if(a.Profile==null && !a.Has("input-encoding")&&!a.Has("source-range")&&!a.Has("target-range")&&!a.Has("sort"))
            throw new ArgumentException("--source-range、--target-range、--sort、または --input-encoding のいずれかが必要です");
        var mapOpts=a.MapLoadOptions();
        bool includeCommon=a.IsIncludeCommon;
        var options=new MapFilterOptions
        {
            TargetRange=Arguments.RangeOf(a.Str("target-range",p=>p.MapFilterTargetRange,"unicode")),
            IncludeCommonInSource=includeCommon,
            IncludeCommonInTarget=includeCommon,
            SortOrder=Arguments.SortOf(a.Str("sort",p=>p.MapFilterSort,"preserve")),
            ExcludeSelfReferences=mapOpts.ExcludeSelfReferences,
            ResolveChains=mapOpts.ResolveChains,
            SuppressExcludedSelfReferenceDiagnostics=mapOpts.SuppressExcludedSelfReferenceDiagnostics
        };
        if(a.Has("source-range")) options.SourceRange=Arguments.RangeOf(a.Get("source-range"));
        else if(a.Has("input-encoding")) options.InputEncoding=Arguments.EncodingOf(a.Get("input-encoding"));
        else if(a.Profile!=null) options.SourceRange=Arguments.RangeOf(a.Profile.MapFilterSourceRange);
        else options.SourceRange=MapTokenRange.Unicode;
        bool dry=a.Has("dry-run");
        string outputPath=a.Get("output");
        if(!dry && outputPath==null)throw new ArgumentException("--output が必要です");
        string reportPath=a.Get("report");
        string mapping=a.MapPath();
        bool isBuiltin=mapping=="builtin";
        bool inputHasHeader=a.MapHasHeader(isBuiltin);
        bool outputHasHeader=a.Has("output-header") ? true : a.Has("output-no-header") ? false : inputHasHeader;

        var outputs=new[]{outputPath,reportPath}.Where(x=>x!=null).ToArray();
        var reserved=new[]{a.ArgumentFile,isBuiltin?null:mapping}.Concat(a.LoadedProfilePaths).Where(x=>x!=null).ToArray();
        BatchPlanner.ValidateOutputPaths(outputs,reserved);
        if(!dry && File.Exists(BatchPlanner.Safe(outputPath)))throw new IOException("出力先が既に存在します");
        if(reportPath!=null && File.Exists(BatchPlanner.Safe(reportPath)))throw new IOException("出力先が既に存在します");

        byte[] bytes;
        if(isBuiltin)bytes=DegradationMap.BuiltinBytes();
        else
        {
            try {bytes=File.ReadAllBytes(BatchPlanner.Safe(mapping));}
            catch(Exception e) when(e is IOException||e is UnauthorizedAccessException)
            {error.WriteLine("マップ読込失敗");return 3;}
        }

        options.IncludeHeader=outputHasHeader;
        var result=DegradationMap.Filter(bytes,inputHasHeader,options,cancel);
        if(!a.IsQuiet)foreach(string warning in result.Warnings)error.WriteLine(warning);

        if(result.SourceMap!=null)
        {
            if(!a.IsQuiet)
            {
                string srcVersion=isBuiltin ? DegradationMap.BuiltinVersion : result.SourceMap.Version;
                var notes=new List<string>();
                if(result.DuplicateCount>0)notes.Add("重複集約 "+result.DuplicateCount+"件");
                if(result.ExcludedSelfReferenceCount>0)notes.Add("自己参照除外 "+result.ExcludedSelfReferenceCount+"件");
                if(result.ResolvedChainCount>0)notes.Add("連鎖解決 "+result.ResolvedChainCount+"件");
                string note=notes.Count>0 ? " ("+string.Join(" / ",notes)+")" : "";
                error.WriteLine("入力 "+srcVersion+" "+result.SourceEntryCount+"件"+note+" SHA-256 "+result.SourceMap.Sha256);
            }
            if(a.IsVerbose)
            {
                int shown=0;
                foreach(var rem in result.RemovedEntries)
                {
                    if(shown>=500)break;
                    error.WriteLine("除去 "+Display(rem.Source)+" "+Points(rem.Source)+" → "+Display(rem.Target)+" "+Points(rem.Target)+" "+rem.Reason);
                    shown++;
                }
                if(result.RemovedEntries.Count>500)
                    error.WriteLine("... 他 "+(result.RemovedEntries.Count-500)+" 件省略（全件は --report を指定）");
            }
            if(reportPath!=null)
            {
                using var rep=new AtomicFile(reportPath);
                result.WriteRemovedReportCsv(rep.Stream,a.IsExcelSafe);
                rep.Commit(cancel);
            }
        }

        foreach(string fault in result.Errors)error.WriteLine(fault);
        if(result.Errors.Count>0 || result.FilteredMap==null)return 3;

        if(!dry)
        {
            using var save=new AtomicFile(outputPath);
            save.Stream.Write(result.OutputBytes,0,result.OutputBytes.Length);
            save.Commit(cancel);
        }
        if(!a.IsQuiet)
        {
            int targetRemoved=result.RemovedByTargetCount+result.RemovedByBothCount;
            if(targetRemoved>0)
                error.WriteLine("注意: 縮退先の範囲指定により "+targetRemoved+" 件を除去しました。除去された縮退元は変換時に未登録扱いとなります。");
            var effSrc=options.EffectiveSourceRange;
            string srcLabel=RangeName(effSrc)+(options.IncludeCommonInSource&&(effSrc==MapTokenRange.JisX0208||effSrc==MapTokenRange.JisX0213)?"+common":"");
            string tgtLabel=RangeName(options.TargetRange)+(options.IncludeCommonInTarget&&(options.TargetRange==MapTokenRange.JisX0208||options.TargetRange==MapTokenRange.JisX0213)?"+common":"");
            string sortNote=options.SortOrder==MapSortOrder.Conversion?" 順:conversion":"";
            error.WriteLine("絞り込み 元:"+srcLabel+" 先:"+tgtLabel+sortNote+" 残存 "+result.KeptCount+"件 除去 "+result.RemovedCount+
                "件 (元 "+result.RemovedBySourceCount+" / 先 "+result.RemovedByTargetCount+" / 両方 "+result.RemovedByBothCount+
                ") 出力 SHA-256 "+result.FilteredMap.Sha256+(dry?" (Dry Run)":""));
        }
        return 0;
    }


    private static int ProfileCommand(Arguments a,Stream output,TextWriter error,CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        switch(a.SubCommand)
        {
            case "init":
            {
                string outPath=a.Get("output",ConversionProfile.DefaultFileName);
                bool minimal=a.Has("minimal");
                bool overwrite=a.Has("overwrite");
                string safe=BatchPlanner.Safe(outPath);
                if(!overwrite && File.Exists(safe))throw new IOException("出力先が既に存在します");
                var profile=new ConversionProfile();
                string json=profile.ToJson(compact:minimal);
                byte[] bytes=new UTF8Encoding(false,true).GetBytes(json);
                using(var save=new AtomicFile(outPath,replace:overwrite,backup:false))
                {
                    save.Stream.Write(bytes,0,bytes.Length);
                    save.Commit(cancel);
                }
                if(!a.IsQuiet)error.WriteLine("プロファイル雛形作成: "+outPath+(minimal?" (最小差分)":""));
                return 0;
            }
            case "validate":
            {
                string targetPath=a.Get("profile-target")??a.Get("profile");
                if(string.IsNullOrWhiteSpace(targetPath))
                    throw new ArgumentException("検証するプロファイル JSON のパスを指定してください");
                string fullPath=Path.GetFullPath(targetPath);
                if(!File.Exists(BatchPlanner.Safe(fullPath)))
                    throw new IOException("プロファイルが見つかりません: "+fullPath);
                var loaded=ConversionProfile.LoadFile(fullPath);
                var changes=ConversionProfile.DescribeChanges(new ConversionProfile(),loaded);
                if(!a.IsQuiet)
                {
                    byte[] msg=Encoding.UTF8.GetBytes("OK version="+loaded.Version+" (既定値との差分 "+changes.Count+"件)\r\n");
                    output.Write(msg,0,msg.Length);
                }
                return 0;
            }
            case "show":
            {
                var effective=a.Profile??new ConversionProfile();
                string json=effective.ToJson(compact:a.Has("minimal"));
                byte[] bytes=new UTF8Encoding(false,true).GetBytes(json);
                output.Write(bytes,0,bytes.Length);
                if(!a.IsQuiet && a.LoadedProfilePaths.Count==0)
                    error.WriteLine("プロファイル読込: なし（組み込み既定値のみ）");
                return 0;
            }
            default:
                throw new ArgumentException("不明な profile サブコマンド: "+a.SubCommand);
        }
    }

    private static string RangeName(MapTokenRange r)=>r switch
    {
        MapTokenRange.Unicode=>"unicode",
        MapTokenRange.JisX0213=>"jis0213",
        MapTokenRange.JisX0208=>"jis0208",
        MapTokenRange.Cp932=>"cp932",
        _=>r.ToString()
    };

    internal static string Display(string token) =>
        token.Any(char.IsControl) ? "[" + Points(token) + "]" : token;

    internal static int Code(Exception e)=>e switch
    {
        ConversionException c=>c.Code,
        OperationCanceledException=>9,
        FormatException or OverflowException or ArgumentException or NotSupportedException=>2,
        IOException or UnauthorizedAccessException=>6,
        _=>99
    };
}
