# 配布手順

1. main で [ビルドと検証](BUILD.md) を行う。SDK 更新時は runtime のセキュリティ修正を確認し、global.json、licenses の配布パック原本、版検査、SBOM、ドキュメントを合わせ、自己完結版も再発行する。OS 側ランタイムの更新は別に必要。
2. Directory.Build.props、サンプルのパッケージ参照、スモーク試験、CHANGELOG、README、HowToUse.ja.txt、HowToUse.en.txt（版表記・仕様・コマンド例の整合）、Release Notes の版を揃える。`python scripts/package.py --check-howtouse`、履歴を含めた Gitleaks、Windows・Linux CI、測定結果、distribution と verification を確認する。ダウンロードした dist 相当のフォルダを `python scripts/package.py dist` で再検査する。
3. 承認された未使用の v* タグを、CI と成果物を確認した main のコミットに付けてそのタグだけを push する。既存タグを移動・再作成せず、既存 Release や添付ファイルを上書きしない。NuGet.org への送信は行わない。
4. Build and verify が同じビルド・試験・配布検査を再実行し、タグとファイル版・パッケージ版を照合する。配布物を別ランナーで再検証した後、タグ push 専用の権限で新規ドラフトを作る。添付14点を検査してから公開し、再ダウンロードして SHA-256 と ZIP 内容を確認する。失敗したら段階と既存ドラフトを調べ、原因を確定するまで再公開しない。
5. 公開 URL とタグの参照先を確認し、空のディレクトリへ `gh release download v0.6.0 -D downloaded`、続いて `python scripts/package.py downloaded`。SHA256SUMS.txt は自身を除く添付13点を対象とする。GitHub の自動生成ソースアーカイブは別扱い。SBOM は製品の論理依存を示し、.NET の詳細な権利表示は licenses に収録する。
6. Build Provenance Attestation（`actions/attest-build-provenance`、タグリリース時に生成）が付与されたリリースでは、`gh attestation verify downloaded/<asset> --owner ShutenOishi` で成果物の来歴を検証できる（同ジョブは `refs/tags/v*` 限定のため、次期タグリリース時に初回の実動作確認を行う）。
