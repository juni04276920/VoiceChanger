@echo off
rem 파일경로: C:\VoiceChanger\build.bat
rem VoiceChanger Suite 빌드: Release / win-x64 / 단일 파일(self-contained) → Output\VoiceChanger.exe (+ Docs, Plugins, Models, Presets, Tools)
rem 옵션: --nopause  끝나면 창 자동 닫힘 / --verbose  dotnet 전체 출력 표시 / --run  빌드 후 바로 실행    색상 끄기: set NO_COLOR=1
setlocal EnableExtensions EnableDelayedExpansion
cd /d "%~dp0"
for /f "tokens=2 delims=:." %%c in ('chcp') do set /a "OLDCP=%%c" 2>nul
chcp 949 >nul
title VoiceChanger Suite - 빌드
call :init_ui

set "ROOT=%CD%"
set "SELF=%~nx0"
rem 버전은 VoiceChanger.csproj 의 Version 항목에서 읽는다(화면 첫 줄의 버전으로 새 파일이 제대로 들어왔는지 바로 확인)
set "APPVER=4.5.1"
if exist "VoiceChanger.csproj" for /f "tokens=3 delims=<>" %%v in ('findstr /l /c:"<Version>" "VoiceChanger.csproj"') do set "APPVER=%%v"
rem dotnet/컴파일러 메시지를 영어(ASCII)로 고정 - 로그 파일 인코딩이 깨지지 않고 오류 검색이 쉬움(이 창에서만 적용)
set "DOTNET_CLI_UI_LANGUAGE=en-US"
set "VSLANG=1033"
set "DOTNET_NOLOGO=1"
set "PROJECT=VoiceChanger.csproj"
set "CONFIG=Release"
set "RID=win-x64"
set "PUBDIR=%ROOT%\bin\publish\%RID%"
set "OUTDIR=%ROOT%\Output"
set "LOG=%ROOT%\Logs\build_last.log"
set "NOPAUSE="
set "VERBOSE="
set "RUNAFTER="
set "PROMPTED="
for %%a in (%*) do (
    if /i "%%~a"=="--nopause" set "NOPAUSE=1"
    if /i "%%~a"=="--verbose" set "VERBOSE=1"
    if /i "%%~a"=="--run" set "RUNAFTER=1"
)
set /a "WARNS=0"
if not exist "Logs\" mkdir "Logs" >nul 2>&1
> "%LOG%" echo VoiceChanger build log - %date% %time%
call :clock TSTART

call :banner "빌드"
echo     %DIM%!CONFIG! · !RID! · 단일 파일 실행형 · !ROOT!%RST%

rem 압축 파일 안에서 바로 실행 / 한 단계 안쪽 폴더에 풀린 경우를 먼저 잡아낸다
call :zip_check
if errorlevel 1 goto :fail

rem ==================== 1. 사전 점검 ====================
call :step 1 4 "사전 점검"
where dotnet >nul 2>&1
if errorlevel 1 (
    call :bad "dotnet 을 찾을 수 없습니다 - setup.bat 을 먼저 실행하세요"
    goto :fail
)
set "SDKVER="
set /a "SDKMAJOR=0"
for /f "delims=" %%v in ('dotnet --version 2^>nul') do set "SDKVER=%%v"
for /f "delims=." %%m in ("!SDKVER!") do set /a "SDKMAJOR=%%m" 2>nul
if !SDKMAJOR! lss 10 (
    call :bad ".NET 10 SDK 이상이 필요합니다 - 현재 '!SDKVER!' - setup.bat 을 실행하세요"
    goto :fail
)
call :ok ".NET SDK !SDKVER!"
if not exist "%PROJECT%" (
    call :bad "!PROJECT! 를 찾을 수 없습니다 - 압축을 푼 폴더에서 실행하세요"
    goto :fail
)
call :ok "프로젝트 !PROJECT!"
rem 이전 버전 위에 덮어쓴 경우 남은 소스 파일 정리(setup.bat 을 건너뛰었을 때 대비)
call :layout_check
call :stale_check
tasklist /fi "imagename eq VoiceChanger.exe" 2>nul | find /i "VoiceChanger.exe" >nul
if not errorlevel 1 (
    taskkill /im VoiceChanger.exe /f >nul 2>&1
    timeout /t 1 /nobreak >nul
    call :info "실행 중이던 VoiceChanger 를 닫았습니다 - exe 덮어쓰기용"
)

