using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using JisDegradation.CommandLine;
using JisDegradation.Core;

namespace JisDegradation.App
{
    public sealed partial class MainForm
    {
        private CancellationTokenSource cancel;
        private bool closeRequested;
        private byte[] outputBytes;
        private string command;
        private int lastInputTab;

        private static string Required(string value, string key)
        {
            if (string.IsNullOrWhiteSpace(value))
                throw new ArgumentException(S(key) + " — " + S("Required"));
            return value;
        }

        private static string RequiredPath(TextBox box) => Path.GetFullPath(Required(box.Text, box.Name));

        private void AddMap(List<string> args, ConversionProfile baseProfile = null)
        {
            string mapValue = external.Checked ? RequiredPath(mapFile) : "builtin";
            if (baseProfile == null || !string.Equals(mapValue, baseProfile.Map, StringComparison.Ordinal))
            {
                args.Add("--map");
                args.Add(mapValue);
            }
            if (external.Checked && (baseProfile == null || header.Checked != baseProfile.MapHasHeader))
                args.Add(header.Checked ? "--map-header" : "--map-no-header");
            if (baseProfile == null)
            {
                if (!excludeSelfRef.Checked) args.Add("--keep-self-ref");
                else if (hideExcludedSelfRef.Checked) args.Add("--hide-excluded-self-ref");
                if (!resolveChains.Checked) args.Add("--no-resolve-chains");
            }
            else
            {
                if (excludeSelfRef.Checked != baseProfile.ExcludeSelfRef)
                    args.Add(excludeSelfRef.Checked ? "--exclude-self-ref" : "--keep-self-ref");
                bool effHide = excludeSelfRef.Checked && hideExcludedSelfRef.Checked;
                if (effHide != baseProfile.HideExcludedSelfRef)
                    args.Add(effHide ? "--hide-excluded-self-ref" : "--show-excluded-self-ref");
                if (resolveChains.Checked != baseProfile.ResolveChains)
                    args.Add(resolveChains.Checked ? "--resolve-chains" : "--no-resolve-chains");
            }
        }

        private static void AddFlag(List<string> args, bool current, bool? baseValue, string posFlag, string negFlag, bool builtinDefault = false)
        {
            if (baseValue.HasValue)
            {
                if (current != baseValue.Value) args.Add(current ? posFlag : negFlag);
            }
            else if (current != builtinDefault)
            {
                args.Add(current ? posFlag : negFlag);
            }
        }

        // The preview and the worker always receive the same vector. Shell-specific
        // presentation is isolated in ShellCommand.
        private string[] ConversionArgs(int target, bool test, bool list = false, ConversionProfile baseProfile = null, string profilePath = null, bool isolateFromDefaultProfile = false, bool useRerunFailed = false)
        {
            var a = new List<string>();
            if (target == 0) a.AddRange(new[] { "convert-text", "--text", source.Text });
            else
            {
                a.Add("convert");
                if (target == 1)
                {
                    Required(files.Text, "Inputs");
                    if (useRerunFailed && !string.IsNullOrEmpty(lastFailedSummaryPath) && File.Exists(lastFailedSummaryPath))
                    {
                        a.AddRange(new[] { "--rerun-failed", lastFailedSummaryPath });
                    }
                    else
                    {
                        foreach (string path in files.Lines.Where(x => !string.IsNullOrWhiteSpace(x)))
                            a.AddRange(new[] { "--input", Path.GetFullPath(path) });
                    }
                }
                else
                {
                    a.AddRange(new[] { "--input-dir", RequiredPath(inputFolder) });
                    if (recurse.Checked) a.Add("--recursive");
                    if (flatten.Checked) a.Add("--flatten");
                    foreach (string pattern in patterns.Lines.Where(x => !string.IsNullOrWhiteSpace(x)))
                        a.AddRange(new[] { "--pattern", pattern });
                    foreach (string pattern in excludes.Lines.Where(x => !string.IsNullOrWhiteSpace(x)))
                        a.AddRange(new[] { "--exclude", pattern });
                }
                if (overwrite.Checked)
                {
                    if (baseProfile == null || !baseProfile.Overwrite) a.Add("--overwrite");
                }
                else
                {
                    if (baseProfile != null && baseProfile.Overwrite) a.Add("--no-overwrite");
                    a.AddRange(new[] { "--output-dir", RequiredPath(target == 1 ? destination : outputFolder) });
                    string col = new[] { "fail", "skip", "replace" }[collision.SelectedIndex];
                    if (baseProfile == null || col != baseProfile.Collision)
                        a.AddRange(new[] { "--collision", col });
                }
                if (overwrite.Checked || collision.SelectedIndex == 2)
                {
                    if (baseProfile == null || backup.Checked != baseProfile.Backup)
                        a.Add(backup.Checked ? "--backup" : "--no-backup");
                }
                AddFlag(a, keepGoing.Checked, baseProfile?.ContinueOnError, "--continue-on-error", "--no-continue-on-error");
                int jobCount = (int)jobs.Value;
                if (baseProfile == null ? jobCount > 1 : jobCount != baseProfile.Jobs)
                    a.AddRange(new[] { "--jobs", jobCount.ToString(CultureInfo.InvariantCulture) });
                if (baseProfile == null || input.Text != baseProfile.InputEncoding)
                    a.AddRange(new[] { "--input-encoding", input.Text });
                if (list) a.Add("--list");
            }
            if (profilePath != null) a.AddRange(new[] { "--profile", profilePath });
            else if (isolateFromDefaultProfile) a.Add("--no-profile");
            if (baseProfile == null || set.Text != baseProfile.Charset)
                a.AddRange(new[] { "--charset", set.Text });
            if (baseProfile == null || output.Text != baseProfile.OutputEncoding)
                a.AddRange(new[] { "--output-encoding", output.Text });
            AddMap(a, baseProfile);
            string act = new[] { "replace", "abort", "remove" }[action.SelectedIndex];
            if (baseProfile == null || act != baseProfile.UnmappableAction)
                a.AddRange(new[] { "--on-unmappable", act });
            if (action.SelectedIndex == 0 && (baseProfile == null || replacement.Text != baseProfile.Replacement))
                a.AddRange(new[] { "--replacement", replacement.Text });
            if (!string.IsNullOrWhiteSpace(log.Text)) a.AddRange(new[] { "--log", RequiredPath(log) });
            if (!string.IsNullOrWhiteSpace(csv.Text)) a.AddRange(new[] { "--csv-log", RequiredPath(csv) });
            if (!string.IsNullOrWhiteSpace(pdf.Text))
            {
                a.AddRange(new[] { "--pdf", RequiredPath(pdf) });
                int pdfLim = (int)limit.Value;
                if (baseProfile == null || pdfLim != baseProfile.PdfLimit)
                    a.AddRange(new[] { "--pdf-limit", pdfLim.ToString(CultureInfo.InvariantCulture) });
            }
            AddFlag(a, detailed.Checked, baseProfile?.Detailed, "--details", "--no-details");
            AddFlag(a, anonymous.Checked, baseProfile?.Anonymous, "--anonymous", "--no-anonymous");
            AddFlag(a, excel.Checked, baseProfile?.ExcelSafe, "--excel-safe", "--no-excel-safe");
            if (test) a.Add("--dry-run");
            string diagLvl = new[] { "verbose", "summary", "quiet" }[diagnostics.SelectedIndex];
            if (baseProfile == null)
            {
                if (diagLvl == "verbose") a.Add("--verbose");
                else if (diagLvl == "quiet") a.Add("--quiet");
            }
            else if (diagLvl != baseProfile.DiagnosticsLevel)
            {
                a.Add("--" + diagLvl);
            }
            AddFlag(a, warningsOk.Checked, baseProfile?.WarningsAsSuccess, "--warnings-as-success", "--no-warnings-as-success");
            return a.ToArray();
        }

