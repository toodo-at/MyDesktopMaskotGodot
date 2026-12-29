@echo off
setlocal EnableExtensions DisableDelayedExpansion
chcp 65001 >nul
set "result=1"
set "pwsh=%ProgramFiles%\PowerShell\7\pwsh.exe"
if not exist "%pwsh%" set "pwsh=pwsh.exe"

echo Windows x64 配布版をビルドします。
"%pwsh%" -NoLogo -NoProfile -File "%~dp0packaging\Build.ps1"
set "result=%errorlevel%"
if not "%result%"=="0" goto failed

echo 完了しました。出力先は "%~dp0dist" です。
goto finish

:failed
echo ビルドに失敗しました。上のエラーと README.md のビルド手順を確認してください。
:finish
if /i not "%~1"=="/nopause" pause
exit /b %result%
