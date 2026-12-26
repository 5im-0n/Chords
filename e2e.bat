@echo off
rem End-to-end checks that touch real input:
rem   1. injectcheck  - SendInput / clipboard output against a text box the harness owns
rem   2. hook-e2e     - a Chords.exe built with /define:CHORDS_TEST (accepts synthetic input)
rem                     is driven by a harness that types "dd" + Tab and "sals" + Enter
rem These briefly open and focus their own windows. Nothing else on the desktop is touched
rem unless the harness cannot take the foreground, in which case it skips and sends nothing.
setlocal
set "ROOT=%~dp0"

set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%CSC%" (
  echo csc.exe was not found.
  exit /b 1
)

if not exist "%ROOT%bin\test" mkdir "%ROOT%bin\test"

echo == building the test build of Chords ==
"%CSC%" /nologo /target:winexe /optimize+ /platform:anycpu /codepage:65001 /define:CHORDS_TEST ^
  /out:"%ROOT%bin\test\Chords-test.exe" ^
  /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll ^
  "%ROOT%src\*.cs"
if errorlevel 1 exit /b 1

echo == building the harnesses ==
"%CSC%" /nologo /target:exe /codepage:65001 /main:Chords.InjectCheck ^
  /out:"%ROOT%bin\test\injectcheck.exe" ^
  /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll ^
  "%ROOT%src\*.cs" "%ROOT%tools\InjectCheck.cs"
if errorlevel 1 exit /b 1

"%CSC%" /nologo /target:exe /codepage:65001 ^
  /out:"%ROOT%bin\test\hook-e2e.exe" ^
  /r:System.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll ^
  "%ROOT%tools\HookE2E.cs"
if errorlevel 1 exit /b 1

echo == building the two stamped versions for the update check ==
powershell -NoProfile -ExecutionPolicy Bypass -File "%ROOT%tools\MakeVersion.ps1" -Version v0.0.1 -Out "%ROOT%bin\test\upd-old\Version.g.cs"
if errorlevel 1 exit /b 1
"%CSC%" /nologo /target:winexe /optimize+ /platform:anycpu /codepage:65001 /define:CHORDS_TEST ^
  /out:"%ROOT%bin\test\upd-old\Chords.exe" ^
  /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll ^
  "%ROOT%src\*.cs" "%ROOT%bin\test\upd-old\Version.g.cs"
if errorlevel 1 exit /b 1

powershell -NoProfile -ExecutionPolicy Bypass -File "%ROOT%tools\MakeVersion.ps1" -Version v0.0.2 -Out "%ROOT%bin\test\upd-new\Version.g.cs"
if errorlevel 1 exit /b 1
"%CSC%" /nologo /target:winexe /optimize+ /platform:anycpu /codepage:65001 /define:CHORDS_TEST ^
  /out:"%ROOT%bin\test\upd-new\Chords.exe" ^
  /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll ^
  "%ROOT%src\*.cs" "%ROOT%bin\test\upd-new\Version.g.cs"
if errorlevel 1 exit /b 1

"%CSC%" /nologo /target:exe /codepage:65001 ^
  /out:"%ROOT%bin\test\update-e2e.exe" ^
  /r:System.dll ^
  "%ROOT%tools\UpdateE2E.cs"
if errorlevel 1 exit /b 1

echo.
echo == injection checks: SendInput and clipboard ==
"%ROOT%bin\test\injectcheck.exe"
set "RC1=%errorlevel%"

echo.
echo == hook end-to-end: Chords-test.exe + harness ==
"%ROOT%bin\test\hook-e2e.exe" "%ROOT%bin\test\Chords-test.exe"
set "RC2=%errorlevel%"

echo.
echo == update end-to-end: local release feed, swap and restart ==
"%ROOT%bin\test\update-e2e.exe" "%ROOT%bin\test\upd-old\Chords.exe" "%ROOT%bin\test\upd-new\Chords.exe"
set "RC3=%errorlevel%"

echo.
if not "%RC1%"=="0" (
  echo Injection checks FAILED ^(exit code %RC1%^).
  exit /b 1
)
if not "%RC2%"=="0" (
  echo Hook end-to-end FAILED ^(exit code %RC2%^).
  exit /b 1
)
if not "%RC3%"=="0" (
  echo Update end-to-end FAILED ^(exit code %RC3%^).
  exit /b 1
)
echo All end-to-end checks passed.
exit /b 0
