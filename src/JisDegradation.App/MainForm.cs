using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Resources;
using System.Windows.Forms;
using JisDegradation.CommandLine;

namespace JisDegradation.App
{
    /// <summary>変換設定を両 CLI と共有する Windows Forms 画面。</summary>
    public sealed partial class MainForm : Form
    {
        private static readonly ResourceManager Resources =
            new ResourceManager("JisDegradation.App.UiText", typeof(MainForm).Assembly);
        private static string S(string key) => Resources.GetString(key) ?? key;

        private readonly TabControl tabs = new TabControl { Dock = DockStyle.Fill, Multiline = true };
        private TabPage textTab, filesTab, folderTab, settingsTab, resultsTab, commandTab;
        private readonly Label summary = LabelFor("Ready"), state = LabelFor("Ready");
        private readonly Button stop = new Button { AutoSize = true, Enabled = false, Text = S("Cancel") };
        private readonly ProgressBar busy = new ProgressBar { Visible = false, Style = ProgressBarStyle.Marquee };
        private readonly TextBox source = Box("Source", 6), converted = Box("Converted", 6, true),
            files = Box("Inputs", 7), destination = Box("Destination"), inputFolder = Box("FromDirectory"),
            outputFolder = Box("ToDirectory"), patterns = Box("Patterns", 3), excludes = Box("Excludes", 3),
            replacement = Box("Replacement"), log = Box("Log"), csv = Box("Csv"), pdf = Box("Pdf"),
            mapFile = Box("MapFile"), find = Box("Search"), diagCsv = Box("DiagCsv"), mapFilterOutput = Box("MapFilterOutput"),
            mapInfo = Box("MapInfo", 7, true),
            query = Box("Query"), character = Box("Character", 8, true), results = Box("Results", 12, true),
            executable = Box("Executable"), commandProfilePath = Box("CommandProfilePath"), preview = Box("Command", 6, true);
        private readonly ComboBox input = Combo("InputEncoding", "utf8", "utf8-bom", "cp932"),
            output = Combo("OutputEncoding", "utf8-bom", "utf8", "cp932"),
            set = Combo("Set", "jis0213", "jis0208", "unicode"),
            action = Combo("Action", S("Replace"), S("Abort"), S("Remove")),
            collision = Combo("Collision", S("Fail"), S("Skip"), S("Update")),
            diagnostics = Combo("Diagnostics", S("Verbose"), S("Summary"), S("Quiet")),
            mapFilterSource = Combo("MapFilterSourceRange", "cp932", "jis0208", "jis0213", "unicode"),
            mapFilterTarget = Combo("MapFilterTargetRange", "unicode", "jis0213", "jis0208", "cp932"),
            mapFilterSort = Combo("MapFilterSort", "preserve", "conversion"),
            diagKind = EditableCombo("DiagKind", "all", "error", "self-ref", "chain", "cycle", "cycle-entry", "duplicate", "outside-0213", "cycle,cycle-entry", "chain,cycle,cycle-entry"),
            shell = Combo("Shell", "PowerShell", "cmd.exe"),
            mode = Combo("Target", S("TextTab"), S("FilesTab"), S("FolderTab"), S("MapFilterTarget"), S("MapValidateTarget"), S("ScanTarget")),
            host = Combo("Host", "JisDegradation.Cli.exe", "JisDegradation.exe"),
            resultsFilter = Combo("ResultsFilter", S("FilterAll"), S("FilterChanges"), S("FilterIssues"));
        private readonly CheckBox overwrite = Check("Overwrite"), backup = Check("Backup", true),
            recurse = Check("Recurse"), flatten = Check("Flatten"), keepGoing = Check("Continue"),
            external = Check("External"), header = Check("Header", true),
            excludeSelfRef = Check("ExcludeSelfRef", true), hideExcludedSelfRef = Check("HideExcludedSelfRef"),
            resolveChains = Check("ResolveChains", true), strictValidate = Check("StrictValidate"),
            detailed = Check("Detailed"), anonymous = Check("Anonymous"), excel = Check("Excel"),
            codepoint = Check("Codepoint"), dry = Check("Dry"), warningsOk = Check("WarningsOk"), saveMinimalProfile = Check("SaveMinimalProfile"), mapFilterIncludeCommon = Check("MapFilterIncludeCommon"),
            useProfileInCommand = Check("UseProfileInCommand");
        private readonly NumericUpDown jobs = new NumericUpDown { Minimum = 1, Maximum = 64, Value = 1 };
        private readonly NumericUpDown limit = new NumericUpDown { Maximum = 100000, Value = 500 };
        private readonly NumericUpDown fontPoints = new NumericUpDown { Minimum = 8, Maximum = 28, Value = 11 };
        private readonly Label guide = LabelFor("Guide"), profileDiffInfo = LabelFor("ProfileDiffInfo"), resultsStats = LabelFor("ResultsStats");
        private string rawResultsText = "";
        private string loadedProfileBanner;
        private string[] lastFailedFiles = Array.Empty<string>();
        private bool lastFailedFromFolder;
        private string lastFailedSummaryPath;
        private bool updatingFilesFromRetry;
        private Button retryFailed;
        private readonly GuiUiState uiState = GuiUiState.Load();

