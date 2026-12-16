using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using JisDegradation.Core;

namespace JisDegradation.CommandLine;

internal sealed class Arguments
{
    const string Flags =
        "no-profile map-header map-no-header exclude-self-ref keep-self-ref show-excluded-self-ref hide-excluded-self-ref " +
        "resolve-chains no-resolve-chains strict no-strict output-header output-no-header include-common no-include-common " +
        "base-header base-no-header override-header override-no-header old-header old-no-header new-header new-no-header " +
        "minimal recursive flatten overwrite no-overwrite backup no-backup dry-run list quiet summary verbose " +
        "details no-details anonymous no-anonymous excel-safe no-excel-safe continue-on-error no-continue-on-error " +
        "warnings-as-success no-warnings-as-success fail-on-changes no-fail-on-changes stream no-stream";
    const string ProfileOpts = "profile no-profile";
    const string Map = "map map-header map-no-header exclude-self-ref keep-self-ref show-excluded-self-ref hide-excluded-self-ref resolve-chains no-resolve-chains";
    const string Target = "charset output-encoding";
    const string TextConversion = ProfileOpts + " " + Map + " " + Target + " output on-unmappable replacement log csv-log pdf pdf-limit summary-json details no-details anonymous no-anonymous excel-safe no-excel-safe dry-run warnings-as-success no-warnings-as-success";
    const string Conversion = TextConversion + " collision backup no-backup stream no-stream";
    const string FileOptions = " input input-dir input-encoding rerun-failed output-dir overwrite no-overwrite recursive pattern exclude flatten list continue-on-error no-continue-on-error jobs";
    const string ScanOptions = ProfileOpts + " " + Map + " " + Target + " on-unmappable replacement input input-dir input-encoding rerun-failed recursive pattern exclude continue-on-error no-continue-on-error jobs list text text-base64 log csv-log pdf pdf-limit summary-json suggest-map-csv details no-details anonymous no-anonymous excel-safe no-excel-safe warnings-as-success no-warnings-as-success fail-on-changes no-fail-on-changes";

    readonly Dictionary<string, List<string>> data = new Dictionary<string, List<string>>();
    public string Command { get; }
    public string SubCommand { get; }
    public string ArgumentFile { get; }
    public ConversionProfile Profile { get; private set; }
    public List<string> LoadedProfilePaths { get; } = new List<string>();
    public bool DefaultProfileLoaded { get; private set; }

    public bool Has(string name) => data.ContainsKey(name);
    public string[] All(string name) => Has(name) ? data[name].ToArray() : Array.Empty<string>();
    public string Get(string name, string fallback = null) => Has(name) ? data[name][0] : fallback;
    public string TextInput()
    {
        if (Has("text")) return Get("text");
        if (Has("text-base64"))
        {
            try
            {
                byte[] bytes = Convert.FromBase64String(Get("text-base64"));
                return new System.Text.UTF8Encoding(false, true).GetString(bytes);
            }
            catch (Exception ex) when (ex is FormatException || ex is System.Text.DecoderFallbackException)
            {
                throw new ArgumentException("--text-base64 の形式が不正です", ex);
            }
        }
        throw new ArgumentException("--text が必要です");
    }

    public string Need(string name) => Get(name) ?? throw new ArgumentException("--" + name + " が必要です");

    public bool SupportsProfile =>
        Command == "convert" || Command == "convert-text" || Command == "scan" ||
        Command == "validate-map" || Command == "filter-map" || Command == "inspect-char" ||
        Command == "merge-map" || Command == "diff-map" ||
        (Command == "profile" && SubCommand == "show");

