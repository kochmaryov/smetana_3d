# CLI-харнесс прогона эталонных моделей в слайсерах (задача 4.6, docs/dod-measurements.md §5).
# 9 фикстур (cup / stand / enclosure × bin.stl / obj / 3mf) × 2 слайсера = 18 проверок.
# Результат — JSON в artifacts/qa/slicer/ (gitignored). Ничего не устанавливает и не коммитит.
# См. deploy/qa/README.md.

[CmdletBinding()]
param(
    [ValidateSet('prusa', 'cura', 'all')]
    [string]$Slicer = 'all',
    [string]$Fixtures = '',
    [string]$Out = '',
    [int]$TimeoutSec = 600
)

$ErrorActionPreference = 'Stop'
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path

if (-not $Fixtures) { $Fixtures = Join-Path $repoRoot 'tests\SmetaNA.Formats.Tests\Fixtures\ReferenceModels' }
if (-not $Out)      { $Out      = Join-Path $repoRoot 'artifacts\qa\slicer\result.json' }
if (-not (Test-Path $Fixtures)) { throw "Fixtures dir not found: $Fixtures" }

function Quote-Arg {
    param([string]$A)
    if ($A -match '[\s"]') { return '"' + ($A -replace '"', '\"') + '"' }
    return $A
}

function Invoke-Tool {
    # Надёжный запуск с таймаутом и захватом вывода (.NET Process, без Start-Process).
    param([string]$FilePath, [string[]]$Arguments, [int]$TimeoutSec)
    $argString = ($Arguments | ForEach-Object { Quote-Arg ([string]$_) }) -join ' '
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $FilePath
    $psi.Arguments = $argString
    $psi.UseShellExecute = $false
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.CreateNoWindow = $true
    $proc = New-Object System.Diagnostics.Process
    $proc.StartInfo = $psi
    try { $proc.Start() | Out-Null } catch {
        return [pscustomobject]@{ ExitCode = -1; StdOut = ''; StdErr = $_.Exception.Message; TimedOut = $false }
    }
    # Читаем оба потока параллельно, чтобы не упереться в pipe-буфер.
    $soTask = $proc.StandardOutput.ReadToEndAsync()
    $seTask = $proc.StandardError.ReadToEndAsync()
    $timedOut = $false
    if (-not $proc.WaitForExit($TimeoutSec * 1000)) {
        $timedOut = $true
        try { $proc.Kill() } catch { }
        $proc.WaitForExit()
    }
    $exitCode = $proc.ExitCode
    $stdout = $soTask.GetAwaiter().GetResult()
    $stderr = $seTask.GetAwaiter().GetResult()
    $proc.Dispose()
    return [pscustomobject]@{ ExitCode = $exitCode; StdOut = [string]$stdout; StdErr = [string]$stderr; TimedOut = $timedOut }
}