        /// <summary>画面を作成する。変換、検査、書出しは操作時に開始する。</summary>
        public MainForm()
        {
            SuspendLayout();
            Text = S("Title");
            AutoScaleMode = AutoScaleMode.Font;
            if (uiState.FontSize >= 8 && uiState.FontSize <= 28)
                fontPoints.Value = uiState.FontSize;
            Font = new Font(SystemFonts.MessageBoxFont.FontFamily, (float)fontPoints.Value);
            var area = Screen.FromControl(this).WorkingArea;
            int w = uiState.WindowWidth >= 400 ? uiState.WindowWidth : Font.Height * 53;
            int h = uiState.WindowHeight >= 300 ? uiState.WindowHeight : Font.Height * 38;
            Size = new Size(Math.Min(area.Width, w), Math.Min(area.Height, h));
            MinimumSize = new Size(420, 360);
            StartPosition = FormStartPosition.CenterScreen;
            Padding = new Padding(8);

            patterns.Lines = new[] { "*.txt", "*.csv" };
            replacement.Text = "〓";
            executable.Text = DefaultExe();
            tabs.Name = "Tabs";
            tabs.AccessibleName = S("Tabs");
            TextPage();
            FilePages();
            SettingsPage();
            Page("MapTab", LabelFor("Sample"), external,
                Field("MapFile", mapFile, Row(ButtonFor("Browse", () => Pick(mapFile)), HistoryButton("MapFile", () => uiState.RecentMaps, p => { external.Checked = true; mapFile.Text = p; }))),
                Row(header, excludeSelfRef, hideExcludedSelfRef, resolveChains, strictValidate),
                Field("Search", find),
                Field("DiagKind", diagKind),
                Field("DiagCsv", diagCsv, ButtonFor("Browse", () => PickOutput(diagCsv, ".csv"))),
                Row(ButtonFor("Validate", ValidateMap), ButtonFor("ExportDiagnostics", ExportMapDiagnostics), ButtonFor("Export", ExportMap)),
                Field("MapFilterSourceRange", mapFilterSource),
                Field("MapFilterTargetRange", mapFilterTarget),
                mapFilterIncludeCommon,
                Field("MapFilterSort", mapFilterSort),
                Field("MapFilterOutput", mapFilterOutput, ButtonFor("Browse", () => PickOutput(mapFilterOutput, ".csv"))),
                Row(ButtonFor("FilterPreview", FilterMapPreview), ButtonFor("FilterExport", FilterMapExport)),
                LabelFor("MapInfo"), mapInfo);
            resultsFilter.SelectedIndexChanged += (s, e) => ApplyResultsFilter();
            retryFailed = ButtonFor("RetryFailed", RetryFailedFiles);
            retryFailed.Enabled = false;
            resultsTab = Page("ResultsTab", LabelFor("DetailsHelp"),
                Field("ResultsFilter", resultsFilter), resultsStats,
                Row(ButtonFor("Copy", () => Copy(results)), ButtonFor("Clear", ClearResults), retryFailed), results);
            Page("InspectTab", LabelFor("InspectHelp"), Field("Query", query), codepoint,
                Row(ButtonFor("Inspect", Inspect)), LabelFor("Character"), character);
            commandTab = Page("CommandTab", Field("Target", mode), Field("Host", host), Field("Executable", executable,
                    ButtonFor("Browse", () => Pick(executable))), guide, Field("Shell", shell), dry,
                useProfileInCommand, Field("CommandProfilePath", commandProfilePath, Row(ButtonFor("Browse", () => PickProfile(commandProfilePath)), HistoryButton("CommandProfilePath", () => uiState.RecentProfiles, LoadProfileFromPath))),
                profileDiffInfo,
                LabelFor("Secret"), preview, Row(ButtonFor("CopyCommand", CopyCommand),
                    ButtonFor("SaveTxt", () => SaveCommand(".txt")), ButtonFor("SaveBat", () => SaveCommand(".bat")),
                    ButtonFor("SavePs1", () => SaveCommand(".ps1"))));
            Page("AboutTab", LabelFor("Title"), new Label
                {
                    Text = typeof(MainForm).Assembly.GetName().Version + "  /  .NET Framework 4.8",
                    AutoSize = true
                }, LabelFor("Sample"), Field("FontSize", fontPoints), LabelFor("Keyboard"), LabelFor("ReleaseUrl"));

            var root = Grid(1);
            root.Dock = DockStyle.Fill;
            AddRow(root, summary);
            AddRow(root, tabs, true);
            stop.Name = "Cancel";
            stop.AccessibleName = S("Cancel");
            stop.Click += (s, e) => cancel?.Cancel();
            CancelButton = stop;
            busy.AccessibleName = S("Busy");
            AddRow(root, Row(stop, busy, state));
            Controls.Add(root);

            SetupDrop(this, HandleFormDrop);
            SetupDrop(source, paths =>
            {
                string first = paths?.FirstOrDefault(File.Exists);
                if (first != null) LoadTextFromPath(first);
            });
            SetupDrop(files, AppendFiles);
            SetupDrop(destination, paths =>
            {
                string dir = paths?.FirstOrDefault(Directory.Exists);
                if (dir != null) { destination.Text = dir; GuiUiState.AddRecent(uiState.RecentOutputFolders, dir); }
            });
            SetupDrop(inputFolder, paths =>
            {
                string dir = paths?.FirstOrDefault(Directory.Exists);
                if (dir != null) { inputFolder.Text = dir; GuiUiState.AddRecent(uiState.RecentInputFolders, dir); }
            });
            SetupDrop(outputFolder, paths =>
            {
                string dir = paths?.FirstOrDefault(Directory.Exists);
                if (dir != null) { outputFolder.Text = dir; GuiUiState.AddRecent(uiState.RecentOutputFolders, dir); }
            });
            SetupDrop(mapFile, paths =>
            {
                string file = paths?.FirstOrDefault(File.Exists);
                if (file != null) { external.Checked = true; mapFile.Text = file; GuiUiState.AddRecent(uiState.RecentMaps, file); }
            });
            SetupDrop(commandProfilePath, paths =>
            {
                string file = paths?.FirstOrDefault(File.Exists);
                if (file != null) LoadProfileFromPath(file);
            });
            host.SelectedIndexChanged += (s, e) => executable.Text = DefaultExe();
            tabs.SelectedIndexChanged += (s, e) =>
            {
                if (tabs.SelectedTab == textTab) { lastInputTab = 0; mode.SelectedIndex = 0; }
                else if (tabs.SelectedTab == filesTab) { lastInputTab = 1; mode.SelectedIndex = 1; }
                else if (tabs.SelectedTab == folderTab) { lastInputTab = 2; mode.SelectedIndex = 2; }
                UpdateCommand();
            };
            fontPoints.ValueChanged += (s, e) => Font = new Font(Font.FontFamily, (float)fontPoints.Value);
            files.TextChanged += (s, e) => { if (!updatingFilesFromRetry) ClearLastFailedSummary(); };
            foreach (var edit in new[] { files, destination, inputFolder, outputFolder, patterns,
                        excludes, replacement, log, csv, pdf, mapFile, find, diagCsv, mapFilterOutput, executable, commandProfilePath, source })
                edit.TextChanged += (s, e) => UpdateCommand();
            diagKind.TextChanged += (s, e) => UpdateCommand();
            foreach (var list in new[] { input, output, set, action, collision, mapFilterSource, mapFilterTarget, mapFilterSort, diagKind, shell, mode, diagnostics })
                list.SelectedIndexChanged += (s, e) => UpdateCommand();
            foreach (var flag in new[] { overwrite, backup, recurse, flatten, keepGoing, external, header, excludeSelfRef, hideExcludedSelfRef, resolveChains, strictValidate,
                        detailed, anonymous, excel, dry, warningsOk, mapFilterIncludeCommon, useProfileInCommand })
                flag.CheckedChanged += (s, e) => UpdateCommand();
            // Saving always uses bytes captured at conversion time. Never retain them
            // after editing the source, the output format or the active mapping.
            void InvalidateResult(object sender, EventArgs e)
            {
                outputBytes = null;
                converted.Clear();
            }
            foreach (var edit in new[] { source, replacement, mapFile }) edit.TextChanged += InvalidateResult;
            foreach (var list in new[] { output, set, action }) list.SelectedIndexChanged += InvalidateResult;
            foreach (var flag in new[] { external, header, excludeSelfRef, hideExcludedSelfRef, resolveChains }) flag.CheckedChanged += InvalidateResult;
            jobs.ValueChanged += (s, e) => UpdateCommand();
            limit.ValueChanged += (s, e) => UpdateCommand();
            diagnostics.SelectedIndex = 1;
            mapFilterSource.SelectedItem = "unicode";
            FormClosing += (s, e) =>
            {
                if (cancel != null)
                {
                    e.Cancel = true;
                    closeRequested = true;
                    cancel.Cancel();
                    return;
                }
                uiState.FontSize = (int)fontPoints.Value;
                if (WindowState == FormWindowState.Normal)
                {
                    uiState.WindowWidth = Size.Width;
                    uiState.WindowHeight = Size.Height;
                }
                ClearLastFailedSummary();
                try { uiState.Save(); } catch { }
            };
            LoadDefaultProfileOnStartup();
            UpdateCommand();
            ResumeLayout(true);
        }

