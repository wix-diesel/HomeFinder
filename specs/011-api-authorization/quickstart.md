# クイックスタート: API認可設定

**フィーチャー**: `011-api-authorization` | **日付**: 2026-05-08

## 前提条件

- `010-azure-entra-login` フィーチャーが実装・動作確認済みであること
- Azure ポータルへのアクセス権限があること（アプリロール設定のため）
- Docker / Docker Compose がインストール済みであること

---

## Step 1: Azure ポータルでアプリロールを設定する

1. **Azure ポータル** → [Microsoft Entra ID] → [アプリの登録] → HomeFinder API のアプリを開く
2. [アプリのロール] → [アプリのロールを作成] で、運用に使うロールを以下の値で定義する。既存の定義は再利用する。

   | 表示名 | 値 | 種類 |
   |---|---|---|
   | アイテム閲覧 | `Items.Read` | Users/Groups |
   | アイテム作成・更新 | `Items.Create` | Users/Groups |
   | アイテム削除 | `Items.Delete` | Users/Groups |
   | 一般ユーザー | `User` | Users/Groups |
   | 管理者 | `Admin` | Users/Groups |

3. [エンタープライズ アプリケーション] → HomeFinder API → [ユーザーとグループ] → [ユーザーまたはグループの追加] で対象を選び、必要なロールだけを割り当てる。
   - カテゴリー・部屋・棚の参照・作成・更新・削除には `User` と `Admin` のどちらか片方で足りる。この変更に伴う既存の `User` への `Admin` 追加は不要。
   - 物品・画像の操作も必要な場合は、[認可契約](contracts/authorization-contract.md)に従って対応する `Items.*` ロールを個別に割り当てる。
4. [API の公開] で `access_as_user` を有効にし、UI のアプリ登録でこの API の委任されたアクセス許可を設定する。割り当て変更後はサインインし直し、新しい API アクセストークンで動作を確認する。

---

## Step 2: API と UI の設定を確認する

API の `AzureAd` 設定（`TenantId`、`ClientId`、`Audience`）と UI の `VITE_AZURE_API_SCOPE`（`api://<client-id>/access_as_user`）を対象のアプリ登録に合わせる。通常ホストは `Program.cs` で Entra 認証を登録し、`Configuration/ApiStartup.cs` で全コントローラーに委任スコープを要求する。

---

## Step 3: 動作確認

[共有マスタの操作権限](contracts/authorization-contract.md#共有マスタの操作権限)に従い、テスト環境でロールと委任スコープの組み合わせごとに各操作の許可・拒否を確認する。

### バックエンドのみ確認

```bash
# トークンなしで API を呼び出す → 401 が返ることを確認
curl -i http://localhost:5000/api/items
# HTTP/1.1 401 Unauthorized

# 有効なトークン（Items.Read ロールあり）で API を呼び出す → 200 が返ることを確認
curl -i -H "Authorization: Bearer <token>" http://localhost:5000/api/items
# HTTP/1.1 200 OK
```

### フロントエンド E2E 確認

1. `Items.Read` ロールのみを持つユーザーでログインする
2. アイテム一覧ページ → 正常表示されること
3. アイテム削除ボタンを押す → 「アクセス権がありません」トーストが 3〜5 秒表示されること

---

## トラブルシューティング

### 401 が返り続ける
- `appsettings.json` の `TenantId` / `ClientId` / `Audience` が正しいか確認する
- Azure ポータルで API スコープ（`access_as_user`）が公開されているか確認する

### 403 が返る（ロールありユーザーで）
- Azure ポータルの [エンタープライズ アプリケーション] でユーザーにロールが割り当てられているか確認する
- API アクセストークンの `scp` に `access_as_user` が含まれ、`roles` に操作に必要なロールが含まれることをローカルで確認する。トークンは外部サービスに送信しない

### フロントエンドで 401 ループが発生する
- `VITE_AZURE_API_SCOPE` が正しいか確認する
- Azure ポータルで API スコープが公開済み状態（Enabled）か確認する
