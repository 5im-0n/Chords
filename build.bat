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

set "ICON="
if exist "%ROOT%assets\chords.ico" set ICON=/win32icon:"%ROOT%assets\chords.ico"
set "MANIFEST="
if exist "%ROOT%assets\app.manifest" set MANIFEST=/win32manifest:"%ROOT%assets\app.manifest"

"%CSC%" /nologo /target:winexe /optimize+ /platform:anycpu /codepage:65001 ^
  /out:"%ROOT%bin\Chords.exe" %ICON% %MANIFEST% ^
  /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll ^
  "%ROOT%src\*.cs"

if errorlevel 1 (
  echo.
  echo Build failed.
  exit /b 1
)

echo.
echo Built "%ROOT%bin\Chords.exe"
exit /b 0
