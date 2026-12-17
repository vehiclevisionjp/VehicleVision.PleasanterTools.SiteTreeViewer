# 共通リポジトリ指示

<!-- AGENT-RULES:BEGIN
     このブロックは scripts/sync-agents.sh で AGENTS.md へ複写する。 -->

## 必ず守る規約

1. 応答、Issue、PR、コミット、レビュー、コメントとドキュメントは日本語で書く。CLI の進行メッセージだけは英語でよい。
2. 作業ブランチは `develop` から分岐し、PR の base も `develop` とする。`master` はリリース確定用。
3. 作業に着手する前に、これからやること・やるべきこと（作業中に見つけたものを含む）を、先に Issue にする。会話の「残りの作業」も Issue に起こし、リポジトリをまたぐ作業は、中心のリポジトリに親の Issue を起こして各リポジトリの Issue から参照する。Issue を作ってから変更し、PR 本文に `Closes #N` を書く。初期リポジトリ作成のみ直接配置する。
4. 作業中の PR は Draft とし、タイトルに `WIP:` を付ける。Draft 解除はレビュー可能、WIP 除去はマージ可能の合図。
5. CI をスキップするコミット指定を使わない。実装変更後は Release ビルドと影響するテストを実行する。
6. 本リポジトリはデュアルライセンス（AGPL-3.0-or-later ＋ 商用。[LICENSING.md](../LICENSING.md)）。
   Pleasanter 本体は AGPL v3 の参照専用ソース。必要時に取得し、Git では追跡しない。コピー・流用・リンク・プロジェクト参照せず、ビルドや配布物へ含めない。取り込むと商用側を提供できなくなる。
   Manual・Overview の参照用リポジトリもサブモジュールで追跡せず、`references.json` から必要時に取得する。
   private の取得は実行者本人の認証を使い、参照更新用 bot の App は使わない。
7. API キーとパスワードはコード・設定ファイル・ログ・公開ファイル・ブラウザへ出さない。環境変数か Git 管理外の設定から読む。未検証を動作済みとして説明しない。
8. 依存 OSS は寛容ライセンス（MIT / BSD 系 / Apache-2.0）に限定する。追加時にライセンスを一次情報で確認し、NOTICE とロックファイルを更新する。GPL・AGPL・LGPL などのコピーレフトの依存が入ると商用側を提供できなくなるため。ただし、当社の共通部品（Core・DotNetClient）は、VehicleVision.PleasanterTools のツールが組み込む場合に呼び出し元と一体として扱うため例外とする（LICENSING.md の `core`・`dotnetclient`。本ツールは Core.Data・Core.Web と DotNetClient を使う。SessionLink（トリプルライセンスの共通部品）も使うが、この例外への位置づけと LICENSING.md の `dotnetclient` の表示は、Template の判断待ちで、未反映）。
9. 作業前に [共通指示](../.github/copilot-instructions.md) の全文を読む。外部仕様は一次情報で確認し、出典と参照日を残す。
10. README は利用者向けの取扱説明・製品説明の入口にする。ビルド・テスト・CI・エージェント運用など開発者向けの説明は [開発ガイド](../_documents/開発ガイド.md) と [開発運用](../_documents/開発運用.md) に分離する。
11. `if` / `else` / `for` / `foreach` / `while` / `using` / `lock` などの本文の `{}` を省略しない（1 行で済む本文も同じ）。C# は `.editorconfig` とビルドで、TypeScript・Svelte は ESLint の `curly` で強制する。
12. 公開するリポジトリはライセンスの種類を問わず CLA を必須にする（将来の再許諾のため）。
    internal の Template は対象外。ブランチごとの必須化条件と管理者の署名確認は [開発運用](../_documents/開発運用.md) に従う。
