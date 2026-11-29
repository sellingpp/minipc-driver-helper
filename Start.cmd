@echo off
rem The EXE is built from src\ on first use. build-stamp.txt records which version.txt it was built from, so a newer ZIP
rem extracted over an older folder is rebuilt instead of running the old EXE against the new database.
setlocal
set "SP_DIR=%~dp0"
if not exist "%SP_DIR%SellingPointDriverHelper.exe" goto build
if not exist "%SP_DIR%version.txt" goto run
if not exist "%SP_DIR%build-stamp.txt" goto build
fc /b "%SP_DIR%version.txt" "%SP_DIR%build-stamp.txt" >nul 2>nul
if errorlevel 1 goto build
:run
start "" "%SP_DIR%SellingPointDriverHelper.exe" %*
exit /b %errorlevel%
:build
if not exist "%SP_DIR%src\DriverHelper.cs" goto nosource
if not exist "%SP_DIR%Launch.ps1" goto nosource
echo [SellingPoint] 프로그램을 준비하고 있어요. 처음 한 번만 10~30초 걸려요... (Building once, please wait)
call "%SP_DIR%Build-from-source.cmd" %*
exit /b %errorlevel%
:nosource
if exist "%SP_DIR%SellingPointDriverHelper.exe" goto run
echo.
echo  [셀링포인트 드라이버 도우미]
echo  ZIP 파일을 먼저 풀어 주세요.
echo  ZIP 파일을 오른쪽 클릭 - "압축 풀기" (모두 압축 풀기) 를 한 뒤,
echo  풀린 폴더 안의 Start.cmd 를 실행하세요.
echo.
echo  Please extract the whole ZIP first, then run Start.cmd in the extracted folder.
echo.
pause
exit /b 1
