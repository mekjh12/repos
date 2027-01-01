@echo off
cd /d "%~dp0"
git rm -q -f --ignore-unmatch Structures/Mesh/PieceMeshBuilder.cs
if exist "Structures\Mesh\PieceMeshBuilder.cs" del /q "Structures\Mesh\PieceMeshBuilder.cs"
git rm -q -f --ignore-unmatch Structures/Mesh/PieceMeshBuilder.Bridge.cs
if exist "Structures\Mesh\PieceMeshBuilder.Bridge.cs" del /q "Structures\Mesh\PieceMeshBuilder.Bridge.cs"
git rm -q -f --ignore-unmatch Structures/Mesh/PieceMeshBuilder.Door.cs
if exist "Structures\Mesh\PieceMeshBuilder.Door.cs" del /q "Structures\Mesh\PieceMeshBuilder.Door.cs"
git rm -q -f --ignore-unmatch Structures/Mesh/PieceMeshBuilder.Mud.cs
if exist "Structures\Mesh\PieceMeshBuilder.Mud.cs" del /q "Structures\Mesh\PieceMeshBuilder.Mud.cs"
git rm -q -f --ignore-unmatch Structures/Mesh/PieceMeshBuilder.Props.cs
if exist "Structures\Mesh\PieceMeshBuilder.Props.cs" del /q "Structures\Mesh\PieceMeshBuilder.Props.cs"
git rm -q -f --ignore-unmatch Structures/Mesh/PieceMeshBuilder.Rock.cs
if exist "Structures\Mesh\PieceMeshBuilder.Rock.cs" del /q "Structures\Mesh\PieceMeshBuilder.Rock.cs"
git rm -q -f --ignore-unmatch Structures/Mesh/PieceMeshBuilder.Roof.cs
if exist "Structures\Mesh\PieceMeshBuilder.Roof.cs" del /q "Structures\Mesh\PieceMeshBuilder.Roof.cs"
git rm -q -f --ignore-unmatch Structures/Mesh/PieceMeshBuilder.Thatch.cs
if exist "Structures\Mesh\PieceMeshBuilder.Thatch.cs" del /q "Structures\Mesh\PieceMeshBuilder.Thatch.cs"
git rm -q -f --ignore-unmatch Structures/Mesh/PieceMeshBuilder.Wood.cs
if exist "Structures\Mesh\PieceMeshBuilder.Wood.cs" del /q "Structures\Mesh\PieceMeshBuilder.Wood.cs"
git rm -q -f --ignore-unmatch Structures/Mesh/KoreaPieceBuilder.cs
if exist "Structures\Mesh\KoreaPieceBuilder.cs" del /q "Structures\Mesh\KoreaPieceBuilder.cs"
git rm -q -f --ignore-unmatch Structures/Mesh/KoreaPieceBuilder.Bridge.cs
if exist "Structures\Mesh\KoreaPieceBuilder.Bridge.cs" del /q "Structures\Mesh\KoreaPieceBuilder.Bridge.cs"
git rm -q -f --ignore-unmatch Structures/Mesh/KoreaPieceBuilder.Door.cs
if exist "Structures\Mesh\KoreaPieceBuilder.Door.cs" del /q "Structures\Mesh\KoreaPieceBuilder.Door.cs"
git rm -q -f --ignore-unmatch Structures/Mesh/KoreaPieceBuilder.Mud.cs
if exist "Structures\Mesh\KoreaPieceBuilder.Mud.cs" del /q "Structures\Mesh\KoreaPieceBuilder.Mud.cs"
git rm -q -f --ignore-unmatch Structures/Mesh/KoreaPieceBuilder.Props.cs
if exist "Structures\Mesh\KoreaPieceBuilder.Props.cs" del /q "Structures\Mesh\KoreaPieceBuilder.Props.cs"
git rm -q -f --ignore-unmatch Structures/Mesh/KoreaPieceBuilder.Roof.cs
if exist "Structures\Mesh\KoreaPieceBuilder.Roof.cs" del /q "Structures\Mesh\KoreaPieceBuilder.Roof.cs"
git rm -q -f --ignore-unmatch Structures/Mesh/KoreaPieceBuilder.Thatch.cs
if exist "Structures\Mesh\KoreaPieceBuilder.Thatch.cs" del /q "Structures\Mesh\KoreaPieceBuilder.Thatch.cs"
git rm -q -f --ignore-unmatch Structures/Mesh/KoreaPieceBuilder.Wood.cs
if exist "Structures\Mesh\KoreaPieceBuilder.Wood.cs" del /q "Structures\Mesh\KoreaPieceBuilder.Wood.cs"
git rm -q -f --ignore-unmatch Structures/Collision/RoofVolume.cs
if exist "Structures\Collision\RoofVolume.cs" del /q "Structures\Collision\RoofVolume.cs"
git rm -q -f --ignore-unmatch remove_old_6.bat
if exist "remove_old_6.bat" del /q "remove_old_6.bat"
echo Done. Old files removed.
pause
