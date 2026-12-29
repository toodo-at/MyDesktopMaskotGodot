#requires -Version 7.4
# 同じ dist 内の完成した配布物から、ショートカットの固定参照先だけを更新する。
param([Parameter(Mandatory)][string]$BuildDirectory)
$ErrorActionPreference = 'Stop'
$source = Get-Item -LiteralPath $BuildDirectory
$dist = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../dist'))
if (!$source.PSIsContainer -or $source.Parent.FullName -ne $dist -or $source.Name -notmatch '^Windows-\d{8}-\d{6}$' -or $source.LinkType) {
    throw 'dist 内の日時付きビルドフォルダーを指定してください。'
}
$target = Join-Path $dist 'MyDesktopMaskot'
$required = @(
    'MascotLauncher.exe', 'MyDesktopMaskotGodot.exe', 'MyDesktopMaskotGodot.pck',
    'data_MyDesktopMaskotGodot_windows_x86_64/MyDesktopMaskotGodot.dll',
    'data_MyDesktopMaskotGodot_windows_x86_64/coreclr.dll', 'backend/MascotBackend/MascotBackend.exe',
    'launcher.json', 'backend/config.json', 'Logic/character.json', 'Shortcut.ps1'
)
foreach ($name in $required) {
    if (!(Test-Path -LiteralPath (Join-Path $source.FullName $name) -PathType Leaf)) { throw "配布物が不完全です。$name がありません。" }
}

# 起動途中や常駐中のファイル差し替えを防ぐ。本体を強制終了しない。
$created = $false
$gate = [Threading.Mutex]::new($true, 'Local\MyDesktopMaskotGodot.Launcher', [ref]$created)
if (!$created) {
    $gate.Dispose()
    throw "マスコットを終了後、再ビルドせずに次を実行してください。 ./packaging/Update-Desktop.ps1 ./dist/$($source.Name)"
}
$changes = [Collections.Generic.Stack[object]]::new()
$token = [Guid]::NewGuid().ToString('N')
try {
    if ((Test-Path -LiteralPath $target) -and (Get-Item -LiteralPath $target).LinkType) { throw '固定配置先がリンクのため更新を中止しました。' }

    # 既存の設定・個体定義・素材は初回のみ配備する。local や独自ファイルは走査・削除しない。
    foreach ($file in Get-ChildItem -LiteralPath $source.FullName -Recurse -File) {
        $relative = [IO.Path]::GetRelativePath($source.FullName, $file.FullName).Replace('\','/')
        if ($relative -notmatch '^(MascotLauncher\.exe|MyDesktopMaskotGodot\.(exe|pck)|Shortcut\.ps1|START\.txt|launcher\.json|backend/config\.json|(Media|Logic|Licenses|backend/MascotBackend|data_MyDesktopMaskotGodot_windows_x86_64)/.+)$') { continue }
        if ($file.Extension -in '.vrm','.gguf','.log' -or $file.Name -eq 'settings.json') { continue }
        $dest = Join-Path $target $relative
        $exists = Test-Path -LiteralPath $dest -PathType Leaf
        if ($exists -and $relative -match '^(launcher\.json$|backend/config\.json$|Logic/|Media/)') { continue }

        $parent = [IO.DirectoryInfo]::new([IO.Path]::GetDirectoryName($dest))
        for ($dir = $parent; $dir.FullName -ne $dist; $dir = $dir.Parent) {
            if ($dir.LinkTarget) { throw "配置先にリンクがあります。$dir" }
        }
        if ($exists) {
            if ((Get-Item -LiteralPath $dest).LinkType) { throw "配置先にリンクがあります。$dest" }
            if ((Get-FileHash -LiteralPath $dest).Hash -eq (Get-FileHash -LiteralPath $file.FullName).Hash) { continue }
        }
        [void][IO.Directory]::CreateDirectory($parent.FullName)
        $temp = "$dest.$token.new"
        $backup = "$dest.$token.bak"
        try {
            [IO.File]::Copy($file.FullName, $temp)
            if ($exists) { [IO.File]::Replace($temp, $dest, $backup) }
            else { [IO.File]::Move($temp, $dest) }
            $changes.Push(@{ Path=$dest; Backup=$backup; Existed=$exists })
        } finally { [IO.File]::Delete($temp) }
    }
    $link = Join-Path ([Environment]::GetFolderPath('DesktopDirectory')) 'My Desktop Maskot.lnk'
    if (!(Test-Path -LiteralPath $link)) { & (Join-Path $target 'Shortcut.ps1') }
    else {
        $shortcut = (New-Object -ComObject WScript.Shell).CreateShortcut($link)
        if ($shortcut.TargetPath -ne (Join-Path $target 'MascotLauncher.exe')) {
            Write-Warning "同名のリンクは別の場所を参照しているため変更していません。$link"
        }
    }
} catch {
    foreach ($change in $changes) {
        try {
            if ($change.Existed) { [IO.File]::Move($change.Backup, $change.Path, $true) }
            else { [IO.File]::Delete($change.Path) }
        } catch { Write-Warning "復元できませんでした。$($change.Path) を確認してください。$_" }
    }
    throw
} finally {
    $gate.ReleaseMutex()
    $gate.Dispose()
}
foreach ($change in $changes) {
    if ($change.Existed) {
        try { [IO.File]::Delete($change.Backup) } catch { Write-Warning "退避ファイルを保持しました。$($change.Backup)" }
    }
}
Write-Output "固定配置先を更新しました（$($changes.Count) ファイル）。$target"
