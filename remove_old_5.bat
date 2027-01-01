@echo off
cd /d "%~dp0"
git rm -q --ignore-unmatch Terrain/Farm/FarmSoilTexture.cs
git rm -q --ignore-unmatch Terrain/Streamer/TreeSpecies.cs
git rm -q --ignore-unmatch move_landscape.bat
echo Done. Old files removed.
pause