        private void TextPage()
        {
            textTab = Page("TextTab", Row(ButtonFor("Load", LoadText), ButtonFor("Paste", source.Paste),
                    ButtonFor("Select", () => { source.Focus(); source.SelectAll(); }),
                    ButtonFor("Clear", () => { source.Clear(); converted.Clear(); outputBytes = null; })),
                LabelFor("Source"), source, Row(ButtonFor("Convert", () => ConvertTarget(0)),
                    ButtonFor("Copy", () => Copy(converted)), ButtonFor("Save", SaveText),
                    ButtonFor("Results", () => tabs.SelectedTab = resultsTab)),
                LabelFor("Converted"), converted);
        }

        private void FilePages()
        {
            filesTab = Page("FilesTab", LabelFor("Inputs"),
                Row(ButtonFor("Add", ChooseFiles), ButtonFor("Clear", files.Clear)), files,
                Field("Destination", destination, Row(ButtonFor("ChooseDirectory", () => Folder(destination)), HistoryButton("Destination", () => uiState.RecentOutputFolders, p => destination.Text = p))),
                LabelFor("OutputHelp"), RunButtons(1));
            folderTab = Page("FolderTab", Field("FromDirectory", inputFolder, Row(ButtonFor("Browse", () => Folder(inputFolder)), HistoryButton("FromDirectory", () => uiState.RecentInputFolders, p => inputFolder.Text = p))),
                Field("ToDirectory", outputFolder, Row(ButtonFor("Browse", () => Folder(outputFolder)), HistoryButton("ToDirectory", () => uiState.RecentOutputFolders, p => outputFolder.Text = p))),
                Row(recurse, flatten), LabelFor("Patterns"), patterns, LabelFor("Excludes"), excludes, RunButtons(2));
        }

