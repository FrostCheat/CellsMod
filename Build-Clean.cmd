@echo off
title CellsMod - Compilacion limpia
cd /d "%~dp0"
powershell.exe -NoProfile -ExecutionPolicy Bypass -NoExit -File "%~dp0Build-Clean.ps1"
