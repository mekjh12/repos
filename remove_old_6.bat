@echo off
cd /d "%~dp0"
git rm -q --ignore-unmatch Structures/Mesh/PieceMeshBuilder.cs
git rm -q --ignore-unmatch Structures/Mesh/PieceMeshBuilder.Bridge.cs
git rm -q --ignore-unmatch Structures/Mesh/PieceMeshBuilder.Door.cs
git rm -q --ignore-unmatch Structures/Mesh/PieceMeshBuilder.Mud.cs
git rm -q --ignore-unmatch Structures/Mesh/PieceMeshBuilder.Props.cs
git rm -q --ignore-unmatch Structures/Mesh/PieceMeshBuilder.Rock.cs
git rm -q --ignore-unmatch Structures/Mesh/PieceMeshBuilder.Roof.cs
git rm -q --ignore-unmatch Structures/Mesh/PieceMeshBuilder.Thatch.cs
git rm -q --ignore-unmatch Structures/Mesh/PieceMeshBuilder.Wood.cs
echo Done. Old files removed.
pause
