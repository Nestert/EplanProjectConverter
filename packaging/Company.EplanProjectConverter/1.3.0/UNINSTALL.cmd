@echo off
setlocal
set "PSModulePath="
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0TOOLS\register-project-converter-debug.ps1" -Package -Operation unregister -EplanVersion "@EPLAN_VERSION@"
set "result=%errorlevel%"
if not "%result%"=="0" echo Operation failed. See INSTALL-RU.txt.
pause
exit /b %result%
