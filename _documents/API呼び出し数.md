# API 呼び出し数

サイトの API 呼び出し数（`ApiCount`）を、レイヤー「API 呼び出し数」（アイコン: `api`）で示します。Issue #59、親 #2。

## 定義（ソースで確認）

- 確認したソース: Pleasanter 1.5.11.0、コミット `d54be4e20a404a2fea9a839b7649df2ff1c0f8c0`（参照日 2026-12-17）。
  - `Implem.Pleasanter/Models/Sites/SiteModel.cs` の `WithinApiLimits`・`UpdateApiCount`: サイトの API を呼ぶたびに、`Sites.ApiCount` を 1 増やす。`ApiCountDate` が今日より前なら、`ApiCountDate` を今日にして `ApiCount` を 0 から数え直す（日付の比較は、画面の時間帯の日付）。`ApiCount` が上限（`ApiLimit()`）を超えたら呼び出しを拒否する。
  - `Implem.Pleasanter/Libraries/Settings/ContractSettings.cs` の `ApiLimit()`: 契約の `ApiLimitPerSite`、無ければ `Parameters.Api.LimitPerSite`。既定の `App_Data/Parameters/Api.json` では `LimitPerSite` は `0`。
  - **上限が 0 以下（無制限）のときは、`WithinApiLimits` が値を更新しない**ので、`ApiCount` は増えません。
- データの出どころは `Sites.ApiCount`（整数）・`Sites.ApiCountDate`（日時）です。読み取りは SELECT のみで、テナントで絞ります。

## 印にする条件・しない条件

- 印にする: ツリーにあるサイトのうち、`ApiCount` が 1 以上のもの。ピル「API N」（`api`）、サブ行に「API N（集計日）」、詳細欄に呼び出し数と集計日を出します。
- 印にしない: `ApiCount` が 0 のサイト。上限が無制限で数えない環境では、すべてのサイトに印が付きません（注記に出します）。
- 集計日が空、または 1900 年以前（Pleasanter の既定値）のときは、集計日を「不明」と出します。
- 数は **1 日ごとの値**です。次の API 呼び出しまで 0 に戻らないので、集計日が古い数は、その日の値で、今日の値ではありません（今日かどうかは判定しません。Pleasanter の時間帯が DB の値からは分からないため。安全側）。

## 画面

新しいレイヤーにしました（詳細欄の節も付きます）。サイトごとの数はツリー全体で見比べる性質で、既存のレイヤー（ピルと凡例）の形に合うためです。承継はしないので、サイト自身にだけ印を付けます。

## ゴミ箱・見つからないサイト

ツリーに出るサイトだけが対象です。ゴミ箱のサイトと、見つからないサイト（`GoneSites`）は、印を付けません（既存のレイヤーと同じ）。

## 限界

- 呼び出しの内訳（利用者・API の種類）や履歴は、DB にないので示しません。
- 上限の値は、契約・パラメーターのファイルにあり、DB にないので、残りの回数は示しません。

## 実機の確認

PostgreSQL 16・SQL Server 2022・MySQL 8.0（Pleasanter 1.5.11.0、`LimitPerSite` = 100 で実際に API を呼んで数えさせた）で、同じシナリオ（数が 1 以上・0・承継しているサイト・集計日が古い数・ゴミ箱）の API の出力（`/api/layers/apicount`）が 3 つの DB で一致することを確認しました（2026-12-17）。ゴミ箱のサイトと、数が 0 のサイトに印は付きません。画面は PostgreSQL のみで、ヘッドレスのブラウザで確認しました。
