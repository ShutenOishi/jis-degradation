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

        private static string Required(string value, string key)
        {
            if (string.IsNullOrWhiteSpace(value))
                throw new ArgumentException(S(key) + " — " + S("Required"));
            return value;
        }

        private static string RequiredPath(TextBox box) => Path.GetFullPath(Required(box.Text, box.Name));

        private void AddMap(List<string> args)
        {
            args.Add("--map");
            args.Add(external.Checked ? RequiredPath(mapFile) : "builtin");
            if (external.Checked) args.Add(header.Checked ? "--map-header" : "--map-no-header");
            if (!excludeSelfRef.Checked) args.Add("--keep-self-ref");
            else if (hideExcludedSelfRef.Checked) args.Add("--hide-excluded-self-ref");
            if (!resolveChains.Checked) args.Add("--no-resolve-chains");
        }

        // The preview and the worker always receive the same vector. Shell-specific
        // presentation is isolated in ShellCommand.
        private string[] ConversionArgs(int target, bool test, bool list = false)
        {
            var a = new List<string>();
            if (target == 0) a.AddRange(new[] { "convert-text", "--text", source.Text });
            else
            {
                a.Add("convert");
                if (target == 1)
                {
                    Required(files.Text, "Inputs");
                    foreach (string path in files.Lines.Where(x => !string.IsNullOrWhiteSpace(x)))
                        a.AddRange(new[] { "--input", Path.GetFullPath(path) });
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
                if (overwrite.Checked) a.Add("--overwrite");
                else
                {
                    a.AddRange(new[] { "--output-dir", RequiredPath(target == 1 ? destination : outputFolder) });
                    a.AddRange(new[] { "--collision", new[] { "fail", "skip", "replace" }[collision.SelectedIndex] });
                }
                if (overwrite.Checked || collision.SelectedIndex == 2)
                    a.Add(backup.Checked ? "--backup" : "--no-backup");
                if (keepGoing.Checked) a.Add("--continue-on-error");
                if (jobs.Value > 1) a.AddRange(new[] { "--jobs", jobs.Value.ToString(CultureInfo.InvariantCulture) });
                a.AddRange(new[] { "--input-encoding", input.Text });
                if (list) a.Add("--list");
            }
            a.AddRange(new[] { "--charset", set.Text, "--output-encoding", output.Text });
            AddMap(a);
            a.AddRange(new[] { "--on-unmappable", new[] { "replace", "abort", "remove" }[action.SelectedIndex] });
            if (action.SelectedIndex == 0) a.AddRange(new[] { "--replacement", replacement.Text });
            if (!string.IsNullOrWhiteSpace(log.Text)) a.AddRange(new[] { "--log", RequiredPath(log) });
            if (!string.IsNullOrWhiteSpace(csv.Text)) a.AddRange(new[] { "--csv-log", RequiredPath(csv) });
            if (!string.IsNullOrWhiteSpace(pdf.Text))
                a.AddRange(new[] { "--pdf", RequiredPath(pdf), "--pdf-limit", limit.Value.ToString(CultureInfo.InvariantCulture) });
            if (detailed.Checked) a.Add("--details");
            if (anonymous.Checked) a.Add("--anonymous");
            if (excel.Checked) a.Add("--excel-safe");
            if (test) a.Add("--dry-run");
            if (diagnostics.SelectedIndex == 0) a.Add("--verbose");
            if (diagnostics.SelectedIndex == 2) a.Add("--quiet");
            if (warningsOk.Checked) a.Add("--warnings-as-success");
            return a.ToArray();
        }

        private string[] FilterMapArgs(bool test, bool forceVerbose = false)
        {
            var a = new List<string> { "filter-map", "--source-range", mapFilterSource.Text, "--target-range", mapFilterTarget.Text };
            if (mapFilterIncludeCommon.Checked) a.Add("--include-common");
            a.AddRange(new[] { "--sort", mapFilterSort.Text });
            AddMap(a);
            if (!test) a.AddRange(new[] { "--output", RequiredPath(mapFilterOutput) });
            else if (!string.IsNullOrWhiteSpace(mapFilterOutput.Text)) a.AddRange(new[] { "--output", RequiredPath(mapFilterOutput) });
            if (test) a.Add("--dry-run");
            if (forceVerbose || diagnostics.SelectedIndex == 0) a.Add("--verbose");
            else if (diagnostics.SelectedIndex == 2) a.Add("--quiet");
            return a.ToArray();
        }

        private string[] ValidateMapArgs(bool requireDiagCsv, bool includeConfiguredDiagCsv)
        {
            var args = new List<string> { "validate-map" };
            AddMap(args);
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
                if (kind.Length > 0 && !string.Equals(kind, "all", StringComparison.OrdinalIgnoreCase))
                {
                    Arguments.ParseDiagnosticKinds(kind);
                    args.AddRange(new[] { "--diagnostics-kind", kind });
                }
                if (excel.Checked) args.Add("--excel-safe");
            }
            if (strictValidate.Checked) args.Add("--strict");
            if (diagnostics.SelectedIndex == 2) args.Add("--quiet");
            return args.ToArray();
        }

        private string[] CommandArgs(int target, bool test) =>
            target == 3 ? FilterMapArgs(test) :
            target == 4 ? ValidateMapArgs(requireDiagCsv: false, includeConfiguredDiagCsv: true) :
            ConversionArgs(target, test);

        private void ConvertTarget(int target, bool test = false, bool list = false)
        {
            mode.SelectedIndex = target;
            dry.Checked = test;
            string[] args = ConversionArgs(target, test, list);
            if (!test && !list && (action.SelectedIndex == 2 || (target != 0 &&
                (overwrite.Checked || collision.SelectedIndex == 2))) &&
                MessageBox.Show(this, S("Confirm"), Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
                    MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            if (target == 0)
            {
                outputBytes = null;
                converted.Clear();
            }
            Run(args, target == 0 ? converted : results);
        }

        private void ValidateMap()
        {
            mode.SelectedIndex = 4;
            dry.Checked = false;
            Run(ValidateMapArgs(requireDiagCsv: false, includeConfiguredDiagCsv: false), mapInfo);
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
            Run(ValidateMapArgs(requireDiagCsv: true, includeConfiguredDiagCsv: true), mapInfo);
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
            Run(FilterMapArgs(true, forceVerbose: true), mapInfo);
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
            Run(FilterMapArgs(false, forceVerbose: true), mapInfo);
        }

        private void Inspect()
        {
            character.Clear();
            string inputQuery = codepoint.Checked ? query.Text.Trim() : query.Text;
            var args = new List<string> { "inspect-char", codepoint.Checked ? "--codepoint" : "--char",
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
                    if (updateResults) results.Text = details;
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
                (overwrite.Checked ? "  /  " + S("Overwrite") : "");
            mapFile.Enabled = header.Enabled = external.Checked;
            hideExcludedSelfRef.Enabled = excludeSelfRef.Checked;
            replacement.Enabled = action.SelectedIndex == 0;
            destination.Enabled = outputFolder.Enabled = collision.Enabled = !overwrite.Checked;
            backup.Enabled = overwrite.Checked || collision.SelectedIndex == 2;
            dry.Enabled = mode.SelectedIndex != 4;
            if (tabs.SelectedTab != commandTab) return;
            guide.Text = S("Guide");
            try
            {
                string[] args = CommandArgs(mode.SelectedIndex, dry.Checked);
                command = ShortCommand(args, shell.SelectedIndex == 0, false);
                preview.Text = command ?? S("TooLong");
            }
            catch (Exception ex)
            {
                command = null;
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
            string[] args = CommandArgs(mode.SelectedIndex, dry.Checked);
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
            if (box == mapFile) external.Checked = true;
            box.Text = dialog.FileName;
        }

        private void Folder(TextBox box)
        {
            using var dialog = new FolderBrowserDialog();
            if (dialog.ShowDialog(this) == DialogResult.OK) box.Text = dialog.SelectedPath;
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
            string path = dialog.FileName;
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
            UseExternalMap = external.Checked,
            MapFile = mapFile.Text,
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
            external.Checked = p.UseExternalMap;
            mapFile.Text = p.MapFile;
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

        private void SaveProfile()
        {
            string json = CaptureProfile().ToJson();
            using var dialog = new SaveFileDialog
            {
                Filter = "*.json|*.json",
                DefaultExt = "json",
                RestoreDirectory = true,
                OverwritePrompt = false
            };
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            string path = dialog.FileName;
            if (!path.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException(S("Extension") + ".json");
            bool exists = File.Exists(path);
            if (exists && MessageBox.Show(this, S("ConfirmOverwriteProfile") + Environment.NewLine + path, Text,
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                return;
            byte[] bytes = new UTF8Encoding(false, true).GetBytes(json);
            Work((token, progress) =>
            {
                using var save = new AtomicFile(path, replace: exists, backup: false);
                save.Stream.Write(bytes, 0, bytes.Length);
                save.Commit(token);
                return () => state.Text = S("ProfileSaved");
            });
        }

        private void LoadProfile()
        {
            using var dialog = new OpenFileDialog { Filter = "*.json|*.json", RestoreDirectory = true };
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            string path = BatchPlanner.Safe(dialog.FileName);
            using var stream = File.OpenRead(path);
            if (stream.Length > 1024 * 1024) throw new IOException("プロファイルファイルが大きすぎます（上限 1 MiB）");
            string json;
            using (var reader = new StreamReader(stream, new UTF8Encoding(false, true), detectEncodingFromByteOrderMarks: true))
                json = reader.ReadToEnd();
            var loaded = ConversionProfile.Parse(json);
            var changes = ConversionProfile.DescribeChanges(CaptureProfile(), loaded);
            if (changes.Count == 0)
            {
                MessageBox.Show(this, S("ProfileNoChanges"), Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                state.Text = S("ProfileNoChanges");
                return;
            }
            string summaryText = string.Join(Environment.NewLine, changes);
            if (MessageBox.Show(this, S("ConfirmApplyProfile") + Environment.NewLine + Environment.NewLine + summaryText, Text,
                MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK)
                return;
            ApplyProfile(loaded);
            results.Text = S("ProfileLoaded") + Environment.NewLine + summaryText;
            state.Text = S("ProfileLoaded");
        }

        private void ShowError(Exception ex)
        {
            state.Text = S("Error");
            results.Text = ex.Message;
            tabs.SelectedTab = resultsTab;
        }
    }
}
