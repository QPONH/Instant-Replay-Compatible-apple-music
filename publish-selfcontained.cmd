@echo off
setlocal
cd /d "%~dp0"
where dotnet >nul 2>nul
if errorlevel 1 (
  echo [ERROR] .NET SDK not found. Install .NET 10 SDK, or use build-framework.cmd.
  pause
  exit /b 1
)
dotnet publish src\WmfCapGuardGui.csproj -c Release -r win-x64 --self-contained true -o dist
if errorlevel 1 (
  echo [ERROR] publish failed.
  pause
  exit /b 1
)
if not exist scripts mkdir scripts
copy /y dist\WmfCapGuard.exe scripts\WmfCapGuard.exe >nul
if errorlevel 1 exit /b 1
echo.
echo Published self-contained single file:
echo   dist\WmfCapGuard.exe   (also copied to scripts\)
echo Run scripts\install.cmd to install.
pause