13. 用語は、一般に通じるカタカナ語を無理に漢字へ訳さない。「ボタン」を釦と書かず、「プレビュー」「スクリーンショット」「インポート」「エクスポート」を使う（下見・写し・取り込み・書き出しと書かない）。識別子（クラス名・設定名・ファイル名など）は変えない。
<!-- AGENT-RULES:END -->

## プロジェクト

Pleasanter の DB を読み取り専用で読み、サイトツリーと権限の状態（承継・中身・利用者のアクセス）をレイヤーで重ねて描く Web アプリ。C#／.NET 10（ASP.NET Core の最小 API）と、ビルド不要の ES モジュール（UIkit 3・SVG）。`src/*.Core` が DB の読み取り・レイヤー・リンクの解釈、`src/*.Web` が API と画面。新しいレイヤーは [レイヤーの足し方](../_documents/レイヤーの足し方.md)。設計と未決定事項は [アーキテクチャ方針](../_documents/アーキテクチャ方針.md) を確認する。

## SiteTreeViewer 固有の規約

上の「必ず守る規約」に加えて、このリポジトリでは次を守る。

### データと安全

- **DB は読み取り専用**。SELECT のみで、`ReadOnlyGuard` を通る形にする。書き込みは Pleasanter の Web API 経由だけ（書き込み機能は設定で有効にしたときだけ動く）。唯一の例外は、操作用の利用者の `Users.ApiKey` の 1 列・1 行の読み取り（[DBの接続と読み取り専用](../_documents/DBの接続と読み取り専用.md)）。`ApiKey`・パスワード・クッキーの値を、ログ・画面・エラーメッセージ・Issue・PR・コミットに出さない。
- 新しい SQL は、**PostgreSQL・SQL Server・MySQL の 3 方言**で動くこと。真偽値・引用符・並び順・`COUNT` などの違いに注意し、設定したテナントの範囲を守る。
- 新しいレイヤーは [レイヤーの足し方](../_documents/レイヤーの足し方.md) と [点検ビュー](../_documents/点検ビュー.md) に沿う。**定義**（何を印とし、何を印としないか）を、Pleasanter 1.5.11.0 のソース（`bash scripts/sync-reference.sh` で取得）で確かめ、根拠（コミット SHA・参照日）とともに `_documents/` に書く。迷う点は、安全側で決め、Issue にコメントで根拠を残す。

### 共通部品の使い分け

- **Pleasanter の Web API の呼び出しは、DotNetClient を最優先で使う。** 自前の `HttpClient` での呼び出しを、新しく作らない（現在、API の呼び出しは `Core/Writing/DotNetWriteClient.cs` が DotNetClient を包む 1 か所にある）。
- **DotNetClient に足りない機能が出たら、DotNetClient に追加して対応する。** DotNetClient のリポジトリに Issue を起こし、追加してから使う。やむを得ず SiteTreeViewer 側で回避するときは、その旨と Issue の番号を、コードのコメントに残す。
- **API 以外の共通の機能（DB の読み取り、認証の部品、設定、ログなど）は、Core で対応する。** SiteTreeViewer の中に、ほかのツールでも要りそうな部品を作らない。Core の公開 API・認証・暗号の変更は、レビューを待つ。
- Pleasanter のログインの確認（SSO）は、SessionLink を使う（Core.Web の同等の部品は使わない）。

### 画面の文言

- アプリの画面の文言は**書き言葉**（「〜です」「〜しました」。口語の「〜している」「〜した。」は使わない）。ER ビューの「箱」は使わず「サイト」と書く。アイコン中心にし、**色だけに頼らない**。

### 検証

