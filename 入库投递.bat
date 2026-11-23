@echo off
setlocal enabledelayedexpansion
set "LIB=%~dp0VFXLibrary\entries"
set "INCOMING=%~dp0VFXLibrary\incoming"

if "%~1"=="" (
  echo 用法一：把特效文件夹（含 .meta 的 Assets 子目录整体）直接拖到这个 bat 图标上。
  echo 用法二：把 .unitypackage 文件直接拖到这个 bat 图标上（不用解压）。
  echo 拖完后打开 Unity，在 VFX Hub 窗口点「收编外部文件夹」或「解包unitypackage入库」完成入库。
  pause
  exit /b
)

if not exist "%LIB%" mkdir "%LIB%"

:loop
if "%~1"=="" goto done
for %%I in ("%~1") do set "SRC=%%~fI"
for %%I in ("%~1") do set "NAME=%%~nxI"
for %%I in ("%~1") do set "EXT=%%~xI"

if /I "!EXT!"==".unitypackage" (
  if not exist "%INCOMING%" mkdir "%INCOMING%"
  copy /Y "!SRC!" "%INCOMING%\" >/dev/null
  if errorlevel 1 (
    echo [失败] 拷贝出错：!SRC!
  ) else (
    echo [已投递] !NAME! -^> VFXLibrary\incoming
  )
  goto next
)

dir /a:d "!SRC!" >/dev/null 2>&1
if errorlevel 1 (
  echo [跳过] 既不是文件夹也不是 .unitypackage：!SRC!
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

robocopy "!SRC!" "!DEST!\files\Assets\!NAME!" /E /NFL /NDL /NJH /NJS >/dev/null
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
echo 投递完成。打开 Unity，在 VFX Hub 窗口点「收编外部文件夹」或「解包unitypackage入库」即可生成条目。
pause