        private FlowLayoutPanel RunButtons(int target) =>
            Row(ButtonFor("List", () => ConvertTarget(target, list: true)),
                ButtonFor("Preview", () => ConvertTarget(target, test: true)),
                ButtonFor("Run", () => ConvertTarget(target)), ButtonFor("Settings", () => tabs.SelectedTab = settingsTab));

        private void SettingsPage()
        {
            settingsTab = Page("SettingsTab", LabelFor("EncodingHelp"), Field("InputEncoding", input),
                Field("OutputEncoding", output), Field("Set", set), Field("Action", action),
                Field("Replacement", replacement), LabelFor("RemoveWarning"), Row(overwrite, backup, keepGoing),
                Field("Collision", collision), Field("Jobs", jobs), LabelFor("ReportsHelp"),
                Field("Log", log, ButtonFor("Browse", () => PickOutput(log, ".txt"))),
                Field("Csv", csv, ButtonFor("Browse", () => PickOutput(csv, ".csv"))),
                Field("Pdf", pdf, ButtonFor("Browse", () => PickOutput(pdf, ".pdf"))),
                Field("Limit", limit), Row(detailed, anonymous, excel),
                Field("Diagnostics", diagnostics), warningsOk,
                Row(ButtonFor("SaveProfile", SaveProfile), ButtonFor("LoadProfile", LoadProfile), saveMinimalProfile));
        }

