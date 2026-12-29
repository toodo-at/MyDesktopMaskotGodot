# 検証に使用したローカル環境向けの任意の起動補助。既存サーバーには接続も終了要求もしない。
param(
    [string]$Server = "$HOME/.lmstudio/extensions/backends/llama.cpp-win-x86_64-nvidia-cuda12-avx2-2.90.0/llama-server.exe",
    [string]$Model = "$HOME/.lmstudio/models/lmstudio-community/Qwen3.5-9B-GGUF/Qwen3.5-9B-Q4_K_M.gguf",
    [string]$Vendor = "$HOME/.lmstudio/extensions/backends/vendor/win-llama-cuda12-vendor-v2",
    [ValidateRange(1,65535)][int]$Port = 8080
)
$ErrorActionPreference = 'Stop'
if (-not (Test-Path -LiteralPath $Server -PathType Leaf)) { throw 'llama-server.exe の場所を -Server で指定してください。' }
if (-not (Test-Path -LiteralPath $Model -PathType Leaf)) { throw '利用可能な GGUF の場所を -Model で指定してください。' }
$originalPath = $env:PATH
try {
    if ($Vendor -and (Test-Path -LiteralPath $Vendor -PathType Container)) { $env:PATH = "$Vendor;$originalPath" }
    & $Server -m $Model --alias mascot --host 127.0.0.1 --port $Port --parallel 1 --threads-http 2 --threads 4 -c 4096 -ngl 99 --reasoning off --no-webui --no-slots --cors-origins localhost
    if ($LASTEXITCODE -ne 0) { throw 'モデルとポート、サーバーのオプションを確認してください。' }
}
finally { $env:PATH = $originalPath }