function Resolve-PrusaSlicer {
    $exe = $env:SMETANA_PRUSASLICER_EXE
    if (-not $exe -or -not (Test-Path $exe)) {
        $exe = Get-ChildItem 'D:\tools\slicers\prusaslicer' -Recurse -Filter 'prusa-slicer-console.exe' -ErrorAction SilentlyContinue | Select-Object -First 1 -ExpandProperty FullName
    }
    $datadir = $env:SMETANA_PRUSASLICER_DATADIR
    if (-not $datadir) { $datadir = 'D:\tools\slicers\prusaslicer-data' }
    if (-not (Test-Path (Join-Path $datadir 'PrusaSlicer.ini'))) {
        New-Item -ItemType Directory -Force -Path $datadir | Out-Null
        [IO.File]::WriteAllLines((Join-Path $datadir 'PrusaSlicer.ini'), @('no_defaults = 1', 'printer = - default FFF -'))
    }
    $profile = Join-Path $PSScriptRoot 'profiles\prusa\prusaslicer.ini'
    # Профиль Original Prusa i3 MK3S: извлечь vendor-бандл из портативного zip
    # (resources/profiles/PrusaResearch.ini), выкинув [vendor] и [printer_model:*], — иначе
    # --load воспринимает его как vendor-бандл и не регистрирует пресеты.
    $vendorIni = $null
    $vendorVersion = $null
    if ($exe -and (Test-Path $exe)) {
        $candidate = Join-Path (Split-Path $exe -Parent) 'resources\profiles\PrusaResearch.ini'
        if (Test-Path $candidate) {
            $raw = Get-Content $candidate -Raw
            if ($raw -match 'config_version\s*=\s*([0-9][^\s]*)') { $vendorVersion = $Matches[1] }
            $stripped = Join-Path ([IO.Path]::GetTempPath()) 'smetana-qa-PrusaResearch.ini'
            $lines = Get-Content $candidate
            $buf = New-Object System.Collections.Generic.List[string]
            $skip = $false
            foreach ($line in $lines) {
                if ($line -match '^\[(vendor|printer_model):') { $skip = $true; continue }
                if ($skip) { if ($line -match '^\[') { $skip = $false } else { continue } }
                $buf.Add($line)
            }
            [IO.File]::WriteAllLines($stripped, $buf)
            $vendorIni = $stripped
        }
    }
    return [pscustomobject]@{
        Exe = $exe; DataDir = $datadir; Profile = $profile
        VendorIni = $vendorIni; VendorVersion = $vendorVersion
        PrinterProfile = 'Original Prusa i3 MK3S & MK3S+'
        PrintProfile = '0.20mm QUALITY @MK3'
        MaterialProfile = 'Prusament PLA'
    }
}

function Resolve-CuraEngine {
    $exe = $env:SMETANA_CURAENGINE_EXE
    if (-not $exe -or -not (Test-Path $exe)) {
        $exe = Get-ChildItem 'D:\tools\slicers\cura' -Recurse -Filter 'CuraEngine.exe' -ErrorAction SilentlyContinue | Select-Object -First 1 -ExpandProperty FullName
    }
    $defs = $env:SMETANA_CURAENGINE_DEFS
    if (-not $defs) {
        $defs = Get-ChildItem 'D:\tools\slicers\cura' -Recurse -Filter 'fdmprinter.def.json' -ErrorAction SilentlyContinue | Select-Object -First 1 -ExpandProperty DirectoryName
    }
    return [pscustomobject]@{ Exe = $exe; Defs = $defs }
}

function Get-CuraSettings {
    # Расплющивает definition-дерево fdmprinter.def.json в map: key -> {type, default_value, value}.
    param([string]$DefsDir)
    $defFile = Join-Path $DefsDir 'fdmprinter.def.json'
    if (-not (Test-Path $defFile)) { return @{} }
    $j = Get-Content $defFile -Raw | ConvertFrom-Json
    $map = @{}
    $stack = New-Object System.Collections.Stack
    $stack.Push($j.settings)
    while ($stack.Count -gt 0) {
        $node = $stack.Pop()
        foreach ($p in $node.PSObject.Properties) {
            $v = $p.Value
            if ($null -eq $v) { continue }
            if ($v.PSObject.Properties['type'] -and [string]$v.type -ne 'category') {
                $map[$p.Name] = $v
            }
            if ($v.PSObject.Properties['children']) { $stack.Push($v.children) }
        }
    }
    return $map
}

function Format-CuraValue {
    param($V)
    if ($null -eq $V) { return '' }
    if ($V -is [bool]) { return $V.ToString().ToLowerInvariant() }
    if ($V -is [double] -or $V -is [single] -or $V -is [decimal]) {
        return ([double]$V).ToString([Globalization.CultureInfo]::InvariantCulture)
    }
    return [string]$V
}

