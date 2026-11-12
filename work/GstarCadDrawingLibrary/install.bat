@echo off
rem 浩辰CAD辅助工具插件 - 一键安装（双击运行即可，无需修改系统设置）
rem 通过 -ExecutionPolicy Bypass 一次性绕过脚本执行策略限制
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0install.ps1"
echo.
pause
