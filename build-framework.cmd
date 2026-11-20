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
"%CSC%" /nologo /target:winexe /optimize+ /win32icon:src\app.ico ^
  /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:Microsoft.CSharp.dll ^
  /out:out\WmfCapGuard.exe src\Program.cs
if errorlevel 1 (
  echo [ERROR] compile failed.
  pause
  exit /b 1
)
echo.
echo Built: out\WmfCapGuard.exe
echo Copy it next to scripts\install.ps1 (or into scripts\) and run install.cmd.
pause
