# HomeFinder

## 自動デプロイ

`main` への push で CI (ビルド・テスト・コンテナビルド) を実行し、すべて成功した場合に API / UI イメージを GHCR に公開します。その後、公開したイメージの digest を [HomeFinderIaC](https://github.com/wix-diesel/HomeFinderIaC) に渡し、Azure Container Apps へデプロイします。

初回のみ、HomeFinder の Actions Secret `IAC_DISPATCH_TOKEN` の設定が必要です。設定・反映順序・結果確認は [自動デプロイの手順](docs/deployment.md) を参照してください。

## ローカル起動手順

### 前提

- .NET 10 SDK
- Node.js 26.x
- pnpm 10.8.1
- SQL Server (ローカルまたはリモート)

## バックエンド起動

```bash
cd src/HomeFinder.Api
dotnet run
```

## フロントエンド起動

```bash
cd src/HomeFinder.UI
pnpm install
pnpm dev
```

## Docker で起動（Linux コンテナ）

### 前提

- Docker Desktop または Docker Engine
- Docker Compose v2
- 外部 SQL Server (ローカルまたはリモート)
- 接続先DBユーザーに DDL 権限（テーブル作成/変更権限）があること

リポジトリのルートにある `.env` またはシェルの環境変数で
`HOMEFINDER_SQLSERVER_CONNECTION_STRING` を指定します。Compose はこの変数が未設定または空の場合にエラーを返します。

`.env` の記入例（接続先と認証情報は利用する SQL Server の値に置き換えてください）。

```dotenv
HOMEFINDER_SQLSERVER_CONNECTION_STRING='Server=sql-server.example,1433;Database=HomeFinderDb;User Id=<db-user>;Password=<db-password>;TrustServerCertificate=True'
```

`.env` は Git の管理対象外です。停止時を含む Compose コマンドでも同じ設定を使用してください。

### 起動

```bash
docker compose up --build -d
```

### アクセス先

通常の Compose 起動では、UI と API のポートを開発端末のループバックアドレス（`127.0.0.1`）に限定します。

- フロントエンド: http://localhost:5173
- バックエンド API: http://localhost:5000

### 別端末からの共同検証

開発端末への SSH 接続が許可されている場合は、検証端末で次のコマンドを実行します。
`user@dev-host` は開発端末の接続先に置き換えてください。

```bash
ssh -N -L 127.0.0.1:5173:127.0.0.1:5173 -L 127.0.0.1:5000:127.0.0.1:5000 user@dev-host
```

接続中は検証端末でも上記の localhost の URL を使用できます。Entra のリダイレクト先と API の接続先を
既定のまま利用でき、Compose の公開範囲を変更する必要はありません。検証後は Ctrl+C で転送を終了します。

### 停止

```bash
docker compose down
```

データボリュームも削除する場合:

```bash
docker compose down -v
```

## 主要 API 動作確認

### 一覧取得

```bash
curl -X GET http://localhost:5000/api/items
```

### 詳細取得

```bash
curl -X GET http://localhost:5000/api/items/{id}
```

### 新規登録

```bash
curl -X POST http://localhost:5000/api/items \
  -H "Content-Type: application/json" \
  -d '{"name":"歯ブラシ","quantity":2}'
```

## 画像機能（007-item-image-upload）

画像の解像度取得・リサイズには SkiaSharp を使用します。Linux 用のネイティブライブラリは
`SkiaSharp.NativeAssets.Linux.NoDependencies` を API / E2E ホストに同梱するため、
画像処理のためにコンテナへ追加のシステムパッケージをインストールする必要はありません。

`IImageProcessor.ResizeAsync` は縦横比を保って指定サイズ内に収め、JPEG を返します。
商品画像のアップロード時には `ConvertToWebPAsync` で WebP（非可逆圧縮、品質80）へ変換し、
`.webp` / `image/webp` として保存します。透過と EXIF の向きを保持し、保存サイズも変換後の値を記録します。
アップロード時の解像度制限（1000x1000 以内）は従来どおりです。
既存の保存画像は元の形式のまま取得でき、再アップロードすると WebP に変換されます。

### 画像アップロード

```bash
curl -X POST http://localhost:5000/api/items/{itemId}/image \
  -F "image=@sample.jpg"
```

- 許可形式: jpg, jpeg, png, webp, bmp（SVG のアップロードは非対応）
- 最大サイズ: 10MB
- 解像度制限: 1000x1000 以内

### 画像取得

```bash
curl -X GET http://localhost:5000/api/items/{itemId}/image --output image.webp
```

### 画像削除

```bash
curl -X DELETE http://localhost:5000/api/items/{itemId}/image
```

## E2E テスト

Entra へのログインを不要にした専用環境で Playwright テストを実行できます。
準備・実行方法と認証方式の分離については [E2E テスト手順](docs/e2e-testing.md) を参照してください。

## エラー確認

- 空名称または数量0以下: 400 Bad Request
- 重複名称: 409 Conflict
- 未存在ID詳細取得: 404 Not Found
- 画像未登録時の画像取得/削除: 404 Not Found
