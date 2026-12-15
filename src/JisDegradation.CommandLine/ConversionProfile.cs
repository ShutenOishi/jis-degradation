using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using JisDegradation.Core;

namespace JisDegradation.CommandLine;

/// <summary>GUI と CLI で共通利用できる変換・マップ設定プロファイル（JSON 形式、version 2）。</summary>
public sealed class ConversionProfile
{
    /// <summary>現行のプロファイル形式バージョン。</summary>
    public const int CurrentVersion = 2;

    /// <summary>EXE と同階層から自動読込する既定プロファイルのファイル名。</summary>
    public const string DefaultFileName = "JisDegradation.profile.json";

    /// <summary>プロファイルファイルの最大許容サイズ（1 MiB）。</summary>
    public const long MaxFileBytes = 1024 * 1024;

    public int Version { get; set; } = CurrentVersion;
    public string InputEncoding { get; set; } = "utf8";
    public string OutputEncoding { get; set; } = "utf8-bom";
    public string Charset { get; set; } = "jis0213";
    public string UnmappableAction { get; set; } = "replace";
    public string Replacement { get; set; } = "〓";
    public bool Overwrite { get; set; }
    public bool Backup { get; set; } = true;
    public bool ContinueOnError { get; set; }
    public string Collision { get; set; } = "fail";
    public int Jobs { get; set; } = 1;
    public int PdfLimit { get; set; } = 500;
    public bool Detailed { get; set; }
    public bool Anonymous { get; set; }
    public bool ExcelSafe { get; set; }
    public string DiagnosticsLevel { get; set; } = "summary";
    public bool WarningsAsSuccess { get; set; }
    public string Map { get; set; } = "builtin";
    public bool MapHasHeader { get; set; } = true;
    public bool ExcludeSelfRef { get; set; } = true;
    public bool HideExcludedSelfRef { get; set; }
    public bool ResolveChains { get; set; } = true;
    public bool StrictValidate { get; set; }
    public string DiagnosticsKind { get; set; } = "all";
    public string MapFilterSourceRange { get; set; } = "unicode";
    public string MapFilterTargetRange { get; set; } = "unicode";
    public bool MapFilterIncludeCommon { get; set; }
    public string MapFilterSort { get; set; } = "preserve";

    /// <summary>内蔵マップ（builtin）を使用するか。</summary>
    public bool IsBuiltinMap => string.Equals(Map, "builtin", StringComparison.Ordinal);

    /// <summary>このプロファイルの複製を返す。</summary>
    public ConversionProfile Clone() => new ConversionProfile
    {
        Version = Version,
        InputEncoding = InputEncoding,
        OutputEncoding = OutputEncoding,
        Charset = Charset,
        UnmappableAction = UnmappableAction,
        Replacement = Replacement,
        Overwrite = Overwrite,
        Backup = Backup,
        ContinueOnError = ContinueOnError,
        Collision = Collision,
        Jobs = Jobs,
        PdfLimit = PdfLimit,
        Detailed = Detailed,
        Anonymous = Anonymous,
        ExcelSafe = ExcelSafe,
        DiagnosticsLevel = DiagnosticsLevel,
        WarningsAsSuccess = WarningsAsSuccess,
        Map = Map,
        MapHasHeader = MapHasHeader,
        ExcludeSelfRef = ExcludeSelfRef,
        HideExcludedSelfRef = HideExcludedSelfRef,
        ResolveChains = ResolveChains,
        StrictValidate = StrictValidate,
        DiagnosticsKind = DiagnosticsKind,
        MapFilterSourceRange = MapFilterSourceRange,
        MapFilterTargetRange = MapFilterTargetRange,
        MapFilterIncludeCommon = MapFilterIncludeCommon,
        MapFilterSort = MapFilterSort
    };

    /// <summary>EXE と同階層の既定プロファイルが存在すればそのフルパスを返す。存在しなければ null。</summary>
    public static string FindDefaultProfilePath(string baseDirectory = null)
    {
        string dir = string.IsNullOrEmpty(baseDirectory) ? AppContext.BaseDirectory : baseDirectory;
        if (string.IsNullOrEmpty(dir)) return null;
        string candidate = Path.Combine(dir, DefaultFileName);
        return File.Exists(candidate) ? Path.GetFullPath(candidate) : null;
    }

