@echo off
setlocal
if "%~1"=="" exit /b 2
set "saverOut=%~f1"
for /f "usebackq tokens=*" %%i in (`"%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe" -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath`) do set "saverVS=%%i"
if not defined saverVS exit /b 3
call "%saverVS%\VC\Auxiliary\Build\vcvars64.bat" >nul
if errorlevel 1 exit /b 4
if not exist "%saverOut%" mkdir "%saverOut%"
rc /nologo /fo "%saverOut%\screensaver-launcher.res" "%~dp0screensaver-launcher.rc"
if errorlevel 1 exit /b 5
cl /nologo /std:c++17 /MT /O2 /W4 /EHsc /Fo"%saverOut%\screensaver-launcher.obj" /Fe"%saverOut%\DeckPanel.scr" "%~dp0screensaver-launcher.cpp" "%saverOut%\screensaver-launcher.res" /link /SUBSYSTEM:WINDOWS advapi32.lib user32.lib
exit /b %errorlevel%
