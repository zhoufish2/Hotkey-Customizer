@echo off
setlocal
set "BASE=%~dp0"
set "CSC=C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"

if not exist "%CSC%" (
    echo ERROR: csc.exe not found at %CSC%
    exit /b 1
)

echo Building FKeyHub.exe ...
"%CSC%" /nologo /target:winexe /platform:x64 /optimize+ ^
    /out:"%BASE%FKeyHub.exe" ^
    /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Security.dll ^
    "%BASE%src\Config.cs" "%BASE%src\ActionRunner.cs" "%BASE%src\HotkeyEngine.cs" "%BASE%src\WiredWatcher.cs" "%BASE%src\Program.cs"
if errorlevel 1 (
    echo BUILD FAILED: FKeyHub.exe
    exit /b 1
)

echo Building FKeyF12.exe ...
"%CSC%" /nologo /target:winexe /platform:x64 /optimize+ ^
    /out:"%BASE%FKeyF12.exe" ^
    "%BASE%src\FKeyF12.cs"
if errorlevel 1 (
    echo BUILD FAILED: FKeyF12.exe
    exit /b 1
)

echo BUILD OK
exit /b 0