    /// <summary>ファイルからプロファイルを読み込んで検証する。相対 map パスはプロファイル配置ディレクトリ基準で解決する。</summary>
    public static ConversionProfile LoadFile(string path, ConversionProfile baseProfile = null)
    {
        if (string.IsNullOrWhiteSpace(path))
            throw new ArgumentException("プロファイルのパスを指定してください");
        string fullPath = Path.GetFullPath(path);
        string safe = BatchPlanner.Safe(fullPath);
        if (!File.Exists(safe))
            throw new ArgumentException("プロファイルファイルが見つかりません: " + fullPath);
        string json;
        try
        {
            using var stream = File.OpenRead(safe);
            if (stream.Length > MaxFileBytes)
                throw new ArgumentException("プロファイルファイルが大きすぎます（上限 1 MiB）: " + fullPath);
            using var reader = new StreamReader(stream, new UTF8Encoding(false, true), detectEncodingFromByteOrderMarks: true);
            json = reader.ReadToEnd();
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is DecoderFallbackException)
        {
            throw new ArgumentException("プロファイル読込失敗 (" + fullPath + "): " + ex.Message, ex);
        }
        try
        {
            return Parse(json, baseProfile, Path.GetDirectoryName(fullPath));
        }
        catch (ArgumentException ex)
        {
            throw new ArgumentException("プロファイル不正 (" + fullPath + "): " + ex.Message, ex);
        }
    }

    /// <summary>妥当性を検証し、不正があれば ArgumentException を投げる。</summary>
    public void Validate()
    {
        if (Version != CurrentVersion)
            throw new ArgumentException("未対応のプロファイル形式バージョンです: " + Version + "（対応: " + CurrentVersion + "。旧 v1 形式は map 統一の v2 形式へ移行してください）");
        RequireIn(InputEncoding, "inputEncoding", "utf8", "utf8-bom", "cp932");
        RequireIn(OutputEncoding, "outputEncoding", "utf8", "utf8-bom", "cp932");
        RequireIn(Charset, "charset", "jis0213", "jis0208", "unicode");
        RequireIn(UnmappableAction, "unmappableAction", "replace", "abort", "remove");
        if (string.IsNullOrEmpty(Replacement) || Replacement.IndexOf('\0') >= 0 || !CharacterSetValidator.IsToken(Replacement))
            throw new ArgumentException("replacement は 1 文字（単一スカラーまたは JIS X 0213 複合文字）にしてください");
        RequireIn(Collision, "collision", "fail", "skip", "replace");
        if (Jobs < 1 || Jobs > 64)
            throw new ArgumentException("jobs は 1〜64 の範囲で指定してください: " + Jobs);
        if (PdfLimit < 0 || PdfLimit > 100000)
            throw new ArgumentException("pdfLimit は 0〜100000 の範囲で指定してください: " + PdfLimit);
        RequireIn(DiagnosticsLevel, "diagnosticsLevel", "verbose", "summary", "quiet");
        if (string.IsNullOrWhiteSpace(Map) || Map.IndexOfAny(new[] { '\0', '\r', '\n' }) >= 0)
            throw new ArgumentException("map は \"builtin\" または有効な CSV パスを指定してください");
        if (!ExcludeSelfRef && HideExcludedSelfRef)
            throw new ArgumentException("excludeSelfRef が false のとき hideExcludedSelfRef は true にできません");
        if (string.IsNullOrWhiteSpace(DiagnosticsKind))
            throw new ArgumentException("diagnosticsKind が空です");
        Arguments.ParseDiagnosticKinds(DiagnosticsKind);
        RequireIn(MapFilterSourceRange, "mapFilterSourceRange", "unicode", "jis0213", "jis0208", "cp932");
        RequireIn(MapFilterTargetRange, "mapFilterTargetRange", "unicode", "jis0213", "jis0208", "cp932");
        RequireIn(MapFilterSort, "mapFilterSort", "preserve", "conversion");
    }

    private static void RequireIn(string value, string name, params string[] allowed)
    {
        if (value != null)
        {
            foreach (string candidate in allowed)
                if (value == candidate) return;
        }
        throw new ArgumentException(name + " の値が不正です: " + (value ?? "(null)") + "（許可: " + string.Join(", ", allowed) + "）");
    }