rem ==================== 2. 이전 빌드 정리 ====================
call :step 2 4 "이전 빌드 정리"
if exist "%PUBDIR%\" rmdir /s /q "%PUBDIR%" >nul 2>&1
if exist "%PUBDIR%\" (
    call :warn "bin\publish 를 지우지 못했습니다 - 사용 중인 파일이 있어도 덮어쓰며 계속합니다"
) else (
    call :ok "bin\publish 정리 완료"
)

rem ==================== 3. 복원 · 컴파일 · 패키징 ====================
call :step 3 4 "패키지 복원 · 컴파일 · 단일 파일 패키징"
call :info "처음 빌드는 패키지 다운로드 때문에 1~3분 걸릴 수 있어요"
set PUBARGS="%PROJECT%" -c %CONFIG% -r %RID% --self-contained true -nologo -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:PublishReadyToRun=false -p:PublishTrimmed=false -p:DebugType=None -p:DebugSymbols=false -o "%PUBDIR%"
call :clock T0
if defined VERBOSE (
    echo.
    dotnet publish %PUBARGS% -fl "-flp:LogFile=%LOG%;Verbosity=minimal;Append;NoSummary"
) else (
    dotnet publish %PUBARGS% -v minimal -clp:NoSummary >> "%LOG%" 2>&1
)
set "RC=!errorlevel!"
call :clock T1
call :elapsed T0 T1 EL
if not "!RC!"=="0" (
    call :bad "빌드 실패 !EL!"
    call :show_log_errors
    call :dup_hint
    goto :fail
)
if not exist "%PUBDIR%\VoiceChanger.exe" (
    call :bad "VoiceChanger.exe 가 만들어지지 않았습니다"
    goto :fail
)
call :count_log_warnings
call :ok "컴파일 · 패키징 완료 !EL!"
if !LOGWARN! gtr 0 call :info "참고용 컴파일 경고 !LOGWARN!건 - 동작에는 영향 없음 - Logs\build_last.log"

rem ==================== 4. Output 구성 ====================
call :step 4 4 "Output 폴더 구성"
for %%d in (Docs Modules Config Logs Presets Plugins Models Models\Encoders Models\F0 Models\Denoise Models\Whisper Sounds Sounds\Cache Sounds\Extracted Scripts Tools Recordings Exports) do (
    if not exist "%OUTDIR%\%%d\" mkdir "%OUTDIR%\%%d" >nul 2>&1
)

copy /y "%PUBDIR%\VoiceChanger.exe" "%OUTDIR%\VoiceChanger.exe" >nul 2>&1
if errorlevel 1 (
    call :bad "VoiceChanger.exe 복사 실패 - 프로그램이 실행 중인지, 백신이 막고 있는지 확인하세요"
    goto :fail
)
set "EXESIZE=0"
for %%f in ("%OUTDIR%\VoiceChanger.exe") do set "EXESIZE=%%~zf"
set /a "EXEMB=EXESIZE/1048576, EXEMB10=(EXESIZE %% 1048576)*10/1048576"
call :ok "실행 파일   VoiceChanger.exe - !EXEMB!.!EXEMB10! MB"

rem 오프라인 사용설명서 - 항상 최신으로
if exist "Docs\*" (
    xcopy "Docs\*" "%OUTDIR%\Docs\" /e /i /y /q >nul 2>&1
    call :ok "사용설명서  Docs\사용설명서.html"
)

