$ErrorActionPreference = 'Stop'
$version = ([xml](Get-Content Directory.Build.props -Raw)).Project.PropertyGroup.Version
if ($env:GITHUB_REF_TYPE -eq 'tag' -and $env:GITHUB_REF_NAME -cne "v$version") { throw 'Version mismatch' }
New-Item -Type Directory dist | Out-Null
Copy-Item src/JisDegradation.App/bin/Release/net48/JisDegradation.exe dist/
Copy-Item stage/cli/JisDegradation.Cli.exe dist/
$assemblies = @(Get-ChildItem dist/*.exe) + @(Get-ChildItem src/JisDegradation.Core/bin/Release/*/JisDegradation.Core.dll) + @(Get-ChildItem src/JisDegradation.Reporting/bin/Release/*/JisDegradation.Reporting.dll)
foreach ($item in $assemblies) {
    $info = $item.VersionInfo
    if ("$($info.FileMajorPart).$($info.FileMinorPart).$($info.FileBuildPart)" -cne $version) {
        throw "Unexpected version for $item $($info.FileVersion)"
    }
}
dotnet pack src/JisDegradation.Core -c Release --no-build -o dist
if ($LASTEXITCODE) { throw 'Pack failed' }
