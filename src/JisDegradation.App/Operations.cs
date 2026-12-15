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

        private string[] CommandArgs(int target, bool test) =>
            target == 3 ? FilterMapArgs(test) : ConversionArgs(target, test);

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
            var args = new List<string> { "validate-map" };
            AddMap(args);
            if (find.Text.Length > 0) args.AddRange(new[] { "--search", find.Text });
            Run(args.ToArray(), mapInfo);
        }

        private void ExportMapDiagnostics()
        {
            var args = new List<string> { "validate-map" };
            AddMap(args);
            string path = SaveAs(".csv");
            if (path == null) return;
            args.AddRange(new[] { "--diagnostics-csv", path });
            if (excel.Checked) args.Add("--excel-safe");
            Run(args.ToArray(), mapInfo);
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
                    if (view == results || (toText && code > 1)) tabs.SelectedIndex = 6;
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
            replacement.Enabled = action.SelectedIndex == 0;
            destination.Enabled = outputFolder.Enabled = collision.Enabled = !overwrite.Checked;
            backup.Enabled = overwrite.Checked || collision.SelectedIndex == 2;
            if (tabs.SelectedIndex != 7) return;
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

        private void ShowError(Exception ex)
        {
            state.Text = S("Error");
            results.Text = ex.Message;
            tabs.SelectedIndex = 6;
        }
    }
}
