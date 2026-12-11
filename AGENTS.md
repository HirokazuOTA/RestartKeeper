# AGENTS.md

このリポジトリで作業する AI エージェント（Claude Code、Codex など）と開発者のためのルールです。
利用者向けの説明は [README.md](README.md)、配布の手順は [docs/DEPLOY.md](docs/DEPLOY.md) にあります。

## プロジェクトの概要

- 指定したアプリが「応答なし」になったり終了したりしたときに、強制終了して起動し直す、Windows 用のタスクトレイ常駐アプリ（Restart On Crash の代わり）
- C# / WinForms / **.NET Framework 4.7.2**（Windows 8.1 に対応するため）
- プロジェクトは `RestartKeeper.csproj` の1つだけ。自動テストはない
- 無人で動く PC でも使う。新しいバージョンは自動アップデート（既定では確認なし）で全台に入るため、**不具合があると、監視しているアプリが止まったままになる**。安全側に倒す変更を優先する

## コマンド

| 目的 | コマンド |
|---|---|
| ビルド | `dotnet build RestartKeeper.csproj -c Release` |
| 発行 | `dotnet publish RestartKeeper.csproj -c Release -o publish` |
| リリース用ビルド | `.\build.ps1 -Notes "変更内容"`（Inno Setup 6 が必要。`dist\` に出力） |
| 配布 | `.\deploy.ps1`（人が実行する。下の「Git と配布」を参照） |

- 変更したら、少なくともビルドが通ることを確かめる。今の時点で警告は0件。**新しい警告は増やさない**

## ソースの構成

| ファイル | 内容 |
|---|---|
| `Program.cs` | エントリポイント。多重起動防止の Mutex、`/tray` 引数 |
| `MainForm.cs` | メイン画面（一覧・ツールバー）、トレイ、監視のタイマー（3秒ごと）、自動アップデートの呼び出し |
| `Monitor.cs` | `WatchEngine`（監視と、強制終了・コマンドの実行）、`Win32`（応答なしの判定、プロセスの場所） |
| `TargetEditForm.cs` / `ProcessPickerForm.cs` | 監視するアプリの追加・編集 / 起動中のアプリから選ぶ画面 |
| `SettingsForm.cs` / `LogForm.cs` | 環境設定 / ログの画面 |
| `Infrastructure.cs` | `SettingsStore`、`Logger`、`Startup`（Run キー） |
| `Models.cs` | `AppSettings`、`WatchTarget`（そのまま settings.json になる） |
| `Updater.cs` | 自動アップデート |
| `Compat.cs` | .NET Framework で足りないものの補い（`IsExternalInit`、`UiFont`） |
| `GlobalUsings.cs` | 共通の using（暗黙の using を無効にしているため） |
| `build.ps1` / `deploy.ps1` / `installer/RestartKeeper.iss` | リリース用ビルド / 配布 / インストーラー |
| `web/index.html` | 配布先のダウンロードページ（`version.json` を読んで最新バージョンを表示） |

## 監視の仕組み（変えるときの注意）

- `MainForm` が3秒ごとに、監視対象の**複製**を `WatchEngine.Check` にバックグラウンドで渡す。`Check` は同時には呼ばれない
- 応答なしの判定は `IsHungAppWindow`（Windows の「応答なし」と同じ、約5秒）。**表示中のウィンドウ**と、ゴーストウィンドウ（`HungWindowFromGhostWindow`）だけを見る。表示していないウィンドウは作業用スレッドのものが多く、誤検知の原因になるため見ない
- 対象は**このツールと同じセッションのプロセスだけ**。フルパスで指定したときは `QueryFullProcessImageName` で場所も比べる。場所が取れないプロセスは「一致」とみなす（二重起動を避けるため）
- 強制終了できなかったとき（管理者として実行されているアプリなど）は、**コマンドを実行しない**。古いプロセスが残ったまま二重に起動しないため。この「迷ったら起動しない」設計を崩さない
- 処理のあとは猶予時間（最低5秒）を置く。起動直後も猶予時間を置く。再起動を繰り返し続けないための仕組みなので外さない

## コードの書き方

- **.NET Framework 4.7.2 で使える API だけを使う。** .NET Core 以降にしかないものはビルドで失敗する。よく引っかかるもの：
  - 範囲・インデックス（`s[3..]`、`^1`）→ `Substring` などを使う
  - `string.Split(char, int)`、`string.Contains(char)` → `Split(new[] { '\n' }, 3)`、`IndexOf` を使う
  - `TextBox.PlaceholderText`、`ApplicationConfiguration.Initialize()`
  - `HttpContent.ReadAsStringAsync(CancellationToken)` などの CancellationToken 付きの多重定義
  - `Process.Kill(bool entireProcessTree)`
- C# は最新の言語バージョン（`LangVersion latest`）。record は `Compat.cs` の `IsExternalInit` で使える
- Nullable は有効。暗黙の using は無効なので、全ファイル共通の using は `GlobalUsings.cs` に足す
- 名前空間は `RestartKeeper`（ファイルスコープ）
- 画面はデザイナーを使わず、コードで組み立てる（`.Designer.cs` / `.resx` はない）。フォントは `UiFont.Create()` を使う（Windows 8.1 には Yu Gothic UI がない）
- 画面の文言・ログ・コメントは日本語。既存の言い回し（「〜しました」「〜できません」）に合わせる。ログには「何が起きたか」と「どうしたか」を書く
- 失敗しても常駐を止めない。ログの書き込み、スタートアップ登録などの付随処理は try/catch で握りつぶし、監視を続ける。1件の監視対象の失敗で、ほかの監視を止めない
- 文字コードは UTF-8。**`build.ps1` / `deploy.ps1` / `installer/*.iss` は BOM 付き UTF-8 を保つ**（BOM がないと Windows PowerShell 5.1 と Inno Setup が Shift-JIS として読み、日本語が化ける）。それ以外は BOM なし。`.editorconfig` に設定済み

## 壊してはいけない互換性

配布済みのPCが、自動アップデートのあとも設定の入れ直しなしで動き続けることが最優先です。

1. **settings.json の形式**：`AppSettings` / `WatchTarget` はそのまま System.Text.Json でシリアライズしている。プロパティの名前を変えない・消さない。追加するときは既定値を持たせる（古い settings.json にはその項目がない）
2. **既存の設定値を変える必要があるとき**：`MainForm` のコンストラクタで一度だけ実行する移行処理を書き、ログに残し、利用者が変えた値は上書きしない
3. **インストーラー**：`installer/RestartKeeper.iss` の `AppId` は絶対に変えない。`PrivilegesRequired=lowest`（ユーザー単位・UAC なし）も、自動アップデートを無人で動かすために必要
4. **自動アップデート**：`Updater.ManifestUrl` を変えると、古いバージョンは古いURLを見続ける（手順は docs/DEPLOY.md）。ダウンロードを「`version.json` と同じホストの https」に限る `ValidateDownloadUrl` と、SHA-256 の照合は外さない。インストーラーに渡す引数（`/VERYSILENT` など）と、`.iss` の `[Run]` で `/tray` 付きで再起動する部分は対になっている
5. **名前の決まり**：起動引数 `/tray`、Mutex `Local\RestartKeeper_SingleInstance`、Run キーの値名 `RestartKeeper`（インストーラーのアンインストール処理が同じ名前を消す）、設定フォルダ `%AppData%\RestartKeeper`

設定の互換性をどうしても崩すときはメジャーバージョンを上げ、CHANGELOG.md に移行のしかたを書く。

## バージョンと変更履歴

- バージョン番号は `RestartKeeper.csproj` の `<Version>` だけで管理する（`build.ps1` がほかへ反映する）
- 上げ方は CHANGELOG.md の表（メジャー：設定の互換性がなくなる／マイナー：機能の追加／パッチ：不具合の修正）
- 利用者から見える変更は CHANGELOG.md に書く（`## x.y.z（yyyy-MM-dd）` の下に `### 追加` / `### 変更` / `### 修正` / `### セキュリティ`。既存の利用者にどう影響するかも書く）
- バージョン番号を上げるのは、リリースすると決めたとき（頼まれたとき）だけ

## 動作確認の注意

- 開発中のビルドも、インストール済みのアプリと**同じ** `%AppData%\RestartKeeper\settings.json` とログを使う。登録されているアプリは本当に強制終了・起動される。試すときはテスト用のアプリ（メモ帳など）を使う
- 多重起動防止のため、インストール版が常駐していると起動できない（トレイの右クリックから終了する）
- **開発中のビルドでも自動アップデートが動く。** サーバーに新しいバージョンがあると、確認なしでインストーラーを実行して終了する。動作確認の前に環境設定で「新しいバージョンを自動で確認する」をオフにする
- 応答なしのテストには、UI スレッドを**ビジーループ**で止めるアプリを使う。`Thread.Sleep` や PowerShell の `Start-Sleep` は STA スレッドでメッセージを処理し続けることがあり、「応答なし」にならない
- AI エージェントは画面を操作できないことが多い。その場合はビルドが通るところまで確かめ、画面で確かめてほしい点を具体的に伝える

## Git と配布

- `bin/`、`obj/`、`publish/`、`dist/` はコミットしない（`.gitignore` 済み）。SSH のパスワードや鍵、settings.json もコミットしない
- コミットメッセージは日本語で、1行目に変更の要約を書く
- **配布（`deploy.ps1` の実行、配布サーバーへのアップロード、`version.json` の作成や変更）は人が行う。** AI エージェントは、頼まれても内容を確認してもらってから実行する。`version.json` を置き換えると全台に自動で配られるため
- `build.ps1` も、頼まれたときだけ実行する。実行し直すとインストーラーの SHA-256 が変わり、`dist\` でアップロードを待っているファイルと食い違うため
- リリースしたら `v<バージョン>` のタグを付ける（docs/DEPLOY.md）
