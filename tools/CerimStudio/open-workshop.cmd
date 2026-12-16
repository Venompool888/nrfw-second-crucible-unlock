@echo off
setlocal
cd /d "%~dp0"
powershell -NoProfile -NonInteractive -Command "try { if ((Invoke-RestMethod -Uri 'http://127.0.0.1:5293/__studio/index.json' -TimeoutSec 4).format -eq 'cerim.mk11-index/1') { exit 0 } } catch {} exit 1"
if not errorlevel 1 (
  start "" "http://127.0.0.1:5293/?workshop=1"
  exit /b 0
)
if not exist "node_modules\.bin\vite.cmd" (
  call npm ci
  if errorlevel 1 goto :error
)
call npm run studio -- --port 5293 --open /?workshop=1
if not errorlevel 1 exit /b 0
:error
pause
exit /b 1
