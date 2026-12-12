@echo off
setlocal
cd /d "%~dp0"
if not exist "node_modules\.bin\vite.cmd" (
  call npm ci
  if errorlevel 1 goto :error
)
call npm run studio -- --open
if not errorlevel 1 exit /b 0
:error
pause
exit /b 1