    /// <summary>整形済み JSON 文字列へシリアライズする。compact=true の場合は既定値と異なる項目のみ出力する。</summary>
    public string ToJson(bool compact = false)
    {
        Validate();
        var def = new ConversionProfile();
        var items = new List<(string Key, Action<StringBuilder> Write)>();
        void AddInt(string k, int v, int dv, bool force = false) { if (force || !compact || v != dv) items.Add((k, sb => sb.Append(v.ToString(CultureInfo.InvariantCulture)))); }
        void AddStr(string k, string v, string dv) { if (!compact || v != dv) items.Add((k, sb => AppendJsonString(sb, v ?? ""))); }
        void AddBool(string k, bool v, bool dv) { if (!compact || v != dv) items.Add((k, sb => sb.Append(v ? "true" : "false"))); }

        AddInt("version", Version, def.Version, force: true);
        AddStr("inputEncoding", InputEncoding, def.InputEncoding);
        AddStr("outputEncoding", OutputEncoding, def.OutputEncoding);
        AddStr("charset", Charset, def.Charset);
        AddStr("unmappableAction", UnmappableAction, def.UnmappableAction);
        AddStr("replacement", Replacement, def.Replacement);
        AddBool("overwrite", Overwrite, def.Overwrite);
        AddBool("backup", Backup, def.Backup);
        AddBool("continueOnError", ContinueOnError, def.ContinueOnError);
        AddStr("collision", Collision, def.Collision);
        AddInt("jobs", Jobs, def.Jobs);
        AddInt("pdfLimit", PdfLimit, def.PdfLimit);
        AddBool("detailed", Detailed, def.Detailed);
        AddBool("anonymous", Anonymous, def.Anonymous);
        AddBool("excelSafe", ExcelSafe, def.ExcelSafe);
        AddStr("diagnosticsLevel", DiagnosticsLevel, def.DiagnosticsLevel);
        AddBool("warningsAsSuccess", WarningsAsSuccess, def.WarningsAsSuccess);
        AddStr("map", Map, def.Map);
        AddBool("mapHasHeader", MapHasHeader, def.MapHasHeader);
        AddBool("excludeSelfRef", ExcludeSelfRef, def.ExcludeSelfRef);
        AddBool("hideExcludedSelfRef", HideExcludedSelfRef, def.HideExcludedSelfRef);
        AddBool("resolveChains", ResolveChains, def.ResolveChains);
        AddBool("strictValidate", StrictValidate, def.StrictValidate);
        AddStr("diagnosticsKind", DiagnosticsKind, def.DiagnosticsKind);
        AddStr("mapFilterSourceRange", MapFilterSourceRange, def.MapFilterSourceRange);
        AddStr("mapFilterTargetRange", MapFilterTargetRange, def.MapFilterTargetRange);
        AddBool("mapFilterIncludeCommon", MapFilterIncludeCommon, def.MapFilterIncludeCommon);
        AddStr("mapFilterSort", MapFilterSort, def.MapFilterSort);

        var sb = new StringBuilder();
        sb.Append("{\r\n");
        for (int idx = 0; idx < items.Count; idx++)
        {
            sb.Append("  \"").Append(items[idx].Key).Append("\": ");
            items[idx].Write(sb);
            sb.Append(idx + 1 < items.Count ? ",\r\n" : "\r\n");
        }
        sb.Append("}\r\n");
        return sb.ToString();
    }