rem 플러그인(*.cs / *.dll)과 외부 모듈 DLL
set /a "NPLUG=0"
for %%p in ("Plugins\*.cs" "Plugins\*.dll") do (
    copy /y "%%~fp" "%OUTDIR%\Plugins\" >nul 2>&1 && set /a "NPLUG+=1"
)
for %%p in ("Modules\*.dll") do (
    copy /y "%%~fp" "%OUTDIR%\Modules\" >nul 2>&1 && set /a "NPLUG+=1"
)
call :ok "플러그인    !NPLUG!개"

rem AI 모델(*.onnx, *.voice.json) - 더 새로운 파일만
if exist "Models\" xcopy "Models\*" "%OUTDIR%\Models\" /e /i /y /d /q >nul 2>&1
set /a "NMODEL=0"
for /r "%OUTDIR%\Models" %%m in (*.onnx) do set /a "NMODEL+=1"
if !NMODEL! gtr 0 (
    call :ok "AI 모델     !NMODEL!개"
) else (
    call :info "AI 모델 없음 - 선택 사항이며 DSP 효과는 모두 동작합니다"
)

rem 사용자 프리셋 - Output 쪽에 없는 것만(사용자 수정 보존)
set /a "NPRESET=0"
for %%p in ("Presets\*.json") do (
    if not exist "%OUTDIR%\Presets\%%~nxp" (
        copy /y "%%~fp" "%OUTDIR%\Presets\" >nul 2>&1 && set /a "NPRESET+=1"
    )
)
if !NPRESET! gtr 0 call :ok "프리셋      새로 복사 !NPRESET!개"

rem 외부 도구(yt-dlp / ffmpeg / whisper) - 미리 받아 둔 경우만(없으면 앱이 첫 사용 때 자동 다운로드)
if exist "Tools\*" xcopy "Tools\*" "%OUTDIR%\Tools\" /e /i /y /d /q >nul 2>&1

rem TTS 매크로 - Output 쪽에 없을 때만
if exist "Scripts\macros.json" if not exist "%OUTDIR%\Scripts\macros.json" copy /y "Scripts\macros.json" "%OUTDIR%\Scripts\" >nul 2>&1

if exist "%OUTDIR%\Config\settings.json" (
    call :info "기존 설정 보존 - Output\Config 는 건드리지 않았습니다"
) else (
    call :info "설정 파일은 첫 실행 때 자동으로 만들어집니다"
)

call :write_readme

rem ==================== 요약 ====================
call :clock TEND
call :elapsed TSTART TEND TOTAL
echo.
echo  %GRN%━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━%RST%
echo  %GRN%%BLD%  ● 빌드 성공%RST%  %BLD%v!APPVER!%RST%  %DIM%!TOTAL!%RST%
echo  %GRN%━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━%RST%
echo.
echo     %BLD%실행 파일%RST%   !OUTDIR!\VoiceChanger.exe
echo     %BLD%설명서%RST%      !OUTDIR!\Docs\사용설명서.html
echo     %BLD%빌드 기록%RST%   Logs\build_last.log
echo.
echo     %DIM%Output 폴더는 통째로 다른 곳에 옮겨도 됩니다. 처음 실행하면 설정 마법사가 열려요.%RST%
echo.

if defined RUNAFTER goto :launch
if defined NOPAUSE goto :end
set "PROMPTED=1"
choice /c YN /n /t 15 /d N /m "    지금 실행해 볼까요? [Y/N] (15초 후 자동 N): "
if errorlevel 2 goto :end

:launch
start "" "%OUTDIR%\VoiceChanger.exe"
call :ok "VoiceChanger 를 실행했습니다"
goto :end

rem =====================================================================
rem  공용 서브루틴
rem =====================================================================

:fail
echo.
echo  %RED%━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━%RST%
echo  %RED%%BLD%  ■ 빌드 실패%RST%
echo  %RED%━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━%RST%
echo.
echo     %DIM%· 위 빨간 줄의 파일 이름과 줄 번호에서 문제가 난 곳을 확인하세요%RST%
echo     %DIM%· 전체 기록: Logs\build_last.log  (AI 에게 보여 주면 원인을 찾아 줘요)%RST%
echo     %DIM%· 자세히 보며 다시 빌드: build.bat --verbose%RST%
echo     %DIM%· 패키지 오류라면 setup.bat 을 먼저 실행하세요%RST%
echo.
set "PROMPTED="
call :finish
exit /b 1

