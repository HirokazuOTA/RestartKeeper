<#
.SYNOPSIS
  build.ps1 で作った dist\ の3ファイルを、配布用の Web サーバー（さくらのレンタルサーバー）にアップロードする。

.DESCRIPTION
  アップロードの前に次を確認し、1つでも合わなければ何もアップロードせずに止まる。
    - dist\ に3ファイル（バージョン付きインストーラー、固定名のインストーラー、version.json）がそろっている
    - version.json の sha256 と、インストーラー2つの SHA-256 が一致している
    - version.json の url が公開URLのインストーラーを指している
    - 公開中の version.json より新しいバージョンである

  アップロードは「インストーラー2つ → version.json」の順。version.json は必ず最後に置き換える。
  アップロード後は、公開URLから version.json とインストーラーを取得して照合する。

  ※ version.json を置き換えると、各PCが24時間以内に自動で更新される（既定では確認なし）。
    先にテスト用PCでインストーラーを確認しておくこと（docs\DEPLOY.md）。

.EXAMPLE
  .\deploy.ps1 -WhatIf
  確認だけ行い、アップロードはしない。

.EXAMPLE
  .\deploy.ps1
  確認のあとアップロードする（実行前に確認のメッセージが出る）。
#>
[CmdletBinding(SupportsShouldProcess = $true)]
param(
    # SSH の接続先（さくらのレンタルサーバーのアカウント名@初期ドメイン）
    [string]$SshTarget = 'nextage-web@nextage-web.sakura.ne.jp',
    # 公開フォルダ（https://www.next-age.co.jp/restartkeeper/ に対応）
    [string]$RemoteDir = '/home/nextage-web/www/next-age/restartkeeper',
    # 公開URL（build.ps1 の -BaseUrl、Updater.cs の ManifestUrl と同じ場所）
    [string]$PublicUrl = 'https://www.next-age.co.jp/restartkeeper',
    [string]$DistDir   = (Join-Path $PSScriptRoot 'dist'),
    # 実行前の確認メッセージを出さない
    [switch]$Force
)

