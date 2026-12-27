@echo off
setlocal
set "PROJECT=%~dp0"
set "PROJECT=%PROJECT:~0,-1%"
REM MV-1684: one capture per world of one named area (evidence for Lee's sign-off). Needs Builds\cc-verify built by cc-verify.bat build.
for %%T in (backyard:a11:world1_a11 stormdrain:a9:world2_a9 city:a10:city_a10 reef:a9:reef_a9 mothership:a9:mothership_a9) do (
  if exist "%PROJECT%\Logs\mv1684-capture.log" del /f /q "%PROJECT%\Logs\mv1684-capture.log"
  start "" /min /wait "%PROJECT%\Builds\cc-verify\MaxVsTheWorlds.exe" -batchmode -mv1684shot -mv1684target %%T -logFile "%PROJECT%\Logs\mv1684-capture.log"
  echo EXIT %%T: %ERRORLEVEL%
)