- 実装後に、`dotnet build -c Release`（0 警告）、`dotnet test -c Release` の**通し**（Web.Tests は 5〜7 分かかる。**完了まで待ち、その間に別の `dotnet build` を走らせない**）、`npm run test:js`、`npm run lint:md`、`bash scripts/reference-isolation-check.sh` とそのテスト、`dotnet list package --vulnerable --include-transitive`（0 件）を実行する。
- DB に触れる変更は、**実機**（Docker で、Pleasanter 1.5.11.0 本体と、PostgreSQL 16・SQL Server 2022・MySQL 8.0 の各 DB）で確かめる。実機の確認の範囲（どの DB で、どこまで）を、PR 本文に書き、未確認は未確認と書く。画面の確認はヘッドレスのブラウザ（専用プロファイル）で行い、**保存ダイアログを画面に出さない**。
- Pleasanter 本体のコード・テストを、ビルドや配布物に含めない（`reference-isolation-check` が検査する）。

### git と PR

- コミットは日本語 1 文（型の接頭辞は付けない）。`[skip ci]` は使わない。force push と、共有ブランチの rebase はしない。**他の PR のマージで、base が消えたら**、`git merge origin/develop` で取り込み、**競合がなくても、ビルドと通しを再実行する**（引数の変更などの意味の競合は、自動のマージで検出されない）。
- PR は Draft・`WIP:`・本文は `--body-file` で渡す（`Closes #N`・`Refs #N`）。マージは、利用者が「WIP を外してマージして」と指示したときだけ。
- 並行して動く別のエージェントがいる場合は、共有のファイル（`Program.cs`・`app.js`・`index.html`・`_documents/README.md` など）の変更を、最小の追記にとどめる。

### 後片付け

- 自分が起動したコンテナ・プロセスだけを、名前と PID を確かめてから止める。名前やコマンドラインの一致で、まとめて停止しない。ほかの人のコンテナ（`stv-` 以外の接頭辞など）に触れない。

## 作業の進め方

Issue → `develop` から作業ブランチ → 実装と検証 → push → Draft PR まで進める。
社内メンバーは [develop へのセルフマージ](../_documents/セルフマージ.md) に従い、CI と適用される CLA の通過後、自分の PR をマージできる。
それ以外の貢献では、認証・権限・外部連携・利用者に見える挙動の変更はレビューを待つ。CI で検証できる開発環境整備やドキュメント修正は検証後にマージできる。

日本語のコミットを意図ごとに分け、本文に理由と検証結果を書く。並行作業は `.worktrees/` 内の `git worktree`、一時成果物は `temp/yyyyMMdd_内容/` に置く。

共通規約の編集元はこのファイル。`scripts/sync-agents.sh` で AGENTS.md を再生成し、`--check` で確認する。Claude のローカル許可や秘密は追跡しない。

Claude や Codex が外部記憶を必要とするときは、個別のリポジトリを作らず、Internal の `VehicleVision.PleasanterTools.ClaudeMemory` に `<ツール名>/` フォルダを作って管理する。本体へ記憶ファイルを置かない。正式な規約は常にこのファイルへ残し、記憶と食い違ったら記憶側を直す。規約を変えたら記憶に古い記述が無いか確認する。

Pleasanter の挙動を確かめるときは、まず `bash scripts/sync-reference.sh` で
`_reference/Implem.Pleasanter` を上流の `main` の先頭へ更新してから、実ソースと実機で確認する。
`PLEASANTER_REFERENCE_DIR` を指定した場合は、その取得先を直接読む（ローカルへのリンクは作らない）。
これは一覧ファイルが無い既定の 1 件だけに適用する。
Manual・Overview ではリポジトリ直下の `references.json` または `--manifest <path>` の一覧を使い、
共有先は `--root <dir>` で指定する。各項目の branch を尊重し、参照先をビルド・配布物へ含めない。
private が取得できない場合は未取得と明記し、内容を推測しない。
文書に事実を書くときは、確認したコミット SHA とそのソースへのリンクを併記し、参照日を残す。
実機未検証ならその旨を残す。取得スクリプトの英語コンソール出力は規約 1 の例外とする。

詳細は [開発運用](../_documents/開発運用.md)、[参照ソース](../_reference/README.md)、[ライセンス](../_documents/ライセンス.md) を読む。
