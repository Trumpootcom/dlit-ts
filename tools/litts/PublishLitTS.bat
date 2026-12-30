@echo off
setlocal
set "destination=%~dp0..\..\APP\LitTS"
dotnet publish "%~dp0litts.csproj" -c Release -r win-x64 --self-contained true -o "%destination%"
if errorlevel 1 exit /b 1
echo Published LitTS to %destination%
