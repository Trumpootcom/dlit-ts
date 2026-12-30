@echo off
setlocal
set "destination=%~dp0..\..\APP\SMTS"
dotnet publish "%~dp0src\Smts.Desktop\Smts.Desktop.csproj" -c Release -r win-x64 --self-contained true -o "%destination%"
if errorlevel 1 exit /b 1
echo Published SweetMidiToolSuite to %destination%
