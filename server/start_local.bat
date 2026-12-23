@echo off
cd /d "%~dp0"
REM 0.0.0.0 = reachable from the phone on the same Wi-Fi (allow it in Windows Firewall when asked)
set HOST=0.0.0.0
REM Python with Flask + YOLO is in cv_env (the system Python may not have them)
set PY=python
if exist "cv_env\Scripts\python.exe" set PY=cv_env\Scripts\python.exe
%PY% app.py
pause
