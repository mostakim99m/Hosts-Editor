@echo off
setlocal
title Build Hosts Editor
cd /d "%~dp0"

if not exist "src\App.cs" (
    echo The src folder is missing. Extract the whole zip first, then run build.bat again.
    goto fail
)

rem The C# compiler is part of Windows 10 and 11 (.NET Framework 4). No SDK needed.
set "FW=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319"
if not exist "%FW%\csc.exe" set "FW=%WINDIR%\Microsoft.NET\FrameworkArm64\v4.0.30319"
if not exist "%FW%\csc.exe" set "FW=%WINDIR%\Microsoft.NET\Framework\v4.0.30319"
if not exist "%FW%\csc.exe" (
    echo .NET Framework 4 was not found. Turn it on in "Windows Features", then try again.
    goto fail
)

echo Building HostsEditor.exe ...
"%FW%\csc.exe" /nologo /target:winexe /optimize+ /codepage:65001 /out:HostsEditor.exe ^
 /win32icon:src\app.ico /win32manifest:src\app.manifest ^
 /resource:src\UI.xaml,UI.xaml /resource:src\app.ico,app.ico ^
 /lib:"%FW%\WPF" ^
 /reference:System.dll /reference:System.Core.dll /reference:System.Xaml.dll ^
 /reference:WindowsBase.dll /reference:PresentationCore.dll /reference:PresentationFramework.dll ^
 src\App.cs src\HostsFile.cs
if errorlevel 1 (
    echo.
    echo Build failed. If HostsEditor is open, close it and try again.
    goto fail
)

echo.
echo Done: "%CD%\HostsEditor.exe"
if /i "%~1"=="nopause" exit /b 0
choice /c YN /m "Open it now"
if errorlevel 2 exit /b 0
start "" "HostsEditor.exe"
exit /b 0

:fail
if /i not "%~1"=="nopause" pause
exit /b 1
