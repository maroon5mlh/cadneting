@echo off
REM Build the AutoCAD 2022 (R24.1 / .NET Framework 4.8) variant.
REM Usage: build2022.cmd ["C:\Program Files\Autodesk\AutoCAD 2022"]
REM Without an argument, build2022.ps1 auto-detects the 2022 install path.

powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0build2022.ps1" %*
