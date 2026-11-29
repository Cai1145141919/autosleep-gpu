@echo off
chcp 936 >nul 2>nul
setlocal EnableExtensions
title 独显Autosleep 一键安装

set "SRC=%~dp0AutosleepGpu.exe"
set "DESTDIR=%ProgramFiles%\AutosleepGpu"
set "DEST=%DESTDIR%\AutosleepGpu.exe"
set "TASKNAME=AutosleepGpu"
set "SILENT="
if /I "%~1"=="/q" set "SILENT=1"

cls
echo ==========================================================
echo    独显Autosleep  一键安装
echo    电池: 禁用独显 [ 当前刷新率高于60Hz 时降到60Hz ]
echo    插电: 启用独显 [ 恢复插电基准刷新率 ]
echo ==========================================================
echo.

net session >nul 2>&1
if errorlevel 1 (
    echo [权限] 需要管理员权限，正在自动提权...
    if defined SILENT (
        powershell -NoProfile -Command "Start-Process -FilePath '%~f0' -ArgumentList '/q' -Verb RunAs"
    ) else (
        powershell -NoProfile -Command "Start-Process -FilePath '%~f0' -Verb RunAs"
    )
    exit /b
)

if not exist "%SRC%" (
    echo [错误] 未找到 AutosleepGpu.exe
    echo        请把 install.bat 与 AutosleepGpu.exe 放在同一个文件夹后重试。
    if not defined SILENT pause
    exit /b 1
)

echo [1/5] 关闭正在运行的实例...
taskkill /F /IM AutosleepGpu.exe >nul 2>&1
timeout /t 1 >nul

echo [2/5] 复制程序到 %DESTDIR%
if not exist "%DESTDIR%" md "%DESTDIR%" >nul 2>&1
copy /Y "%SRC%" "%DEST%" >nul
if errorlevel 1 (
    echo [错误] 复制失败，请确认有写入权限。
    if not defined SILENT pause
    exit /b 1
)

echo [3/5] 注册开机自启 (登录时以最高权限静默运行，不弹 UAC)...
schtasks /Create /TN "%TASKNAME%" /TR "\"%DEST%\" --startup" /SC ONLOGON /RL HIGHEST /F >nul 2>&1
if errorlevel 1 (
    echo [警告] 计划任务创建失败。之后可在托盘菜单里手动开启。
) else (
    echo        已创建计划任务: %TASKNAME%
)

echo [4/5] 启动程序...
start "" "%DEST%"
timeout /t 3 >nul

echo [5/5] 完成
echo.
echo ----------------------------------------------------------
echo  程序: %DEST%
echo  配置: %ProgramData%\AutosleepGpu\config.ini
echo  日志: %ProgramData%\AutosleepGpu\autosleep.log
echo ----------------------------------------------------------
echo  托盘图标在右下角，可能收在折叠区(点箭头展开)
echo  右键图标: 状态 / 立即应用 / 重新检测显卡 / 自启开关 / 退出
echo.
echo  注意事项:
echo   * 本工具需要管理员账户；首次运行会弹一次 UAC。
echo   * 仅适用于混合模式；独显直连(MUX)下禁用独显会导致黑屏。
echo   * 只识别到1张显卡时会弹窗提示，然后自行退出。
echo.
if not defined SILENT pause
exit /b 0