        private static TextBox Box(string key, int lines = 1, bool readOnly = false)
        {
            return new TextBox
            {
                Name = key, AccessibleName = S(key),
                Dock = lines > 1 ? DockStyle.Fill : DockStyle.None,
                Anchor = lines > 1 ? (AnchorStyles.Top | AnchorStyles.Left) : (AnchorStyles.Left | AnchorStyles.Right),
                WordWrap = false,
                Multiline = lines > 1, ScrollBars = lines > 1 ? ScrollBars.Both : ScrollBars.None,
                ReadOnly = readOnly, MaxLength = 0, MinimumSize = new Size(120, lines > 1 ? lines * 20 : 0)
            };
        }

        private static ComboBox Combo(string key, params string[] entries)
        {
            var box = new ComboBox
            {
                Name = key, AccessibleName = S(key), DropDownStyle = ComboBoxStyle.DropDownList,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
                Margin = new Padding(3, 3, 3, 4),
                MinimumSize = new Size(160, 0)
            };
            box.Items.AddRange(entries);
            box.SelectedIndex = 0;
            return box;
        }

        private static ComboBox EditableCombo(string key, params string[] entries)
        {
            var box = new ComboBox
            {
                Name = key, AccessibleName = S(key), DropDownStyle = ComboBoxStyle.DropDown,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
                Margin = new Padding(3, 3, 3, 4),
                MinimumSize = new Size(160, 0)
            };
            box.Items.AddRange(entries);
            box.SelectedIndex = 0;
            return box;
        }

        private static CheckBox Check(string key, bool check = false) =>
            new CheckBox { Name = key, AccessibleName = S(key), AutoSize = true, Text = S(key), Checked = check };

        private static Label LabelFor(string key) =>
            new Label { Text = S(key), AutoSize = true, Anchor = AnchorStyles.Left, UseMnemonic = false };

        private Button ButtonFor(string key, Action onClick)
        {
            var button = new Button { Name = key, Text = S(key), AutoSize = true, AccessibleName = S(key) };
            button.Click += (s, e) =>
            {
                try { onClick(); }
                catch (Exception ex) { ShowError(ex); }
            };
            return button;
        }

