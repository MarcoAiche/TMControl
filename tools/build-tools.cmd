@echo off
rem Builds the helper tools in this folder (only query-wheel.exe needs compiling; the .ps1 tools run directly).
cd /d "%~dp0"
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:exe /platform:x64 /r:System.Windows.Forms.dll /out:query-wheel.exe query-wheel.cs
