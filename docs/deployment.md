# 自動デプロイ

## 実行の流れ

1. HomeFinder の `main` に push / PR をマージ。
2. `CI` がバックエンド・フロントエンドのビルドとテスト、両コンテナのビルドを実行。
3. 全ジョブ成功後、`Publish & Deploy` が `publish-ghcr.yml` を再利用し、API / UI を GHCR に公開。
4. 両イメージの公開成功後、`homefinder-image-published` イベントを HomeFinderIaC に送信。
5. HomeFinderIaC の `Deploy HomeFinder (prod)` が、受信した digest のイメージを Azure Container Apps に反映。

PR の CI ではイメージ公開・デプロイを実行しません。CI が失敗・キャンセルされた場合も公開・通知を実行しません。新しい push が届いた場合は、同じブランチで進行中の古い CI / 公開処理をキャンセルします。すでに IaC に送信済みのデプロイは IaC 側で直列実行されます。

GHCR には `latest` と `sha-<40文字のコミットSHA>` タグを公開します。自動デプロイには `ghcr.io/wix-diesel/homefinder-api@sha256:...` / `homefinder-ui@sha256:...` を渡すため、公開後にタグが更新されてもデプロイ対象は変わりません。

## 依存関係の監査

CI は PR と `main` への push の両方で依存関係を監査します。次のいずれかのコマンドが失敗すると、公開に必要なジョブが失敗するため、GHCR への公開と IaC への通知は実行されません。

| 対象 | 実行ディレクトリ | ローカルでの確認コマンド |
| --- | --- | --- |
| バックエンド | `src` | `dotnet restore HomeFinder.sln -p:NuGetAudit=true -p:NuGetAuditMode=all -warnaserror:NU1900,NU1903,NU1904,NU1905` |
| フロントエンド | `src/HomeFinder.UI` | `pnpm audit --audit-level high` |

- High 以上の勧告（NuGet の `NU1903`、`NU1904`）を検出した場合は、推移依存も含めて対象を確認し、依存パッケージを更新してください。
- 勧告の取得に失敗した場合（`NU1900`、`NU1905`、pnpm のレジストリエラーなど）は、取得先と接続を確認して再実行してください。
- 勧告を一時的に除外する場合は、対象の勧告 ID、判断理由、承認者、解除期限を追跡用 Issue に記録し、例外を追加する PR から参照してください。期限までに依存を更新し、除外設定を撤去します。

## 初回設定

1. GitHub で Fine-grained personal access token を作成。
   - Resource owner: `wix-diesel`
   - Repository access: **Only select repositories** → `HomeFinderIaC`
   - Repository permissions: **Contents: Read and write** (Metadata の read は自動付与)
   - 有効期限を設定し、期限前にトークンを更新。
2. **HomeFinder リポジトリ** の Settings → Secrets and variables → Actions → New repository secret に登録。
   - Name: `IAC_DISPATCH_TOKEN`
   - Secret: 作成したトークン
3. HomeFinderIaC の既存 Azure OIDC / `prod` Environment / Azure Secrets を設定済みにする。詳細は [IaC セットアップ手順](https://github.com/wix-diesel/HomeFinderIaC/blob/main/docs/setup.md) を参照。
4. **IaC 側の変更を先に main に反映し、その後 HomeFinder 側の変更を main に反映**。

GitHub の標準 `GITHUB_TOKEN` は HomeFinder リポジトリに限定されるため、他リポジトリへの通知には上記トークンを使用します。`repository_dispatch` に必要な権限は [GitHub 公式ドキュメント](https://docs.github.com/en/rest/repos/repos#create-a-repository-dispatch-event) の Contents: write です。Actions: write は不要です。トークンは Repository Secret に保存し、このドキュメントやコードには記載しません。

IaC の `prod` Environment に required reviewers が設定されている場合、デプロイは承認待ちになります。完全自動で反映する場合は、その承認ルールを解除してください。GHCR の両パッケージは既存構成どおり public 公開が必要です。

## 結果確認と再実行

- HomeFinder の `CI` が全チェック成功後に `Publish & Deploy` を実行することを確認。
- `Trigger IaC Deployment` の Summary で API / UI の digest と IaC の Actions リンクを確認。
- **Azure への反映結果は HomeFinderIaC の `Deploy HomeFinder (prod)` で確認**。HomeFinder 側の成功は、デプロイ要求の送信完了を示します。
- `IAC_DISPATCH_TOKEN` が未設定・期限切れ・権限不足の場合は通知ジョブが失敗します。Secret を修正後、HomeFinder の失敗ジョブを再実行します。
- 片方のイメージ公開に失敗した場合は通知しません。失敗ジョブを再実行し、両方の公開成功を確認します。
- Azure のデプロイに失敗した場合は IaC 側のログを確認し、原因を解消して再実行します。

以前のバージョンに戻す場合は、以前の成功した Summary にある **API / UI 両方の digest** を使い、IaC の `Deploy HomeFinder (prod)` を手動実行してください。`apiImage` / `uiImage` にそれぞれの参照を指定します。入力を省略した手動実行や IaC のインフラ変更による実行は、従来どおり `latest` を使用します。

## UI のセキュリティヘッダー

UI の nginx が HTML、静的ファイル、SPA のフォールバック応答に次のヘッダーを付けます。Azure 側にも既存の設定がある場合は、重複を避けるために適用箇所を調整してください。

| ヘッダー | 管理箇所と方針 |
| --- | --- |
| Content-Security-Policy | nginx。スクリプトと埋め込み元は同一オリジンに限定します。MSAL の通信と認証用 iframe、API、Google Fonts、画像プレビューを個別に許可します。Vue の動的なスタイル指定のため、インラインスタイルを許可します。 |
| X-Content-Type-Options | nginx で `nosniff` を指定します。 |
| Referrer-Policy | nginx で `strict-origin-when-cross-origin` を指定します。 |
| Strict-Transport-Security | HTTPS 終端で管理します。コンテナは HTTP も扱うため付与しません。HTTPS の常時利用と証明書の自動更新を確認したドメインで、短い有効期間から導入します。配下の全ホストの確認が済むまで `includeSubDomains` と `preload` は指定しません。 |

### 適用手順

1. 検証環境では UI コンテナの `HOMEFINDER_CSP_MODE` を既定の `report-only` で開始します。この段階では CSP によるブロックは行いません。`VITE_API_BASE_URL` は HTTP(S) URL または同じオリジンの絶対パスで指定します。CSP に反映するのは API のオリジンのみです。
2. ブラウザーの開発者ツールで HTTPS 応答とポリシー違反の警告を確認します。MSAL のポップアップとリダイレクトによるサインイン、トークン更新、API 通信、画像のプレビューと表示、アイコンフォントを確認します。外部のレポート送信先は設定していません。
3. 違反を解消してから `HOMEFINDER_CSP_MODE=enforce` に切り替え、再起動して同じ操作を確認します。応答には対応する CSP ヘッダーが一つだけ含まれることを確認します。HTTPS 終端の HSTS 設定と有効期間、検証したリビジョンをデプロイ記録に残します。

ローカルでの応答検査は、リポジトリのルートから実行します。コンテナには外部ネットワークを接続せず、両モードでトップページ、ログイン、ポップアップ、実行時設定のヘッダーを確認します。

```sh
docker build -t homefinder-ui:ci -f src/HomeFinder.UI/Dockerfile .
sh src/HomeFinder.UI/scripts/check-security-headers.sh homefinder-ui:ci
```
