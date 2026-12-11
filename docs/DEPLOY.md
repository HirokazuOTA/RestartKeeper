# リリース（配布）手順

新しいバージョンを作って、各PCに自動アップデートで配るまでの手順です。

> **`version.json` を置き換えた時点で、各PCが24時間以内に自動で更新されます（既定では利用者の確認なし）。**
> 無人で動いているサーバーにもそのまま入るため、アップロードの前に必ずテスト用PCで確認してください。

## 全体の流れ

```
1. RestartKeeper.csproj の <Version> を上げ、CHANGELOG.md を書く
2. build.ps1   … dist\ にインストーラー2つと version.json を作る
3. テスト用PCでインストーラーを確認する
4. deploy.ps1  … 配布サーバーにアップロード（version.json は最後）し、公開URLで照合する
5. Git にタグを付ける
6. 各PCが24時間以内に自動で更新される
```

## 配布サーバー

| 項目 | 値 |
|---|---|
| サーバー | さくらのレンタルサーバー `nextage-web.sakura.ne.jp` |
| SSH の接続先 | `nextage-web@nextage-web.sakura.ne.jp` |
| 配置先 | `/home/nextage-web/www/next-age/restartkeeper` |
| 公開URL | `https://www.next-age.co.jp/restartkeeper/`（`https://next-age.co.jp/restartkeeper/` は www 付きにリダイレクトされる） |
| アプリの確認先 | `https://www.next-age.co.jp/restartkeeper/version.json`（`Updater.cs` の `ManifestUrl`） |

配置先に置くファイル：

| ファイル | 内容 |
|---|---|
| `version.json` | 最新版の情報（バージョン、インストーラーのURL、SHA-256、変更内容）。各PCが1日1回読む |
| `RestartKeeper-Setup-<バージョン>.exe` | そのバージョンのインストーラー。自動アップデートで使う。**古いバージョンのものも消さない**（配布を止めるときに使う） |
| `RestartKeeper-Setup.exe` | 最新版と同じもの（固定のファイル名）。初回インストールの案内用 |
| `index.html` | ダウンロードページ（リポジトリの `web\index.html`）。最新バージョンと変更内容は `version.json` から読むので、**リリースのたびに置き直す必要はない**。ページの文面を変えたときだけ、次のコマンドで置く：`scp web\index.html nextage-web@nextage-web.sakura.ne.jp:/home/nextage-web/www/next-age/restartkeeper/` |

SSH のパスワードや秘密鍵は、このリポジトリに書かないでください。

### 初回だけ：SSH の準備

`deploy.ps1` は Windows 標準の OpenSSH（`scp`）でアップロードします。

1. 接続できることを確認し、配置先のフォルダを作ります（初回はホスト鍵の確認が出るので `yes`）。

   ```powershell
   ssh nextage-web@nextage-web.sakura.ne.jp "mkdir -p ~/www/next-age/restartkeeper && ls -l ~/www/next-age/restartkeeper"
   ```

2. （推奨）公開鍵認証にします。パスワード認証のままでも使えますが、アップロードのたびにパスワードを2回聞かれます。

   ```powershell
   ssh-keygen -t ed25519
   Get-Content $env:USERPROFILE\.ssh\id_ed25519.pub | ssh nextage-web@nextage-web.sakura.ne.jp "mkdir -p ~/.ssh && chmod 700 ~/.ssh && cat >> ~/.ssh/authorized_keys && chmod 600 ~/.ssh/authorized_keys"
   ```