        private static TableLayoutPanel Grid(int columns)
        {
            return new TableLayoutPanel
            {
                ColumnCount = columns, RowCount = 0, Margin = Padding.Empty,
                AutoSizeMode = AutoSizeMode.GrowAndShrink
            };
        }

        private static void AddRow(TableLayoutPanel table, Control control, bool fill = false)
        {
            control.TabIndex = table.RowCount;
            table.RowStyles.Add(fill ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.AutoSize));
            table.Controls.Add(control, 0, table.RowCount++);
        }

        private static TableLayoutPanel Field(string key, Control field, Control browse = null)
        {
            var table = Grid(browse == null ? 2 : 3);
            table.AutoSize = true;
            table.Dock = DockStyle.Top;
            table.Padding = new Padding(0, 1, 0, 2);
            table.RowCount = 1;
            table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            table.Controls.Add(LabelFor(key), 0, 0);
            field.Name = key;
            field.AccessibleName = S(key);
            field.TabIndex = 1;
            if (field is NumericUpDown) field.Anchor = AnchorStyles.Left;
            table.Controls.Add(field, 1, 0);
            if (browse != null)
            {
                if (browse is Button)
                {
                    browse.AccessibleName = S(key) + " " + browse.Text;
                    browse.Anchor = AnchorStyles.Left;
                }
                else if (browse is FlowLayoutPanel flp)
                {
                    flp.Dock = DockStyle.None;
                    flp.Anchor = AnchorStyles.Left;
                    flp.AutoSizeMode = AutoSizeMode.GrowAndShrink;
                    flp.WrapContents = false;
                    flp.Margin = Padding.Empty;
                }
                browse.TabIndex = 2;
                table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
                table.Controls.Add(browse, 2, 0);
            }
            if (field is ComboBox combo)
            {
                void SyncHeight()
                {
                    int minHeight = Math.Max(combo.PreferredHeight, combo.Height) + combo.Margin.Vertical + table.Padding.Vertical;
                    if (table.MinimumSize.Height != minHeight)
                    {
                        table.MinimumSize = new Size(0, minHeight);
                    }
                    table.PerformLayout();
                    table.Parent?.PerformLayout();
                }
                combo.HandleCreated += (s, e) => SyncHeight();
                combo.FontChanged += (s, e) => SyncHeight();
                combo.SizeChanged += (s, e) => SyncHeight();
                table.FontChanged += (s, e) => SyncHeight();
                table.VisibleChanged += (s, e) => SyncHeight();
                SyncHeight();
            }
            return table;
        }

        private static FlowLayoutPanel Row(params Control[] controls)
        {
            var row = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Top, Margin = Padding.Empty };
            foreach (var control in controls)
            {
                control.TabIndex = row.Controls.Count;
                row.Controls.Add(control);
            }
            return row;
        }

        private TabPage Page(string key, params Control[] controls)
        {
            var page = new TabPage(S(key)) { Name = key, AutoScroll = true, Padding = new Padding(6) };
            var table = Grid(1);
            table.Dock = DockStyle.Fill;
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            bool flexible = false;
            foreach (Control child in controls)
            {
                bool fill = child is TextBox box && box.Multiline;
                AddRow(table, child, fill);
                flexible |= fill;
            }
            if (!flexible) AddRow(table, new Panel { Size = Size.Empty }, true);
            // Allow scrolling to the last action even at large fonts on a small desktop.
            void Measure()
            {
                int width = Font.Height * 21;
                int height = controls.Sum(x => x.Margin.Vertical + (x is TextBox t && t.Multiline
                    ? Math.Max(t.MinimumSize.Height, Font.Height * 3)
                    : Math.Max(x.MinimumSize.Height, x.GetPreferredSize(new Size(Math.Max(width, page.ClientSize.Width - 36), 0)).Height)));
                table.MinimumSize = new Size(width, height + 10);
            }
            page.Controls.Add(table);
            page.Resize += (s, e) => Measure();
            page.FontChanged += (s, e) => Measure();
            page.VisibleChanged += (s, e) => Measure();
            tabs.TabPages.Add(page);
            return page;
        }
    }
}
