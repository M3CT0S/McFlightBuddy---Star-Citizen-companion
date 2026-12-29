@echo off
rem Sestavi MEKTOS.exe ze zdrojoveho kodu prekladacem, ktery je soucasti Windows.
cd /d "%~dp0"
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" echo Prekladac nenalezen: %CSC% & pause & exit /b 1
"%CSC%" /nologo /target:winexe /platform:anycpu /optimize /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Security.dll /r:System.Xml.dll /win32icon:ikona.ico /resource:ikona.ico,ikona.ico /resource:ikona.png,ikona.png /resource:znacka.png,znacka.png /resource:hlasy\Emma.hlas,Emma.hlas /resource:hlasy\George.hlas,George.hlas /resource:hlasy\Heart.hlas,Heart.hlas /resource:alarmy\alarmy.pak,alarmy.pak /resource:sumy.bin,sumy.bin /out:MEKTOS.exe Mektos.cs Palubni.cs Klavesy.cs Hlas.cs Domov.cs Overlay.cs Lov.cs Lod.cs Zvuk.cs Radio.cs RadioMumble.cs RadioKarta.cs RadioSumy.cs RadioHlas.cs
if errorlevel 1 (echo Sestaveni selhalo.) else (echo Hotovo, spust MEKTOS.exe)
pause
