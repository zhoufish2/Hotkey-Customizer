@echo off
setlocal
set "BASE=%~dp0"
set "CSC=C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
set "DIST=%BASE%dist"
set "STAGE=%DIST%\stage"

if not exist "%CSC%" (
    echo ERROR: csc.exe not found at %CSC%
    exit /b 1
)

if not exist "%BASE%setup_src\payload\campus_connect.ps1" (
    echo ERROR: Missing setup_src\payload\campus_connect.ps1
    exit /b 1
)
if not exist "%BASE%setup_src\payload\boot_wifi_watchdog.ps1" (
    echo ERROR: Missing setup_src\payload\boot_wifi_watchdog.ps1
    exit /b 1
)

if not exist "%DIST%" mkdir "%DIST%"
if exist "%STAGE%" rmdir /s /q "%STAGE%"
mkdir "%STAGE%"

echo Building staged FKeyHub.exe ...
"%CSC%" /nologo /target:winexe /platform:x64 /optimize+ ^
    /out:"%STAGE%\FKeyHub.exe" ^
    /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Security.dll ^
    "%BASE%src\Config.cs" "%BASE%src\ActionRunner.cs" "%BASE%src\HotkeyEngine.cs" "%BASE%src\WiredWatcher.cs" "%BASE%src\Program.cs"
if errorlevel 1 (
    echo BUILD FAILED: staged FKeyHub.exe
    exit /b 1
)

echo Building staged FKeyF12.exe ...
"%CSC%" /nologo /target:winexe /platform:x64 /optimize+ ^
    /out:"%STAGE%\FKeyF12.exe" ^
    "%BASE%src\FKeyF12.cs"
if errorlevel 1 (
    echo BUILD FAILED: staged FKeyF12.exe
    exit /b 1
)

echo Building single-file dist\HotkeyCustomizer_Setup.exe ...
"%CSC%" /nologo /target:winexe /platform:x64 /optimize+ ^
    /out:"%DIST%\HotkeyCustomizer_Setup.exe" ^
    /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Security.dll /r:System.Runtime.Serialization.dll /r:System.Xml.dll /r:System.ServiceProcess.dll ^
    /res:"%STAGE%\FKeyHub.exe",FKeyHub.exe ^
    /res:"%STAGE%\FKeyF12.exe",FKeyF12.exe ^
    /res:"%BASE%setup_src\payload\campus_connect.ps1",campus_connect.ps1 ^
    /res:"%BASE%setup_src\payload\boot_wifi_watchdog.ps1",boot_wifi_watchdog.ps1 ^
    "%BASE%src\Config.cs" ^
    "%BASE%setup_src\SetupModels.cs" ^
    "%BASE%setup_src\SetupInstaller.cs" ^
    "%BASE%setup_src\SetupForm.cs"
if errorlevel 1 (
    echo BUILD FAILED: HotkeyCustomizer_Setup.exe
    exit /b 1
)

rmdir /s /q "%STAGE%"
echo BUILD SETUP OK
exit /b 0
