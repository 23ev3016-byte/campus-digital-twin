@echo off
cd /d "%~dp0"
REM ===== PUBLIC MODE: phone + web campus tour can reach this laptop from anywhere =====
REM Fixed public link (does not change):  https://your-name.ngrok-free.dev
REM The admin password and the phone app token are shown in the "Flask server" window.
REM Admin map from the phone:  the link above + /login
REM Phone app:  Server button -^> URL = the link above, Token = the token from that window.
set NGROK_DOMAIN=your-name.ngrok-free.dev
set HOST=127.0.0.1
REM Python with Flask + YOLO is in cv_env (the system Python may not have them)
set PY=python
if exist "cv_env\Scripts\python.exe" set PY=cv_env\Scripts\python.exe
start "Flask server" cmd /k %PY% app.py
timeout /t 4 >nul
ngrok http 10000 --url https://%NGROK_DOMAIN%
pause
