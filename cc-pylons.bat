@echo off
REM MV-1684: run the Editor-only PylonPlacer in batchmode (proposes pylons; see PylonPlacer.cs).
setlocal
set "PROJECT=%~dp0"
set "PROJECT=%PROJECT:~0,-1%"
if exist "%PROJECT%\Logs\pylons.log" del /f /q "%PROJECT%\Logs\pylons.log"
start "" /min /wait "%UNITY_PATH%" -batchmode -nographics -projectPath "%PROJECT%" -executeMethod MaxWorlds.Editor.PylonPlacer.Run -logFile "%PROJECT%\Logs\pylons.log"
echo EXIT: %ERRORLEVEL%
