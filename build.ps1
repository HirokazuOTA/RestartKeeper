<#
.SYNOPSIS
  発行 → インストーラー作成 → version.json 生成 を一括で行う。

.EXAMPLE
  .\build.ps1 -BaseUrl "https://example.com/restartkeeper" -Notes "応答なしの判定を改善"

  バージョン番号は RestartKeeper.csproj の <Version> から自動で読み取る（-Version で上書きも可）。
  dist\ フォルダに次の3ファイルができるので、deploy.ps1 で BaseUrl の場所にアップロードする（docs\DEPLOY.md）。
    RestartKeeper-Setup-<バージョン>.exe
    RestartKeeper-Setup.exe
    version.json
#>
param(
    [string]$Version = "",
    [string]$BaseUrl = "https://www.next-age.co.jp/restartkeeper",
    [string]$Notes = ""
)

$ErrorActionPreference = 'Stop'
$root    = $PSScriptRoot

# ---- 0. バージョン番号（指定がなければ csproj から読む） ----
if (-not $Version) {
    [xml]$proj = Get-Content (Join-Path $root 'RestartKeeper.csproj') -Encoding UTF8
    $Version = ($proj.Project.PropertyGroup | ForEach-Object { $_.Version } | Where-Object { $_ } | Select-Object -First 1)
}
if ($Version -notmatch '^\d+\.\d+\.\d+$') { throw "バージョン番号の形式が不正です: '$Version'（例：1.0.1）" }
Write-Host "バージョン $Version でビルドします" -ForegroundColor Cyan
$publish = Join-Path $root 'publish'
$dist    = Join-Path $root 'dist'

# ---- 1. 発行（.NET Framework 4.7.2 版：EXE＋DLL＋.config） ----
if (Test-Path $publish) { Remove-Item $publish -Recurse -Force }
dotnet publish (Join-Path $root 'RestartKeeper.csproj') `
    -c Release `
    -p:DebugType=none `
    -p:Version=$Version `
    -o $publish
if ($LASTEXITCODE -ne 0) { throw "dotnet publish に失敗しました" }

# ---- 2. インストーラー作成（Inno Setup 6） ----
$iscc = @(
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
    "$env:ProgramFiles\Inno Setup 6\ISCC.exe",
    "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
) | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw "Inno Setup 6 が見つかりません。https://jrsoftware.org/isinfo.php からインストールしてください" }

New-Item $dist -ItemType Directory -Force | Out-Null
& $iscc "/DMyAppVersion=$Version" "/DPublishDir=$publish" "/O$dist" (Join-Path $root 'installer\RestartKeeper.iss')
if ($LASTEXITCODE -ne 0) { throw "インストーラーの作成に失敗しました" }

# ---- 3. version.json 生成 ----
$setupName = "RestartKeeper-Setup-$Version.exe"
$setupPath = Join-Path $dist $setupName
$hash = (Get-FileHash $setupPath -Algorithm SHA256).Hash

$manifest = [ordered]@{
    version = $Version
    url     = "$($BaseUrl.TrimEnd('/'))/$setupName"
    sha256  = $hash
    notes   = $Notes
} | ConvertTo-Json

# BOMなしUTF-8で保存
[IO.File]::WriteAllText((Join-Path $dist 'version.json'), $manifest, (New-Object Text.UTF8Encoding $false))

# ---- 4. 初回インストール案内用（固定のファイル名で最新版をコピー） ----
$latestPath = Join-Path $dist 'RestartKeeper-Setup.exe'
Copy-Item $setupPath $latestPath -Force

Write-Host ""
Write-Host "完了しました：" -ForegroundColor Green
Write-Host "  $setupPath"
Write-Host "  $latestPath（初回インストール案内用・常に最新版）"
Write-Host "  $(Join-Path $dist 'version.json')"
Write-Host ""
Write-Host "テスト用PCでインストーラーを確認してから、.\deploy.ps1 で $BaseUrl にアップロードしてください。"
Write-Host "手作業で置く場合の順番：1. $setupName  2. RestartKeeper-Setup.exe  3. version.json（最後に置き換える）"
Write-Host "初回インストールの案内URL：$($BaseUrl.TrimEnd('/'))/RestartKeeper-Setup.exe"
