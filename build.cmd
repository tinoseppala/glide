@echo off
rem Builds DesktopSwipe.exe with the C# compiler included in Windows (.NET Framework 4).
cd /d "%~dp0"
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /platform:anycpu /optimize+ /out:DesktopSwipe.exe /r:System.Windows.Forms.dll /r:System.Drawing.dll DesktopSwipe.cs Spaces.cs Extras.cs
