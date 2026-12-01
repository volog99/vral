@echo off
cd /d "%~dp0"
dotnet run --project src\Ryzhuk.Assistant.Host -c Release -- serve
