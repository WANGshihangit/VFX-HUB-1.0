@echo off
setlocal DisableDelayedExpansion
set "LIB=%~dp0VFXLibrary\entries"
set "QUEUE=%~dp0VFXLibrary\incoming\staged"
setlocal EnableDelayedExpansion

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
if /I "%~x1"==".unitypackage" goto queuePackage
for %%I in ("%~1") do set "SRC=%%~fI"
for %%I in ("%~1") do set "NAME=%%~nxI"

dir /a:d "!SRC!" >nul 2>&1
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

robocopy "!SRC!" "!DEST!\files\Assets\!NAME!" /E /NFL /NDL /NJH /NJS >nul
if errorlevel 8 (
  echo [失败] 拷贝出错：!SRC!
) else (
  echo [已投递] !NAME! -^> !DEST!
)

goto next

:queuePackage
setlocal DisableDelayedExpansion
if not exist "%QUEUE%\" mkdir "%QUEUE%"
if not exist "%QUEUE%\" goto packageFailed

:reservePackage
set "JOB=%QUEUE%\%RANDOM%-%RANDOM%-%RANDOM%"
if exist "%JOB%\" goto reservePackage
mkdir "%JOB%" 2>nul
if errorlevel 1 goto packageFailed
copy /Y "%~f1" "%JOB%\%~nx1" >nul
if errorlevel 1 goto packageFailed
> "%JOB%\.vfxhub-copy" echo VFXHub package copy 1
if errorlevel 1 goto packageFailed
echo [已投递] "%~nx1" -^> VFXLibrary\incoming\staged
endlocal
goto next

:packageFailed
echo [失败] 拷贝出错："%~f1"
endlocal
goto next

:next
shift
goto loop

:done
echo.
echo 投递完成。打开 Unity，在 VFX Hub 窗口点「收编外部文件夹」或「解包unitypackage入库」即可生成条目。
pause
