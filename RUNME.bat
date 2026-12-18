@echo off
rem Starts Latchkey from the ready-to-run copy in the LatchkeyApp folder next to this file.
if not exist "%~dp0LatchkeyApp\Latchkey.exe" (
  echo LatchkeyApp\Latchkey.exe is missing. Unpack the whole ZIP into a folder first, then run this again.
  pause
  exit /b 1
)
start "" "%~dp0LatchkeyApp\Latchkey.exe"