:end
call :finish
exit /b 0

:finish
if not defined NOPAUSE if not defined PROMPTED (
    <nul set /p "=    아무 키나 누르면 창이 닫힙니다 . . ."
    pause >nul
    echo.
)
if defined OLDCP chcp !OLDCP! >nul
exit /b 0

:write_readme
> "%OUTDIR%\README.txt" (
    echo VoiceChanger Suite v!APPVER!
    echo ==================================================
    echo.
    echo  실행          VoiceChanger.exe   ^(처음 실행하면 설정 마법사가 열립니다^)
    echo  설명서        Docs\사용설명서.html   ^(앱 안에서는 F1^)
    echo  진단          VoiceChanger.exe --diag   ^(결과: Logs\diagnostics_*.txt, 종료 코드 0=정상 1=문제^)
    echo.
    echo  연결 규칙     송출 출력 = CABLE Input  /  디스코드·게임 마이크 = CABLE Output  /  모든 장치 48000Hz
    echo  창 닫기       트레이로 숨김 - 엔진·단축키·HUD·리모컨은 계속 동작 ^(트레이 오른쪽 클릭 → 완전 종료^)
    echo  화면 초기화   앱 창에서 Ctrl+Shift+R  /  어디서든 Ctrl+Alt+Shift+R  /  트레이 메뉴 → UI 긴급 초기화
    echo  리모컨        설정 → 웹 리모컨 → QR 촬영 ^(같은 Wi-Fi^)
    echo.
    echo  폴더
    echo    Config\       settings.json ^(오디오^), ui.json ^(창·HUD·리모컨^), theme.json ^(테마, 실행 중 수정 즉시 반영^)
    echo    Presets\      목소리 프리셋 ^(_current.json = 자동 저장^)
    echo    Models\       AI 모델 *.onnx, Encoders\ F0\ Denoise\ Whisper\
    echo    Plugins\      사용자 효과 블록 *.cs / *.dll     Modules\  오디오 모듈 DLL
    echo    Sounds\       soundboard.json, Extracted\ ^(유튜브 추출^), Cache\
    echo    Scripts\      macros.json ^(TTS 매크로^)
    echo    Tools\        yt-dlp, ffmpeg, whisper ^(자동 다운로드^)
    echo    Recordings\   30초 리플레이 WAV        Exports\  일괄 변환 결과
    echo    Logs\         실행 기록·진단·오류 리포트
    echo    obs_subtitle.txt   OBS 텍스트 소스용 실시간 자막
)
exit /b 0

:init_ui
set "RST=" & set "BLD=" & set "DIM=" & set "RED=" & set "GRN=" & set "YEL=" & set "CYN=" & set "MAG="
if defined NO_COLOR exit /b 0
ver | findstr /r /c:" 10\.0\." >nul || exit /b 0
set "ESC="
for /f %%e in ('echo prompt $E^| cmd') do set "ESC=%%e"
if not defined ESC exit /b 0
set "RST=!ESC![0m"
set "BLD=!ESC![1m"
set "DIM=!ESC![90m"
set "RED=!ESC![91m"
set "GRN=!ESC![92m"
set "YEL=!ESC![93m"
set "CYN=!ESC![96m"
set "MAG=!ESC![95m"
exit /b 0

:banner
echo.
echo  %MAG%━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━%RST%
echo  %BLD%  ◆ VoiceChanger Suite%RST%  %DIM%·%RST%  %~1   %DIM%v!APPVER!%RST%
echo  %MAG%━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━%RST%
exit /b 0

:step
echo.
echo  %CYN%%BLD%[%~1/%~2]%RST% %BLD%%~3%RST%
>> "%LOG%" echo.
>> "%LOG%" echo ==== [%~1/%~2] %~3 ====
exit /b 0

