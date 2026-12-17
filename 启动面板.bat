@echo off
setlocal
chcp 65001 >nul
cd /d "%~dp0"
if not exist "%~dp0app\ZePanel.exe" (
  echo 尚未构建，请在此目录中运行 README 所列的 dotnet publish 命令。
  pause
  exit /b 2
)
start "" "%~dp0app\ZePanel.exe"
