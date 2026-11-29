@echo off
setlocal
set "SP_PS=%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe"
if exist "%SystemRoot%\Sysnative\WindowsPowerShell\v1.0\powershell.exe" set "SP_PS=%SystemRoot%\Sysnative\WindowsPowerShell\v1.0\powershell.exe"
"%SP_PS%" -NoProfile -ExecutionPolicy Bypass -File "%~dp0Launch.ps1" %*
endlocal
