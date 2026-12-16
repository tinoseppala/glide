@echo off
rem Regenerates assets\glide.ico and assets\glide.png from the drawing in Icon.cs.
cd /d "%~dp0.."
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /out:tools\IconGen.exe /r:System.Drawing.dll tools\IconGen.cs Icon.cs || exit /b 1
tools\IconGen.exe assets
del tools\IconGen.exe