function Get-CuraHeuristic {
    # Эвристика по имени/типу для ключей без literal default_value.
    param([string]$Key, $S)
    $t = [string]$S.type
    if ($t -eq 'bool') { return 'false' }
    if ($t -like '[*') { return '[]' }
    if ($Key -match 'width|diameter|distance|inset|offset') { return '0.4' }
    if ($Key -match 'count|layers') { return '1' }
    if ($Key -match 'speed') { return '30' }
    if ($Key -match 'temp') { return '200' }
    if ($Key -match 'angle') { return '45' }
    if ($Key -match 'enable') { return 'false' }
    if ($t -eq 'int') { return '0' }
    if ($t -eq 'float') { return '0.4' }
    return '0'
}

function Resolve-CuraValue {
    param([hashtable]$Map, [string]$Key, [hashtable]$Resolved, [int]$Depth)
    if ($Depth -gt 12) { return $null }
    if ($Resolved.ContainsKey($Key)) { return $Resolved[$Key] }
    $s = $Map[$Key]
    if (-not $s) { return $null }
    # 1) литеральный default_value.
    $def = $s.default_value
    if ($null -ne $def -and "$def" -ne '') { return (Format-CuraValue $def) }
    # 2) простая value-формула: ссылка на другой ключ / литерал / bool.
    $val = [string]$s.value
    if ($val -match '^[A-Za-z_][A-Za-z0-9_]*$') { return (Resolve-CuraValue $Map $val $Resolved ($Depth + 1)) }
    if ($val -match '^-?\d+(\.\d+)?$') { return $val }
    if ($val -match '(?i)^(true|false)$') { return $val.ToLowerInvariant() }
    # 3) эвристика.
    return (Get-CuraHeuristic $Key $s)
}

function Get-PrusaVersion {
    param($Info)
    $r = Invoke-Tool -FilePath $Info.Exe -Arguments @('--help') -TimeoutSec 30
    $line = ($r.StdOut -split "`r?`n") | Where-Object { $_ -match 'PrusaSlicer-' } | Select-Object -First 1
    if ($line -match 'PrusaSlicer-([0-9][^\s]+)') { return $Matches[1] }
    return 'unknown'
}

function Get-CuraVersion {
    param($Info)
    $r = Invoke-Tool -FilePath $Info.Exe -Arguments @('help') -TimeoutSec 30
    if ($r.StdOut -match 'version\s+([0-9][0-9.]*)') { return $Matches[1] }
    return 'unknown'
}

function Parse-PrusaGcode {
    param([string]$Gcode)
    $res = [pscustomobject]@{ PrintTimeS = $null; FilamentMm = $null; DimensionsMm = $null; DimensionsVerified = $false }
    if (-not $Gcode) { return $res }
    if ($Gcode -match 'estimated printing time \(normal mode\) = ([^\r\n]+)') {
        $t = $Matches[1].Trim()
        $sec = 0
        if ($t -match '(\d+)h') { $sec += [int]$Matches[1] * 3600 }
        if ($t -match '(\d+)m') { $sec += [int]$Matches[1] * 60 }
        if ($t -match '(\d+)s') { $sec += [int]$Matches[1] }
        if ($sec -gt 0) { $res.PrintTimeS = $sec }
    }
    if ($Gcode -match 'filament used \[mm\] = ([\d.]+)') { $res.FilamentMm = [double]$Matches[1] }
    return $res
}

