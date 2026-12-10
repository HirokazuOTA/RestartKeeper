# CLAUDE.md

作業のルールは AGENTS.md にまとめています（Codex など、ほかのエージェントと共通）。下の行で読み込みます。

@AGENTS.md

## Claude Code 向けの補足

- 返答、コミットメッセージ、コード中のコメントは日本語で書く
- 開発環境は Windows。PowerShell 用のコマンドは PowerShell で実行する（`build.ps1` / `deploy.ps1` は Windows PowerShell 5.1 と PowerShell 7 の両方で動く）
- `build.ps1` / `deploy.ps1` / `installer/*.iss` を編集したあとは、BOM が残っているか確かめる（先頭3バイトが `EF BB BF`）
- 配布（`deploy.ps1`）とバージョン番号の変更は、頼まれたときだけ行う。`deploy.ps1` は先に `-WhatIf` で内容を見せ、了承を得てから実行する
