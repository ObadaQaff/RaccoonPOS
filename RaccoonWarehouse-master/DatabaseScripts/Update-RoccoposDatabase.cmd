@echo off
set /p SERVER=SQL Server instance (e.g. .\SQLEXPRESS):
set /p DB=Database name:
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0Update-RoccoposDatabase.ps1" -Server "%SERVER%" -Database "%DB%"
pause
