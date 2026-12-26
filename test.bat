@echo off
rem Builds and runs the headless checks (JSON, sequence parsing, expansion, matcher, worker pipeline).
setlocal
set "ROOT=%~dp0"

set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%CSC%" (
  echo csc.exe was not found.
  exit /b 1
)

if not exist "%ROOT%bin\test" mkdir "%ROOT%bin\test"

"%CSC%" /nologo /target:exe /optimize+ /platform:anycpu /codepage:65001 ^
  /main:Chords.SelfTest ^
  /out:"%ROOT%bin\test\chords-selftest.exe" ^
  /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll ^
  "%ROOT%src\*.cs" "%ROOT%tests\SelfTest.cs"
if errorlevel 1 exit /b 1

"%ROOT%bin\test\chords-selftest.exe"
exit /b %errorlevel%
