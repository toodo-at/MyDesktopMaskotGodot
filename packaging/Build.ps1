#requires -Version 7.4
param([switch]$UpdateDesktop, [string]$Godot = "$env:LOCALAPPDATA/Programs/Godot/4.8/Godot_v4.8-stable_mono_win64/Godot_v4.8-stable_mono_win64_console.exe")
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
Push-Location (Split-Path $PSScriptRoot)
try {
    New-Item -ItemType Directory -Force local,dist | Out-Null
    foreach ($dir in 'local','dist') {
        if (!(Test-Path "$dir/.gdignore")) { New-Item -ItemType File "$dir/.gdignore" | Out-Null }
    }
    if (!(Test-Path local/godot.tpz)) {
        curl.exe -fsSL --retry 2 https://github.com/godotengine/godot-builds/releases/download/4.8-stable/Godot_v4.8-stable_mono_export_templates.tpz -o local/godot.tpz
    }
    if ((Get-FileHash local/godot.tpz -Algorithm SHA512).Hash -ne '50110c0834c8a5bd183aba85842d6836798084f22f25874d8289f2a4605e2192b732aba35d9298deb46314765f36f8461526fa655f0660fc58495535b130992c') {
        throw 'Godot 4.8 .NET テンプレートの SHA512 が一致しません。'
    }
    tar.exe -xf local/godot.tpz -C local templates/windows_release_x86_64.exe templates/windows_debug_x86_64.exe
    $stage = "dist/Windows-$(Get-Date -Format yyyyMMdd-HHmmss)"
    New-Item -ItemType Directory $stage | Out-Null
    New-Item -ItemType Directory "$stage/Logic","$stage/Media","$stage/backend","$stage/Licenses" | Out-Null
    $python = './local/package-env/Scripts/python.exe'
    if (!(Test-Path $python)) { python -m venv local/package-env }
    & $python -m pip install -q -r backend/requirements.txt pyinstaller==6.22.3
    & $python -m PyInstaller --noconfirm --log-level WARN --onedir --name MascotBackend --distpath "$stage/backend" --workpath local/pywork --specpath local backend/server.py
    Copy-Item backend/config.json "$stage/backend/"
    Copy-Item Media/Clock.png,Media/NotificationChime.wav,Media/NotificationStar.png,Media/windows_tray_icon.png "$stage/Media/"
    Copy-Item Logic/character.json "$stage/Logic/"
    Copy-Item packaging/START.txt,packaging/Shortcut.ps1 $stage
    dotnet build MyDesktopMaskotGodot.csproj
    & $Godot --headless --path . --export-release 'Windows Desktop' "$stage/MyDesktopMaskotGodot.exe" *> local/export.log
    if ((Select-String '^ERROR:' local/export.log) -or !(Test-Path "$stage/data_*/coreclr.dll")) { throw 'Godot 書き出し失敗。local/export.log を確認してください。' }
    dotnet publish Launcher/MascotLauncher.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=None -o $stage
    & $python packaging/collect.py "$stage/Licenses"
    foreach ($file in 'LICENSE','COPYRIGHT') {
        curl.exe -fsSL --retry 2 "https://raw.githubusercontent.com/godotengine/godot/4.8-stable/$file.txt" -o "$stage/Licenses/Godot-$file.txt"
    }
    $packages = if ($env:NUGET_PACKAGES) { $env:NUGET_PACKAGES } else { "$HOME/.nuget/packages" }
    foreach ($pkg in 'microsoft.netcore.app.runtime.win-x64','microsoft.windowsdesktop.app.runtime.win-x64') {
        $version = (Get-Content "$stage/data_*/MyDesktopMaskotGodot.runtimeconfig.json" -Raw | ConvertFrom-Json).runtimeOptions.includedFrameworks[0].version
        $notices = if ($pkg -like 'microsoft.windowsdesktop.*') { 'LICENSE' } else { 'LICENSE.TXT','THIRD-PARTY-NOTICES.TXT' }
        foreach ($file in $notices) {
            Copy-Item "$packages/$pkg/$version/$file" "$stage/Licenses/$pkg-$file"
        }
    }
    if (Get-ChildItem $stage -Recurse -Include *.vrm,*.gguf,*.log,settings.json) { throw '配布対象外のファイルが混入しました。' }
    tar.exe -a -cf "$stage.zip" -C $stage .
    Get-FileHash "$stage.zip"
    Write-Output "配布候補 $stage"
    if ($UpdateDesktop) { & "$PSScriptRoot/Update-Desktop.ps1" -BuildDirectory $stage }
} finally { Pop-Location }
