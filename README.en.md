# JIS Degradation

[Download v0.3.0](https://github.com/ShutenOishi/jis-degradation/releases/tag/v0.3.0) · [User Guide (HowToUse.en.txt)](HowToUse.en.txt) · [日本語](README.md)

Convert Unicode text with a one-pass mapping (self-references are excluded and non-cyclic chains are statically flattened on map load by default; use `--keep-self-ref` / `--no-resolve-chains` for legacy behavior, `--hide-excluded-self-ref` to suppress excluded self-reference diagnostics, and cycles fail validation with exit code 3), then check the requested repertoire and encoding independently. The built-in map is **a synthetic example** with just three pairs (髙→高, 﨑→崎, 𠮷→吉). Supply your own validated CSV for production. No network service is required.

- For interactive use on x64 Windows, open JisDegradation.exe from the Windows ZIP. This Japanese Forms UI (with JSON settings profile save/load and map diagnostics kind filter) and its compatibility CLI require .NET Framework 4.8 or later.
- For batch processing, choose JisDegradation.Cli.exe or the cli-win-x64 ZIP. It is a self-contained Native AOT executable (no .NET runtime required) supporting deterministic multi-file parallelism (`--jobs N`) and strict map validation (`validate-map --strict`). Both command lines accept the same options.
- For C#, use the SDK ZIP with DLLs, XML documentation and a consumer sample, or install the Core nupkg from a local source. Core targets net48, netstandard2.0 and net10.0. Reporting targets net48 and net10.0.
- The character-sets ZIP contains 16 CSV files and a manifest. The sample-mappings ZIP includes examples with and without the header. Check downloads against SHA256SUMS.txt.

```powershell
.\JisDegradation.Cli.exe convert --input input.txt --input-encoding utf8 --output new.txt --output-encoding utf8-bom --charset jis0213 --map builtin --on-unmappable abort
```

Use utf8 for UTF-8 without a BOM, utf8-bom for a required BOM, or cp932 for Windows-31J. Choose jis0208, jis0213 or unicode independently. Input matches the longest registered map source (1–8 Unicode scalars) or JIS composite first without splitting JIS X 0213 composites. Matching map entries always apply exactly once. No normalization is performed. A map must be UTF-8 with BOM and two CSV columns, with the header 縮退元,縮退先 unless --map-no-header is used. Both sources and targets support 1–8 Unicode scalars (including whitespace-only degradation such as full-width space to ASCII space), with target repertoire and encoding strictly verified at conversion time. Use `filter-map --source-range ... --target-range ... --sort conversion` (supporting `unicode`, `jis0213`, `jis0208`, `cp932`, optional `--include-common`, `--sort preserve|conversion`, and v0.1.1-compatible `--input-encoding`, as well as the GUI Map tab) to derive a range-filtered and/or conversion-order sorted mapping CSV.

Default replacement is 〓. Exit 1 indicates replacement or deletion (or validation warnings under `validate-map --strict`). Use --dry-run to check first. Explicit diagnostics may still be written. Overwrite requires opt-in and defaults to a backup per file. Logs, reports and generated commands may reveal sensitive data. See the [CLI guide](docs/CLI_REFERENCE.md), [limitations](docs/KNOWN_LIMITATIONS.md) and [third-party notices](THIRD-PARTY-NOTICES.md).
