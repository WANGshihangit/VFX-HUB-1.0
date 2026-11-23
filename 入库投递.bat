@echo off
setlocal enabledelayedexpansion
set "LIB=%~dp0VFXLibrary\entries"

if "%~1"=="" (
  echo 用法：把特效文件夹（含 .meta 的 Assets 子目录整体）直接拖到这个 bat 图标上。
  echo 拖完后打开 Unity，在 VFX Hub 窗口点「收编外部文件夹」完成入库。
  echo 注意：暂不支持 .unitypackage，请先解压成文件夹再投递。
  pause
  exit /b
)

if not exist "%LIB%" mkdir "%LIB%"

:loop
if "%~1"=="" goto done
for %%I in ("%~1") do set "SRC=%%~fI"
for %%I in ("%~1") do set "NAME=%%~nxI"

dir /a:d "!SRC!" >nul 2>&1
if errorlevel 1 (
  echo [跳过] 不是文件夹：!SRC!
  goto next
)

set "DEST=%LIB%\!NAME!"
set "N=1"
:dup
if exist "!DEST!" (
  set "DEST=%LIB%\!NAME!-!N!"
  set /a N+=1
  goto dup
)

robocopy "!SRC!" "!DEST!\files\Assets\!NAME!" /E /NFL /NDL /NJH /NJS >nul
if errorlevel 8 (
  echo [失败] 拷贝出错：!SRC!
) else (
  echo [已投递] !NAME! -^> !DEST!
)

:next
shift
goto loop

:done
echo.
echo 投递完成。打开 Unity，在 VFX Hub 窗口点「收编外部文件夹」即可生成条目。
pause