    public Arguments(string[] args)
    {
        if (args.Length == 2 && args[0] == "--args-file") ArgumentFile = args[1];
        args = ShellCommand.Expand(args);
        Command = args.Length == 0 || args[0] == "--help" ? "help" : args[0] == "--version" ? "version" : args[0];
        int startIndex = 1;
        if (Command == "profile")
        {
            if (args.Length < 2) throw new ArgumentException("profile のサブコマンド（init / validate / show）を指定してください");
            if (args[1] == "--help") { Command = "help"; return; }
            SubCommand = args[1];
            if (SubCommand != "init" && SubCommand != "validate" && SubCommand != "show")
                throw new ArgumentException("不明な profile サブコマンド: " + SubCommand);
            startIndex = 2;
            if (SubCommand == "validate" && args.Length >= 3 && !args[2].StartsWith("--", StringComparison.Ordinal))
            {
                data["profile-target"] = new List<string> { args[2] };
                startIndex = 3;
            }
        }
        else if (Command == "completion")
        {
            if (args.Length < 2) throw new ArgumentException("completion の対象シェル（powershell / bash / zsh）を指定してください");
            if (args[1] == "--help") { Command = "help"; return; }
            SubCommand = args[1].ToLowerInvariant();
            if (SubCommand != "powershell" && SubCommand != "bash" && SubCommand != "zsh")
                throw new ArgumentException("不明なシェル: " + args[1] + "（powershell / bash / zsh を指定してください）");
            startIndex = 2;
        }
        string allowed = AllowedFor(Command, SubCommand);
        var allowedSet = new HashSet<string>((allowed + " quiet summary verbose").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries));
        var flagSet = new HashSet<string>(Flags.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries));
        for (int i = startIndex; i < args.Length; i++)
        {
            string arg = args[i];
            if (arg == "--help") { Command = "help"; return; }
            if (!arg.StartsWith("--", StringComparison.Ordinal)) throw new ArgumentException("オプション名が必要です");
            string name = arg.Substring(2);
            if (name.Length == 0 || !allowedSet.Contains(name))
                throw new ArgumentException("不明なオプション " + arg);
            if (!Has(name)) data[name] = new List<string>();
            else if (name != "input" && name != "pattern" && name != "exclude" && name != "override") throw new ArgumentException(arg + " 重複");
            if (flagSet.Contains(name)) data[name].Add("true");
            else
            {
                if (++i >= args.Length || (name != "text" && name != "char" && name != "search" && (args[i].Length == 0 || args[i].StartsWith("--", StringComparison.Ordinal))))
                    throw new ArgumentException(arg + " の値が必要です");
                data[name].Add(args[i]);
            }
        }
        int diagCount = (Has("quiet") ? 1 : 0) + (Has("summary") ? 1 : 0) + (Has("verbose") ? 1 : 0);
        if (diagCount > 1 ||
            (Has("profile") && Has("no-profile")) ||
            (Has("map-header") && Has("map-no-header")) ||
            (Has("exclude-self-ref") && Has("keep-self-ref")) ||
            (Has("show-excluded-self-ref") && Has("hide-excluded-self-ref")) ||
            (Has("resolve-chains") && Has("no-resolve-chains")) ||
            (Has("strict") && Has("no-strict")) ||
            (Has("include-common") && Has("no-include-common")) ||
            (Has("output-header") && Has("output-no-header")) ||
            (Has("base-header") && Has("base-no-header")) ||
            (Has("override-header") && Has("override-no-header")) ||
            (Has("old-header") && Has("old-no-header")) ||
            (Has("new-header") && Has("new-no-header")) ||
            (Has("input-encoding") && Has("source-range")) ||
            (Has("text") && Has("text-base64")) ||
            (Has("backup") && Has("no-backup")) ||
            (Has("overwrite") && Has("no-overwrite")) ||
            (Has("continue-on-error") && Has("no-continue-on-error")) ||
            (Has("details") && Has("no-details")) ||
            (Has("anonymous") && Has("no-anonymous")) ||
            (Has("excel-safe") && Has("no-excel-safe")) ||
            (Has("warnings-as-success") && Has("no-warnings-as-success")) ||
            (Has("fail-on-changes") && Has("no-fail-on-changes")) ||
            (Has("stream") && Has("no-stream")) ||
            (Has("rerun-failed") && (Has("input") || Has("input-dir") || Has("text") || Has("text-base64"))) ||
            (Command != "profile" && Has("overwrite") && (Has("output") || Has("output-dir") || Has("collision"))))
            throw new ArgumentException("競合する指定です");
        if (Has("keep-self-ref") && Has("hide-excluded-self-ref"))
            throw new ArgumentException("--hide-excluded-self-ref は --keep-self-ref と併用できません");
        if (Has("diagnostics-kind") && !Has("diagnostics-csv"))
            throw new ArgumentException("--diagnostics-kind は --diagnostics-csv と併用してください");
    }

    internal static string AllowedFor(string command, string subCommand = null) => command switch
    {
        "convert" => Conversion + FileOptions,
        "convert-text" => TextConversion + " text text-base64",
        "scan" => ScanOptions,
        "validate-map" => ProfileOpts + " " + Map + " search diagnostics-csv diagnostics-kind excel-safe no-excel-safe strict no-strict",
        "filter-map" => ProfileOpts + " " + Map + " input-encoding source-range target-range include-common no-include-common sort output output-header output-no-header report excel-safe no-excel-safe dry-run",
        "merge-map" => ProfileOpts + " base base-header base-no-header override override-header override-no-header output output-header output-no-header on-conflict sort dry-run exclude-self-ref keep-self-ref show-excluded-self-ref hide-excluded-self-ref resolve-chains no-resolve-chains",
        "diff-map" => ProfileOpts + " old old-header old-no-header new new-header new-no-header output format excel-safe no-excel-safe exclude-self-ref keep-self-ref show-excluded-self-ref hide-excluded-self-ref resolve-chains no-resolve-chains",
        "inspect-char" => ProfileOpts + " " + Map + " " + Target + " char codepoint",
        "export-charset" => "charset output",
        "export-map" => "output",
        "completion" => "output",
        "profile" => subCommand switch
        {
            "init" => "output minimal overwrite no-overwrite",
            "validate" => "profile",
            "show" => ProfileOpts + " minimal",
            _ => "output minimal overwrite no-overwrite profile no-profile"
        },
        "version" or "help" => "",
        _ => throw new ArgumentException("不明なコマンド。help を参照")
    };

    internal static string[] CompletionCommands() => new[]
    {
        "convert", "convert-text", "scan", "validate-map", "filter-map",
        "merge-map", "diff-map", "inspect-char", "export-map", "export-charset",
        "profile", "completion", "version", "help"
    };

    internal static string[] CompletionOptions(string command)
    {
        var opts = (AllowedFor(command) + " quiet summary verbose help")
            .Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(x => x, StringComparer.Ordinal)
            .Select(x => "--" + x)
            .ToArray();
        return opts;
    }

    public void LoadProfiles(string baseDirectory = null)
    {
        if (!SupportsProfile || Has("no-profile")) return;
        ConversionProfile resolved = null;
        string defaultPath = ConversionProfile.FindDefaultProfilePath(baseDirectory);
        if (defaultPath != null)
        {
            try
            {
                resolved = ConversionProfile.LoadFile(defaultPath);
            }
            catch (ArgumentException ex)
            {
                throw new ArgumentException(
                    "既定プロファイル (" + defaultPath + ") の読込に失敗しました。修正するか --no-profile を指定してください: " + ex.Message, ex);
            }
            DefaultProfileLoaded = true;
            LoadedProfilePaths.Add(defaultPath);
        }
        if (Has("profile"))
        {
            string explicitPath = Path.GetFullPath(Get("profile"));
            resolved = ConversionProfile.LoadFile(explicitPath, resolved);
            LoadedProfilePaths.Add(explicitPath);
        }
        Profile = resolved;
    }

    public bool Bool(string pos, string neg, Func<ConversionProfile, bool> fromProfile, bool builtinDefault)
    {
        if (Has(pos)) return true;
        if (neg != null && Has(neg)) return false;
        return Profile != null ? fromProfile(Profile) : builtinDefault;
    }

    public string Str(string name, Func<ConversionProfile, string> fromProfile, string builtinDefault)
    {
        if (Has(name)) return Get(name);
        return Profile != null ? fromProfile(Profile) : builtinDefault;
    }

    public string DiagnosticsLevel()
    {
        if (Has("verbose")) return "verbose";
        if (Has("summary")) return "summary";
        if (Has("quiet")) return "quiet";
        return Profile != null ? Profile.DiagnosticsLevel : "summary";
    }

    public bool IsQuiet => DiagnosticsLevel() == "quiet";
    public bool IsVerbose => DiagnosticsLevel() == "verbose";
    public bool IsAnonymous => Bool("anonymous", "no-anonymous", p => p.Anonymous, false);
    public bool IsExcelSafe => Bool("excel-safe", "no-excel-safe", p => p.ExcelSafe, false);
    public bool IsDetailed => Bool("details", "no-details", p => p.Detailed, false);
    public bool IsOverwrite => Bool("overwrite", "no-overwrite", p => p.Overwrite, false);
    public bool IsBackup => Bool("backup", "no-backup", p => p.Backup, true);
    public bool IsContinueOnError => Bool("continue-on-error", "no-continue-on-error", p => p.ContinueOnError, false);
    public bool IsWarningsAsSuccess => Bool("warnings-as-success", "no-warnings-as-success", p => p.WarningsAsSuccess, false);
    public bool IsStrict => Bool("strict", "no-strict", p => p.StrictValidate, false);
    public bool IsIncludeCommon => Bool("include-common", "no-include-common", p => p.MapFilterIncludeCommon, false);

    public string MapPath() => Str("map", p => p.Map, "builtin");
    public bool MapHasHeader(bool isBuiltin) => isBuiltin || Bool("map-header", "map-no-header", p => p.MapHasHeader, true);

    public MapLoadOptions MapLoadOptions()
    {
        bool excludeSelf = Bool("exclude-self-ref", "keep-self-ref", p => p.ExcludeSelfRef, true);
        bool resolveChains = Bool("resolve-chains", "no-resolve-chains", p => p.ResolveChains, true);
        bool hideExcluded = Bool("hide-excluded-self-ref", "show-excluded-self-ref", p => p.HideExcludedSelfRef, false);
        if (!excludeSelf && hideExcluded)
            throw new ArgumentException("--hide-excluded-self-ref は --keep-self-ref と併用できません");
        return new MapLoadOptions
        {
            ExcludeSelfReferences = excludeSelf,
            ResolveChains = resolveChains,
            SuppressExcludedSelfReferenceDiagnostics = hideExcluded
        };
    }

    public int Jobs()
    {
        if (!Has("jobs")) return Profile != null ? Profile.Jobs : 1;
        string raw = Get("jobs");
        if (!int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) || n < 1 || n > 64)
            throw new ArgumentException("並列数 --jobs は 1〜64 で指定してください");
        return n;
    }

    public int PdfLimit()
    {
        if (!Has("pdf-limit")) return Profile != null ? Profile.PdfLimit : 500;
        int limit = int.Parse(Get("pdf-limit"), CultureInfo.InvariantCulture);
        if (limit < 0 || limit > 100000) throw new ArgumentException("PDF明細上限 0..100000");
        return limit;
    }

    public HashSet<MapDiagnosticKind> DiagnosticKinds()
    {
        if (Has("diagnostics-kind")) return ParseDiagnosticKinds(Get("diagnostics-kind"));
        if (Has("diagnostics-csv") && Profile != null) return ParseDiagnosticKinds(Profile.DiagnosticsKind);
        return null;
    }

    public static HashSet<MapDiagnosticKind> ParseDiagnosticKinds(string raw)
    {
        if (raw == null) return null;
        var set = new HashSet<MapDiagnosticKind>();
        bool all = false;
        foreach (string part in raw.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries))
        {
            string k = part.Trim().ToLowerInvariant();
            if (k == "all") { all = true; continue; }
            set.Add(k switch
            {
                "error" => MapDiagnosticKind.Error,
                "self-ref" => MapDiagnosticKind.SelfReference,
                "chain" => MapDiagnosticKind.Chain,
                "cycle" => MapDiagnosticKind.Cycle,
                "cycle-entry" => MapDiagnosticKind.CycleEntry,
                "duplicate" => MapDiagnosticKind.Duplicate,
                "outside-0213" => MapDiagnosticKind.TargetOutsideJis0213,
                _ => throw new ArgumentException("診断種別の指定が不正です: " + part)
            });
        }
        if (all) return null;
        if (set.Count == 0) throw new ArgumentException("診断種別の指定が不正です");
        return set;
    }

    public static TextEncoding EncodingOf(string s) => s switch
    {
        "utf8" => TextEncoding.Utf8,
        "utf8-bom" => TextEncoding.Utf8Bom,
        "cp932" => TextEncoding.Cp932,
        _ => throw new ArgumentException("文字コードが不正です")
    };

    public static MapTokenRange RangeOf(string s) => s switch
    {
        "unicode" => MapTokenRange.Unicode,
        "jis0213" => MapTokenRange.JisX0213,
        "jis0208" => MapTokenRange.JisX0208,
        "cp932" => MapTokenRange.Cp932,
        _ => throw new ArgumentException("範囲の指定が不正です")
    };

    public static MapSortOrder SortOf(string s) => s switch
    {
        "preserve" => MapSortOrder.Preserve,
        "conversion" => MapSortOrder.Conversion,
        _ => throw new ArgumentException("並び順の指定が不正です")
    };

    public DegradationOptions Options() => new DegradationOptions
    {
        OutputEncoding = EncodingOf(Str("output-encoding", p => p.OutputEncoding, "utf8-bom")),
        TargetCharacterSet = Str("charset", p => p.Charset, "jis0213") switch
        {
            "jis0208" => CharacterSet.JisX0208,
            "jis0213" => CharacterSet.JisX0213,
            "unicode" => CharacterSet.Unicode,
            _ => throw new ArgumentException("文字集合が不正です")
        },
        UnmappableAction = Str("on-unmappable", p => p.UnmappableAction, "replace") switch
        {
            "replace" => UnmappableCharacterAction.Replace,
            "abort" => UnmappableCharacterAction.Abort,
            "remove" => UnmappableCharacterAction.Remove,
            _ => throw new ArgumentException("縮退不能時の指定が不正です")
        },
        ReplacementCharacter = Str("replacement", p => p.Replacement, "〓")
    };
}
