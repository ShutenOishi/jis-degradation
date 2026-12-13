# 開発者向け
- src の Core は net48/netstandard2.0/net10.0 共通。UI、PDF に依存させない。Reporting、CommandLine は両ホストで同一ソース。App は Framework のみ。CLI 仕様変更は GUI と docs とテストにも反映。
- 固定 SDK で dotnet build -c Release、dotnet test -c Release。配布は Windows の CI と同じ手順で確認する。
- UTF-16 コード単位で文字を分割しない。最長一致、元入力に対し一度だけマップ優先、厳密所属と共通許容と符号化を分離。無断で正規化、置換、再帰、上書きしない。両ランタイムのバイト列・統計・終了コード一致を維持。
- data/mappings/builtin.csv の差替は再配布権と検証結果を確認し版・文書を更新して再ビルド。第三者資料の権利表示を維持。実データ、個人情報、鍵を含めない。
- main CI と成果物を確認してから版を合わせ v* タグで公開。タグ移動・上書き・NuGet.org への自動公開は禁止。
