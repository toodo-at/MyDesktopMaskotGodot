@echo off
setlocal EnableExtensions DisableDelayedExpansion
chcp 65001 >nul
set "result=1"
set "pwsh=%ProgramFiles%\PowerShell\7\pwsh.exe"
if not exist "%pwsh%" set "pwsh=pwsh.exe"

echo Windows x64 配布版をビルドします。
"%pwsh%" -NoLogo -NoProfile -File "%~dp0packaging\Build.ps1" -UpdateDesktop
set "result=%errorlevel%"
if not "%result%"=="0" goto failed

echo 完了しました。デスクトップの「My Desktop Maskot」から起動できます。
goto finish

:failed
echo ビルドまたは固定配置先の更新に失敗しました。上のエラーと README.md のビルド手順を確認してください。
:finish
if /i not "%~1"=="/nopause" pause
exit /b %result%