    /// <summary>JSON 文字列を読み込んで検証する。baseProfile 指定時は省略キーを baseProfile から継承する。</summary>
    public static ConversionProfile Parse(string json, ConversionProfile baseProfile = null, string baseDirectory = null)
    {
        if (string.IsNullOrWhiteSpace(json))
            throw new ArgumentException("プロファイル JSON が空です");
        var parser = new JsonObjectParser(json);
        Dictionary<string, object> obj = parser.ParseRootObject();
        if (!obj.ContainsKey("version"))
            throw new ArgumentException("プロファイルに version がありません");
        var p = baseProfile != null ? baseProfile.Clone() : new ConversionProfile();
        bool mapExplicit = false;
        foreach (var kv in obj)
        {
            switch (kv.Key)
            {
                case "version": p.Version = ExpectInt(kv.Key, kv.Value); break;
                case "inputEncoding": p.InputEncoding = ExpectStr(kv.Key, kv.Value); break;
                case "outputEncoding": p.OutputEncoding = ExpectStr(kv.Key, kv.Value); break;
                case "charset": p.Charset = ExpectStr(kv.Key, kv.Value); break;
                case "unmappableAction": p.UnmappableAction = ExpectStr(kv.Key, kv.Value); break;
                case "replacement": p.Replacement = ExpectStr(kv.Key, kv.Value); break;
                case "overwrite": p.Overwrite = ExpectBool(kv.Key, kv.Value); break;
                case "backup": p.Backup = ExpectBool(kv.Key, kv.Value); break;
                case "continueOnError": p.ContinueOnError = ExpectBool(kv.Key, kv.Value); break;
                case "collision": p.Collision = ExpectStr(kv.Key, kv.Value); break;
                case "jobs": p.Jobs = ExpectInt(kv.Key, kv.Value); break;
                case "pdfLimit": p.PdfLimit = ExpectInt(kv.Key, kv.Value); break;
                case "detailed": p.Detailed = ExpectBool(kv.Key, kv.Value); break;
                case "anonymous": p.Anonymous = ExpectBool(kv.Key, kv.Value); break;
                case "excelSafe": p.ExcelSafe = ExpectBool(kv.Key, kv.Value); break;
                case "diagnosticsLevel": p.DiagnosticsLevel = ExpectStr(kv.Key, kv.Value); break;
                case "warningsAsSuccess": p.WarningsAsSuccess = ExpectBool(kv.Key, kv.Value); break;
                case "map": p.Map = ExpectStr(kv.Key, kv.Value); mapExplicit = true; break;
                case "mapHasHeader": p.MapHasHeader = ExpectBool(kv.Key, kv.Value); break;
                case "excludeSelfRef": p.ExcludeSelfRef = ExpectBool(kv.Key, kv.Value); break;
                case "hideExcludedSelfRef": p.HideExcludedSelfRef = ExpectBool(kv.Key, kv.Value); break;
                case "resolveChains": p.ResolveChains = ExpectBool(kv.Key, kv.Value); break;
                case "strictValidate": p.StrictValidate = ExpectBool(kv.Key, kv.Value); break;
                case "diagnosticsKind": p.DiagnosticsKind = ExpectStr(kv.Key, kv.Value); break;
                case "mapFilterSourceRange": p.MapFilterSourceRange = ExpectStr(kv.Key, kv.Value); break;
                case "mapFilterTargetRange": p.MapFilterTargetRange = ExpectStr(kv.Key, kv.Value); break;
                case "mapFilterIncludeCommon": p.MapFilterIncludeCommon = ExpectBool(kv.Key, kv.Value); break;
                case "mapFilterSort": p.MapFilterSort = ExpectStr(kv.Key, kv.Value); break;
                default:
                    throw new ArgumentException("未知のキーが含まれています: " + kv.Key);
            }
        }
        if (mapExplicit && !string.IsNullOrWhiteSpace(p.Map) && !p.IsBuiltinMap &&
            !string.IsNullOrEmpty(baseDirectory) && !Path.IsPathRooted(p.Map))
        {
            p.Map = Path.GetFullPath(Path.Combine(baseDirectory, p.Map));
        }
        p.Validate();
        return p;
    }

