@echo off
setlocal
set "COLLECTOR_PYTHON=%CODEX_PRIMARY_RUNTIME_PYTHON%"
if not defined COLLECTOR_PYTHON set "COLLECTOR_PYTHON=C:\Users\Ayoob\.cache\codex-runtimes\codex-primary-runtime\dependencies\python\python.exe"
if not exist "%COLLECTOR_PYTHON%" (
  echo Python was not found. See TELEGRAM_COLLECTOR.md for the local setup command.
  pause
  exit /b 1
)
set "PYTHONPATH=%~dp0..\.telegram-collector\packages"
"%COLLECTOR_PYTHON%" -c "import telethon, tkinter" >nul 2>&1
if errorlevel 1 (
  echo The collector needs Telethon and Tkinter. Nothing has been installed or connected.
  echo Read TELEGRAM_COLLECTOR.md in this folder for setup, then run this launcher again.
  pause
  exit /b 1
)
"%COLLECTOR_PYTHON%" "%~dp0telegram_collector.py" --gui
if errorlevel 1 pause
