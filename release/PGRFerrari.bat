@echo off
cd /d "%~dp0"
dotnet PGRFerrari.dll %*
if errorlevel 1 pause
