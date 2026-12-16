# JIS Degradation

[Download v0.6.0](https://github.com/ShutenOishi/jis-degradation/releases/tag/v0.6.0) · [User Guide (HowToUse.en.txt)](HowToUse.en.txt) · [日本語](README.md)

Convert Unicode text with a one-pass mapping, then check the requested repertoire and encoding independently. No network service is required.

- **Built-in Map (`builtin`)**: Embeds **21,623 entries** generated from the official IPA/CITPC **MJ Degradation Map 1.2.0** (CC BY-SA 2.1 JP; 12,561 single-scalar + 8,973 IVS + 89 SVS, all targets within JIS X 0213), together with its deterministic generator (`tools/generate-mj-map/`). Custom external CSV maps are also supported.
- **Map Load Rules**: By default, self-references are excluded and non-cyclic chains are statically flattened on map load (`--keep-self-ref` / `--no-resolve-chains` restore legacy behavior; `--hide-excluded-self-ref` suppresses excluded self-reference diagnostics; cycles fail validation with exit code 3).

## Choosing a Package

- **Windows GUI & Compatibility CLI**: Open `JisDegradation.exe` from the Windows ZIP (requires x64 Windows and .NET Framework 4.8 or later). Includes unified GUI/CLI `version: 2` JSON profile save/load, auto-loading of `JisDegradation.profile.json` next to the EXE, short `--profile` CLI command generation, minimal diff-only profile save, grouped load diff preview, `profile init/validate/show` CLI helpers, and map diagnostics kind filter.
- **Native AOT Batch CLI**: Choose `JisDegradation.Cli.exe` or `cli-win-x64.zip` (self-contained Native AOT executable, no .NET runtime required). Supports deterministic multi-file parallelism (`--jobs N`) and strict map validation (`validate-map --strict`). Both CLIs accept identical options.
- **.NET SDK**: Use `sdk.zip` (DLLs, XML documentation, consumer sample) or install `JisDegradation.Core` nupkg from a local source. Core targets `net48`, `netstandard2.0`, and `net10.0`; Reporting targets `net48` and `net10.0`.
- **Reference Data & MJ Map Pack**: `character-sets.zip` contains 16 repertoire CSVs and `manifest.json`. `sample-mappings.zip` includes sample CSVs and `mj-degradation-1.2.0.csv`. `jis-degradation-0.6.0-mj-map.zip` bundles the minimal CSV (21,623 entries), raw CSV (31,677 entries), full metadata CSV (64,200 rows across 58,862 MJ glyphs), validation/duplicate reports, and CC BY-SA 2.1 JP license texts.
- **Checksum Verification**: Verify downloads against `SHA256SUMS.txt` using the bundled `scripts/verify-checksums.ps1`, `sha256sum -c SHA256SUMS.txt` (Linux), `shasum -a 256 -c SHA256SUMS.txt` (macOS), or PowerShell `Get-FileHash`.

## Quick Start

```powershell
.\JisDegradation.Cli.exe convert --input input.txt --input-encoding utf8 --output new.txt --output-encoding utf8-bom --charset jis0213 --map builtin --on-unmappable abort
```

- **Encoding & Repertoire**: Use `utf8` (no BOM), `utf8-bom` (required BOM), or `cp932` (Windows-31J), and choose `jis0208`, `jis0213`, or `unicode` independently. Input matches the longest registered map source (1–8 Unicode scalars) or JIS composite first without splitting JIS X 0213 composites; matching entries apply exactly once with zero implicit normalization.
- **Custom Map Rules & Tools**: External maps must be UTF-8 with BOM and two CSV columns (`縮退元,縮退先` unless `--map-no-header` is specified), supporting 1–8 Unicode scalars on both sides (including whitespace-only degradation such as full-width space to ASCII space). Use `filter-map --source-range ... --target-range ... --sort conversion` (`unicode`, `jis0213`, `jis0208`, `cp932`, optional `--include-common`, `--sort preserve|conversion`, v0.1.1-compatible `--input-encoding`), `merge-map` (`--on-conflict override|error`), and `diff-map` (`--format txt|csv`).
- **Exit Codes & Safety**: Default replacement is `〓`. Exit `1` indicates replacement/deletion (or warnings under `validate-map --strict`, or changes under `scan --fail-on-changes`). Use `--dry-run` to check first; overwrite requires opt-in and defaults to per-file backup. Logs, reports, and generated commands may contain file paths or input text.
- **Licensing**: Source code, samples, and generator scripts are MIT-licensed (`LICENSE`); the embedded/bundled MJ degradation map data (`builtin.csv.deflate`, CSVs, and verification reports) is a separate work under [CC BY-SA 2.1 JP](licenses/CC-BY-SA-2.1-JP.txt) (retain notices on redistribution; ShareAlike applies only when modifying the map data itself). See [CLI guide](docs/CLI_REFERENCE.md), [limitations](docs/KNOWN_LIMITATIONS.md), and [third-party notices](THIRD-PARTY-NOTICES.md).

## CI Template, Shell Completion & Map Suggestions

- A GitHub Actions template for `scan --fail-on-changes` is bundled at [docs/ci/jis-degradation-scan.yml](docs/ci/jis-degradation-scan.yml) (and inside the release ZIPs).
- `scan --suggest-map-csv` outputs a UTF-8 with BOM `縮退元,縮退先` template CSV for unmapped characters; `--rerun-failed` retries only failed files (preserving recursive directory structure); `completion powershell|bash|zsh` generates shell completions.