        private string[] ScanArgs(int inputSource, ConversionProfile baseProfile = null, string profilePath = null, bool isolateFromDefaultProfile = false)
        {
            var a = new List<string> { "scan" };
            if (inputSource == 0) a.AddRange(new[] { "--text", source.Text });
            else if (inputSource == 1)
            {
                Required(files.Text, "Inputs");
                foreach (string path in files.Lines.Where(x => !string.IsNullOrWhiteSpace(x)))
                    a.AddRange(new[] { "--input", Path.GetFullPath(path) });
            }
            else
            {
                a.AddRange(new[] { "--input-dir", RequiredPath(inputFolder) });
                if (recurse.Checked) a.Add("--recursive");
                foreach (string pattern in patterns.Lines.Where(x => !string.IsNullOrWhiteSpace(x)))
                    a.AddRange(new[] { "--pattern", pattern });
                foreach (string pattern in excludes.Lines.Where(x => !string.IsNullOrWhiteSpace(x)))
                    a.AddRange(new[] { "--exclude", pattern });
            }
            if (inputSource != 0)
            {
                AddFlag(a, keepGoing.Checked, baseProfile?.ContinueOnError, "--continue-on-error", "--no-continue-on-error");
                int jobCount = (int)jobs.Value;
                if (baseProfile == null ? jobCount > 1 : jobCount != baseProfile.Jobs)
                    a.AddRange(new[] { "--jobs", jobCount.ToString(CultureInfo.InvariantCulture) });
                if (baseProfile == null || input.Text != baseProfile.InputEncoding)
                    a.AddRange(new[] { "--input-encoding", input.Text });
            }
            if (profilePath != null) a.AddRange(new[] { "--profile", profilePath });
            else if (isolateFromDefaultProfile) a.Add("--no-profile");
            if (baseProfile == null || set.Text != baseProfile.Charset)
                a.AddRange(new[] { "--charset", set.Text });
            if (baseProfile == null || output.Text != baseProfile.OutputEncoding)
                a.AddRange(new[] { "--output-encoding", output.Text });
            AddMap(a, baseProfile);
            string act = new[] { "replace", "abort", "remove" }[action.SelectedIndex];
            if (baseProfile == null || act != baseProfile.UnmappableAction)
                a.AddRange(new[] { "--on-unmappable", act });
            if (action.SelectedIndex == 0 && (baseProfile == null || replacement.Text != baseProfile.Replacement))
                a.AddRange(new[] { "--replacement", replacement.Text });
            if (!string.IsNullOrWhiteSpace(log.Text)) a.AddRange(new[] { "--log", RequiredPath(log) });
            if (!string.IsNullOrWhiteSpace(csv.Text)) a.AddRange(new[] { "--csv-log", RequiredPath(csv) });
            if (!string.IsNullOrWhiteSpace(pdf.Text))
            {
                a.AddRange(new[] { "--pdf", RequiredPath(pdf) });
                int pdfLim = (int)limit.Value;
                if (baseProfile == null || pdfLim != baseProfile.PdfLimit)
                    a.AddRange(new[] { "--pdf-limit", pdfLim.ToString(CultureInfo.InvariantCulture) });
            }
            AddFlag(a, detailed.Checked, baseProfile?.Detailed, "--details", "--no-details");
            AddFlag(a, anonymous.Checked, baseProfile?.Anonymous, "--anonymous", "--no-anonymous");
            AddFlag(a, excel.Checked, baseProfile?.ExcelSafe, "--excel-safe", "--no-excel-safe");
            string diagLvl = new[] { "verbose", "summary", "quiet" }[diagnostics.SelectedIndex];
            if (baseProfile == null)
            {
                if (diagLvl == "verbose") a.Add("--verbose");
                else if (diagLvl == "quiet") a.Add("--quiet");
            }
            else if (diagLvl != baseProfile.DiagnosticsLevel)
            {
                a.Add("--" + diagLvl);
            }
            AddFlag(a, warningsOk.Checked, baseProfile?.WarningsAsSuccess, "--warnings-as-success", "--no-warnings-as-success");
            return a.ToArray();
        }

