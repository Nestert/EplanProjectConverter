@echo off
setlocal
set "PSModulePath="
echo Remove a remaining Project Converter registration in EPLAN 2023.0.3.19351.
echo Use only after UNINSTALL.cmd and a restart. Close EPLAN first.
echo Package: "%~dp0"
choice /C YN /N /M "Continue [Y/N]? "
if not "%errorlevel%"=="1" exit /b 1
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0TOOLS\repair-project-converter-uninstall.ps1" -PackageRoot "%~dp0."
set "result=%errorlevel%"
if not "%result%"=="0" echo Not confirmed. See INSTALL-RU.txt.
pause
exit /b %result%