SSH が使えない場合は、FTP クライアントやさくらのファイルマネージャーで置いても構いません（[手作業で置く場合](#手作業で置く場合)）。

## 手順

### 1. バージョン番号と変更履歴

1. `RestartKeeper.csproj` の `<Version>` を上げる（上げ方は [CHANGELOG.md](../CHANGELOG.md) の表）
2. `CHANGELOG.md` の先頭に、新しいバージョンの変更内容を書く
3. コミットする

バージョン番号を書き換えるのは `RestartKeeper.csproj` だけです。アプリ内の表示、インストーラー名、`version.json` には `build.ps1` が反映します。

### 2. ビルド

事前に [Inno Setup 6](https://jrsoftware.org/isinfo.php) をインストールしておきます。

```powershell
.\build.ps1 -Notes "変更内容"
```

- `-Notes` は、利用者が手動で更新するときの確認ダイアログに表示されます
- `-BaseUrl` は既定値（`https://www.next-age.co.jp/restartkeeper`）のままで構いません
- `dist\` に `RestartKeeper-Setup-<バージョン>.exe`、`RestartKeeper-Setup.exe`、`version.json` ができます

> `build.ps1` を実行し直すと、インストーラーの SHA-256 が毎回変わります。
> アップロードするのは、**必ず同じ回のビルドでできた3ファイル**にしてください（混ざると各PCでハッシュが一致せず、更新が中止されます）。

### 3. テスト用PCで確認する

アップロードの前に、前のバージョンが入っているPCで確認します。

- [ ] `dist\RestartKeeper-Setup-<バージョン>.exe` を実行して、上書きインストールできる
- [ ] タイトルバーに新しいバージョン番号が出る
- [ ] 監視するアプリの一覧と環境設定が引き継がれていて、状態が「監視中」になる
- [ ] 変更した機能が動く
- [ ] （任意）自動アップデートと同じサイレント更新を試す。終わるとトレイ常駐で起動し、「バージョン x.x.x に更新しました」と出る

  ```powershell
  .\dist\RestartKeeper-Setup-<バージョン>.exe /VERYSILENT /SUPPRESSMSGBOXES /NORESTART /CLOSEAPPLICATIONS
  ```

- [ ] OS や .NET Framework に関わる変更なら、Windows 8.1 でも確認する

### 4. アップロード

```powershell
.\deploy.ps1 -WhatIf   # 確認だけ（アップロードしない）
.\deploy.ps1           # アップロード（実行前に確認のメッセージが出る）
```

`deploy.ps1` は次の順に動きます。途中で問題があれば、そこで止まります。

1. `dist\` の3ファイルがそろっているか、SHA-256 が `version.json` と一致しているか、URL が公開先を指しているかを確認
2. 公開中の `version.json` より新しいバージョンかを確認
3. 公開中の `version.json` を `dist\version.previous.json` に保存（配布を止めるときに使う）
4. インストーラー2つをアップロード → 成功したら `version.json` をアップロード
5. 公開URLから `version.json` とインストーラーを取得し、SHA-256 を照合

#### 手作業で置く場合

FTP クライアントなどで置く場合は、必ず次の順番にしてください。`version.json` を先に置くと、まだないインストーラーを各PCが取りに行って失敗します。

1. `RestartKeeper-Setup-<バージョン>.exe`
2. `RestartKeeper-Setup.exe`（上書き）
3. `version.json`（上書き。必ず最後）

置いたあと、公開URLで中身を確認します。

```powershell
Invoke-RestMethod "https://www.next-age.co.jp/restartkeeper/version.json?t=$(Get-Date -Format yyyyMMddHHmmss)"
```

### 5. Git にタグを付ける

```powershell
git tag v<バージョン>
git push origin v<バージョン>
```

### 6. 配布の様子を見る

- 各PCは、前回の確認から24時間たったときに確認します。全台にいきわたるまで、最大で1日ほどかかります
- 確認に失敗したPCは、1時間後にもう一度確認します
- 手元のPCですぐ確かめるときは、アプリの「ヘルプ → 更新の確認」
- 各PCの記録
  - `%AppData%\RestartKeeper\logs\yyyyMMdd.log`：「新しいバージョン x.x.x があります」「バージョン x.x.x への更新を開始します」「更新に失敗しました」
  - `%AppData%\RestartKeeper\logs\update_*.log`：インストーラーのログ

## 困ったとき

### 配布を途中で止めたい

`version.json` を前のバージョンのものに戻します。まだ更新していないPCは更新しなくなります（すでに更新したPCはそのまま）。

```powershell
scp dist\version.previous.json nextage-web@nextage-web.sakura.ne.jp:/home/nextage-web/www/next-age/restartkeeper/version.json
```

前のバージョンのインストーラー（`RestartKeeper-Setup-<前のバージョン>.exe`）がサーバーに残っている必要があります。`RestartKeeper-Setup.exe`（初回インストール用）も、前のバージョンのインストーラーで上書きしておきます。

### 前のバージョンに戻したい

各PCは **今より新しいバージョン番号にしか更新しません**。`version.json` を古いバージョンにしても、すでに更新したPCは戻りません。

戻すときは、戻したい内容のソース（`git revert` など）で `<Version>` を上げてビルドし、通常どおり配布します。
例：1.0.1 に問題があった → 1.0.0 の内容を 1.0.2 として配布する

### version.json を置いたのに更新されない

各PCのログ（`%AppData%\RestartKeeper\logs\yyyyMMdd.log`）を見ます。

| ログ | 原因と対処 |
|---|---|
| ハッシュ値が一致しません | `version.json` とインストーラーが別のビルドのもの。同じ回のビルドの3ファイルを置き直す |
| ダウンロードURLが不正です | インストーラーのURLが https でない、または `version.json` と別のホスト。`build.ps1` の `-BaseUrl` を確認 |
| 更新の確認に失敗しました | 公開URLに届かない、または `version.json` の形式が不正 |
| （何も出ない） | 前回の確認から24時間たっていない、または環境設定で自動確認がオフ |

.NET Framework 4.7.2 以上が入っていないPCでは、インストーラーが中止し、元のアプリを起動し直します（監視は止まりません）。そのPCには .NET Framework 4.8 を入れてもらいます。

## 変えるときに注意すること

- **インストーラーの `AppId`（`installer\RestartKeeper.iss`）は絶対に変えない。** 変えると別のアプリとして二重にインストールされます
- **公開URL（`Updater.cs` の `ManifestUrl`）を変えるとき**：古いバージョンのアプリは古いURLを見続けます。新しいURLを入れたバージョンを、まず古いURLで配布し、全台が更新されたのを確かめてから古いURLを片付けます。インストーラーのURLは `version.json` と同じホストでないと各PCが拒否します（`Updater.ValidateDownloadUrl`）
- **配布サーバー上の古いインストーラーは消さない**（配布を止めるときに使います）