        private string[] FilterMapArgs(bool test, bool forceVerbose = false, ConversionProfile baseProfile = null, string profilePath = null, bool isolateFromDefaultProfile = false)
        {
            var a = new List<string> { "filter-map" };
            if (profilePath != null) a.AddRange(new[] { "--profile", profilePath });
            else if (isolateFromDefaultProfile) a.Add("--no-profile");
            if (baseProfile == null || mapFilterSource.Text != baseProfile.MapFilterSourceRange)
                a.AddRange(new[] { "--source-range", mapFilterSource.Text });
            if (baseProfile == null || mapFilterTarget.Text != baseProfile.MapFilterTargetRange)
                a.AddRange(new[] { "--target-range", mapFilterTarget.Text });
            AddFlag(a, mapFilterIncludeCommon.Checked, baseProfile?.MapFilterIncludeCommon, "--include-common", "--no-include-common");
            if (baseProfile == null || mapFilterSort.Text != baseProfile.MapFilterSort)
                a.AddRange(new[] { "--sort", mapFilterSort.Text });
            AddMap(a, baseProfile);
            if (!test) a.AddRange(new[] { "--output", RequiredPath(mapFilterOutput) });
            else if (!string.IsNullOrWhiteSpace(mapFilterOutput.Text)) a.AddRange(new[] { "--output", RequiredPath(mapFilterOutput) });
            if (test) a.Add("--dry-run");
            string diagLvl = forceVerbose ? "verbose" : new[] { "verbose", "summary", "quiet" }[diagnostics.SelectedIndex];
            if (baseProfile == null)
            {
                if (diagLvl == "verbose") a.Add("--verbose");
                else if (diagLvl == "quiet") a.Add("--quiet");
            }
            else if (diagLvl != baseProfile.DiagnosticsLevel)
            {
                a.Add("--" + diagLvl);
            }
            return a.ToArray();
        }

        private string[] ValidateMapArgs(bool requireDiagCsv, bool includeConfiguredDiagCsv, ConversionProfile baseProfile = null, string profilePath = null, bool isolateFromDefaultProfile = false)
        {
            var args = new List<string> { "validate-map" };
            if (profilePath != null) args.AddRange(new[] { "--profile", profilePath });
            else if (isolateFromDefaultProfile) args.Add("--no-profile");
            AddMap(args, baseProfile);
            if (find.Text.Length > 0) args.AddRange(new[] { "--search", find.Text });
            string diagPath = (requireDiagCsv || includeConfiguredDiagCsv) && !string.IsNullOrWhiteSpace(diagCsv.Text)
                ? RequiredPath(diagCsv)
                : null;
            if (requireDiagCsv && diagPath == null)
                throw new ArgumentException(S("DiagCsv") + " — " + S("Required"));
            if (diagPath != null)
            {
                args.AddRange(new[] { "--diagnostics-csv", diagPath });
                string kind = diagKind.Text.Trim();
                string effectiveKind = kind.Length == 0 ? "all" : kind;
                if (baseProfile == null)
                {
                    if (kind.Length > 0 && !string.Equals(kind, "all", StringComparison.OrdinalIgnoreCase))
                    {
                        Arguments.ParseDiagnosticKinds(kind);
                        args.AddRange(new[] { "--diagnostics-kind", kind });
                    }
                }
                else if (!string.Equals(effectiveKind, baseProfile.DiagnosticsKind, StringComparison.OrdinalIgnoreCase))
                {
                    Arguments.ParseDiagnosticKinds(effectiveKind);
                    args.AddRange(new[] { "--diagnostics-kind", effectiveKind });
                }
                AddFlag(args, excel.Checked, baseProfile?.ExcelSafe, "--excel-safe", "--no-excel-safe");
            }
            AddFlag(args, strictValidate.Checked, baseProfile?.StrictValidate, "--strict", "--no-strict");
            string diagLvl = new[] { "verbose", "summary", "quiet" }[diagnostics.SelectedIndex];
            if (baseProfile == null)
            {
                if (diagLvl == "quiet") args.Add("--quiet");
            }
            else if (diagLvl != baseProfile.DiagnosticsLevel)
            {
                args.Add("--" + diagLvl);
            }
            return args.ToArray();
        }

        private string[] CommandArgs(int target, bool test, out IReadOnlyList<string> profileOverrides)
        {
            ConversionProfile baseProfile = null;
            string profilePath = null;
            profileOverrides = Array.Empty<string>();
            if (useProfileInCommand.Checked)
            {
                profilePath = RequiredPath(commandProfilePath);
                baseProfile = ConversionProfile.LoadFile(profilePath);
                profileOverrides = ConversionProfile.DescribeChanges(baseProfile, CaptureProfile());
            }
            return target == 3 ? FilterMapArgs(test, baseProfile: baseProfile, profilePath: profilePath) :
                target == 4 ? ValidateMapArgs(requireDiagCsv: false, includeConfiguredDiagCsv: true, baseProfile: baseProfile, profilePath: profilePath) :
                target == 5 ? ScanArgs(lastInputTab, baseProfile: baseProfile, profilePath: profilePath) :
                ConversionArgs(target, test, baseProfile: baseProfile, profilePath: profilePath);
        }

