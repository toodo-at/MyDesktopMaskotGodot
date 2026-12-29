# デスクトップへランチャーのショートカットだけを作成する。
$ErrorActionPreference = 'Stop'
$exe = Join-Path $PSScriptRoot 'MascotLauncher.exe'
if (!(Test-Path -LiteralPath $exe)) { throw '配布フォルダーを展開してから実行してください。' }
$link = Join-Path ([Environment]::GetFolderPath('DesktopDirectory')) 'My Desktop Maskot.lnk'
$shell = New-Object -ComObject WScript.Shell
$shortcut = $shell.CreateShortcut($link)
if ((Test-Path -LiteralPath $link) -and [IO.Path]::GetFileName($shortcut.TargetPath) -ne 'MascotLauncher.exe') {
    throw '同名の別のショートカットがあります。'
}
$shortcut.TargetPath = $exe
$shortcut.WorkingDirectory = $PSScriptRoot
$shortcut.IconLocation = "$exe,0"
$shortcut.Description = 'デスクトップマスコットを起動'
$shortcut.Save()
Write-Output $link