function Parse-CuraGcode {
    param([string]$Gcode)
    $res = [pscustomobject]@{ PrintTimeS = $null; FilamentMm = $null; DimensionsMm = $null; DimensionsVerified = $false }
    if (-not $Gcode) { return $res }
    if ($Gcode -match ';TIME:([\d.]+)') { $res.PrintTimeS = [int][double]$Matches[1] }
    if ($Gcode -match 'Filament used:\s*([\d.]+)m') { $res.FilamentMm = [double]$Matches[1] * 1000.0 }
    $minx = $miny = $maxx = $maxy = $minz = $maxz = $null
    if ($Gcode -match ';MINX:([-\d.]+)') { $minx = [double]$Matches[1] }
    if ($Gcode -match ';MINY:([-\d.]+)') { $miny = [double]$Matches[1] }
    if ($Gcode -match ';MAXX:([-\d.]+)') { $maxx = [double]$Matches[1] }
    if ($Gcode -match ';MAXY:([-\d.]+)') { $maxy = [double]$Matches[1] }
    if ($Gcode -match ';MINZ:([-\d.]+)') { $minz = [double]$Matches[1] }
    if ($Gcode -match ';MAXZ:([-\d.]+)') { $maxz = [double]$Matches[1] }
    if ($null -ne $minx -and $null -ne $maxx -and $null -ne $miny -and $null -ne $maxy -and $null -ne $minz -and $null -ne $maxz) {
        # Это toolpath-bbox (модель + skirt/brim), а не AABB модели — сверку ±0.01 мм не выдаём.
        $res.DimensionsMm = [pscustomobject]@{ x = [math]::Round($maxx - $minx, 3); y = [math]::Round($maxy - $miny, 3); z = [math]::Round($maxz - $minz, 3) }
        $res.DimensionsVerified = $false
    }
    return $res
}

function Get-ErrorLines {
    param([string]$Text)
    return @($Text -split "`r?`n" | Where-Object { $_ -match '\[error\]|non-manifold|not manifold|not watertight|wasn.t found|Trying to retrieve setting' } | ForEach-Object { $_.Trim() } | Where-Object { $_ } | Select-Object -First 20)
}

function Get-WarningLines {
    param([string]$Text)
    return @($Text -split "`r?`n" | Where-Object { $_ -match '\[warning\]|warning' } | ForEach-Object { $_.Trim() } | Where-Object { $_ } | Select-Object -First 20)
}

function Run-PrusaCheck {
    param($Info, $Fixture, [string]$GcodeFile)
    $argList = @('--datadir', $Info.DataDir)
    if ($Info.VendorIni) {
        $argList += @('--load', $Info.VendorIni, '--load', $Info.Profile, '--export-gcode',
                      '--printer-profile', $Info.PrinterProfile,
                      '--print-profile', $Info.PrintProfile,
                      '--material-profile', $Info.MaterialProfile)
    } else {
        $argList += @('--load', $Info.Profile, '--export-gcode')
    }
    $argList += @('-o', $GcodeFile, $Fixture.Path)
    $r = Invoke-Tool -FilePath $Info.Exe -Arguments $argList -TimeoutSec $script:TimeoutSec
    $sliced = ($r.ExitCode -eq 0) -and (Test-Path $GcodeFile) -and ((Get-Item $GcodeFile).Length -gt 0)
    $gcodeText = if ($sliced) { Get-Content $GcodeFile -Raw -ErrorAction SilentlyContinue } else { $null }
    $parsed = Parse-PrusaGcode -Gcode $gcodeText
    $check = [ordered]@{
        model = $Fixture.Model
        format = $Fixture.Format
        exitCode = $r.ExitCode
        sliced = $sliced
        errors = @()
        warnings = @()
        dimensionsMm = $parsed.DimensionsMm
        dimensionsVerified = $parsed.DimensionsVerified
        printTimeS = $parsed.PrintTimeS
        filamentMm = $parsed.FilamentMm
        blockedReason = $null
    }
    if ($r.TimedOut) { $check.errors += "timeout after $($script:TimeoutSec)s" }
    $allOut = $r.StdOut + "`r`n" + $r.StdErr
    if (-not $sliced) {
        $check.errors += @(Get-ErrorLines $allOut)
        if ($r.ExitCode -ne 0 -and $check.errors.Count -eq 0) { $check.errors += "exit code $($r.ExitCode)" }
    }
    $check.warnings = @(Get-WarningLines $allOut)
    return [pscustomobject]$check
}

