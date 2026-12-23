@echo off
rem Builds OtsukaNo6.exe with the C# compiler that ships with Windows (.NET Framework 4.x).
setlocal
set FW=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319
set WPF=%FW%\WPF
cd /d "%~dp0"
"%FW%\csc.exe" /nologo /target:winexe /optimize+ /out:OtsukaNo6.exe ^
  /r:"%WPF%\PresentationCore.dll" /r:"%WPF%\PresentationFramework.dll" /r:"%WPF%\WindowsBase.dll" ^
  /r:"%FW%\System.Xaml.dll" /r:System.dll /r:System.Core.dll ^
  OtsukaNo6.cs
endlocal
