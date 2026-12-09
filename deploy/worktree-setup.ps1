# Подготовка рабочего worktree Paseo: нативные библиотеки и restore.
# Нативные бинарники в git не коммитятся, а worktree не видит gitignored-файлы
# исходного checkout — поэтому копируем их из источника (PASEO_SOURCE_CHECKOUT_PATH).
param(
    [string]$SourceCheckout = $env:PASEO_SOURCE_CHECKOUT_PATH
)

$ErrorActionPreference = "Stop"
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$isWindowsOs = ($env:OS -eq "Windows_NT")
$rid = if ($isWindowsOs) { "win-x64" } else { "linux-x64" }

if ([string]::IsNullOrWhiteSpace($SourceCheckout)) {
    $SourceCheckout = $repoRoot
    Write-Host "[setup] PASEO_SOURCE_CHECKOUT_PATH не задан — беру текущий checkout: $SourceCheckout"
}

function Copy-NativeSet {
    param([string]$From, [string]$To, [string]$Label)
    $target = Join-Path $repoRoot $To
    if (Test-Path $target) {
        $existing = @(Get-ChildItem $target -File | Where-Object { $_.Extension -in ".dll", ".so" })
        if ($existing.Count -gt 0) {
            Write-Host "[setup] $Label уже на месте: $($existing.Count) файл(ов)"
            return
        }
    }
    if (-not (Test-Path $From)) {
        throw "[setup] Нет ${Label}: ни в worktree, ни в источнике ($From). Соберите/скачайте бинарники в основном checkout."
    }
    New-Item -ItemType Directory -Force -Path $target | Out-Null
    Copy-Item (Join-Path $From "*") $target -Force
    Write-Host "[setup] $Label скопирован из $From"
}

Copy-NativeSet `
    -From (Join-Path $SourceCheckout "spikes/Spike.Manifold/native/$rid") `
    -To "src/SmetaNA.Manifold/runtimes/$rid/native" `
    -Label "Manifold"

Copy-NativeSet `
    -From (Join-Path $SourceCheckout "src/SmetaNA.Formats/ThreeMf/native/$rid") `
    -To "src/SmetaNA.Formats/ThreeMf/native/$rid" `
    -Label "lib3mf"

Write-Host "[setup] dotnet restore"
& dotnet restore (Join-Path $repoRoot "SmetaNA.slnx")
if ($LASTEXITCODE -ne 0) { throw "[setup] dotnet restore завершился с кодом $LASTEXITCODE" }
Write-Host "[setup] готово"