function Run-CuraCheck {
    param($Info, $Fixture, [string]$GcodeFile, [hashtable]$SettingsMap)
    $jdef = Join-Path $Info.Defs 'fdmprinter.def.json'
    # Базовые значения + досочинённые вычисляемые ключи (итеративно).
    $resolved = @{ support_enable = 'false' }
    $sliced = $false
    $r = $null
    $allOut = ''
    $maxIter = 40
    for ($i = 0; $i -lt $maxIter -and -not $sliced; $i++) {
        $cmdArgs = @('slice', '-v', '-j', $jdef)
        foreach ($k in $resolved.Keys) { $cmdArgs += @('-s', "$k=$($resolved[$k])") }
        $cmdArgs += @('-o', $GcodeFile, '-l', $Fixture.Path)
        Remove-Item $GcodeFile -ErrorAction SilentlyContinue
        $r = Invoke-Tool -FilePath $Info.Exe -Arguments $cmdArgs -TimeoutSec $script:TimeoutSec
        $allOut = $r.StdOut + "`r`n" + $r.StdErr
        $sliced = ($r.ExitCode -eq 0) -and (Test-Path $GcodeFile) -and ((Get-Item $GcodeFile).Length -gt 0)
        if ($sliced) { break }
        $missing = @([regex]::Matches($allOut, 'no value given:\s*([A-Za-z_][A-Za-z0-9_]*)') | ForEach-Object { $_.Groups[1].Value } | Sort-Object -Unique)
        $added = 0
        foreach ($k in $missing) {
            if ($resolved.ContainsKey($k)) { continue }
            $val = Resolve-CuraValue -Map $SettingsMap -Key $k -Resolved $resolved -Depth 0
            if ($null -ne $val -and "$val" -ne '') { $resolved[$k] = $val; $added++ }
        }
        if ($added -eq 0) { break }
    }

    $gcodeText = if ($sliced) { Get-Content $GcodeFile -Raw -ErrorAction SilentlyContinue } else { $null }
    $parsed = Parse-CuraGcode -Gcode $gcodeText
    $synthesized = @($resolved.Keys | Where-Object { $_ -ne 'support_enable' } | Sort-Object)
    $check = [ordered]@{
        model = $Fixture.Model
        format = $Fixture.Format
        exitCode = if ($r) { $r.ExitCode } else { $null }
        sliced = $sliced
        errors = @()
        warnings = @()
        dimensionsMm = $parsed.DimensionsMm
        dimensionsVerified = $parsed.DimensionsVerified
        printTimeS = $parsed.PrintTimeS
        filamentMm = $parsed.FilamentMm
        blockedReason = $null
        resolvedSettings = $synthesized
    }
    if ($r -and $r.TimedOut) { $check.errors += "timeout after $($script:TimeoutSec)s" }
    if (-not $sliced) {
        $check.errors += @(Get-ErrorLines $allOut)
        if ($r -and $r.ExitCode -ne 0 -and $check.errors.Count -eq 0) { $check.errors += "exit code $($r.ExitCode)" }
        $remaining = @([regex]::Matches($allOut, 'no value given:\s*([A-Za-z_][A-Za-z0-9_]*)') | ForEach-Object { $_.Groups[1].Value } | Sort-Object -Unique)
        if ($allOut -match 'Unable to recognize the extension|only STL and OBJ') {
            $check.blockedReason = 'CuraEngine standalone loads only STL and OBJ; 3MF requires the UltiMaker Cura frontend model-loading path.'
        } elseif ($remaining.Count -gt 0) {
            $check.blockedReason = "Could not resolve derived settings: $($remaining -join ', ')."
        } elseif ($allOut -match 'Trying to retrieve setting with no value given') {
            $check.blockedReason = 'Could not resolve all derived settings for CuraEngine standalone.'
        }
    }
    $check.warnings = @(Get-WarningLines $allOut)
    return [pscustomobject]$check
}

# --- основной ход -----------------------------------------------------------------

