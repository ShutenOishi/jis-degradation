param([string]$Exe = '.\JisDegradation.Cli.exe')
& $Exe convert --input "$PSScriptRoot\input.txt" --input-encoding utf8 --output converted.txt --output-encoding utf8-bom --charset jis0213 --map builtin --csv-log changes.csv --details --pdf report.pdf
exit $LASTEXITCODE
