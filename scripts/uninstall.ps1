param(
  [switch]$Uninstall
)
$ErrorActionPreference = 'Stop'
$srcDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$installDir = Join-Path $env:LOCALAPPDATA 'WmfCapGuard'
$exeName = 'WmfCapGuard.exe'
$startup = [Environment]::GetFolderPath('Startup')
$lnkPath = Join-Path $startup 'WmfCapGuard.lnk'

function Stop-Guard {
  Get-Process WmfCapGuard -ErrorAction SilentlyContinue | ForEach-Object {
    try { $_.Kill(); Write-Host "stopped WmfCapGuard pid=$($_.Id)" } catch { Write-Host "stop failed: $($_.Exception.Message)" }
  }
}

if ($Uninstall) {
  Stop-Guard
  if (Test-Path $lnkPath) { Remove-Item $lnkPath -Force; Write-Host "removed startup shortcut" }
  $amVbs = Join-Path $startup 'WmfCapGuard-AM.vbs'
  if (Test-Path $amVbs) { Remove-Item $amVbs -Force; Write-Host "removed delayed-start script" }
  Get-ChildItem $startup -Filter '*.lnk.disabled' -ErrorAction SilentlyContinue | Where-Object { $_.Name -match 'AppleMusic' } | ForEach-Object {
    $orig = $_.FullName.Substring(0, $_.FullName.Length - '.disabled'.Length)
    if (-not (Test-Path $orig)) { Move-Item $_.FullName $orig -Force; Write-Host "restored Apple Music autostart shortcut" }
  }
  if (Test-Path $installDir) {
    $logCopy = Join-Path $srcDir ("guard-final-{0}.log" -f (Get-Date -Format 'yyyyMMdd-HHmmss'))
    $cfgLog = Join-Path $env:APPDATA 'WmfCapGuard\guard.log'
    if (Test-Path $cfgLog) { Copy-Item $cfgLog $logCopy -Force }
    elseif (Test-Path (Join-Path $installDir 'guard.log')) { Copy-Item (Join-Path $installDir 'guard.log') $logCopy -Force }
    Remove-Item $installDir -Recurse -Force
    Write-Host "removed $installDir (log kept at $logCopy)"
  }
  Write-Host 'uninstalled.'
  exit 0
}

Stop-Guard
Start-Sleep -Milliseconds 400
New-Item -ItemType Directory -Force -Path $installDir | Out-Null
Copy-Item (Join-Path $srcDir $exeName) (Join-Path $installDir $exeName) -Force
Write-Host "installed to $installDir"

$ws = New-Object -ComObject WScript.Shell
$sc = $ws.CreateShortcut($lnkPath)
$sc.TargetPath = Join-Path $installDir $exeName
$sc.WorkingDirectory = $installDir
$sc.WindowStyle = 7
$sc.Description = 'Keeps NVIDIA Instant Replay alive while Apple Music runs'
$sc.Save()
Write-Host "startup shortcut: $lnkPath"

Stop-Guard
Start-Sleep -Milliseconds 300
Start-Process -FilePath (Join-Path $installDir $exeName)
Start-Sleep -Milliseconds 900
$g = Get-Process WmfCapGuard -ErrorAction SilentlyContinue
if ($g) { Write-Host "guard running pid=$($g[0].Id)" } else { Write-Host 'WARNING: guard not running' }
Write-Host "log: $env:APPDATA\WmfCapGuard\guard.log"