    /// <summary>変更される項目の差分一覧を日本語で返す。</summary>
    public static IReadOnlyList<string> DescribeChanges(ConversionProfile before, ConversionProfile after)
    {
        if (before == null) throw new ArgumentNullException(nameof(before));
        if (after == null) throw new ArgumentNullException(nameof(after));
        var list = new List<string>();
        void Diff(string label, string a, string b)
        {
            if (a != b) list.Add(label + ": " + a + " → " + b);
        }
        string BoolText(bool v) => v ? "ON" : "OFF";
        Diff("入力符号化", before.InputEncoding, after.InputEncoding);
        Diff("出力符号化", before.OutputEncoding, after.OutputEncoding);
        Diff("出力文字集合", before.Charset, after.Charset);
        Diff("縮退不能時", before.UnmappableAction, after.UnmappableAction);
        Diff("代替文字", before.Replacement, after.Replacement);
        Diff("元ファイルを上書き", BoolText(before.Overwrite), BoolText(after.Overwrite));
        Diff("バックアップ作成", BoolText(before.Backup), BoolText(after.Backup));
        Diff("エラー後も続行", BoolText(before.ContinueOnError), BoolText(after.ContinueOnError));
        Diff("同名衝突時", before.Collision, after.Collision);
        Diff("並列実行数", before.Jobs.ToString(CultureInfo.InvariantCulture), after.Jobs.ToString(CultureInfo.InvariantCulture));
        Diff("PDF 明細上限", before.PdfLimit.ToString(CultureInfo.InvariantCulture), after.PdfLimit.ToString(CultureInfo.InvariantCulture));
        Diff("詳細ログ", BoolText(before.Detailed), BoolText(after.Detailed));
        Diff("パス匿名化", BoolText(before.Anonymous), BoolText(after.Anonymous));
        Diff("Excel 向け CSV 安全化", BoolText(before.ExcelSafe), BoolText(after.ExcelSafe));
        Diff("処理結果の表示", before.DiagnosticsLevel, after.DiagnosticsLevel);
        Diff("警告でも終了コード 0", BoolText(before.WarningsAsSuccess), BoolText(after.WarningsAsSuccess));
        Diff("マップ", before.Map, after.Map);
        Diff("ヘッダーあり", BoolText(before.MapHasHeader), BoolText(after.MapHasHeader));
        Diff("自己参照を除外する", BoolText(before.ExcludeSelfRef), BoolText(after.ExcludeSelfRef));
        Diff("除外自己参照の診断を抑止", BoolText(before.HideExcludedSelfRef), BoolText(after.HideExcludedSelfRef));
        Diff("非循環連鎖を解決する", BoolText(before.ResolveChains), BoolText(after.ResolveChains));
        Diff("警告もエラー扱い (--strict)", BoolText(before.StrictValidate), BoolText(after.StrictValidate));
        Diff("診断出力の種別", before.DiagnosticsKind, after.DiagnosticsKind);
        Diff("絞り込み縮退元範囲", before.MapFilterSourceRange, after.MapFilterSourceRange);
        Diff("絞り込み縮退先範囲", before.MapFilterTargetRange, after.MapFilterTargetRange);
        Diff("絞り込み共通許容を含める", BoolText(before.MapFilterIncludeCommon), BoolText(after.MapFilterIncludeCommon));
        Diff("絞り込み出力並び順", before.MapFilterSort, after.MapFilterSort);
        return list.AsReadOnly();
    }

