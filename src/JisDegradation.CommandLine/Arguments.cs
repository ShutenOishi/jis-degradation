using System;
using System.Collections.Generic;
using System.Linq;
using JisDegradation.Core;

namespace JisDegradation.CommandLine;

internal sealed class Arguments
{
    const string Flags="map-header map-no-header exclude-self-ref keep-self-ref show-excluded-self-ref hide-excluded-self-ref resolve-chains no-resolve-chains strict output-header output-no-header include-common recursive flatten overwrite backup no-backup dry-run list quiet verbose details anonymous excel-safe continue-on-error warnings-as-success";
    const string Map="map map-header map-no-header exclude-self-ref keep-self-ref show-excluded-self-ref hide-excluded-self-ref resolve-chains no-resolve-chains";
    const string Target="charset output-encoding";
    const string Conversion=Map+" "+Target+" output on-unmappable replacement log csv-log pdf pdf-limit details anonymous excel-safe dry-run warnings-as-success collision backup no-backup";
    const string FileOptions=" input input-dir input-encoding output-dir overwrite recursive pattern exclude flatten list continue-on-error jobs";
    readonly Dictionary<string,List<string>> data=new Dictionary<string,List<string>>();
    public string Command {get;}
    public string ArgumentFile {get;}
    public bool Has(string name)=>data.ContainsKey(name);
    public string[] All(string name)=>Has(name)?data[name].ToArray():Array.Empty<string>();
    public string Get(string name,string fallback=null)=>Has(name)?data[name][0]:fallback;
    public string Need(string name)=>Get(name)??throw new ArgumentException("--"+name+" が必要です");
    public Arguments(string[] args)
    {
        if (args.Length == 2 && args[0] == "--args-file") ArgumentFile = args[1];
        args = ShellCommand.Expand(args);
        Command=args.Length==0||args[0]=="--help"?"help":args[0]=="--version"?"version":args[0];
        string allowed=Command switch
        {
            "convert"=>Conversion+FileOptions,
            "convert-text"=>Conversion+" text",
            "validate-map"=>Map+" search diagnostics-csv diagnostics-kind excel-safe strict",
            "filter-map"=>Map+" input-encoding source-range target-range include-common sort output output-header output-no-header report excel-safe dry-run",
            "inspect-char"=>Map+" "+Target+" char codepoint",
            "export-charset"=>"charset output",
            "export-map"=>"output",
            "version" or "help"=>"",
            _=>throw new ArgumentException("不明なコマンド。help を参照")
        };
        for(int i=1;i<args.Length;i++)
        {
            string arg=args[i];
            if(arg=="--help"){Command="help";return;}
            if(!arg.StartsWith("--",StringComparison.Ordinal))throw new ArgumentException("オプション名が必要です");
            string name=arg.Substring(2);
            if(name.Length==0 || !(allowed+" quiet verbose").Split(' ').Contains(name))
                throw new ArgumentException("不明なオプション "+arg);
            if(!Has(name))data[name]=new List<string>();
            else if(name!="input"&&name!="pattern"&&name!="exclude")throw new ArgumentException(arg+" 重複");
            if(Flags.Split(' ').Contains(name))data[name].Add("true");
            else
            {
                if(++i>=args.Length || (name!="text" && name!="char" && name!="search" && (args[i].Length==0 || args[i].StartsWith("--",StringComparison.Ordinal))))
                    throw new ArgumentException(arg+" の値が必要です");
                data[name].Add(args[i]);
            }
        }
        if((Has("quiet")&&Has("verbose"))||(Has("map-header")&&Has("map-no-header"))||
           (Has("exclude-self-ref")&&Has("keep-self-ref"))||(Has("show-excluded-self-ref")&&Has("hide-excluded-self-ref"))||
           (Has("resolve-chains")&&Has("no-resolve-chains"))||
           (Has("output-header")&&Has("output-no-header"))||(Has("input-encoding")&&Has("source-range"))||
           (Has("backup")&&Has("no-backup"))||(Has("overwrite")&&(Has("output")||Has("output-dir")||Has("collision"))))
            throw new ArgumentException("競合する指定です");
        if(Has("keep-self-ref")&&Has("hide-excluded-self-ref"))
            throw new ArgumentException("--hide-excluded-self-ref は --keep-self-ref と併用できません");
        if(Has("diagnostics-kind")&&!Has("diagnostics-csv"))
            throw new ArgumentException("--diagnostics-kind は --diagnostics-csv と併用してください");
    }
    public MapLoadOptions MapLoadOptions()=>new MapLoadOptions
    {
        ExcludeSelfReferences=!Has("keep-self-ref"),
        ResolveChains=!Has("no-resolve-chains"),
        SuppressExcludedSelfReferenceDiagnostics=Has("hide-excluded-self-ref")
    };
    public int Jobs()
    {
        string raw=Get("jobs");
        if(raw==null)return 1;
        if(!int.TryParse(raw,System.Globalization.NumberStyles.Integer,System.Globalization.CultureInfo.InvariantCulture,out int n)||n<1||n>64)
            throw new ArgumentException("並列数 --jobs は 1〜64 で指定してください");
        return n;
    }
    public HashSet<MapDiagnosticKind> DiagnosticKinds()=>ParseDiagnosticKinds(Get("diagnostics-kind"));
    public static HashSet<MapDiagnosticKind> ParseDiagnosticKinds(string raw)
    {
        if(raw==null)return null;
        var set=new HashSet<MapDiagnosticKind>();
        bool all=false;
        foreach(string part in raw.Split(new[]{',',';'},StringSplitOptions.RemoveEmptyEntries))
        {
            string k=part.Trim().ToLowerInvariant();
            if(k=="all"){all=true;continue;}
            set.Add(k switch
            {
                "error"=>MapDiagnosticKind.Error,
                "self-ref"=>MapDiagnosticKind.SelfReference,
                "chain"=>MapDiagnosticKind.Chain,
                "cycle"=>MapDiagnosticKind.Cycle,
                "cycle-entry"=>MapDiagnosticKind.CycleEntry,
                "duplicate"=>MapDiagnosticKind.Duplicate,
                "outside-0213"=>MapDiagnosticKind.TargetOutsideJis0213,
                _=>throw new ArgumentException("診断種別の指定が不正です: "+part)
            });
        }
        if(all)return null;
        if(set.Count==0)throw new ArgumentException("診断種別の指定が不正です");
        return set;
    }
    public static TextEncoding EncodingOf(string s)=>s switch
    {
        "utf8"=>TextEncoding.Utf8, "utf8-bom"=>TextEncoding.Utf8Bom, "cp932"=>TextEncoding.Cp932,
        _=>throw new ArgumentException("文字コードが不正です")
    };
    public static MapTokenRange RangeOf(string s)=>s switch
    {
        "unicode"=>MapTokenRange.Unicode, "jis0213"=>MapTokenRange.JisX0213, "jis0208"=>MapTokenRange.JisX0208, "cp932"=>MapTokenRange.Cp932,
        _=>throw new ArgumentException("範囲の指定が不正です")
    };
    public static MapSortOrder SortOf(string s)=>s switch
    {
        "preserve"=>MapSortOrder.Preserve, "conversion"=>MapSortOrder.Conversion,
        _=>throw new ArgumentException("並び順の指定が不正です")
    };
    public DegradationOptions Options()=>new DegradationOptions
    {
        OutputEncoding=EncodingOf(Get("output-encoding","utf8-bom")),
        TargetCharacterSet=Get("charset","jis0213") switch
        {
            "jis0208"=>CharacterSet.JisX0208,"jis0213"=>CharacterSet.JisX0213,"unicode"=>CharacterSet.Unicode,
            _=>throw new ArgumentException("文字集合が不正です")
        },
        UnmappableAction=Get("on-unmappable","replace") switch
        {
            "replace"=>UnmappableCharacterAction.Replace,"abort"=>UnmappableCharacterAction.Abort,"remove"=>UnmappableCharacterAction.Remove,
            _=>throw new ArgumentException("縮退不能時の指定が不正です")
        },
        ReplacementCharacter=Get("replacement","〓")
    };
}
