@echo off
chcp 936 >nul 2>nul
setlocal EnableExtensions
title 独显Autosleep 一键卸载

set "DESTDIR=%ProgramFiles%\AutosleepGpu"
set "DEST=%DESTDIR%\AutosleepGpu.exe"
set "TASKNAME=AutosleepGpu"
set "DATADIR=%ProgramData%\AutosleepGpu"
set "YES="
if /I "%~1"=="/y" set "YES=1"

cls
echo ==========================================================
echo    独显Autosleep  一键卸载
echo ==========================================================
echo.

net session >nul 2>&1
if errorlevel 1 (
    echo [权限] 需要管理员权限，正在自动提权...
    if defined YES (
        powershell -NoProfile -Command "Start-Process -FilePath '%~f0' -ArgumentList '/y' -Verb RunAs"
    ) else (
        powershell -NoProfile -Command "Start-Process -FilePath '%~f0' -Verb RunAs"
    )
    exit /b
)

if not defined YES (
    choice /C YN /N /M "确认卸载 独显Autosleep ? (Y=卸载 N=取消) "
    if errorlevel 2 (
        echo 已取消。
        timeout /t 2 >nul
        exit /b 1
    )
)

echo [1/5] 恢复独显并恢复刷新率...
if exist "%DEST%" "%DEST%" --simulate ac >nul 2>&1
timeout /t 2 >nul

echo [2/5] 结束进程...
taskkill /F /IM AutosleepGpu.exe >nul 2>&1
timeout /t 1 >nul

echo [3/5] 删除开机自启任务...
schtasks /Delete /TN "%TASKNAME%" /F >nul 2>&1

echo [4/5] 删除程序目录...
if exist "%DESTDIR%" rd /S /Q "%DESTDIR%" >nul 2>&1

echo [5/5] 处理配置与日志...
if defined YES (
    if exist "%DATADIR%" rd /S /Q "%DATADIR%" >nul 2>&1
    echo        已删除 %DATADIR%
) else (
    choice /C YN /N /M "是否同时删除配置与日志 ? (Y=删除 N=保留) "
    if errorlevel 2 (
        echo        已保留（下次安装会沿用它记录的刷新率基准）
    ) else (
        if exist "%DATADIR%" rd /S /Q "%DATADIR%" >nul 2>&1
        echo        已删除
    )
)

echo.
echo 卸载完成：托盘图标已消失，开机不再自动运行。
echo 独显已恢复为启用状态。
echo.
if not defined YES pause
exit /b 0
