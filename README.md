# VehicleVision.PleasanterTools.SiteTreeViewer

Pleasanter のサイトツリー（親子）を土台に、サイトごとの設定を「レイヤー」として重ねて見せる Web アプリです。
最初のレイヤーは権限の承継状態・権限の中身で、どのサイトがどのサイトの権限を引き継いでいるかを樹形図で確認できます。

> 状態: 開発中（最初の動く版）。リリースはまだありません。

## できること（予定を含む）

- Pleasanter の DB を **読み取り専用** で読み、サイトツリーを上から下への樹形図で表示します
- レイヤー（承継状態・権限の中身・利用者のアクセスなど）を、ボタンで重ねたり外したりできます
- ツリーの開閉・検索は、どのレイヤーでも変わりません

- 点検ビューで、権限の異常（権限がない・承継元がない・承継の循環・無効な対象）、親が見つからないサイト、リンク切れ（設定を読めないサイトを含む）を、項目ごとに一覧できます。サイト名からツリーの該当ノードへ移り、ツリー上にも警告の印を重ねます（[点検ビュー](_documents/点検ビュー.md)）
- 利用者のアクセス（実効権限。理由は本人・組織・グループ・入れ子・全ユーザー）と、利用者・組織・グループから、アクセスできるサイトを引く逆引きビュー。複数テナントを切り替えられます。評価の規則と、扱っていない範囲（特権ユーザー・レコード単位の権限など）は [利用者のアクセスと逆引き](_documents/利用者のアクセスと逆引き.md)
- ER ビューで、テーブルサイトのリンク（リンク列・ルックアップ）を、サイトと矢印の関係図で見られます。リンク切れは赤の破線と ✕、範囲はフォルダで絞り込み、サイトからツリーの位置へ飛べます。権限のレイヤーもサイトに重ね、SVG・PNG に書き出せます（[ER ビュー](_documents/ER%20ビュー.md)）
- 既定は **localhost だけ** で待ち受けます。localhost の外へ出すときは **認証が必須** です（Pleasanter にログイン済みのテナント管理者、アプリ専用の管理者アカウント（パスワード・TOTP・パスキー）、または SAML。[認証の運用手順書](_documents/認証の運用手順書.md)）。認証の設定がそろわない非 localhost の起動は失敗します

## 動かす

読み取り専用の DB ロールを用意し、接続文字列を環境変数で渡します（コミットしないでください）。

```sh
export SITETREEVIEWER_DB_CONNECTIONSTRING='Host=...;Database=Implem.Pleasanter;Username=...;Password=...;SSL Mode=VerifyFull'
dotnet run --project src/VehicleVision.PleasanterTools.SiteTreeViewer.Web
# → http://127.0.0.1:5280
```

- 対応する DB は PostgreSQL・SQL Server・MySQL（`SITETREEVIEWER_DB_PROVIDER` に `postgresql`・`sqlserver`・`mysql`）。暗号化されていない接続は止まります。接続文字列の例・読み取り専用の保証の違い（SQL Server は DB 側の読み取り専用の宣言がなく、読み取り専用のロールが必要）・ロールの作り方は [DB の接続と読み取り専用](_documents/DBの接続と読み取り専用.md)
- そのほかの設定: `SITETREEVIEWER_PLEASANTER_SCHEMA`（既定 `Implem.Pleasanter`）・`SITETREEVIEWER_PLEASANTER_TENANT_ID`（既定のテナント）・`SITETREEVIEWER_PLEASANTER_TENANT_IDS`（切り替えを許すテナント。カンマ区切り）・`ASPNETCORE_URLS`。認証を有効にするときは、見てよいテナントの明示が必須です
- 認証（Pleasanter と同じドメインのリバースプロキシ配下で公開する構成・設定の一覧・トラブルシュート）は [認証の運用手順書](_documents/認証の運用手順書.md)。認証用の保存先は Pleasanter の DB とは別（既定は SQLite）
- レイヤーを足すには [レイヤーの足し方](_documents/レイヤーの足し方.md)

設計は [アーキテクチャ方針](_documents/アーキテクチャ方針.md)、開発は [開発ガイド](_documents/開発ガイド.md) と [開発運用](_documents/開発運用.md) を参照してください。

## ライセンス

**AGPL-3.0-or-later と商用ライセンスのデュアルライセンス**です。詳細は [ライセンスについて](LICENSING.md) を参照してください。

| | ライセンス | 想定する利用 |
| --- | --- | --- |
| A | [GNU AGPL v3 以降](LICENSE) | オープンソースとして利用・改変・再配布する場合 |
| B | [株式会社ピー・エム・シー ITソリューション事業部の商用ライセンス](LICENSE-COMMERCIAL.md) | AGPL の義務を負わずに利用したい場合（個別契約） |

依存のライセンスは [NOTICE](NOTICE) にあります。