:ok
set "_m=%~1"
echo     %GRN%●%RST% !_m!
>> "%LOG%" echo [OK] !_m!
exit /b 0

:warn
set "_m=%~1"
set /a "WARNS+=1"
echo     %YEL%▲%RST% %YEL%!_m!%RST%
>> "%LOG%" echo [WARN] !_m!
exit /b 0

:bad
set "_m=%~1"
echo     %RED%■%RST% %RED%!_m!%RST%
>> "%LOG%" echo [FAIL] !_m!
exit /b 0

:info
set "_m=%~1"
echo       %DIM%!_m!%RST%
exit /b 0

:clock
set "%~1="
set "_t=%time: =0%"
for /f "tokens=1-4 delims=:.," %%a in ("!_t!") do set /a "%~1=(((1%%a-100)*60+(1%%b-100))*60+(1%%c-100))*100+(1%%d-100)" 2>nul
exit /b 0

:elapsed
set "%~3="
if not defined %~1 exit /b 0
if not defined %~2 exit /b 0
set /a "_e=!%~2!-!%~1!"
if !_e! lss 0 set /a "_e+=8640000"
set /a "_s=_e/100, _d=(_e %% 100)/10, _min=_s/60, _sec=_s %% 60"
if !_min! gtr 0 (
    set "%~3=· !_min!분 !_sec!초"
) else (
    set "%~3=· !_s!.!_d!초"
)
exit /b 0

:count_log_warnings
set "LOGWARN=0"
for /f %%c in ('findstr /i /c:" warning " "%LOG%" 2^>nul ^| find /c /v ""') do set "LOGWARN=%%c"
exit /b 0

:show_log_errors
set /a "_n=0"
for /f "usebackq delims=" %%l in (`findstr /i /c:" error " "%LOG%" 2^>nul`) do (
    set /a "_n+=1"
    if !_n! leq 12 (
        set "_l=%%l"
        set "_l=!_l:%ROOT%\=!"
        echo       %RED%│%RST% !_l!
    )
)
if !_n! gtr 12 (
    set /a "_more=_n-12"
    echo       %DIM%… 외 !_more!건 - Logs\build_last.log%RST%
)
if !_n! equ 0 echo       %DIM%오류 줄을 찾지 못했습니다 - Logs\build_last.log 를 열어 확인하세요%RST%
exit /b 0

:dup_hint
rem 같은 이름 중복 정의(CS0101 등) = 이전 버전 파일이 섞였을 때의 전형적인 증상
findstr /c:"error CS0101" /c:"error CS0111" /c:"error CS0260" /c:"error CS0579" /c:"error CS0102" "%LOG%" >nul 2>&1
if errorlevel 1 exit /b 0
echo.
call :info "같은 이름이 두 번 정의됐다는 오류예요 - 이전 버전 파일이 섞였을 가능성이 큽니다"
call :info "해결: 기존 폴더 이름 뒤에 _old 를 붙이고 같은 자리에 새 zip 을 푼 뒤 setup.bat → build.bat"
call :info "     (setup.bat 이 이전 폴더의 AI 모델·프리셋·사운드·설정을 가져올지 물어봐요)"
exit /b 0

:zip_check
rem 프로젝트 파일이 없을 때 원인별 안내: 압축 파일 안에서 실행 / 한 단계 안쪽 폴더에 풀림 / 그 밖
if exist "%ROOT%\VoiceChanger.csproj" exit /b 0
set "_p=!ROOT:\Temp\=!"
if not "!_p!"=="!ROOT!" (
    call :bad "압축 파일 안에서 바로 실행한 것 같습니다 - 이 상태로는 진행할 수 없어요"
    call :info "zip 파일을 마우스 오른쪽 → '압축 풀기'로 먼저 푼 뒤, 풀린 폴더 안의 !SELF! 을 실행하세요"
    exit /b 1
)
set "_n="
for /d %%d in ("%ROOT%\*") do if not defined _n if exist "%%~fd\VoiceChanger.csproj" set "_n=%%~nxd"
if defined _n (
    call :bad "이 폴더가 아니라 안쪽 '!_n!' 폴더에 프로젝트가 있습니다"
    call :info "'!_n!' 폴더로 들어가서 그 안의 !SELF! 을 실행하세요"
    exit /b 1
)
call :bad "VoiceChanger.csproj 를 찾을 수 없습니다 - 압축을 푼 폴더 안에서 !SELF! 을 실행하세요"
exit /b 1

