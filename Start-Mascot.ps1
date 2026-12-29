param([string]$Godot = $env:GODOT4_MONO, [switch]$Smoke, [switch]$Live)
$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    if (-not $Godot) {
        $Godot = Join-Path $env:LOCALAPPDATA 'Programs/Godot/4.8/Godot_v4.8-stable_mono_win64/Godot_v4.8-stable_mono_win64_console.exe'
        if (-not (Test-Path -LiteralPath $Godot)) { $Godot = (Get-Command godot.exe).Source }
    }
    dotnet build MyDesktopMaskotGodot.csproj
    if ($LASTEXITCODE -ne 0) { throw 'C# ビルド失敗' }
    $arguments = @('--path', '.')
    if ($Smoke -or $Live) {
        if (-not (Test-Path -LiteralPath local/AliciaSolid.vrm)) { throw '検証用 VRM を local に配置してください。' }
        $arguments += @('--','--smoke')
        if ($Live) { $arguments += '--live' }
    }
    & $Godot @arguments
    if ($LASTEXITCODE -ne 0) { throw "Godot 終了コード $LASTEXITCODE" }
}
finally { Pop-Location }
