@echo off
setlocal
set "ROOT=%~dp0"

set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%CSC%" (
  echo csc.exe was not found. Chords is built with the C# compiler that ships with .NET Framework 4.x.
  exit /b 1
)

if not exist "%ROOT%bin" mkdir "%ROOT%bin"
if not exist "%ROOT%obj" mkdir "%ROOT%obj"

rem Version stamped into the exe: "build.bat v0.0.1", or git describe when no argument is given.
set "VERSION=%~1"
powershell -NoProfile -ExecutionPolicy Bypass -File "%ROOT%tools\MakeVersion.ps1" -Version "%VERSION%" -Out "%ROOT%obj\Version.g.cs"
if errorlevel 1 (
  echo Could not generate the assembly version.
  exit /b 1
)

set "ICON="
if exist "%ROOT%assets\chords.ico" set ICON=/win32icon:"%ROOT%assets\chords.ico"
set "MANIFEST="
if exist "%ROOT%assets\app.manifest" set MANIFEST=/win32manifest:"%ROOT%assets\app.manifest"

"%CSC%" /nologo /target:winexe /optimize+ /platform:anycpu /codepage:65001 ^
  /out:"%ROOT%bin\Chords.exe" %ICON% %MANIFEST% ^
  /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll ^
  "%ROOT%src\*.cs" "%ROOT%obj\Version.g.cs"

if errorlevel 1 (
  echo.
  echo Build failed.
  exit /b 1
)

echo.
echo Built "%ROOT%bin\Chords.exe"
exit /b 0
