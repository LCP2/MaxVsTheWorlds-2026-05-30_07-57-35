@echo off
setlocal
set "PROJECT=%~dp0"
set "PROJECT=%PROJECT:~0,-1%"
cd /d "%PROJECT%"
for %%K in (mv1693mid mv1693arrival) do (
  if exist "%PROJECT%\Logs\%%K-capture.log" del /f /q "%PROJECT%\Logs\%%K-capture.log"
  start "" /min /wait "%PROJECT%\Builds\cc-verify\MaxVsTheWorlds.exe" -batchmode -%%K -logFile "%PROJECT%\Logs\%%K-capture.log"
  echo %%K EXIT: %ERRORLEVEL%
)
