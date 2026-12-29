@echo off
setlocal
dotnet run --project "%~dp0tools\litts\litts.csproj" -- "%~dp0."