    /// <summary>変更される項目の差分をタブ別グループ付きで整形して返す（U6）。</summary>
    public static string FormatGroupedChanges(ConversionProfile before, ConversionProfile after, out int changedCount, out int unchangedCount)
    {
        if (before == null) throw new ArgumentNullException(nameof(before));
        if (after == null) throw new ArgumentNullException(nameof(after));
        var conv = new List<string>();
        var map = new List<string>();
        int unchanged = 0;
        void Diff(List<string> group, string label, string a, string b)
        {
            if (a != b) group.Add("  • " + label + ": " + a + " → " + b);
            else unchanged++;
        }
        string BoolText(bool v) => v ? "ON" : "OFF";
        Diff(conv, "入力符号化", before.InputEncoding, after.InputEncoding);
        Diff(conv, "出力符号化", before.OutputEncoding, after.OutputEncoding);
        Diff(conv, "出力文字集合", before.Charset, after.Charset);
        Diff(conv, "縮退不能時", before.UnmappableAction, after.UnmappableAction);
        Diff(conv, "代替文字", before.Replacement, after.Replacement);
        Diff(conv, "元ファイルを上書き", BoolText(before.Overwrite), BoolText(after.Overwrite));
        Diff(conv, "バックアップ作成", BoolText(before.Backup), BoolText(after.Backup));
        Diff(conv, "エラー後も続行", BoolText(before.ContinueOnError), BoolText(after.ContinueOnError));
        Diff(conv, "同名衝突時", before.Collision, after.Collision);
        Diff(conv, "並列実行数", before.Jobs.ToString(CultureInfo.InvariantCulture), after.Jobs.ToString(CultureInfo.InvariantCulture));
        Diff(conv, "PDF 明細上限", before.PdfLimit.ToString(CultureInfo.InvariantCulture), after.PdfLimit.ToString(CultureInfo.InvariantCulture));
        Diff(conv, "詳細ログ", BoolText(before.Detailed), BoolText(after.Detailed));
        Diff(conv, "パス匿名化", BoolText(before.Anonymous), BoolText(after.Anonymous));
        Diff(conv, "Excel 向け CSV 安全化", BoolText(before.ExcelSafe), BoolText(after.ExcelSafe));
        Diff(conv, "処理結果の表示", before.DiagnosticsLevel, after.DiagnosticsLevel);
        Diff(conv, "警告でも終了コード 0", BoolText(before.WarningsAsSuccess), BoolText(after.WarningsAsSuccess));
        Diff(map, "マップ", before.Map, after.Map);
        Diff(map, "ヘッダーあり", BoolText(before.MapHasHeader), BoolText(after.MapHasHeader));
        Diff(map, "自己参照を除外する", BoolText(before.ExcludeSelfRef), BoolText(after.ExcludeSelfRef));
        Diff(map, "除外自己参照の診断を抑止", BoolText(before.HideExcludedSelfRef), BoolText(after.HideExcludedSelfRef));
        Diff(map, "非循環連鎖を解決する", BoolText(before.ResolveChains), BoolText(after.ResolveChains));
        Diff(map, "警告もエラー扱い (--strict)", BoolText(before.StrictValidate), BoolText(after.StrictValidate));
        Diff(map, "診断出力の種別", before.DiagnosticsKind, after.DiagnosticsKind);
        Diff(map, "絞り込み縮退元範囲", before.MapFilterSourceRange, after.MapFilterSourceRange);
        Diff(map, "絞り込み縮退先範囲", before.MapFilterTargetRange, after.MapFilterTargetRange);
        Diff(map, "絞り込み共通許容を含める", BoolText(before.MapFilterIncludeCommon), BoolText(after.MapFilterIncludeCommon));
        Diff(map, "絞り込み出力並び順", before.MapFilterSort, after.MapFilterSort);

        changedCount = conv.Count + map.Count;
        unchangedCount = unchanged;
        var sb = new StringBuilder();
        sb.Append("変更: ").Append(changedCount).Append("件 / 維持: ").Append(unchangedCount).Append("件");
        if (conv.Count > 0)
        {
            sb.AppendLine().AppendLine().Append("[変換設定]");
            foreach (string line in conv) sb.AppendLine().Append(line);
        }
        if (map.Count > 0)
        {
            sb.AppendLine().AppendLine().Append("[マップ設定]");
            foreach (string line in map) sb.AppendLine().Append(line);
        }
        return sb.ToString();
    }

    private static string ExpectStr(string key, object value) =>
        value is string s ? s : throw new ArgumentException(key + " は文字列である必要があります");

    private static bool ExpectBool(string key, object value) =>
        value is bool b ? b : throw new ArgumentException(key + " は真偽値 (true/false) である必要があります");

    private static int ExpectInt(string key, object value) =>
        value is int n ? n : throw new ArgumentException(key + " は整数である必要があります");

    private static void AppendJsonString(StringBuilder sb, string value)
    {
        sb.Append('"');
        foreach (char c in value)
        {
            switch (c)
            {
                case '"': sb.Append("\\\""); break;
                case '\\': sb.Append("\\\\"); break;
                case '\b': sb.Append("\\b"); break;
                case '\f': sb.Append("\\f"); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '\t': sb.Append("\\t"); break;
                default:
                    if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                    else sb.Append(c);
                    break;
            }
        }
        sb.Append('"');
    }

    private sealed class JsonObjectParser
    {
        private readonly string s;
        private int i;

        public JsonObjectParser(string json)
        {
            s = json.Length > 0 && json[0] == '\uFEFF' ? json.Substring(1) : json;
        }

        public Dictionary<string, object> ParseRootObject()
        {
            SkipWs();
            if (i >= s.Length || s[i] != '{')
                throw new ArgumentException("JSON の先頭がオブジェクト '{' ではありません");
            i++;
            var dict = new Dictionary<string, object>(StringComparer.Ordinal);
            SkipWs();
            if (i < s.Length && s[i] == '}')
            {
                i++;
                EnsureEnd();
                return dict;
            }
            while (true)
            {
                SkipWs();
                string key = ReadString();
                if (dict.ContainsKey(key))
                    throw new ArgumentException("JSON に重複キーがあります: " + key);
                SkipWs();
                Expect(':');
                SkipWs();
                object value = ReadScalarValue();
                dict.Add(key, value);
                SkipWs();
                if (i >= s.Length) throw new ArgumentException("JSON オブジェクトが閉じていません");
                if (s[i] == ',') { i++; continue; }
                if (s[i] == '}') { i++; break; }
                throw new ArgumentException("JSON 構文エラー（位置 " + i + "）");
            }
            EnsureEnd();
            return dict;
        }

