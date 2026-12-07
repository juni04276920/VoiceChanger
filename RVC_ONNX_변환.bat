@echo off
rem 파일경로: C:\VoiceChanger\RVC_ONNX_변환.bat
rem RVC .pth → VoiceChanger 용 .onnx 일괄 변환기. .pth 파일(여러 개)이나 폴더를 이 파일 위에 끌어다 놓으면 끝.
rem  - RVC 폴더의 runtime\python.exe(PyTorch 포함)를 자동으로 찾아 Docs\export_rvc_onnx.py(자체 내장판)를 실행
rem  - 결과는 Output\Models(없으면 Models)에 저장 → 켜져 있는 앱이 바로 인식('새 AI 목소리 모델' 알림)
rem  - RVC 위치를 바꾸려면 Tools\rvc_python.txt 를 지우거나 set VC_RVC_PYTHON=경로\python.exe 후 실행
setlocal EnableExtensions DisableDelayedExpansion
for /f "tokens=2 delims=:." %%c in ('chcp') do set /a "OLDCP=%%c" 2>nul
chcp 949 >nul
title VoiceChanger - RVC 모델 변환
cd /d "%~dp0"
set "ROOT=%~dp0"
if "%ROOT:~-1%"=="\" set "ROOT=%ROOT:~0,-1%"

echo.
echo   ◆ VoiceChanger · RVC 모델 변환  (.pth → .onnx)
echo   ──────────────────────────────────────────────
echo.

set "SCRIPT=%ROOT%\Docs\export_rvc_onnx.py"
if not exist "%SCRIPT%" set "SCRIPT=%ROOT%\export_rvc_onnx.py"
if not exist "%SCRIPT%" (
    echo   [실패] Docs\export_rvc_onnx.py 가 없어요. zip 을 다시 풀어 주세요.
    goto :finish_fail
)

rem ---- 결과를 둘 곳: 앱이 실제로 읽는 Output\Models 우선 ----
set "OUTDIR=%ROOT%\Output\Models"
if not exist "%ROOT%\Output\Models\" set "OUTDIR=%ROOT%\Models"
if not exist "%OUTDIR%\" mkdir "%OUTDIR%" >nul 2>&1

rem ---- PyTorch 가 든 파이썬 찾기 ----
set "PY="
set "SAVED=%ROOT%\Tools\rvc_python.txt"
if defined VC_RVC_PYTHON if exist "%VC_RVC_PYTHON%" set "PY=%VC_RVC_PYTHON%"
if not defined PY if exist "%SAVED%" set /p PY=<"%SAVED%"
if defined PY if not exist "%PY%" set "PY="
if not defined PY call :search
if not defined PY call :ask
if not defined PY goto :finish_fail
if not exist "%ROOT%\Tools\" mkdir "%ROOT%\Tools" >nul 2>&1
> "%SAVED%" echo %PY%
echo   파이썬 : %PY%
echo   저장 위치: %OUTDIR%
echo.

if "%~1"=="" goto :prompt_inputs
call :convert %*
goto :report

:prompt_inputs
echo   변환할 .pth 파일(여러 개 가능)이나 폴더를 이 창에 끌어다 놓고 Enter 를 누르세요.
echo   (다음부터는 .pth 를 이 bat 파일 위에 바로 끌어다 놓으면 더 편해요)
echo.
set "IN="
set /p IN=  파일 : 
if not defined IN goto :finish_fail
call :convert %IN%
goto :report

rem ======================================================================
:convert
"%PY%" -I -X utf8 "%SCRIPT%" %* --out-dir "%OUTDIR%"
set "RC=%ERRORLEVEL%"
if not "%RC%"=="3" exit /b 0
echo.
echo   격리 모드에서 PyTorch 를 못 찾아 일반 모드로 한 번 더 시도해요...
"%PY%" -X utf8 "%SCRIPT%" %* --out-dir "%OUTDIR%"
set "RC=%ERRORLEVEL%"
exit /b 0

:report
echo.
if "%RC%"=="0" goto :finish_ok
if "%RC%"=="3" (
    del /q "%SAVED%" >nul 2>&1
    echo   [실패] 고른 파이썬에 PyTorch 가 없어요. RVC 압축을 푼 폴더를 다시 골라 주세요.
    goto :finish_fail
)
if "%RC%"=="1" (
    echo   [안내] 일부 파일만 변환됐어요. 위의 [실패] 줄에 이유가 적혀 있어요.
    echo          출처를 믿을 수 있는 파일이 '안전 모드' 때문에 실패했다면 앱의 [모델 추가]를 쓰세요(한 번 더 물어봐요).
    goto :finish
)
echo   [실패] 변환하지 못했어요. 위의 메시지를 확인해 주세요.
goto :finish_fail

:finish_ok
echo   ● 변환 완료! 앱이 켜져 있으면 곧 '새 AI 목소리 모델' 알림이 떠요 → [바로 써 보기]
echo     (RVC 모델은 Models\Encoders\contentvec.onnx 가 함께 있어야 해요)
goto :finish

:finish_fail
echo.
echo   도움말: 앱 안에서도 목소리 화면 [모델 추가] 또는 Ctrl+K 'RVC 모델 변환' 으로 똑같이 할 수 있어요.

:finish
echo.
pause
if defined OLDCP chcp %OLDCP% >nul
endlocal
exit /b 0

rem ======================================================================
:search
rem 드라이브 루트·다운로드·바탕화면·문서에서 이름에 RVC/Retrieval 이 들어간 폴더(와 그 한 단계 아래)의 runtime\python.exe
for %%D in (C D E F G) do if not defined PY if exist "%%D:\" call :scanroot "%%D:"
if not defined PY call :scanroot "%USERPROFILE%\Downloads"
if not defined PY call :scanroot "%USERPROFILE%\Desktop"
if not defined PY call :scanroot "%USERPROFILE%\Documents"
if not defined PY call :scanroot "%USERPROFILE%"
if defined PY echo   RVC 폴더를 찾았어요.
exit /b 0

:scanroot
if defined PY exit /b 0
for /d %%R in ("%~1\*RVC*" "%~1\*Retrieval*") do (
    if not defined PY if exist "%%~fR\runtime\python.exe" set "PY=%%~fR\runtime\python.exe"
    if not defined PY for /d %%S in ("%%~fR\*") do (
        if not defined PY if exist "%%~fS\runtime\python.exe" set "PY=%%~fS\runtime\python.exe"
    )
)
exit /b 0

:ask
echo   RVC 폴더를 자동으로 찾지 못했어요.
echo   RVC 압축을 푼 폴더(go-web.bat 과 runtime 폴더가 있는 곳)를 이 창에 끌어다 놓고 Enter 를 누르세요.
echo   (그냥 Enter = 취소)
echo.
set "IN="
set /p IN=  RVC 폴더 : 
if not defined IN exit /b 0
set IN=%IN:"=%
if exist "%IN%\runtime\python.exe" set "PY=%IN%\runtime\python.exe"
if not defined PY if exist "%IN%\python.exe" set "PY=%IN%\python.exe"
if not defined PY if /i "%IN:~-10%"=="python.exe" if exist "%IN%" set "PY=%IN%"
if not defined PY for /d %%S in ("%IN%\*") do if not defined PY if exist "%%~fS\runtime\python.exe" set "PY=%%~fS\runtime\python.exe"
if not defined PY echo   [실패] 그 폴더에서 python.exe 를 찾지 못했어요.
exit /b 0
