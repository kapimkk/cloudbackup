@echo off
setlocal
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0verify-and-trust.ps1" %*
if errorlevel 1 (
  echo A verificacao falhou. O programa nao foi liberado.
  exit /b 1
)
echo Pronto. O hash foi conferido e este usuario confia no publicador.
exit /b 0