:layout_check
rem 폴더 구성 점검(업데이트 안전장치)
rem  1) 안쪽 폴더에 프로젝트 사본(*.csproj)이 또 있으면 알려 준다 - 빌드에서는 VoiceChanger.csproj 가 자동으로 뺀다
rem  2) source-manifest.txt(이 버전의 소스 목록)에 없는 *.cs / *.xaml 을 Backup\old_날짜\ 로 옮긴다
rem     - 이전 버전 위에 덮어써서 남은 파일이 같은 이름을 두 번 정의해 빌드가 깨지는 것을 막음
rem     - 데이터 폴더(Plugins·Models·Output 등)는 건드리지 않음. 끄려면 set VC_NO_CLEANUP=1 후 실행
set /a "LAYOUT_MOVED=0, LAYOUT_NESTED=0"
set "LEGDIR="
set "LEGREL="
set "MOVEDLIST="
set "NESTLIST="
set "LAYOUT_SKIP=Output Logs Plugins Models Presets Sounds Scripts Tools Recordings Exports Backup bin obj .vs .git .idea"
for /d %%d in ("%ROOT%\*") do (
    set "_skip="
    for %%x in (%LAYOUT_SKIP%) do if /i "%%~nxd"=="%%x" set "_skip=1"
    if not defined _skip (
        dir /s /b /a-d "%%~fd\*.csproj" >nul 2>&1
        if not errorlevel 1 (
            set "_n=%%~nxd"
            set "NEST[!_n: =?!]=1"
            set /a "LAYOUT_NESTED+=1"
            if defined NESTLIST (set "NESTLIST=!NESTLIST!, %%~nxd") else set "NESTLIST=%%~nxd"
        )
    )
)
if defined VC_NO_CLEANUP goto :layout_report
if not exist "%ROOT%\source-manifest.txt" goto :layout_report
for /f "usebackq eol=# delims=" %%l in ("%ROOT%\source-manifest.txt") do (
    set "_l=%%l"
    set "MF[!_l: =?!]=1"
)
for /f "delims=" %%f in ('dir /s /b /a-d "%ROOT%\*.cs" "%ROOT%\*.xaml" 2^>nul') do (
    set "_ok="
    if /i "%%~xf"==".cs" set "_ok=1"
    if /i "%%~xf"==".xaml" set "_ok=1"
    if defined _ok (
        set "_f=%%f"
        set "_r=!_f:%ROOT%\=!"
        set "_seg="
        for /f "delims=\" %%s in ("!_r!") do set "_seg=%%s"
        set "_k=!_seg: =?!"
        set "_skip="
        if /i not "!_seg!"=="!_r!" (
            for %%x in (%LAYOUT_SKIP%) do if /i "!_seg!"=="%%x" set "_skip=1"
            if defined NEST[!_k!] set "_skip=1"
        )
        if not defined _skip (
            set "_k=!_r: =?!"
            if not defined MF[!_k!] call :move_legacy "%%f"
        )
    )
)

:layout_report
if !LAYOUT_MOVED! gtr 0 (
    call :ok "이전 버전에서 남은 파일 !LAYOUT_MOVED!개 정리 → !LEGREL!"
    call :info "!MOVEDLIST!"
    if !LAYOUT_MOVED! gtr 6 (
        set /a "_more=LAYOUT_MOVED-6"
        call :info "… 외 !_more!개"
    )
    call :info "새 버전과 이름이 겹쳐 빌드가 깨지지 않도록 옮겼어요. 필요하면 그 폴더에서 되찾을 수 있습니다"
    if exist "%ROOT%\obj\" rmdir /s /q "%ROOT%\obj" >nul 2>&1
)
if !LAYOUT_NESTED! gtr 0 (
    call :warn "안쪽 폴더에 프로젝트 사본이 또 있습니다 - !NESTLIST!"
    call :info "압축이 한 단계 안쪽에 풀린 흔적이에요. 빌드에서는 자동으로 빼니 그대로 둬도 되고, 필요 없으면 지워도 됩니다"
)
exit /b 0

