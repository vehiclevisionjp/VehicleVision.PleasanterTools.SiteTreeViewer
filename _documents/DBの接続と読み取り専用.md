# DB の接続と読み取り専用

Pleasanter の DB を読む設定と、読み取り専用の保証の強さを、方言ごとに整理する（Issue #4）。
対応する DB は PostgreSQL・SQL Server・MySQL。接続の基盤は `Core.Data`（NuGet）の `AppDatabase`・`DbConnectionFactory`・`ConnectionSecurity` で、新しい依存は足していない。

## 設定

| 設定名（環境変数） | 内容 |
| --- | --- |
| `SITETREEVIEWER_DB_PROVIDER` | `postgresql`（既定）・`sqlserver`・`mysql`。大文字小文字は区別しない。`sqlite` は対象外 |
| `SITETREEVIEWER_DB_CONNECTIONSTRING` | 接続文字列。必須。コミットしない。ログにも出さない |
| `SITETREEVIEWER_DB_ALLOW_INSECURE` | `true` のときだけ、暗号化の検査を緩める（3 方言とも同じ意味。下記） |
| `SITETREEVIEWER_PLEASANTER_SCHEMA` | Pleasanter のテーブルを持つスキーマ（MySQL では DB 名）。未設定なら方言ごとの既定 |

### 接続文字列の例（値は架空）

```sh
# PostgreSQL
export SITETREEVIEWER_DB_PROVIDER=postgresql
export SITETREEVIEWER_DB_CONNECTIONSTRING='Host=db.example;Database=Implem.Pleasanter;Username=stv_reader;Password=...;SSL Mode=VerifyFull'

# SQL Server
export SITETREEVIEWER_DB_PROVIDER=sqlserver
export SITETREEVIEWER_DB_CONNECTIONSTRING='Server=db.example;Database=Implem.Pleasanter;User Id=stv_reader;Password=...'

# MySQL
export SITETREEVIEWER_DB_PROVIDER=mysql
export SITETREEVIEWER_DB_CONNECTIONSTRING='Server=db.example;Database=Implem.Pleasanter;User=stv_reader;Password=...;SslMode=VerifyFull'
```

### 方言ごとの差

| 項目 | PostgreSQL | SQL Server | MySQL |
| --- | --- | --- | --- |
| スキーマの既定 | `Implem.Pleasanter` | `dbo` | 接続文字列の `Database`（無ければ、起動時にエラーで止める） |
| 識別子の引用 | `"x"` | `[x]` | `` `x` `` |
| 真偽値の列 | boolean | bit | tinyint(1)（MySqlConnector が bool で返す） |
| `SiteSettings` | text | nvarchar(max) | longtext |
| 値の列の検索（削除済みサイト） | `= ANY(@ids)`（配列） | `IN @ids`（Dapper が展開） | 同左 |
| 配列の検索の `LIKE '%[%'` | そのまま | `[` が文字クラスのため、`ESCAPE '!'` で逃がす | そのまま（`ESCAPE '!'` は同じ結果） |
| 行の順序 | 全 SELECT に `ORDER BY` を付ける（既定の順序は DB ごとに違い、表示の順序を変えるため） | 同左 | 同左 |

方言差は `PleasanterSql`（1 か所）に閉じ込める。識別子は `[名前]` と書き、`SqlDialect.Format` が変換する。
削除済みサイトの ID の検索は、SQL Server のパラメータ数の上限（2,100）に備えて、1,000 件ずつに分けて引く。
ゴミ箱（`Sites_deleted`）の検索は、指した ID だけを、テナントで絞って読む（`SiteId`・`ParentId`・`Title`・`ReferenceType`・`Updator`・`UpdatedTime`。3 つの DB で同じ列名）。集合として使うので `ORDER BY` は付けない（[ゴミ箱と見つからないサイト](ゴミ箱と見つからないサイト.md)）。

### 暗号化

- PostgreSQL・MySQL は、`SSL Mode` / `SslMode` が無効・平文へ落ちる設定・証明書を確かめない設定なら、起動時に止める
- SQL Server は、常に `Encrypt=True` で接続する。`Encrypt=False` と `TrustServerCertificate=True` は、起動時に止める
- `SITETREEVIEWER_DB_ALLOW_INSECURE=true` は、検証環境の自己署名の証明書などのために、この検査を緩める。3 方言で同じ意味であり、緩めるのは証明書の確認であって、SQL Server の暗号化そのものではない
- 起動時に、接続できるかを一度確かめる。失敗しても止めず、ログに警告を出す（DB が後から起動する場合がある）。警告には、方言・設定名・ドライバの理由だけを出し、接続文字列・パスワードは出さない

## 読み取り専用の保証

保証の強さは、方言で違う。

| 層 | PostgreSQL | SQL Server | MySQL |
| --- | --- | --- | --- |
| アプリ: SQL は固定のテンプレートだけ（利用者の入力を連結しない） | あり | あり | あり |
| アプリ: 実行前に「単一の SELECT」を検査 | あり | あり | あり |
| DB: 読み取り専用のトランザクション | `SET TRANSACTION READ ONLY`。書き込みは DB が拒否する | **なし** | `START TRANSACTION READ ONLY`。書き込みは DB が拒否する |
| DB: 読み取り専用のロール（SELECT だけを付与） | 推奨 | **必須に近い。実質的な保証はこれだけ** | 推奨 |

