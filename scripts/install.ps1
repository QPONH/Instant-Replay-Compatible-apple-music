param([switch]$Uninstall)
$ErrorActionPreference = 'Stop'
$installDir = Join-Path $env:LOCALAPPDATA 'WmfCapGuard'
$exe = Join-Path $installDir 'WmfCapGuard.exe'
$source = Join-Path $PSScriptRoot 'WmfCapGuard.exe'
$startup = [Environment]::GetFolderPath('Startup')
$settings = Join-Path $env:APPDATA 'WmfCapGuard'
$log = Join-Path $settings 'guard.log'
$ini = Join-Path $settings 'config.ini'

function Stop-InstalledGuard {
    foreach ($process in Get-Process -Name WmfCapGuard -ErrorAction SilentlyContinue) {
        if ($process.Path -ne $exe) { continue }
        $process.Kill()
        if (!$process.WaitForExit(5000)) { throw 'Could not stop the installed copy.' }
    }
}

if ($Uninstall) {
    Stop-InstalledGuard
    $name = 'WmfCapGuard-' + [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
    try {
        $scheduler = New-Object -ComObject Schedule.Service
        $scheduler.Connect()
        $scheduler.GetFolder('\').DeleteTask($name, 0)
    } catch {
        $hr = $_.Exception.GetBaseException().HResult
        if ($hr -ne -2147024894 -and $hr -ne -2147024893) {
            Write-Warning "Could not verify removal of scheduled task $name. $($_.Exception.Message)"
        }
    }
    foreach ($item in 'WmfCapGuard.lnk','WmfCapGuard-AM.vbs') {
        $path = Join-Path $startup $item
        if (Test-Path -LiteralPath $path) { Remove-Item -LiteralPath $path }
    }
    if (Test-Path -LiteralPath $ini) {
        $entry = Get-Content -LiteralPath $ini -Encoding UTF8 | Where-Object { $_ -match '^amdisabled=' } | Select-Object -Last 1
        if ($entry) {
            $backup = $entry.Substring('amdisabled='.Length)
            if ($backup -like '*.lnk.disabled' -and [IO.Path]::GetDirectoryName([IO.Path]::GetFullPath($backup)) -eq $startup -and (Test-Path -LiteralPath $backup -PathType Leaf)) {
                $original = $backup.Substring(0,$backup.Length - '.disabled'.Length)
                if (Test-Path -LiteralPath $original) { Write-Warning "Retained existing shortcut and backup $backup" }
                else { Move-Item -LiteralPath $backup -Destination $original }
            }
        }
    }
    if (Test-Path -LiteralPath $log) {
        $copy = Join-Path $PSScriptRoot ("guard-final-{0}.log" -f (Get-Date -Format 'yyyyMMdd-HHmmss'))
        try { Copy-Item -LiteralPath $log -Destination $copy }
        catch { Write-Warning "Log remains at $log" }
    }
    if (Test-Path -LiteralPath $exe) { Remove-Item -LiteralPath $exe }
    if ((Test-Path -LiteralPath $installDir) -and !(Get-ChildItem -LiteralPath $installDir -Force)) {
        Remove-Item -LiteralPath $installDir
    }
    Write-Host "Uninstalled. Settings retained at $settings"
    return
}

if (!(Test-Path -LiteralPath $source -PathType Leaf)) { throw 'Build first or unpack all files next to install.cmd.' }
New-Item -ItemType Directory -Force -Path $installDir | Out-Null
Stop-InstalledGuard
if ($source -ne $exe) { Copy-Item -LiteralPath $source -Destination $exe -Force }
$setup = Start-Process -FilePath $exe -ArgumentList '--install-startup' -WindowStyle Hidden -PassThru -Wait
if ($setup.ExitCode -ne 0) { Write-Warning "Autostart setup failed. Check $log" }
$instance = Start-Process -FilePath $exe -ArgumentList '--startup' -WorkingDirectory $installDir -WindowStyle Hidden -PassThru
if ($instance.WaitForExit(700)) { Write-Warning 'Guard exited. Check for another running copy or a startup error.' }
else { Write-Host "Running $exe (PID $($instance.Id))" }
Write-Host "Log: $log"
