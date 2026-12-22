@echo off
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" -nologo -target:winexe -platform:x64 -optimize+ -r:System.Windows.Forms.dll -r:System.Drawing.dll -out:"%~dp0FileZillaDark.exe" "%~dp0FileZillaDark.cs"
if errorlevel 1 pause