- **SQL Server は、トランザクションでの読み取り専用の宣言がない。** `ApplicationIntent=ReadOnly` は、可用性グループの読み取り可能なレプリカへの経路指定であり、書き込みを禁じる設定ではない。当てにしない
- したがって SQL Server では、アプリの検査とテンプレートの固定に加えて、**`db_datareader` だけを持つ DB ロールで接続する運用を必須とみなす**。他の 2 方言と同じ強さの DB 側の保証ではない
- MySQL の `READ ONLY` のトランザクションでも、一時テーブルへの書き込みは許される。実害はないが、完全な禁止ではない
- どの方言でも、接続する DB 利用者には SELECT だけを与える。次の例を参照する

### 読み取り専用のロールの作り方（例）

PostgreSQL:

```sql
CREATE ROLE stv_reader LOGIN PASSWORD '...';
GRANT CONNECT ON DATABASE "Implem.Pleasanter" TO stv_reader;
GRANT USAGE ON SCHEMA "Implem.Pleasanter" TO stv_reader;
GRANT SELECT ON ALL TABLES IN SCHEMA "Implem.Pleasanter" TO stv_reader;
```

SQL Server（`master` で実行してから、対象の DB で実行する）:

```sql
CREATE LOGIN stv_reader WITH PASSWORD = '...';
USE [Implem.Pleasanter];
CREATE USER stv_reader FOR LOGIN stv_reader;
ALTER ROLE db_datareader ADD MEMBER stv_reader;
```

MySQL:

```sql
CREATE USER 'stv_reader'@'%' IDENTIFIED BY '...';
GRANT SELECT ON `Implem.Pleasanter`.* TO 'stv_reader'@'%';
```

Pleasanter の `Users` のパスワードのハッシュなどの列も、SELECT の権限があれば読める。本ツールは、その列を選ばない（テストで検査）。さらに絞りたい場合は、列単位の権限で必要な列だけを与える。

### 唯一の例外: 操作用の利用者の API キー（Issue #33）

書き込み機能（[`認証の運用手順書.md`](認証の運用手順書.md) の「書き込み」の節）を有効にしたときだけ、`Users.ApiKey` を読む。**読み取り専用の原則の唯一の例外**であり、次のとおり範囲を固定している。書き込みが無効なら、この読み取りは行わない。

- 読む列は **`Users.ApiKey` の 1 列だけ**。行は、設定した操作用の利用者の **`LoginId`（と、設定したテナント）で 1 行に絞る**（`WHERE`）。ほかの列・ほかの行・結合・`SELECT *` は読まない
- アプリの検査（`ReadOnlyGuard`）が、`ApiKey` という語を含む SQL を、この 1 種類の形だけに限る。形が違えば、実行前に拒否する。ほかの読み取りの SQL が `ApiKey` を含まないことと合わせて、テストで固定している
- キーはメモリ上だけで扱う。ログ・画面・エラー・監査ログ・例外の文言には出さない（文字列化は伏せる）
- 読み取りは、これまでと同じく、読み取り専用のトランザクション（PostgreSQL・MySQL）の中で行う。3 つの DB で同じ SQL の形（方言の引用だけが違う）

読み取り専用ロールには、`Users.ApiKey` の SELECT が要る。`SELECT` を表全体に付与している（上の例）なら、追加の作業は無い。**列単位の権限に絞っている場合は、`ApiKey` の列を足す。** 足さないと、キーを読めず、書き込みはできない（理由が画面に出る）。

```sql
-- PostgreSQL（列単位に絞っている場合）
GRANT SELECT ("LoginId", "ApiKey") ON "Implem.Pleasanter"."Users" TO stv_reader;
```

SQL Server・MySQL でも、列単位の権限で足りる（実機で確認。次の例は、読み取りで使う `Users` の列に、`ApiKey` を足したもの）。

```sql
-- SQL Server（Users 全体を拒否し、列だけを許す場合。表の DENY より、列の GRANT が優先される）
GRANT SELECT ON OBJECT::dbo.Users (UserId, LoginId, Name, DeptId, Disabled, TenantId, TenantManager, ApiKey) TO stv_reader;

-- MySQL
GRANT SELECT (UserId, LoginId, Name, DeptId, Disabled, TenantId, TenantManager, ApiKey) ON `Implem.Pleasanter`.`Users` TO 'stv_reader'@'%';
```

- `ApiKey` は、Pleasanter がそのまま API の認証に使う値である。**この列を読めるロールの接続文字列は、API キーと同じ強さで守る**（SQL Server の `db_datareader` は、全列の SELECT を含む）
- 読み取り専用ロールでキーを読めること自体が、DB へ届く者に、操作用の利用者の権限での書き込みを許す。DB への接続を、アプリのサーバーに限ること

## 確かめたこと

Pleasanter 1.5.11.0 の CodeDefiner（公式のイメージ）で、3 つの DB（Docker。PostgreSQL 16・SQL Server 2022・MySQL 8.0）にスキーマを作り、同じ検証データ（ツリー・承継・権限・組織・グループ・入れ子・リンク・壊れた設定の JSON・リンク切れ・削除済みサイト・2 テナント）を入れた。
全 API（`/api/tree`・`layers/*`・`links`・`inspection`・`access/*`・`tenants`・`export/sites`・`users`）の結果は、順序を正規化したうえで 3 つの DB で一致した。
`SELECT` のみを付与した読み取り専用のロールでも、同じ結果が得られた。書き込みは、PostgreSQL・MySQL は読み取り専用のトランザクションで、SQL Server はロールの権限で拒否された。

- SQL Server の CodeDefiner は、全文検索（Full-Text Search）が無いイメージでは、その設定の段階だけエラーを出す（テーブルの作成には影響しない）。本ツールは全文検索を使わない
- 実機では、暗号化の検査を `ALLOW_INSECURE` で緩めた（自己署名の証明書のため）
