# 元の JSON は読み取り専用。移行先は常に新しいファイルとする。
param([Parameter(Mandatory)][string]$Source, [string]$Output = './settings.migrated.json')
$ErrorActionPreference = 'Stop'
$configuration = Get-Content -LiteralPath $Source -Encoding UTF8 -Raw | ConvertFrom-Json
$result = [ordered]@{}
function Copy-SettingValue([string]$Name, $Value) {
    if ($null -ne $Value) { $result[$Name] = $Value }
}
Copy-SettingValue Topmost $configuration.window.topmost
Copy-SettingValue Taskbar $configuration.window.showInTaskbar
Copy-SettingValue Drag $configuration.character.drag.enabled
Copy-SettingValue Effects $configuration.effects.enabled
Copy-SettingValue AutoTalk $configuration.triggers.autoTalk.enabled
Copy-SettingValue Interval $configuration.triggers.autoTalk.intervalSeconds
Copy-SettingValue Level $configuration.logging.level
Copy-SettingValue FileLog $configuration.logging.writeToFile
Copy-SettingValue RetentionDays $configuration.logging.retentionDays
Copy-SettingValue RequestKey $configuration.shortcuts.requestSpeech
Copy-SettingValue SettingsKey $configuration.shortcuts.openSettings
Copy-SettingValue AudioMode $configuration.audio.mode
Copy-SettingValue X $configuration.window.lastPosition.x
Copy-SettingValue Y $configuration.window.lastPosition.y
if ($null -ne $configuration.audio.masterVolume) { $result.Volume = [int](100 * [double]$configuration.audio.masterVolume) }
if ($null -ne $configuration.character.scale) { $result.Scale = [Math]::Clamp([int](100 * [double]$configuration.character.scale),60,160) }
if ($null -ne $configuration.bubble.maxWidth) { $result.BubbleWidth = [Math]::Clamp([int]$configuration.bubble.maxWidth,280,600) }
if ($null -ne $configuration.bubble.scrollPixelsPerSecond) { $result.ScrollSpeed = [Math]::Clamp([int]$configuration.bubble.scrollPixelsPerSecond,0,160) }
if ($result.Count -eq 0) { throw '対応する設定が見つかりません。' }
$result | ConvertTo-Json | Out-File -LiteralPath $Output -NoClobber -Encoding utf8
Write-Output "移行候補を $Output に出力しました。会話先・モデル・個体は新規に指定してください。"