        private void ConvertTarget(int target, bool test = false, bool list = false)
        {
            mode.SelectedIndex = target;
            dry.Checked = test;
            bool useRerun = target == 1 && !list && !string.IsNullOrEmpty(lastFailedSummaryPath) && File.Exists(lastFailedSummaryPath);
            string[] args = ConversionArgs(target, test, list, isolateFromDefaultProfile: true, useRerunFailed: useRerun);
            if (!test && !list && (action.SelectedIndex == 2 || (target != 0 &&
                (overwrite.Checked || collision.SelectedIndex == 2))) &&
                MessageBox.Show(this, S("Confirm"), Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
                    MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            if (target == 0)
            {
                outputBytes = null;
                converted.Clear();
            }
            if ((target == 1 || target == 2) && !list)
                RunWithFailedTracking(args, target == 2);
            else
                Run(args, target == 0 ? converted : results);
        }

        private void ValidateMap()
        {
            mode.SelectedIndex = 4;
            dry.Checked = false;
            Run(ValidateMapArgs(requireDiagCsv: false, includeConfiguredDiagCsv: false, isolateFromDefaultProfile: true), mapInfo);
        }

        private void ExportMapDiagnostics()
        {
            mode.SelectedIndex = 4;
            dry.Checked = false;
            var check = new List<string>();
            AddMap(check);
            string kind = diagKind.Text.Trim();
            if (kind.Length > 0) Arguments.ParseDiagnosticKinds(kind);
            if (string.IsNullOrWhiteSpace(diagCsv.Text))
            {
                string path = SaveAs(".csv");
                if (path == null) return;
                diagCsv.Text = path;
            }
            Run(ValidateMapArgs(requireDiagCsv: true, includeConfiguredDiagCsv: true, isolateFromDefaultProfile: true), mapInfo);
        }

        private void ExportMap()
        {
            string path = SaveAs(".csv");
            if (path != null) Run(new[] { "export-map", "--output", path }, mapInfo);
        }

        private void FilterMapPreview()
        {
            mode.SelectedIndex = 3;
            dry.Checked = true;
            Run(FilterMapArgs(true, forceVerbose: true, isolateFromDefaultProfile: true), mapInfo);
        }

        private void FilterMapExport()
        {
            mode.SelectedIndex = 3;
            dry.Checked = false;
            if (string.IsNullOrWhiteSpace(mapFilterOutput.Text))
            {
                string path = SaveAs(".csv");
                if (path == null) return;
                mapFilterOutput.Text = path;
            }
            Run(FilterMapArgs(false, forceVerbose: true, isolateFromDefaultProfile: true), mapInfo);
        }

        private void Inspect()
        {
            character.Clear();
            string inputQuery = codepoint.Checked ? query.Text.Trim() : query.Text;
            var args = new List<string> { "inspect-char", "--no-profile", codepoint.Checked ? "--codepoint" : "--char",
                inputQuery, "--charset", set.Text, "--output-encoding", output.Text };
            if (external.Checked)
            {
                // 外部マップ未指定や不正パスでも文字属性自体は表示する（U6=A）
                string mapArg = string.IsNullOrWhiteSpace(mapFile.Text)
                    ? Path.Combine(Path.GetTempPath(), "jis-unset-map-" + Guid.NewGuid().ToString("N") + ".csv")
                    : mapFile.Text;
                args.AddRange(new[] { "--map", mapArg, header.Checked ? "--map-header" : "--map-no-header" });
                if (!excludeSelfRef.Checked) args.Add("--keep-self-ref");
                else if (hideExcludedSelfRef.Checked) args.Add("--hide-excluded-self-ref");
                if (!resolveChains.Checked) args.Add("--no-resolve-chains");
            }
            else
            {
                AddMap(args);
            }
            Run(args.ToArray(), character, appendStderrOnSuccess: false, updateResults: false);
        }

        private static TextEncoding EncodingOf(string id) => id == "utf8" ? TextEncoding.Utf8 :
            id == "cp932" ? TextEncoding.Cp932 : TextEncoding.Utf8Bom;

        // Coalesce worker notifications. The UI queue stays bounded even with many small files.
        private sealed class Activity : IProgress<string>
        {
            private string latest;
            public void Report(string value) => Interlocked.Exchange(ref latest, value);
            public string Take() => Interlocked.Exchange(ref latest, null);
        }

        private sealed class Diagnostics : TextWriter
        {
            private const int Cap = 512 * 1024;
            private readonly StringBuilder buffer = new StringBuilder();
            public override Encoding Encoding => Encoding.UTF8;
            public override void Write(char value)
            {
                if (buffer.Length < Cap) buffer.Append(value);
                else if (buffer.Length == Cap)
                {
                    if (char.IsHighSurrogate(buffer[Cap - 1])) buffer.Length--;
                    buffer.AppendLine().Append(S("Truncated"));
                }
            }
            public override string ToString() => buffer.ToString();
        }

        private async void Work(Func<CancellationToken, IProgress<string>, Action> operation)
        {
            if (cancel != null) return;
            var activity = new Activity();
            using var timer = new System.Windows.Forms.Timer { Interval = 150 };
            timer.Tick += (s, e) => state.Text = activity.Take() ?? state.Text;
            cancel = new CancellationTokenSource();
            tabs.Enabled = false;
            stop.Enabled = busy.Visible = true;
            state.Text = S("Busy");
            timer.Start();
            try
            {
                var token = cancel.Token;
                Action display = await Task.Run(() => operation(token, activity), token);
                timer.Stop();
                display();
            }
            catch (OperationCanceledException) { state.Text = S("Cancelled"); }
            catch (Exception ex) { ShowError(ex); }
            finally
            {
                cancel.Dispose();
                cancel = null;
                tabs.Enabled = true;
                stop.Enabled = busy.Visible = false;
                if (closeRequested) Close();
            }
        }

        private static string LinesForDisplay(string text) => text.Replace("\0", "\\u0000")
            .Replace("\r\n", "\n").Replace('\r', '\n').Replace("\n", "\r\n");

        private void ClearLastFailedSummary()
        {
            string path = lastFailedSummaryPath;
            lastFailedSummaryPath = null;
            if (!string.IsNullOrEmpty(path))
            {
                try { if (File.Exists(path)) File.Delete(path); } catch { }
            }
        }

        private void RunWithFailedTracking(string[] baseArgs, bool fromFolder)
        {
            string tempSummary = Path.Combine(Path.GetTempPath(), "jisdeg-summary-" + Guid.NewGuid().ToString("N") + ".json");
            var withSummary = new List<string>(baseArgs) { "--summary-json", tempSummary };
            Work((token, activity) =>
            {
                string[] failed = Array.Empty<string>();
                bool keepSummary = false;
                try
                {
                    using var buffer = new MemoryStream();
                    using var messages = new Diagnostics();
                    int code = Runner.Run(withSummary.ToArray(), Stream.Null, buffer, messages, token, activity);
                    string details = LinesForDisplay(messages.ToString());
                    string stdoutText = LinesForDisplay(Encoding.UTF8.GetString(buffer.ToArray()).TrimStart('\uFEFF'));
                    string value = stdoutText + details;
                    if (File.Exists(tempSummary))
                    {
                        try { failed = SummaryJson.ReadFailedPaths(tempSummary); } catch { }
                    }
                    keepSummary = failed.Length > 0 && File.Exists(tempSummary);
                    return () =>
                    {
                        SetResultsText(value);
                        ClearLastFailedSummary();
                        lastFailedFiles = failed;
                        lastFailedFromFolder = fromFolder;
                        lastFailedSummaryPath = keepSummary ? tempSummary : null;
                        retryFailed.Enabled = lastFailedFiles.Length > 0;
                        state.Text = S("Exit") + code + (code == 0 ? "  " + S("Done") : "  " + S("CheckResults"));
                        tabs.SelectedTab = resultsTab;
                    };
                }
                finally
                {
                    if (!keepSummary)
                    {
                        try { if (File.Exists(tempSummary)) File.Delete(tempSummary); } catch { }
                    }
                }
            });
        }

        private void RetryFailedFiles()
        {
            if (lastFailedFiles.Length == 0) return;
            updatingFilesFromRetry = true;
            try
            {
                files.Clear();
                AppendFiles(lastFailedFiles);
            }
            finally
            {
                updatingFilesFromRetry = false;
            }
            if (lastFailedFromFolder && string.IsNullOrWhiteSpace(destination.Text) && !string.IsNullOrWhiteSpace(outputFolder.Text))
                destination.Text = outputFolder.Text;
            tabs.SelectedTab = filesTab;
            state.Text = $"失敗ファイル {lastFailedFiles.Length} 件を「複数ファイル」タブへ読み込みました";
        }

        private void Run(string[] args, TextBox view, bool appendStderrOnSuccess = true, bool updateResults = true)
        {
            TextEncoding encoding = EncodingOf(output.Text);
            bool toText = view == converted;
            Work((token, activity) =>
            {
                using var buffer = new MemoryStream();
                using var messages = new Diagnostics();
                int code = Runner.Run(args, Stream.Null, buffer, messages, token, activity);
                string details = LinesForDisplay(messages.ToString());
                byte[] data = buffer.ToArray();
                string value = "";
                if (toText && (code == 0 || code == 1))
                {
                    // The UTF-8 body can start with U+FEFF even when no preamble was requested.
                    buffer.Position = 0;
                    value = encoding == TextEncoding.Utf8 ? new UTF8Encoding(false, true).GetString(data)
                        : TextCodec.Read(buffer, encoding);
                    if (value.Contains("\0")) throw new ArgumentException(S("NullText"));
                }
                else if (!toText)
                {
                    string stdoutText = LinesForDisplay(Encoding.UTF8.GetString(data).TrimStart('\uFEFF'));
                    value = (appendStderrOnSuccess || code != 0) ? stdoutText + details : stdoutText;
                }
                return () =>
                {
                    if (updateResults) SetResultsText(details);
                    view.Text = value;
                    if (toText && (code == 0 || code == 1)) outputBytes = data;
                    state.Text = S("Exit") + code + (code == 0 ? "  " + S("Done") : updateResults ? "  " + S("CheckResults") : "  " + S("Error"));
                    if (view == results || (toText && code > 1)) tabs.SelectedTab = resultsTab;
                };
            });
        }

        private string DefaultExe() => Path.Combine(AppDomain.CurrentDomain.BaseDirectory, host.Text);

        private void UpdateCommand()
        {
            summary.Text = input.Text + " → " + output.Text + "  /  " + set.Text + "  /  " + action.Text +
                "  /  " + S(external.Checked ? "External" : "SampleShort") +
                (overwrite.Checked ? "  /  " + S("Overwrite") : "") +
                (string.IsNullOrEmpty(loadedProfileBanner) ? "" : "  /  " + loadedProfileBanner);
            mapFile.Enabled = header.Enabled = external.Checked;
            hideExcludedSelfRef.Enabled = excludeSelfRef.Checked;
            replacement.Enabled = action.SelectedIndex == 0;
            destination.Enabled = outputFolder.Enabled = collision.Enabled = !overwrite.Checked;
            backup.Enabled = overwrite.Checked || collision.SelectedIndex == 2;
            dry.Enabled = mode.SelectedIndex != 4 && mode.SelectedIndex != 5;
            commandProfilePath.Enabled = useProfileInCommand.Checked;
            if (tabs.SelectedTab != commandTab) return;
            guide.Text = S("Guide");
            try
            {
                string[] args = CommandArgs(mode.SelectedIndex, dry.Checked, out var overrides);
                profileDiffInfo.Text = !useProfileInCommand.Checked
                    ? ""
                    : overrides.Count == 0
                        ? "プロファイルと完全一致（上書き項目なし）"
                        : "プロファイルからの上書き " + overrides.Count + " 件: " + string.Join(" / ", overrides.Take(4)) + (overrides.Count > 4 ? " ..." : "");
                command = ShortCommand(args, shell.SelectedIndex == 0, false);
                preview.Text = command ?? S("TooLong");
            }
            catch (Exception ex)
            {
                command = null;
                profileDiffInfo.Text = "";
                preview.Text = ex.Message;
            }
        }

        private string ShortCommand(string[] args, bool ps, bool script)
        {
            string text = ShellCommand.Format(executable.Text, args, ps, script);
            return text.Length <= 7800 ? text : null;
        }

        private void CopyCommand()
        {
            if (command == null) throw new ArgumentException(preview.Text);
            Clipboard.SetText(command);
        }

        private void SaveCommand(string extension)
        {
            string[] args = CommandArgs(mode.SelectedIndex, dry.Checked, out _);
            bool ps = extension == ".ps1" || (extension == ".txt" && shell.SelectedIndex == 0);
            bool script = extension != ".txt";
            string value = ShortCommand(args, ps, script);
            string path = SaveAs(extension);
            if (path == null) return;
            string companion = null;
            if (value == null)
            {
                if (MessageBox.Show(this, S("TooLong"), Text, MessageBoxButtons.OKCancel) != DialogResult.OK) return;
                companion = path + ".args";
                value = ShortCommand(new[] { "--args-file", companion }, ps, script);
                if (value == null) throw new ArgumentException(S("ShorterPath"));
            }
            Work((token, progress) =>
            {
                if (companion != null) SaveNew(companion, Encoding.ASCII.GetBytes(ShellCommand.Pack(args)), token);
                try
                {
                    byte[] preamble = extension == ".bat" ? Array.Empty<byte>() : Encoding.UTF8.GetPreamble();
                    SaveNew(path, preamble.Concat(Encoding.UTF8.GetBytes(value)).ToArray(), token);
                }
                catch
                {
                    if (companion != null) File.Delete(companion);
                    throw;
                }
                return () => state.Text = S("Done");
            });
        }

        private void ChooseFiles()
        {
            using var dialog = new OpenFileDialog { Multiselect = true, RestoreDirectory = true };
            if (dialog.ShowDialog(this) == DialogResult.OK) AppendFiles(dialog.FileNames);
        }

        private void AppendFiles(string[] paths)
        {
            files.Lines = files.Lines.Concat(paths).Where(x => !string.IsNullOrWhiteSpace(x))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        }

        private void Pick(TextBox box)
        {
            using var dialog = new OpenFileDialog { RestoreDirectory = true };
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            if (box == mapFile)
            {
                external.Checked = true;
                GuiUiState.AddRecent(uiState.RecentMaps, dialog.FileName);
            }
            box.Text = dialog.FileName;
        }

        private void Folder(TextBox box)
        {
            using var dialog = new FolderBrowserDialog();
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            box.Text = dialog.SelectedPath;
            if (box == inputFolder) GuiUiState.AddRecent(uiState.RecentInputFolders, dialog.SelectedPath);
            else if (box == outputFolder || box == destination) GuiUiState.AddRecent(uiState.RecentOutputFolders, dialog.SelectedPath);
        }

        private void PickOutput(TextBox box, string extension)
        {
            string path = SaveAs(extension);
            if (path != null) box.Text = path;
        }

        private string SaveAs(string extension)
        {
            using var dialog = new SaveFileDialog
            {
                Filter = "*" + extension + "|*" + extension,
                DefaultExt = extension.Substring(1),
                RestoreDirectory = true,
                OverwritePrompt = false
            };
            if (dialog.ShowDialog(this) != DialogResult.OK) return null;
            if (File.Exists(dialog.FileName)) throw new IOException(S("NewFile"));
            if (!dialog.FileName.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException(S("Extension") + extension);
            return dialog.FileName;
        }

        private static void SaveNew(string path, byte[] bytes, CancellationToken token)
        {
            using var save = new AtomicFile(path);
            save.Stream.Write(bytes, 0, bytes.Length);
            save.Commit(token);
        }

        private void LoadText()
        {
            using var dialog = new OpenFileDialog { RestoreDirectory = true };
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            LoadTextFromPath(dialog.FileName);
        }

        private void LoadTextFromPath(string path)
        {
            var encoding = EncodingOf(input.Text);
            Work((token, progress) =>
            {
                using var stream = File.OpenRead(BatchPlanner.Safe(path));
                if (stream.Length > 4 * 1024 * 1024) throw new IOException(S("LargeFile"));
                string text = TextCodec.Read(stream, encoding);
                token.ThrowIfCancellationRequested();
                if (text.Contains("\0")) throw new ArgumentException(S("NullText"));
                return () =>
                {
                    source.Text = text;
                    converted.Clear();
                    outputBytes = null;
                    state.Text = S("Done");
                };
            });
        }

        private void SaveText()
        {
            if (outputBytes == null) throw new ArgumentException(S("ConvertFirst"));
            string path = SaveAs(".txt");
            if (path == null) return;
            Work((token, progress) =>
            {
                SaveNew(path, outputBytes, token);
                return () => state.Text = S("Done");
            });
        }

        private static void Copy(TextBox box)
        {
            if (box.TextLength != 0) Clipboard.SetText(box.SelectedText.Length == 0 ? box.Text : box.SelectedText);
        }

        private ConversionProfile CaptureProfile() => new ConversionProfile
        {
            Version = ConversionProfile.CurrentVersion,
            InputEncoding = input.Text,
            OutputEncoding = output.Text,
            Charset = set.Text,
            UnmappableAction = new[] { "replace", "abort", "remove" }[action.SelectedIndex],
            Replacement = replacement.Text,
            Overwrite = overwrite.Checked,
            Backup = backup.Checked,
            ContinueOnError = keepGoing.Checked,
            Collision = new[] { "fail", "skip", "replace" }[collision.SelectedIndex],
            Jobs = (int)jobs.Value,
            PdfLimit = (int)limit.Value,
            Detailed = detailed.Checked,
            Anonymous = anonymous.Checked,
            ExcelSafe = excel.Checked,
            DiagnosticsLevel = new[] { "verbose", "summary", "quiet" }[diagnostics.SelectedIndex],
            WarningsAsSuccess = warningsOk.Checked,
            Map = external.Checked && !string.IsNullOrWhiteSpace(mapFile.Text) ? mapFile.Text : "builtin",
            MapHasHeader = header.Checked,
            ExcludeSelfRef = excludeSelfRef.Checked,
            HideExcludedSelfRef = excludeSelfRef.Checked && hideExcludedSelfRef.Checked,
            ResolveChains = resolveChains.Checked,
            StrictValidate = strictValidate.Checked,
            DiagnosticsKind = string.IsNullOrWhiteSpace(diagKind.Text) ? "all" : diagKind.Text.Trim(),
            MapFilterSourceRange = mapFilterSource.Text,
            MapFilterTargetRange = mapFilterTarget.Text,
            MapFilterIncludeCommon = mapFilterIncludeCommon.Checked,
            MapFilterSort = mapFilterSort.Text
        };

        private void ApplyProfile(ConversionProfile p)
        {
            input.SelectedItem = p.InputEncoding;
            output.SelectedItem = p.OutputEncoding;
            set.SelectedItem = p.Charset;
            action.SelectedIndex = p.UnmappableAction == "abort" ? 1 : p.UnmappableAction == "remove" ? 2 : 0;
            replacement.Text = p.Replacement;
            overwrite.Checked = p.Overwrite;
            backup.Checked = p.Backup;
            keepGoing.Checked = p.ContinueOnError;
            collision.SelectedIndex = p.Collision == "skip" ? 1 : p.Collision == "replace" ? 2 : 0;
            jobs.Value = p.Jobs;
            limit.Value = p.PdfLimit;
            detailed.Checked = p.Detailed;
            anonymous.Checked = p.Anonymous;
            excel.Checked = p.ExcelSafe;
            diagnostics.SelectedIndex = p.DiagnosticsLevel == "summary" ? 1 : p.DiagnosticsLevel == "quiet" ? 2 : 0;
            warningsOk.Checked = p.WarningsAsSuccess;
            external.Checked = !p.IsBuiltinMap;
            mapFile.Text = p.IsBuiltinMap ? "" : p.Map;
            header.Checked = p.MapHasHeader;
            excludeSelfRef.Checked = p.ExcludeSelfRef;
            hideExcludedSelfRef.Checked = p.ExcludeSelfRef && p.HideExcludedSelfRef;
            resolveChains.Checked = p.ResolveChains;
            strictValidate.Checked = p.StrictValidate;
            diagKind.Text = p.DiagnosticsKind;
            mapFilterSource.SelectedItem = p.MapFilterSourceRange;
            mapFilterTarget.SelectedItem = p.MapFilterTargetRange;
            mapFilterIncludeCommon.Checked = p.MapFilterIncludeCommon;
            mapFilterSort.SelectedItem = p.MapFilterSort;
            UpdateCommand();
        }

        private void PickProfile(TextBox target)
        {
            using var dialog = new OpenFileDialog { Filter = "*.json|*.json", RestoreDirectory = true, InitialDirectory = AppDomain.CurrentDomain.BaseDirectory };
            if (dialog.ShowDialog(this) == DialogResult.OK) target.Text = dialog.FileName;
        }

        private void LoadDefaultProfileOnStartup()
        {
            string defaultPath = ConversionProfile.FindDefaultProfilePath(AppDomain.CurrentDomain.BaseDirectory);
            if (defaultPath == null) return;
            try
            {
                var loaded = ConversionProfile.LoadFile(defaultPath);
                ApplyProfile(loaded);
                commandProfilePath.Text = defaultPath;
                loadedProfileBanner = S("DefaultProfileLoaded") + ": " + Path.GetFileName(defaultPath);
                state.Text = loadedProfileBanner;
            }
            catch (Exception ex)
            {
                loadedProfileBanner = S("DefaultProfileError");
                state.Text = S("DefaultProfileError");
                SetResultsText(S("DefaultProfileError") + Environment.NewLine + defaultPath + Environment.NewLine + ex.Message);
            }
        }

        private void SaveProfile()
        {
            var captured = CaptureProfile();
            string json = captured.ToJson(compact: saveMinimalProfile.Checked);
            string defaultPath = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, ConversionProfile.DefaultFileName));
            using var dialog = new SaveFileDialog
            {
                Filter = "*.json|*.json",
                DefaultExt = "json",
                InitialDirectory = AppDomain.CurrentDomain.BaseDirectory,
                FileName = ConversionProfile.DefaultFileName,
                RestoreDirectory = true,
                OverwritePrompt = false
            };
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            string path = Path.GetFullPath(dialog.FileName);
            if (!path.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException(S("Extension") + ".json");
            bool isDefaultTarget = string.Equals(path, defaultPath, StringComparison.OrdinalIgnoreCase);
            bool exists = File.Exists(path);
            if (isDefaultTarget && MessageBox.Show(this, S("ConfirmSaveDefaultProfile") + Environment.NewLine + path, Text,
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                return;
            if (exists && MessageBox.Show(this, S("ConfirmOverwriteProfile") + Environment.NewLine + path, Text,
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                return;
            byte[] bytes = new UTF8Encoding(false, true).GetBytes(json);
            Work((token, progress) =>
            {
                using var save = new AtomicFile(path, replace: exists, backup: false);
                save.Stream.Write(bytes, 0, bytes.Length);
                save.Commit(token);
                return () =>
                {
                    commandProfilePath.Text = path;
                    GuiUiState.AddRecent(uiState.RecentProfiles, path);
                    if (isDefaultTarget) loadedProfileBanner = S("DefaultProfileLoaded") + ": " + Path.GetFileName(path);
                    state.Text = S("ProfileSaved");
                    UpdateCommand();
                };
            });
        }

        private void LoadProfile()
        {
            using var dialog = new OpenFileDialog { Filter = "*.json|*.json", RestoreDirectory = true };
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            LoadProfileFromPath(dialog.FileName);
        }

        private void LoadProfileFromPath(string path)
        {
            string fullPath = Path.GetFullPath(path);
            GuiUiState.AddRecent(uiState.RecentProfiles, fullPath);
            var loaded = ConversionProfile.LoadFile(fullPath);
            string summaryText = ConversionProfile.FormatGroupedChanges(CaptureProfile(), loaded, out int changedCount, out _);
            if (changedCount == 0)
            {
                MessageBox.Show(this, S("ProfileNoChanges"), Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                state.Text = S("ProfileNoChanges");
                return;
            }
            if (MessageBox.Show(this, S("ConfirmApplyProfile") + Environment.NewLine + Environment.NewLine + summaryText, Text,
                MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK)
                return;
            commandProfilePath.Text = fullPath;
            loadedProfileBanner = S("ProfileLoaded") + ": " + Path.GetFileName(fullPath);
            ApplyProfile(loaded);
            SetResultsText(S("ProfileLoaded") + Environment.NewLine + summaryText);
            state.Text = S("ProfileLoaded");
        }

        private void SetResultsText(string text)
        {
            rawResultsText = text ?? "";
            ApplyResultsFilter();
        }

        private void ClearResults()
        {
            rawResultsText = "";
            ApplyResultsFilter();
        }

        private void ApplyResultsFilter()
        {
            var modeVal = resultsFilter.SelectedIndex switch
            {
                1 => ResultsFilterMode.ChangesAndIssues,
                2 => ResultsFilterMode.WarningsAndErrors,
                _ => ResultsFilterMode.All
            };
            results.Text = ResultsLineFilter.Filter(rawResultsText, modeVal, out int total, out int changes, out int issues);
            resultsStats.Text = total == 0 ? "" : $"全 {total} 行 / 変更・注意 {changes} 件 / 警告・エラー {issues} 件";
        }

        private void SetupDrop(Control target, Action<string[]> onDrop)
        {
            target.AllowDrop = true;
            target.DragEnter += (s, e) => e.Effect = e.Data.GetDataPresent(DataFormats.FileDrop)
                ? DragDropEffects.Copy : DragDropEffects.None;
            target.DragDrop += (s, e) =>
            {
                try
                {
                    if (e.Data.GetData(DataFormats.FileDrop) is string[] paths && paths.Length > 0)
                        onDrop(paths);
                }
                catch (Exception ex) { ShowError(ex); }
            };
        }

        private void HandleFormDrop(string[] paths)
        {
            if (paths == null || paths.Length == 0) return;
            string first = paths[0];
            if (File.Exists(first) && first.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            {
                LoadProfileFromPath(first);
                return;
            }
            if (tabs.SelectedTab?.Name == "MapTab" && File.Exists(first) && first.EndsWith(".csv", StringComparison.OrdinalIgnoreCase))
            {
                external.Checked = true;
                mapFile.Text = first;
                GuiUiState.AddRecent(uiState.RecentMaps, first);
                return;
            }
            if (Directory.Exists(first))
            {
                inputFolder.Text = first;
                GuiUiState.AddRecent(uiState.RecentInputFolders, first);
                tabs.SelectedTab = folderTab;
                return;
            }
            AppendFiles(paths);
            tabs.SelectedTab = filesTab;
        }

        private Button HistoryButton(string key, Func<List<string>> itemsSource, Action<string> onSelect)
        {
            var button = new Button { Name = key + "History", Text = S("History"), AutoSize = true, AccessibleName = S(key) + " " + S("History") };
            button.Click += (s, e) =>
            {
                var menu = new ContextMenuStrip();
                var items = itemsSource();
                if (items == null || items.Count == 0)
                {
                    menu.Items.Add(new ToolStripMenuItem(S("NoHistory")) { Enabled = false });
                }
                else
                {
                    foreach (string item in items)
                    {
                        string captured = item;
                        menu.Items.Add(captured, null, (ms, me) =>
                        {
                            try { onSelect(captured); }
                            catch (Exception ex) { ShowError(ex); }
                        });
                    }
                }
                menu.Show(button, new System.Drawing.Point(0, button.Height));
            };
            return button;
        }

        private void ShowError(Exception ex)
        {
            state.Text = S("Error");
            SetResultsText(ex.Message);
            tabs.SelectedTab = resultsTab;
        }
    }
}
