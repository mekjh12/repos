@echo off
chcp 65001 >nul
cd /d "%~dp0"
if not exist csgl3d\csgl3d.sln (
  echo 저장소의 맨 위 폴더에서 실행해야 합니다.
  pause
  exit /b 1
)
echo 안 쓰는 파일 367개를 지웁니다. git 기록에는 남아 있어 되살릴 수 있습니다.
pause
rem 고친 파일이 섞여 있으면 하나도 지우기 전에 멈춘다
git rm -q -n --ignore-unmatch --pathspec-from-file=remove_unused.txt >nul
if errorlevel 1 goto fail
git rm -q --ignore-unmatch --pathspec-from-file=remove_unused.txt
if errorlevel 1 goto fail
echo 다 지웠습니다.
pause
del remove_unused.txt
del "%~f0"
exit /b
:fail
echo 지우지 못했습니다. 위의 메시지를 확인하세요. 아무것도 지우지 않았거나 일부만 지웠습니다.
pause
exit /b 1