$ErrorActionPreference = 'Stop'
# Windows PowerShell 5.1 は既定で TLS 1.2 を使わないことがあるため
[Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12

$base       = $PublicUrl.TrimEnd('/')
$remote     = "${SshTarget}:$($RemoteDir.TrimEnd('/'))/"
$latestName = 'RestartKeeper-Setup.exe'

if (Test-Path $DistDir) { $DistDir = (Resolve-Path $DistDir).ProviderPath }

# Windows PowerShell 5.1 の Get-FileHash は -WhatIf 付きで実行すると値を返さないため、.NET で計算する
function Get-Sha256([string]$Path) {
    $sha = [Security.Cryptography.SHA256]::Create()
    $fs = [IO.File]::OpenRead($Path)
    try { [BitConverter]::ToString($sha.ComputeHash($fs)).Replace('-', '') }
    finally { $fs.Dispose(); $sha.Dispose() }
}

function Get-NoCacheUrl([string]$Url) { "${Url}?t=$([DateTime]::UtcNow.Ticks)" }

# 公開中の version.json の中身（文字列）。まだ置いていなければ $null
function Read-PublicManifestText {
    try {
        $res = Invoke-WebRequest (Get-NoCacheUrl "$base/version.json") -UseBasicParsing
        return [Text.Encoding]::UTF8.GetString($res.RawContentStream.ToArray())
    }
    catch {
        $status = $null
        if ($_.Exception.Response) { $status = [int]$_.Exception.Response.StatusCode }
        if ($status -eq 404) { return $null }
        throw "公開中の version.json を取得できません: $($_.Exception.Message)"
    }
}

# ---- 1. dist\ の中身を確認 ----
$manifestPath = Join-Path $DistDir 'version.json'
if (-not (Test-Path $manifestPath)) { throw "$manifestPath がありません。先に build.ps1 を実行してください" }
$manifest = [IO.File]::ReadAllText($manifestPath, [Text.Encoding]::UTF8) | ConvertFrom-Json

$version = [string]$manifest.version
if ($version -notmatch '^\d+\.\d+\.\d+$') { throw "version.json のバージョン番号の形式が不正です: '$version'" }

$setupName  = "RestartKeeper-Setup-$version.exe"
$setupPath  = Join-Path $DistDir $setupName
$latestPath = Join-Path $DistDir $latestName
foreach ($p in $setupPath, $latestPath) {
    if (-not (Test-Path $p)) { throw "$p がありません。先に build.ps1 を実行してください" }
}

$expectedUrl = "$base/$setupName"
if ($manifest.url -ne $expectedUrl) {
    throw "version.json の url が公開先と違います: $($manifest.url)（正しくは $expectedUrl）。build.ps1 の -BaseUrl を確認してください"
}

$hash = Get-Sha256 $setupPath
if ($hash -ne $manifest.sha256) {
    throw "$setupName の SHA-256 が version.json と一致しません。build.ps1 をやり直してください"
}
if ((Get-Sha256 $latestPath) -ne $hash) {
    throw "$latestName が $setupName と同じファイルではありません。build.ps1 をやり直してください"
}

$projPath = Join-Path $PSScriptRoot 'RestartKeeper.csproj'
if (Test-Path $projPath) {
    [xml]$proj = Get-Content $projPath -Encoding UTF8
    $projVersion = $proj.Project.PropertyGroup | ForEach-Object { $_.Version } | Where-Object { $_ } | Select-Object -First 1
    if ($projVersion -ne $version) {
        Write-Warning "RestartKeeper.csproj のバージョン（$projVersion）と dist\version.json のバージョン（$version）が違います"
    }
}

# ---- 2. 公開中のバージョンと比べる ----
$currentRaw = Read-PublicManifestText
$current = if ($currentRaw) { $currentRaw | ConvertFrom-Json } else { $null }
$currentText = if ($current) { [string]$current.version } else { '（未公開）' }
if ($current -and ([version]$version -le [version]$current.version)) {
    throw "公開中のバージョン（$($current.version)）より新しくありません。各PCは新しいバージョンにしか更新しないため、RestartKeeper.csproj の <Version> を上げてビルドし直してください"
}

Write-Host ""
Write-Host "公開する内容" -ForegroundColor Cyan
Write-Host "  バージョン     : $currentText → $version"
Write-Host "  変更内容       : $($manifest.notes)"
Write-Host "  アップロード先 : $remote"
Write-Host "  公開URL        : $base/"
Write-Host "  SHA-256        : $hash"
Write-Host ""

if (-not $WhatIfPreference -and -not $Force) {
    $ok = $PSCmdlet.ShouldContinue(
        "version.json を置き換えると、各PCが24時間以内に自動で更新されます（既定では確認なし）。`nテスト用PCでの確認は済んでいますか？",
        "バージョン $version を公開します")
    if (-not $ok) { Write-Host "中止しました。何もアップロードしていません。"; return }
}

# 配布を途中で止めるときに戻せるよう、公開中だった version.json を残しておく（docs\DEPLOY.md「配布を途中で止めたい」）
if ($currentRaw -and -not $WhatIfPreference) {
    $previousPath = Join-Path $DistDir 'version.previous.json'
    [IO.File]::WriteAllText($previousPath, $currentRaw, (New-Object Text.UTF8Encoding $false))
    Write-Host "公開中だった version.json（$currentText）を $previousPath に保存しました"
}

# ---- 3. アップロード（インストーラー2つ → version.json の順） ----
# パスワード認証の場合は、インストーラーと version.json で2回パスワードを聞かれる
Push-Location $DistDir
try {
    if ($PSCmdlet.ShouldProcess("$remote（$setupName, $latestName）", 'インストーラーをアップロード')) {
        & scp $setupName $latestName $remote
        if ($LASTEXITCODE -ne 0) {
            throw "インストーラーのアップロードに失敗しました（scp 終了コード $LASTEXITCODE）。version.json はまだ置き換えていないので、各PCには影響ありません"
        }
    }
    if ($PSCmdlet.ShouldProcess("${remote}version.json", 'version.json をアップロード（公開）')) {
        & scp 'version.json' $remote
        if ($LASTEXITCODE -ne 0) {
            throw "version.json のアップロードに失敗しました（scp 終了コード $LASTEXITCODE）。公開中の $base/version.json の中身を確認してください"
        }
    }
}
finally {
    Pop-Location
}
if ($WhatIfPreference) { return }

# ---- 4. 公開URLから取得して照合 ----
Write-Host ""
Write-Host "公開URLから取得して確認しています..." -ForegroundColor Cyan
$publishedRaw = Read-PublicManifestText
$published = if ($publishedRaw) { $publishedRaw | ConvertFrom-Json } else { $null }
if (-not $published -or $published.version -ne $version -or $published.sha256 -ne $hash) {
    throw "公開中の version.json が新しいものになっていません。数分おいて $base/version.json を確認してください"
}

$tmp = Join-Path ([IO.Path]::GetTempPath()) 'RestartKeeper-deploy-check.exe'
try {
    foreach ($url in $expectedUrl, "$base/$latestName") {
        Invoke-WebRequest (Get-NoCacheUrl $url) -OutFile $tmp -UseBasicParsing
        if ((Get-Sha256 $tmp) -ne $hash) { throw "$url の SHA-256 が一致しません。アップロードし直してください" }
        Write-Host "  OK  $url"
    }
}
finally {
    if (Test-Path $tmp) { Remove-Item $tmp -Force }
}

Write-Host ""
Write-Host "バージョン $version を公開しました。" -ForegroundColor Green
Write-Host "各PCは24時間以内に更新されます（すぐ確かめるときは、アプリの「ヘルプ → 更新の確認」）。"
Write-Host "Git にタグを付けておきます： git tag v$version; git push origin v$version"
