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
    if ((Find-Widget 'Converted').Text -cne '高崎吉') { throw ('Conversion failed ' + (Find-Widget 'Results').Text) }
    $tabs.SelectedIndex = 4
    (Find-Widget 'Validate').PerformClick()
    Wait-Widget
    if ((Find-Widget 'MapInfo').Text -notmatch '[0-9A-Fa-f]{64}') { throw 'No map hash' }
    $tabs.SelectedIndex = 5
    (Find-Widget 'Query').Text = '髙'
    (Find-Widget 'Inspect').PerformClick()
    Wait-Widget
    if ((Find-Widget 'Character').Text -notmatch '9AD9') { throw 'No code point' }
    $tabs.SelectedIndex = 8
    (Find-Widget 'FontSize').Value = 14
    if ($form.Font.SizeInPoints -lt 13) { throw 'Font did not change' }
    $tabs.SelectedIndex = 1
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

    $tabs.SelectedIndex = 2
    (Find-Widget 'FromDirectory').Text = $root
    (Find-Widget 'ToDirectory').Text = $outDir
    (Find-Widget 'Excludes').Text = '*.tmp'
    (Find-Widget 'Recurse').Checked = $true
    (Find-Widget 'Flatten').Checked = $true
    $tabs.SelectedIndex = 7
    (Find-Widget 'Dry').Checked = $true
    $preview = (Find-Widget 'Command').Text
    foreach ($option in @('JisDegradation.Cli.exe', '--recursive', '--flatten', '--exclude', '*.tmp', '--dry-run')) {
        if (!$preview.Contains($option)) { throw "No $option in preview" }
    }

    $tabs.SelectedIndex = 0
    $difficult = '髙 〓 & echo x >injected & %TEMP% ! ^ $ ` '' " ' + [char]0x2019 + ' $(exit 43) ' + "`r`n" + 'trail\'
    $text.Text = $difficult
    $tabs.SelectedIndex = 7
    (Find-Widget 'Dry').Checked = $false
    foreach ($exe in @($App, $Cli)) {
        (Find-Widget 'Executable').Text = $exe
        $preview = (Find-Widget 'Command').Text
        if ($preview -notmatch "'--packed' '([^']+)'") { throw 'Packed preview unavailable' }
        $decoded = [JisDegradation.CommandLine.ShellCommand]::Expand([string[]]@('--packed', $Matches[1]))
        if ($decoded[0] -cne 'convert-text' -or $decoded[2] -cne $difficult) { throw 'Argument round-trip failed' }
        foreach ($program in @('cmd.exe', 'powershell.exe', 'pwsh.exe')) {
            Test-Generated $exe $program "髙 〓 & ' `$() " $false
            Test-Generated $exe $program $difficult $false
            Test-Generated $exe $program $difficult $true
            Write-Output "$program / $([IO.Path]::GetFileName($exe)) — byte comparisons passed."
        }
    }
}
finally {
    $form.Dispose()
    [IO.Directory]::Delete($root, $true)
}
