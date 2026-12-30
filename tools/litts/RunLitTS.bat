@echo off
setlocal
dotnet run --project "%~dp0litts.csproj" -- "%~dp0..\.." --snap-left