:stale_check
rem 예전 버전 파일이 남아 있으면 NU1510 / WFO0003 / IL3000 경고가 다시 난다 - 빌드 전에 원인과 해결을 알려 준다
rem  NU1510 : 예전 csproj 의 ProtectedData 패키지 참조(.NET 10 에 이미 포함)
rem  WFO0003: 예전 app.manifest 의 dpiAware 설정(새 버전은 Program.Main 에서 API 로 설정)
rem  IL3000 : 예전 PluginLoader.cs 의 Assembly.Location 사용(단일 파일 exe 에서는 빈 문자열)
set "STALE="
findstr /i /c:"Cryptography.ProtectedData" "%ROOT%\VoiceChanger.csproj" >nul 2>&1
if not errorlevel 1 (
    call :warn "예전 VoiceChanger.csproj 가 남아 있습니다 - NU1510 경고의 원인(필요 없는 ProtectedData 패키지 참조)"
    set "STALE=1"
)
if exist "%ROOT%\app.manifest" (
    findstr /i /c:"dpiAware" "%ROOT%\app.manifest" >nul 2>&1
    if not errorlevel 1 (
        call :warn "예전 app.manifest 가 남아 있습니다 - WFO0003 경고의 원인(매니페스트 DPI 설정)"
        set "STALE=1"
    )
)
if exist "%ROOT%\Core\Effects\PluginLoader.cs" (
    findstr /c:"CreateFromFile" "%ROOT%\Core\Effects\PluginLoader.cs" >nul 2>&1
    if not errorlevel 1 (
        call :warn "예전 PluginLoader.cs 가 남아 있습니다 - IL3000 경고의 원인(Assembly.Location 사용)"
        set "STALE=1"
    )
)
if defined STALE (
    call :info "새 zip 의 같은 이름 파일로 덮어쓰면 사라집니다 - README_먼저읽기.txt 의 [5] 참고"
    call :info "가장 확실한 방법: 기존 폴더 이름 뒤에 _old 를 붙이고 같은 자리에 새 zip 을 푼 뒤 setup.bat 실행"
)
exit /b 0

:move_legacy
set "_src=%~1"
set "_rel=!_src:%ROOT%\=!"
if not defined LEGDIR call :make_legacy_dir
set "_dst=!LEGDIR!\!_rel!"
for %%p in ("!_dst!") do if not exist "%%~dpp" mkdir "%%~dpp" >nul 2>&1
move /y "!_src!" "!_dst!" >nul 2>&1
if exist "!_src!" (
    call :warn "옮기지 못한 이전 버전 파일 - !_rel!"
    exit /b 0
)
set /a "LAYOUT_MOVED+=1"
if !LAYOUT_MOVED! leq 6 (
    if defined MOVEDLIST (set "MOVEDLIST=!MOVEDLIST! · !_rel!") else set "MOVEDLIST=!_rel!"
)
>> "%LOG%" echo moved legacy: !_rel! → !LEGREL!
exit /b 0

:make_legacy_dir
set "_stamp="
for /f "delims=" %%t in ('powershell -NoProfile -Command "Get-Date -Format yyyyMMdd_HHmmss" 2^>nul') do set "_stamp=%%t"
if not defined _stamp set "_stamp=!RANDOM!!RANDOM!"
set "LEGREL=Backup\old_!_stamp!"
set "LEGDIR=%ROOT%\!LEGREL!"
mkdir "!LEGDIR!" >nul 2>&1
exit /b 0
