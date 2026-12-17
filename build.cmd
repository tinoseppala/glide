@echo off
rem Builds Glide.exe with the C# compiler included in Windows (.NET Framework 4). Nothing to install.
cd /d "%~dp0"
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /platform:anycpu /optimize+ /win32icon:assets\glide.ico /out:Glide.exe /r:System.Windows.Forms.dll /r:System.Drawing.dll Glide.cs Spaces.cs Extras.cs Exclusions.cs Icon.cs