# Фикстуры — 9 файлов (cup / stand / enclosure × stl / obj / 3mf).
$fixtureList = @()
foreach ($name in @('cup', 'stand', 'enclosure')) {
    foreach ($ext in @('bin.stl', 'obj', '3mf')) {
        $fp = Join-Path $Fixtures "$name.$ext"
        if (Test-Path $fp) {
            $fmt = if ($ext -eq 'bin.stl') { 'stl' } else { $ext }
            $fixtureList += [pscustomobject]@{ Model = $name; Format = $fmt; Path = $fp }
        }
    }
}
if ($fixtureList.Count -eq 0) { Write-Warning "No fixtures found in $Fixtures"; exit 3 }

$targets = @()
if ($Slicer -in @('prusa', 'all')) {
    $ps = Resolve-PrusaSlicer
    if (-not $ps.Exe -or -not (Test-Path $ps.Exe)) {
        Write-Error "PrusaSlicer not found (D:\tools\slicers\prusaslicer or SMETANA_PRUSASLICER_EXE)"; exit 2
    }
    $targets += [pscustomobject]@{ Name = 'prusa'; Info = $ps }
}
if ($Slicer -in @('cura', 'all')) {
    $cu = Resolve-CuraEngine
    if (-not $cu.Exe -or -not (Test-Path $cu.Exe)) {
        Write-Error "CuraEngine not found (D:\tools\slicers\cura or SMETANA_CURAENGINE_EXE)"; exit 2
    }
    $targets += [pscustomobject]@{ Name = 'cura'; Info = $cu }
}

$outDir = Split-Path $Out -Parent
New-Item -ItemType Directory -Force -Path $outDir | Out-Null
$workDir = Join-Path $outDir 'gcode'
New-Item -ItemType Directory -Force -Path $workDir | Out-Null

$overallOk = $true
foreach ($t in $targets) {
    $slicerName = if ($t.Name -eq 'prusa') { 'prusa-slicer' } else { 'curaengine' }
    $version = if ($t.Name -eq 'prusa') { Get-PrusaVersion $t.Info } else { Get-CuraVersion $t.Info }
    $curaSettings = $null
    if ($t.Name -eq 'cura') { $curaSettings = Get-CuraSettings $t.Info.Defs }
    $checks = @()
    foreach ($f in $fixtureList) {
        $gcode = Join-Path $workDir "$($t.Name)-$($f.Model)-$($f.Format).gcode"
        Remove-Item $gcode -ErrorAction SilentlyContinue
        $check = if ($t.Name -eq 'prusa') { Run-PrusaCheck $t.Info $f $gcode } else { Run-CuraCheck $t.Info $f $gcode $curaSettings }
        $checks += $check
        $status = if ($check.sliced) { 'OK  ' } else { 'FAIL' }
        Write-Host ("[{0}] {1}/{2}: exit={3} sliced={4}" -f $status, $check.model, $check.format, $check.exitCode, $check.sliced)
        if (-not $check.sliced) { $overallOk = $false }
    }

    $profileName = $null
    $profileVersion = $null
    if ($t.Name -eq 'prusa') {
        $profileName = $t.Info.PrinterProfile
        $profileVersion = $t.Info.VendorVersion
    }

    $doc = [ordered]@{
        schema = 1
        ranAt = (Get-Date).ToString('o')
        slicer = [ordered]@{ name = $slicerName; version = $version; profile = $profileName; profileVersion = $profileVersion }
        checks = $checks
    }

    if ($Slicer -eq 'all') {
        $leaf = [IO.Path]::GetFileNameWithoutExtension($Out)
        $ext = [IO.Path]::GetExtension($Out)
        $path = Join-Path $outDir "$leaf-$($t.Name)$ext"
    } else {
        $path = $Out
    }
    $doc | ConvertTo-Json -Depth 10 | Set-Content -Path $path -Encoding UTF8
    $okCount = @($checks | Where-Object { $_.sliced }).Count
    $failCount = $checks.Count - $okCount
    Write-Host ("slicer={0} version={1} ok={2} fail={3} -> {4}" -f $slicerName, $version, $okCount, $failCount, $path)
}

if (-not $overallOk) { exit 1 }
exit 0
