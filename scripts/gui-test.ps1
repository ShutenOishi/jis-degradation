param(
    [Parameter(Mandatory)][string] $App,
    [Parameter(Mandatory)][string] $Cli
)

$ErrorActionPreference = 'Stop'
$App = (Resolve-Path -LiteralPath $App).Path
$Cli = (Resolve-Path -LiteralPath $Cli).Path
# The Forms test must load the same CLR as the production executable.
if ($PSVersionTable.PSEdition -ne 'Desktop') {
    & powershell.exe -NoLogo -NoProfile -STA -NonInteractive -File $PSCommandPath -App $App -Cli $Cli
    if ($LASTEXITCODE -ne 0) { throw "Windows Forms test failed ($LASTEXITCODE)" }
    return
}

Add-Type -AssemblyName System.Windows.Forms
[void][Reflection.Assembly]::LoadFrom($App)
[Windows.Forms.Application]::EnableVisualStyles()
$root = Join-Path ([IO.Path]::GetTempPath()) ('jis-gui-' + [Guid]::NewGuid().ToString('N'))
[void][IO.Directory]::CreateDirectory($root)
$utf8 = [Text.UTF8Encoding]::new($false, $true)

function Assert-ComboBoxesNotClipped([int]$FontSize) {
    $tabs.SelectedTab = $tabs.TabPages['AboutTab']
    (Find-Widget 'FontSize').Value = $FontSize
    [Windows.Forms.Application]::DoEvents()
    $checked = 0
    foreach ($tabName in @('SettingsTab', 'MapTab', 'CommandTab')) {
        $page = $tabs.TabPages[$tabName]
        $tabs.SelectedTab = $page
        $page.PerformLayout()
        [Windows.Forms.Application]::DoEvents()
        $queue = [Collections.Generic.Queue[Windows.Forms.Control]]::new()
        $queue.Enqueue($page)
        while ($queue.Count -gt 0) {
            $ctrl = $queue.Dequeue()
            foreach ($child in $ctrl.Controls) {
                $queue.Enqueue($child)
                if ($child -is [Windows.Forms.ComboBox]) {
                    $checked++
                    $parent = $child.Parent
                    $outer = $parent.Parent
                    if ($child.Height -lt $child.PreferredHeight) {
                        throw "ComboBox $($child.Name) shrunk at ${FontSize}pt: Height=$($child.Height) < PreferredHeight=$($child.PreferredHeight)"
                    }
                    if ($child.Top -lt $parent.Padding.Top) {
                        throw "ComboBox $($child.Name) clipped at top (${FontSize}pt): Top=$($child.Top) < Padding.Top=$($parent.Padding.Top)"
                    }
                    if ($child.Bottom -gt ($parent.ClientSize.Height - $parent.Padding.Bottom)) {
                        throw "ComboBox $($child.Name) clipped at bottom (${FontSize}pt): Top=$($child.Top) Height=$($child.Height) PreferredHeight=$($child.PreferredHeight) Bottom=$($child.Bottom) Margin=$($child.Margin) ParentClientHeight=$($parent.ClientSize.Height) ParentPadding=$($parent.Padding) ParentMin=$($parent.MinimumSize)"
                    }
                    $requiredParentHeight = $child.Height + $child.Margin.Vertical + $parent.Padding.Vertical
                    if ($parent.Height -lt $requiredParentHeight) {
                        throw "ComboBox $($child.Name) parent row too short (${FontSize}pt): ParentHeight=$($parent.Height) < Required=$requiredParentHeight"
                    }
                    if ($outer -ne $null -and $parent.Bottom -gt $outer.ClientSize.Height) {
                        throw "ComboBox $($child.Name) row clipped by page table (${FontSize}pt): RowBottom=$($parent.Bottom) > OuterHeight=$($outer.ClientSize.Height)"
                    }
                }
            }
        }
    }
    if ($checked -lt 13) {
        throw "Expected at least 13 ComboBoxes to be checked at ${FontSize}pt, got $checked"
    }
    Write-Output "ComboBox geometry check passed at ${FontSize}pt ($checked ComboBoxes)."
}


