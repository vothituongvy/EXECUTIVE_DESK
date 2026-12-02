@echo off
REM Chay toan bo Executive Desk: go "run" (them "run -Mobile" de mo ca app mobile)
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0run.ps1" %*
