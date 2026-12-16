# Смоук-прогон окна редактора: сборка + короткий запуск с self-check.
# Отчёт печатается в stdout; код выхода 0 — PASS. См. docs/release.md и SmokeCheck.
param(
    [int]$Seconds = 5,
    [switch]$NoBuild
)

$ErrorActionPreference = "Stop"
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$project = Join-Path $repoRoot "src/SmetaNA.EditorUI/SmetaNA.EditorUI.csproj"

if (-not $NoBuild) {
    & dotnet build $project -c Debug --nologo
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
}

$bin = Join-Path $repoRoot "src/SmetaNA.EditorUI/bin/Debug/net10.0"
$exe = Join-Path $bin "SmetaNA.EditorUI.exe"
if (Test-Path $exe) {
    & $exe --smoke $Seconds
    exit $LASTEXITCODE
}

$dll = Join-Path $bin "SmetaNA.EditorUI.dll"
if (Test-Path $dll) {
    & dotnet $dll --smoke $Seconds
    exit $LASTEXITCODE
}

throw "Не найден SmetaNA.EditorUI.exe/.dll в $bin"