function Assert-FieldLabelsAligned([int]$FontSize) {
    $tabs.SelectedTab = $tabs.TabPages['AboutTab']
    (Find-Widget 'FontSize').Value = $FontSize
    [Windows.Forms.Application]::DoEvents()
    $checked = 0
    foreach ($page in $tabs.TabPages) {
        $tabs.SelectedTab = $page
        $page.PerformLayout()
        [Windows.Forms.Application]::DoEvents()
        $queue = [Collections.Generic.Queue[Windows.Forms.Control]]::new()
        $queue.Enqueue($page)
        while ($queue.Count -gt 0) {
            $ctrl = $queue.Dequeue()
            foreach ($child in $ctrl.Controls) {
                $queue.Enqueue($child)
                if ($child -is [Windows.Forms.TableLayoutPanel] -and $child.RowCount -eq 1 -and $child.ColumnCount -ge 2) {
                    $label = $child.GetControlFromPosition(0, 0)
                    $field = $child.GetControlFromPosition(1, 0)
                    if ($label -is [Windows.Forms.Label] -and $field -ne $null) {
                        $checked++
                        $labelCenter = $label.Top + ($label.Height / 2.0)
                        $fieldCenter = $field.Top + ($field.Height / 2.0)
                        $diff = [Math]::Abs($labelCenter - $fieldCenter)
                        if ($diff -gt 4.0) {
                            throw "Label '$($label.Text)' misaligned with '$($field.Name)' on $($page.Name) (${FontSize}pt): labelCenter=$labelCenter fieldCenter=$fieldCenter diff=$diff"
                        }
                        if ($child.ColumnCount -ge 3) {
                            $browse = $child.GetControlFromPosition(2, 0)
                            if ($browse -ne $null) {
                                $browseCenter = $browse.Top + ($browse.Height / 2.0)
                                $bDiff = [Math]::Abs($browseCenter - $fieldCenter)
                                if ($bDiff -gt 4.0) {
                                    throw "Browse control misaligned with '$($field.Name)' on $($page.Name) (${FontSize}pt): browseCenter=$browseCenter fieldCenter=$fieldCenter diff=$bDiff"
                                }
                                if ($browse -is [Windows.Forms.FlowLayoutPanel] -and $browse.Controls.Count -gt 1) {
                                    $firstTop = $browse.Controls[0].Top
                                    foreach ($bChild in $browse.Controls) {
                                        if ([Math]::Abs($bChild.Top - $firstTop) -gt 2) {
                                            throw "Browse FlowLayoutPanel wrapped on '$($field.Name)' (${FontSize}pt)"
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
            }
        }
    }
    if ($checked -lt 20) {
        throw "Expected at least 20 Field rows to be checked at ${FontSize}pt, got $checked"
    }
    Write-Output "Field label alignment check passed at ${FontSize}pt ($checked fields)."
}

function Find-Widget($Name) {
    $matchesFound = $form.Controls.Find($Name, $true)
    if ($matchesFound.Length -eq 0) { throw "Cannot find $Name" }
    return $matchesFound[0]
}

function Wait-Widget {
    $watch = [Diagnostics.Stopwatch]::StartNew()
    while (!$tabs.Enabled) {
        if ($watch.Elapsed.TotalSeconds -gt 30) { throw 'GUI did not finish within 30 seconds' }
        [Windows.Forms.Application]::DoEvents()
        Start-Sleep -Milliseconds 20
    }
    [Windows.Forms.Application]::DoEvents()
}

function Invoke-Generated([string]$Program, [string]$Parameters) {
    $start = [Diagnostics.ProcessStartInfo]::new($Program, $Parameters)
    $start.WorkingDirectory = $root
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $child = [Diagnostics.Process]::Start($start)
    try {
        if (!$child.WaitForExit(30000)) {
            $child.Kill()
            throw "$Program timed out"
        }
        if ($child.ExitCode -ne 0) { throw "$Program returned $($child.ExitCode)" }
    }
    finally { $child.Dispose() }
}

function Test-BrokenPipe([string]$Exe) {
    $start = [Diagnostics.ProcessStartInfo]::new($Exe, 'convert --input cancel-me.txt --output - --quiet')
    $start.WorkingDirectory = $root
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.RedirectStandardOutput = $true
    $child = [Diagnostics.Process]::Start($start)
    try {
        $stream = $child.StandardOutput.BaseStream
        $read = $stream.ReadAsync([byte[]]::new(1), 0, 1)
        if (!$read.Wait(30000) -or $read.Result -ne 1) { throw 'No data in pipe' }
        $stream.Close()
        if (!$child.WaitForExit(30000) -or $child.ExitCode -ne 6) {
            throw "Broken pipe did not report output failure for $Exe"
        }
    }
    finally {
        if (!$child.HasExited) { $child.Kill() }
        $child.Dispose()
    }
}

function Test-Generated([string]$Exe, [string]$Shell, [string]$Value, [bool]$UseFile) {
    $isPs = $Shell -ne 'cmd.exe'
    $path = Join-Path $root "出力 & ! %TEMP%.txt"
    [string[]]$vector = @('convert-text', '--text', $Value, '--charset', 'unicode',
        '--map', 'builtin', '--replacement', '〓', '--output-encoding', 'utf8', '--output', $path)
    $packed = [JisDegradation.CommandLine.ShellCommand]::Pack($vector)
    if ($UseFile) {
        $file = Join-Path $root "設定 ! %TEMP%.args"
        [IO.File]::WriteAllText($file, $packed, [Text.Encoding]::ASCII)
        $vector = @('--args-file', $file)
    }
    $script = [JisDegradation.CommandLine.ShellCommand]::Format($Exe, $vector, $isPs, $true)
    if ($isPs) {
        [IO.File]::WriteAllText((Join-Path $root 'test.ps1'), $script, [Text.Encoding]::UTF8)
        Invoke-Generated $Shell '-NoLogo -NoProfile -NonInteractive -File test.ps1'
    }
    else {
        [IO.File]::WriteAllText((Join-Path $root 'test.bat'), $script, [Text.Encoding]::ASCII)
        Invoke-Generated $Shell '/d /v:on /c test.bat'
    }
    $actual = [Convert]::ToBase64String([IO.File]::ReadAllBytes($path))
    $expected = [Convert]::ToBase64String($utf8.GetBytes($Value.Replace('髙', '高')))
    if ($actual -cne $expected) { throw "$Shell lost data" }
    if (Test-Path -LiteralPath (Join-Path $root 'injected')) { throw "$Shell executed input text" }
    [IO.File]::Delete($path)
}

$form = [JisDegradation.App.MainForm]::new()
try {
    $form.Show()
    [Windows.Forms.Application]::DoEvents()
    $tabs = Find-Widget 'Tabs'
    if ($tabs.TabCount -ne 9) { throw 'Missing tabs' }
    $text = Find-Widget 'Source'
    if (!$text.AccessibleName) { throw 'Missing accessible name' }
    $text.Text = '髙﨑𠮷'
    (Find-Widget 'Convert').PerformClick()
    Wait-Widget
    if ((Find-Widget 'Converted').Text -cne '高﨑吉') { throw ('Conversion failed ' + (Find-Widget 'Results').Text) }
    $text.Text = '髙'
    if ((Find-Widget 'Converted').Text.Length) { throw 'Stale result after edit' }
    (Find-Widget 'Convert').PerformClick()
    Wait-Widget
    if ((Find-Widget 'Converted').Text -cne '高') { throw 'Conversion after edit failed' }
    $expectedTabs = @('TextTab', 'FilesTab', 'FolderTab', 'SettingsTab', 'MapTab', 'ResultsTab', 'InspectTab', 'CommandTab', 'AboutTab')
    $actualTabs = @($tabs.TabPages | ForEach-Object { $_.Name })
    if (($actualTabs -join ',') -cne ($expectedTabs -join ',')) {
        throw ('Unexpected tab order: ' + ($actualTabs -join ','))
    }
    $tabs.SelectedTab = $tabs.TabPages['SettingsTab']
    (Find-Widget 'Set').SelectedIndex = 2
    if ((Find-Widget 'Converted').Text.Length) { throw 'Stale result after settings change' }
    (Find-Widget 'Set').SelectedIndex = 0
    $tabs.SelectedTab = $tabs.TabPages['MapTab']
    (Find-Widget 'Validate').PerformClick()
    Wait-Widget
    if ((Find-Widget 'MapInfo').Text -notmatch '[0-9A-Fa-f]{64}') { throw 'No map hash' }
    (Find-Widget 'MapFilterSourceRange').SelectedIndex = 0
    (Find-Widget 'MapFilterTargetRange').SelectedIndex = 2
    (Find-Widget 'MapFilterSort').SelectedIndex = 1
    (Find-Widget 'FilterPreview').PerformClick()
    Wait-Widget
    $filterInfo = (Find-Widget 'MapInfo').Text
    if (!$filterInfo.Contains('残存 26件') -or !$filterInfo.Contains('除去 21597件')) {
        throw ('Filter preview failed ' + $filterInfo)
    }
    $guiFiltered = Join-Path $root 'gui-filtered.csv'
    (Find-Widget 'MapFilterOutput').Text = $guiFiltered
    (Find-Widget 'FilterExport').PerformClick()
    Wait-Widget
    if (!(Test-Path -LiteralPath $guiFiltered)) { throw 'GUI filter export did not create file' }
    $guiFilteredBytes = [Convert]::ToBase64String([IO.File]::ReadAllBytes($guiFiltered))
    $tabs.SelectedTab = $tabs.TabPages['InspectTab']
    (Find-Widget 'Query').Text = '髙'
    (Find-Widget 'Inspect').PerformClick()
    Wait-Widget
    if ((Find-Widget 'Character').Text -notmatch '9AD9') { throw 'No code point' }
    Assert-ComboBoxesNotClipped 11
    Assert-FieldLabelsAligned 11
    Assert-ComboBoxesNotClipped 20
    Assert-FieldLabelsAligned 20
    Assert-ComboBoxesNotClipped 14
    Assert-FieldLabelsAligned 14
    $tabs.SelectedTab = $tabs.TabPages['AboutTab']
    if ($form.Font.SizeInPoints -lt 13) { throw 'Font did not change' }
    $tabs.SelectedTab = $tabs.TabPages['FilesTab']
    $sourcePath = Join-Path $root 'cancel-me.txt'
    $outDir = Join-Path $root 'out'
    [void][IO.Directory]::CreateDirectory($outDir)
    [IO.File]::WriteAllText($sourcePath, ('A' * 8388608), $utf8)
    (Find-Widget 'Inputs').Text = $sourcePath
    (Find-Widget 'Destination').Text = $outDir
    (Find-Widget 'Run').PerformClick()
    if ($tabs.Enabled -or !(Find-Widget 'Cancel').Enabled) { throw 'Operation did not yield to UI' }
    (Find-Widget 'Cancel').PerformClick()
    Wait-Widget
    if (Test-Path -LiteralPath (Join-Path $outDir 'cancel-me.txt')) { throw 'Cancelled output committed' }

    $tabs.SelectedTab = $tabs.TabPages['FolderTab']
    (Find-Widget 'FromDirectory').Text = $root
    (Find-Widget 'ToDirectory').Text = $outDir
    (Find-Widget 'Excludes').Text = '*.tmp'
    (Find-Widget 'Recurse').Checked = $true
    (Find-Widget 'Flatten').Checked = $true
    (Find-Widget 'Diagnostics').SelectedIndex = 2
    (Find-Widget 'WarningsOk').Checked = $true
    (Find-Widget 'Anonymous').Checked = $true
    (Find-Widget 'Continue').Checked = $true
    $tabs.SelectedTab = $tabs.TabPages['CommandTab']
    (Find-Widget 'Dry').Checked = $true
    $preview = (Find-Widget 'Command').Text
    foreach ($option in @('JisDegradation.Cli.exe', '--recursive', '--flatten', '--exclude', '*.tmp', '--dry-run',
        '--quiet', '--warnings-as-success', '--anonymous', '--continue-on-error')) {
        if (!$preview.Contains($option)) { throw "No $option in preview" }
    }
    if ($preview.Contains('--verbose')) { throw 'Conflicting diagnostics' }

    $tabs.SelectedTab = $tabs.TabPages['TextTab']
    $difficult = '髙 〓 & echo x >injected & %TEMP% ! ^ $ ` '' " ' + [char]0x2019 + ' $(exit 43) ' + "`r`n" + 'trail\'
    $text.Text = $difficult
    $tabs.SelectedTab = $tabs.TabPages['CommandTab']
    (Find-Widget 'Dry').Checked = $false
    foreach ($exe in @($App, $Cli)) {
        Test-BrokenPipe $exe
        (Find-Widget 'Executable').Text = $exe
        $preview = (Find-Widget 'Command').Text
        if ($preview.Contains('--packed')) { throw 'Deprecated --packed should not be generated' }
        if (!$preview.Contains('convert-text') -or !$preview.Contains('--text-base64')) { throw 'Readable preview unavailable' }
        foreach ($program in @('cmd.exe', 'powershell.exe', 'pwsh.exe')) {
            Test-Generated $exe $program "髙 〓 & ' `$() " $false
            Test-Generated $exe $program $difficult $false
            Test-Generated $exe $program $difficult $true
            Write-Output "$program / $([IO.Path]::GetFileName($exe)) — byte comparisons passed."
        }
    }

    # Convert using the actual form, then run the exact command from its
    # preview through PowerShell and compare the resulting bytes.
    $inFile = Join-Path $root '日本語 ! &.dat'
    $outFile = Join-Path $outDir '日本語 ! &.dat'
    $mapFile = Join-Path $root '外部 % !.csv'
    [IO.File]::WriteAllText($inFile, '髙😀', $utf8)
    [IO.File]::WriteAllText($mapFile, "髙,山`r`n", [Text.Encoding]::UTF8)
    (Find-Widget 'MapFile').Text = $mapFile
    (Find-Widget 'External').Checked = $true
    (Find-Widget 'Header').Checked = $false
    (Find-Widget 'Replacement').Text = '？'
    (Find-Widget 'Patterns').Text = '*.dat'
    $tabs.SelectedTab = $tabs.TabPages['FolderTab']
    $runButton = $tabs.SelectedTab.Controls.Find('Run', $true)[0]
    $runButton.PerformClick()
    Wait-Widget
    if ($tabs.SelectedTab.Name -cne 'ResultsTab') { throw ('Expected auto-switch to ResultsTab, got ' + $tabs.SelectedTab.Name) }
    $reference = [Convert]::ToBase64String([IO.File]::ReadAllBytes($outFile))
    if ($reference -cne [Convert]::ToBase64String($utf8.GetBytes(([char]0xFEFF).ToString() + '山？'))) {
        throw 'Form conversion did not use all selected settings'
    }
    [IO.File]::Delete($outFile)
    $tabs.SelectedTab = $tabs.TabPages['CommandTab']
    foreach ($exe in @($App, $Cli)) {
        (Find-Widget 'Executable').Text = $exe
        $script = (Find-Widget 'Command').Text + "`r`nexit `$LASTEXITCODE`r`n"
        [IO.File]::WriteAllText((Join-Path $root 'preview.ps1'), $script, [Text.Encoding]::UTF8)
        Invoke-Generated 'powershell.exe' '-NoLogo -NoProfile -NonInteractive -File preview.ps1'
        if ([Convert]::ToBase64String([IO.File]::ReadAllBytes($outFile)) -cne $reference) {
            throw "GUI preview and form differ for $exe"
        }
        [IO.File]::Delete($outFile)
    }

    # Round-trip the GUI-generated short --profile command (with override) on both EXEs.
    $profPath = Join-Path $root 'short-cmd.json'
    $profObj = New-Object JisDegradation.CommandLine.ConversionProfile
    $profObj.OutputEncoding = 'utf8-bom'
    $profObj.Charset = 'jis0213'
    $profObj.Map = $mapFile
    $profObj.MapHasHeader = $false
    $profObj.Replacement = '〓'
    $profObj.DiagnosticsLevel = 'quiet'
    $profObj.WarningsAsSuccess = $true
    $profObj.Anonymous = $true
    $profObj.ContinueOnError = $true
    [IO.File]::WriteAllText($profPath, $profObj.ToJson(), $utf8)
    (Find-Widget 'CommandProfilePath').Text = $profPath
    (Find-Widget 'UseProfileInCommand').Checked = $true
    $tabs.SelectedTab = $tabs.TabPages['CommandTab']
    (Find-Widget 'Target').SelectedIndex = 2
    (Find-Widget 'Dry').Checked = $false
    foreach ($exe in @($App, $Cli)) {
        (Find-Widget 'Executable').Text = $exe
        $preview = (Find-Widget 'Command').Text
        if (!$preview.Contains('--profile') -or !$preview.Contains('--replacement')) {
            throw "Short --profile preview missing expected args: $preview"
        }
        if ($preview.Contains('--charset') -or $preview.Contains('--output-encoding')) {
            throw "Short --profile preview should omit matching profile options: $preview"
        }
        $script = $preview + "`r`nexit `$LASTEXITCODE`r`n"
        [IO.File]::WriteAllText((Join-Path $root 'profile-preview.ps1'), $script, [Text.Encoding]::UTF8)
        Invoke-Generated 'powershell.exe' '-NoLogo -NoProfile -NonInteractive -File profile-preview.ps1'
        if ([Convert]::ToBase64String([IO.File]::ReadAllBytes($outFile)) -cne $reference) {
            throw "Short --profile command output differs for $exe"
        }
        [IO.File]::Delete($outFile)
    }
    (Find-Widget 'UseProfileInCommand').Checked = $false

    # Verify ScanTarget command generation and execution
    $tabs.SelectedTab = $tabs.TabPages['TextTab']
    (Find-Widget 'Source').Text = '髙あ'
    $tabs.SelectedTab = $tabs.TabPages['CommandTab']
    (Find-Widget 'Target').SelectedIndex = 5
    foreach ($exe in @($App, $Cli)) {
        (Find-Widget 'Executable').Text = $exe
        $scanPreview = (Find-Widget 'Command').Text
        if (!$scanPreview.Contains('scan') -or !$scanPreview.Contains('--text')) { throw "scan preview invalid: $scanPreview" }
        $script = $scanPreview + "`r`nexit `$LASTEXITCODE`r`n"
        [IO.File]::WriteAllText((Join-Path $root 'scan-preview.ps1'), $script, [Text.Encoding]::UTF8)
        Invoke-Generated 'powershell.exe' '-NoLogo -NoProfile -NonInteractive -File scan-preview.ps1'
    }

    # Round-trip the GUI-generated filter-map command on both EXEs.
    $cmdFiltered = Join-Path $root 'cmd-filtered.csv'
    (Find-Widget 'External').Checked = $false
    (Find-Widget 'MapFilterOutput').Text = $cmdFiltered
    $tabs.SelectedTab = $tabs.TabPages['CommandTab']
    (Find-Widget 'Target').SelectedIndex = 3
    (Find-Widget 'Dry').Checked = $false
    foreach ($exe in @($App, $Cli)) {
        (Find-Widget 'Executable').Text = $exe
        $preview = (Find-Widget 'Command').Text
        if (!$preview.Contains('filter-map') -or !$preview.Contains('--source-range') -or !$preview.Contains('--target-range') -or !$preview.Contains('--sort')) {
            throw "filter-map preview missing expected arguments: $preview"
        }
        $script = $preview + "`r`nexit `$LASTEXITCODE`r`n"
        [IO.File]::WriteAllText((Join-Path $root 'filter-preview.ps1'), $script, [Text.Encoding]::UTF8)
        Invoke-Generated 'powershell.exe' '-NoLogo -NoProfile -NonInteractive -File filter-preview.ps1'
        if ([Convert]::ToBase64String([IO.File]::ReadAllBytes($cmdFiltered)) -cne $guiFilteredBytes) {
            throw "GUI filter-map preview and form differ for $exe"
        }
        [IO.File]::Delete($cmdFiltered)
    }
}
finally {
    $form.Dispose()
    [IO.Directory]::Delete($root, $true)
}
