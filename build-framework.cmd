@echo off
setlocal
cd /d "%~dp0"
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" (
  echo [ERROR] .NET Framework 4.x csc.exe not found.
  pause
  exit /b 1
)
if not exist out mkdir out
"%CSC%" /nologo /target:winexe /optimize+ /unsafe+ /codepage:65001 /win32icon:src\app.ico ^
  /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:Microsoft.CSharp.dll ^
  /out:out\WmfCapGuard.exe src\*.cs
if errorlevel 1 (
  echo [ERROR] compile failed.
  pause
  exit /b 1
)
echo.
echo Built: out\WmfCapGuard.exe
copy /y out\WmfCapGuard.exe scripts\WmfCapGuard.exe >nul
if errorlevel 1 exit /b 1
echo Run scripts\install.cmd to install.
pause


