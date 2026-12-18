# Frontend 実装ガイド

## セットアップ

Node.js 26.x と pnpm 10.8.1 を使用します。nvm を使う場合は `src/HomeFinder.UI` で `nvm install` を実行できます。

```bash
cd src/HomeFinder.UI
pnpm install
pnpm dev
```

## テスト

```bash
pnpm test:run
```

## 共通コンポーネントの使い方

- `src/components/common/StatePanel.vue`: 空状態・検証エラー・送信中・失敗の4状態表示に利用する。
- `src/components/common/AppPrimaryButton.vue`: 主要アクションを統一し、`loading` 時に重複送信を防止する。
- `src/components/common/FormField.vue`: 入力欄のラベル・ヘルプ・エラー表示を統一する。
- `src/components/common/PageSectionHeader.vue`: 一覧/登録などページ先頭の見出しを統一する。
- `src/components/common/ViewModeToggle.vue`: デスクトップのカード/テーブル表示切替に利用する。

## 実装ルール

1. 新しい入力フォームは `FormField` と `AppPrimaryButton` を優先利用する。
2. 画面状態は `StatePanel` で表現し、個別の生テキスト表示を増やさない。
3. API送信用データは `services/itemPayloadMapper.ts` でUI状態から変換する。

## API 契約ドキュメント

| Feature | 契約ドキュメント |
|---------|----------------|
| 001 物品インベントリ | [specs/001-item-inventory/contracts/](../../specs/001-item-inventory/contracts/) |
| 006 アイテム詳細ページ | [specs/006-item-detail-page/contracts/](../../specs/006-item-detail-page/contracts/) |

feature 006 の詳細ページ API については [item-detail-api.md](../../specs/006-item-detail-page/contracts/item-detail-api.md) を参照してください。
