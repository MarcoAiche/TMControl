@echo off
rem Builds TMControl.exe with the C# compiler included in Windows (.NET Framework 4.x). No SDK needed.
cd /d "%~dp0"
powershell -NoProfile -ExecutionPolicy Bypass -File src\make-icon.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File src\draw-rims.ps1 >nul
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /optimize+ /platform:x64 /win32icon:src\tmcontrol.ico /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Core.dll /r:Microsoft.VisualBasic.dll /resource:src\logo.png,logo.png /resource:src\rim_gt.png,rim_gt.png /resource:src\rim_open.png,rim_open.png /out:TMControl.exe src\*.cs