        private void EnsureEnd()
        {
            SkipWs();
            if (i != s.Length) throw new ArgumentException("JSON の末尾に余分な文字があります（位置 " + i + "）");
        }

        private void SkipWs()
        {
            while (i < s.Length && (s[i] == ' ' || s[i] == '\t' || s[i] == '\r' || s[i] == '\n')) i++;
        }

        private void Expect(char c)
        {
            if (i >= s.Length || s[i] != c)
                throw new ArgumentException("JSON 構文エラー（'" + c + "' が必要です。位置 " + i + "）");
            i++;
        }

        private object ReadScalarValue()
        {
            if (i >= s.Length) throw new ArgumentException("JSON 値が途中で終了しました");
            char c = s[i];
            if (c == '"') return ReadString();
            if (c == 't' && MatchLiteral("true")) return true;
            if (c == 'f' && MatchLiteral("false")) return false;
            if (c == 'n' && MatchLiteral("null")) return null;
            if (c == '-' || (c >= '0' && c <= '9')) return ReadInt();
            throw new ArgumentException("JSON 値が不正です（位置 " + i + "）");
        }

        private bool MatchLiteral(string literal)
        {
            if (i + literal.Length > s.Length) return false;
            for (int k = 0; k < literal.Length; k++)
                if (s[i + k] != literal[k]) return false;
            i += literal.Length;
            return true;
        }

        private int ReadInt()
        {
            int start = i;
            if (s[i] == '-') i++;
            int digitsStart = i;
            while (i < s.Length && s[i] >= '0' && s[i] <= '9') i++;
            if (i == digitsStart) throw new ArgumentException("JSON 数値が不正です（位置 " + start + "）");
            if (i < s.Length && (s[i] == '.' || s[i] == 'e' || s[i] == 'E'))
                throw new ArgumentException("JSON 数値は整数で指定してください（位置 " + start + "）");
            string token = s.Substring(start, i - start);
            if ((token.Length > 1 && token[0] == '0') || (token.Length > 2 && token[0] == '-' && token[1] == '0'))
                throw new ArgumentException("JSON 数値の先頭 0 は不正です（位置 " + start + "）");
            if (!int.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value))
                throw new ArgumentException("JSON 整数が範囲外です: " + token);
            return value;
        }

        private string ReadString()
        {
            Expect('"');
            var sb = new StringBuilder();
            while (i < s.Length)
            {
                char c = s[i++];
                if (c == '"') return sb.ToString();
                if (c < 0x20) throw new ArgumentException("JSON 文字列に未エスケープ制御文字があります");
                if (c == '\\')
                {
                    if (i >= s.Length) throw new ArgumentException("JSON エスケープが途中で終了しました");
                    char e = s[i++];
                    switch (e)
                    {
                        case '"': sb.Append('"'); break;
                        case '\\': sb.Append('\\'); break;
                        case '/': sb.Append('/'); break;
                        case 'b': sb.Append('\b'); break;
                        case 'f': sb.Append('\f'); break;
                        case 'n': sb.Append('\n'); break;
                        case 'r': sb.Append('\r'); break;
                        case 't': sb.Append('\t'); break;
                        case 'u':
                            if (i + 4 > s.Length) throw new ArgumentException("JSON \\u エスケープが途中で終了しました");
                            string hex = s.Substring(i, 4);
                            if (!int.TryParse(hex, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int code))
                                throw new ArgumentException("JSON \\u エスケープが不正です: \\u" + hex);
                            sb.Append((char)code);
                            i += 4;
                            break;
                        default:
                            throw new ArgumentException("JSON エスケープが不正です: \\" + e);
                    }
                }
                else
                {
                    sb.Append(c);
                }
            }
            throw new ArgumentException("JSON 文字列が閉じていません");
        }
    }
}
