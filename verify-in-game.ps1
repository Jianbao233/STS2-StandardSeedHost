param(
    [string]$GameDir = 'F:\Steam\steamapps\common\Slay the Spire 2',
    [string]$OutDir = (Join-Path $env:TEMP 'SeededStartVerify'),
    [ValidateRange(1024,65535)][int]$Port = 34750,
    [ValidateSet('All','StandardHostOnly','BlitzHostOnly','DreadHostOnly','StandardRandom','StandardBoth','StandardSolo','BlitzSolo','DreadSolo','LockedModes','UnlockedModes')]
    [string]$Case = 'All',
    [switch]$Capture
)
$ErrorActionPreference = 'Stop'
$data = Join-Path $GameDir 'data_sts2_windows_x86_64'
$gameVersion = (Get-Content -LiteralPath (Join-Path $GameDir 'release_info.json') -Raw | ConvertFrom-Json).version -replace '^v',''
$stage = Join-Path $PSScriptRoot 'torelease\StandardSeedHost'
if (-not (Test-Path -LiteralPath (Join-Path $stage "bin\g$gameVersion\StandardSeedHost.Impl.dll"))) { throw 'Build an exact staged package first.' }
dotnet build (Join-Path $PSScriptRoot 'tests\EngineProbe\EngineProbe.csproj') -c Release --nologo -v q "/p:Sts2DataDir=$data"
if ($LASTEXITCODE -ne 0) { throw 'Observer build failed' }
$cases = @(
    @{ Name='StandardHostOnly'; Mode='Standard' },
    @{ Name='BlitzHostOnly'; Mode='Blitz' },
    @{ Name='DreadHostOnly'; Mode='Dread' },
    @{ Name='StandardRandom'; Mode='Standard'; Random=$true },
    @{ Name='StandardBoth'; Mode='Standard'; GuestMod=$true },
    @{ Name='StandardSolo'; Mode='Standard'; Solo=$true },
    @{ Name='BlitzSolo'; Mode='Blitz'; Solo=$true },
    @{ Name='DreadSolo'; Mode='Dread'; Solo=$true },
    @{ Name='LockedModes'; Mode='Locked'; Solo=$true },
    @{ Name='UnlockedModes'; Mode='Unlocked'; Solo=$true }
)
if ($Case -ne 'All') { $cases = @($cases | Where-Object Name -eq $Case) }
$stamp = Get-Date -Format 'yyyyMMdd-HHmmss-fff'
$runRoot = [IO.Path]::GetFullPath((Join-Path $OutDir $stamp))
$runtime = Join-Path $runRoot 'game'
$exe = Join-Path $runtime 'SlayTheSpire2.exe'
$mods = Join-Path $runtime 'mods'
$observer = Join-Path $mods 'SeededStartVerify'
New-Item -ItemType Directory -Path $runRoot | Out-Null
$processes = [Collections.Generic.List[Diagnostics.Process]]::new()
$summaries = @()
function Await-File([string]$path, [int]$seconds, [Diagnostics.Process]$process) {
    $deadline = (Get-Date).AddSeconds($seconds)
    while ((Get-Date) -lt $deadline) {
        if (Test-Path -LiteralPath $path) { return }
        if ($process.HasExited) { throw "Process $($process.Id) exited before $path" }
        Start-Sleep -Milliseconds 500
    }
    throw "Timeout waiting for $path"
}
function Start-Isolated([hashtable]$scenario, [string]$role, [string]$scenarioDir) {
    $clientId = if ($role -eq 'join') { 1000 } else { 1 }
    $profile = Join-Path $scenarioDir "profile-$role"
    $roaming = Join-Path $profile 'Roaming'
    $temp = Join-Path $profile 'Temp'
    $saveDir = Join-Path $roaming "SlayTheSpire2\default\$clientId"
    $local = Join-Path $profile 'Local'
    New-Item -ItemType Directory -Force -Path $saveDir,$temp,$local | Out-Null
    $progress = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'tests\EngineProbe\fixture-progress.json') -Raw | ConvertFrom-Json
    if ($scenario.Mode -eq 'Locked') {
        $progress.epochs = @($progress.epochs | Where-Object id -notin @('DREAD_EPOCH','BLITZ_EPOCH'))
        foreach ($stats in $progress.character_stats) { $stats.max_ascension = 0 }
    }
    foreach ($relative in @('modded\profile1\saves','profile1\saves')) {
        $progressDir = Join-Path $saveDir $relative
        New-Item -ItemType Directory -Force -Path $progressDir | Out-Null
        $progress | ConvertTo-Json -Depth 100 | Set-Content -LiteralPath (Join-Path $progressDir 'progress.save') -Encoding utf8NoBOM
    }
    $settings = [pscustomobject]@{schema_version=8;skip_intro_logo=$true;language='zhs'}
    $disabled = @()
    $ids = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    foreach ($file in Get-ChildItem -LiteralPath $mods -Recurse -File -Filter '*.json') {
        try {
            $m = Get-Content -LiteralPath $file.FullName -Raw | ConvertFrom-Json
            if (-not $m.id -or ($null -eq $m.has_dll -and $null -eq $m.has_pck) -or -not $ids.Add([string]$m.id)) { continue }
            $enabled = $m.id -eq 'SeededStartVerify' -or ($m.id -eq 'StandardSeedHost' -and ($role -ne 'join' -or $scenario.GuestMod))
            if (-not $enabled) { $disabled += [pscustomobject]@{id=[string]$m.id;source='mods_directory';is_enabled=$false} }
        } catch { continue }
    }
    $settings | Add-Member mod_settings ([pscustomobject]@{mods_enabled=$true;mod_list=$disabled}) -Force
    $settings | Add-Member seen_ea_disclaimer $true -Force
    $settings | ConvertTo-Json -Depth 100 | Set-Content -LiteralPath (Join-Path $saveDir 'settings.save') -Encoding utf8NoBOM
    $launchArgs = @('--force-steam=off','--audio-driver','Dummy',"--clientId=$clientId", "--seedverify-role=$role", "--seedverify-mode=$($scenario.Mode)", "--seedverify-out=$scenarioDir", "--seedverify-port=$Port", "--seedverify-target=g$gameVersion")
    if ($Capture -and $role -eq 'single') { $launchArgs += @('--windowed','--resolution','1920x1080') } else { $launchArgs += '--headless' }
    if ($role -ne 'single') { $launchArgs += @('--fastmp', $(if ($role -eq 'join') { 'join' } else { 'host_' + $scenario.Mode.ToLowerInvariant() })) }
    if ($scenario.Random) { $launchArgs += '--seedverify-random' }
    if ($scenario.GuestMod) { $launchArgs += '--seedverify-guest-mod' }
    $quoted = $launchArgs | ForEach-Object { if ($_ -match '\s') { '"' + $_ + '"' } else { $_ } }
    $process = Start-Process -FilePath $exe -WorkingDirectory $runtime -ArgumentList $quoted -PassThru -WindowStyle Hidden -RedirectStandardOutput (Join-Path $scenarioDir "$role.stdout.log") -RedirectStandardError (Join-Path $scenarioDir "$role.stderr.log") -Environment @{APPDATA=$roaming;LOCALAPPDATA=$local;USERPROFILE=$profile;HOME=$profile;TEMP=$temp;TMP=$temp}
    $processes.Add($process)
    Write-Output "Started $($scenario.Name)/$role PID=$($process.Id)"
    return $process
}
try {
    # Only the disposable runtime receives a test observer or a mod. No Steam files or other mods are copied.
    New-Item -ItemType Directory -Path $observer | Out-Null
    $files = Get-ChildItem -LiteralPath $GameDir -File | Where-Object Extension -in '.exe','.pck','.dll','.json'
    Copy-Item -LiteralPath $files.FullName -Destination $runtime
    Copy-Item -LiteralPath $data -Destination $runtime -Recurse
    Copy-Item -LiteralPath $stage -Destination $mods -Recurse
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'tests\EngineProbe\.godot\mono\temp\bin\Release\SeededStartVerify.dll') -Destination $observer
    @{id='SeededStartVerify';name='Seeded Start test observer';version='0.0.1';author='@Bilibili我叫煎包';has_dll=$true;has_pck=$false;affects_gameplay=$false;min_game_version='0.113.0'} | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $observer 'mod_manifest.json') -Encoding utf8NoBOM
    foreach ($scenario in $cases) {
        $scenarioDir = Join-Path $runRoot $scenario.Name
        New-Item -ItemType Directory -Force -Path $scenarioDir | Out-Null
        if ($scenario.Solo) {
            $single = @(Start-Isolated $scenario 'single' $scenarioDir)[-1]
            Await-File (Join-Path $scenarioDir 'single.json') 180 $single
            $roles = @('single')
        } else {
            $hostProcess = @(Start-Isolated $scenario 'host' $scenarioDir)[-1]
            Await-File (Join-Path $scenarioDir 'host-lobby-ready') 150 $hostProcess
            $joinProcess = @(Start-Isolated $scenario 'join' $scenarioDir)[-1]
            Await-File (Join-Path $scenarioDir 'join.json') 180 $joinProcess
            Await-File (Join-Path $scenarioDir 'host.json') 30 $hostProcess
            $roles = @('host','join')
        }
        foreach ($process in $processes) {
            if (-not $process.WaitForExit(30000)) { $process.Kill($true); throw 'Test process did not exit' }
        }
        $reports = @($roles | ForEach-Object { Get-Content -LiteralPath (Join-Path $scenarioDir "$_.json") -Raw | ConvertFrom-Json })
        $logs = @($roles | ForEach-Object { Get-Content -LiteralPath (Join-Path $scenarioDir "$_.stdout.log") -Raw }) -join "`n"
        $ok = @($reports | Where-Object result -ne 'PASS').Count -eq 0 -and $logs -notmatch 'Seed should not be changed|initialization failed|Exception encountered while processing message.*Seed'
        if ($scenario.Mode -notin 'Locked','Unlocked') {
            $ok = $ok -and !!$reports[0].beginSeed -and @($reports.beginSeed | Select-Object -Unique).Count -eq 1
        }
        $summary = [pscustomobject]@{case=$scenario.Name;passed=$ok;reports=$reports}
        $summaries += $summary
        $summary | ConvertTo-Json -Depth 10 -Compress | Write-Output
        $processes.Clear()
        if (-not $ok) { throw "Scenario failed: $($scenario.Name)" }
    }
} finally {
    foreach ($process in $processes) { if (-not $process.HasExited) { $process.Kill($true) } }
    $summaries | ConvertTo-Json -Depth 12 | Set-Content -LiteralPath (Join-Path $runRoot 'results.json') -Encoding utf8NoBOM
    Write-Output "Evidence: $runRoot"
    if (Test-Path -LiteralPath $runtime) {
        $resolved = (Resolve-Path -LiteralPath $runtime).Path
        if ($resolved -ne (Join-Path $runRoot 'game') -or (Get-Item -LiteralPath $resolved).LinkType) { throw 'Unexpected runtime cleanup path' }
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }
}
