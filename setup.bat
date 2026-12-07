@echo off
rem 파일경로: C:\VoiceChanger\setup.bat
rem VoiceChanger Suite 환경 설정: .NET 10 SDK 확인/설치 - 작업 폴더 - 패키지 복원 - 오디오/가상 케이블 - 리모컨 방화벽 - 48kHz 안내
rem 옵션: --nopause (끝나면 창 자동 닫힘)    색상 끄기: set NO_COLOR=1 후 실행
setlocal EnableExtensions EnableDelayedExpansion
cd /d "%~dp0"
for /f "tokens=2 delims=:." %%c in ('chcp') do set /a "OLDCP=%%c" 2>nul
chcp 949 >nul
title VoiceChanger Suite - 환경 설정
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
set "NOPAUSE="
if /i "%~1"=="--nopause" set "NOPAUSE=1"
if not exist "Logs\" mkdir "Logs" >nul 2>&1
set "LOG=%ROOT%\Logs\setup_last.log"
> "%LOG%" echo VoiceChanger setup log - %date% %time%
set /a "WARNS=0"
call :clock TSTART

call :banner "환경 설정"
echo     %DIM%위치  !ROOT!%RST%
echo     %DIM%로그  Logs\setup_last.log%RST%

rem 압축 파일 안에서 바로 실행 / 한 단계 안쪽 폴더에 풀린 경우를 먼저 잡아낸다
call :zip_check
if errorlevel 1 goto :fail

rem ==================== 1. .NET 10 SDK ====================
call :step 1 6 ".NET 10 SDK"
set "HAS_SDK10="
set "SDKVER="
where dotnet >nul 2>&1
if not errorlevel 1 (
    for /f "tokens=1" %%v in ('dotnet --list-sdks 2^>nul') do (
        set "VER=%%v"
        set /a "MAJOR=0"
        for /f "delims=." %%m in ("%%v") do set /a "MAJOR=%%m" 2>nul
        if !MAJOR! geq 10 (
            set "HAS_SDK10=1"
            set "SDKVER=%%v"
        )
    )
)
if defined HAS_SDK10 (
    call :ok ".NET SDK !SDKVER! 설치되어 있음"
    goto :step2
)

call :warn ".NET 10 SDK 가 없습니다"
where winget >nul 2>&1
if errorlevel 1 (
    call :bad "winget 을 사용할 수 없어 자동 설치가 불가능합니다"
    call :info "직접 설치: https://dotnet.microsoft.com/download/dotnet/10.0  - 설치 후 setup.bat 다시 실행"
    goto :fail
)
call :info "winget 으로 설치합니다 - Microsoft.DotNet.SDK.10  (관리자 확인 창이 뜨면 '예')"
echo.
winget install --id Microsoft.DotNet.SDK.10 -e --accept-source-agreements --accept-package-agreements
if errorlevel 1 (
    echo.
    call :bad "winget 설치에 실패했습니다"
    call :info "직접 설치: https://dotnet.microsoft.com/download/dotnet/10.0"
    goto :fail
)
echo.
call :ok ".NET 10 SDK 설치 완료"
echo.
echo     %YEL%%BLD%이 창을 닫고 setup.bat 을 한 번 더 실행하세요.%RST%
echo     %DIM%새로 설치한 dotnet 경로(PATH)는 새 창에서부터 적용됩니다.%RST%
goto :end

rem ==================== 2. 작업 폴더 · 이전 버전 정리 ====================
:step2
call :step 2 6 "작업 폴더 · 이전 버전 정리"
call :layout_check
call :stale_check
set /a "DIRS=0, NEWDIRS=0"
for %%d in (Core Config Diagnostics Docs Modules Logs Presets Output Plugins Models Models\Encoders Models\F0 Models\Denoise Models\Whisper Sounds Sounds\Cache Sounds\Extracted Scripts Tools Recordings Exports) do (
    set /a "DIRS+=1"
    if not exist "%%d\" (
        mkdir "%%d" >nul 2>&1
        if exist "%%d\" set /a "NEWDIRS+=1"
    )
)
if !NEWDIRS! gtr 0 (
    call :ok "폴더 !DIRS!개 준비 완료 - 새로 만든 폴더 !NEWDIRS!개"
) else (
    call :ok "폴더 !DIRS!개 모두 준비되어 있음"
)
call :import_old

rem ==================== 3. 패키지 복원 ====================
call :step 3 6 "NuGet 패키지 복원"
if not exist "VoiceChanger.csproj" (
    call :bad "VoiceChanger.csproj 를 찾을 수 없습니다 - 압축을 푼 폴더에서 실행하세요"
    goto :fail
)
call :info "NAudio · ONNX Runtime DirectML · Roslyn 등 - 처음에는 1~2분 걸릴 수 있어요"
call :clock T0
dotnet restore "VoiceChanger.csproj" -r win-x64 -v minimal >> "%LOG%" 2>&1
set "RC=!errorlevel!"
call :clock T1
call :elapsed T0 T1 EL
if not "!RC!"=="0" (
    call :bad "패키지 복원 실패 !EL!"
    call :show_log_errors
    call :info "인터넷 연결과 NuGet 소스(dotnet nuget list source)를 확인하세요"
    goto :fail
)
call :count_log_warnings
if !LOGWARN! gtr 0 (
    call :ok "패키지 복원 완료 !EL!"
    call :info "참고용 경고 !LOGWARN!건 - Logs\setup_last.log"
) else (
    call :ok "패키지 복원 완료 !EL!"
)

rem ==================== 4. 오디오 / 가상 케이블 ====================
call :step 4 6 "오디오 환경"
sc query Audiosrv 2>nul | find "RUNNING" >nul 2>&1
if errorlevel 1 (
    call :warn "Windows Audio 서비스가 꺼져 있습니다 - 관리자 명령 프롬프트에서 net start Audiosrv"
) else (
    call :ok "Windows Audio 서비스 실행 중"
)

set /a "DEVCOUNT=0"
set "CABLE="
for /f "usebackq delims=" %%n in (`powershell -NoProfile -Command "Get-CimInstance Win32_SoundDevice | ForEach-Object { $_.Name }" 2^>nul`) do (
    set /a "DEVCOUNT+=1"
    >> "%LOG%" echo device: %%n
    if not defined CABLE (
        echo %%n| findstr /i /c:"VB-Audio" /c:"CABLE" /c:"Voicemeeter" >nul && set "CABLE=%%n"
    )
)
if defined CABLE (
    call :ok "가상 오디오 케이블 감지 - !CABLE!"
    call :info "연결 규칙: 송출 출력 = CABLE Input  /  디스코드·게임 마이크 = CABLE Output"
) else (
    call :warn "가상 오디오 케이블이 없습니다 - 상대방에게 목소리를 보내려면 필요해요"
    call :info "1. https://vb-audio.com/Cable/ 에서 VB-CABLE 다운로드"
    call :info "2. VBCABLE_Setup_x64.exe 를 관리자 권한으로 실행 → Install → 재부팅"
    call :info "3. 송출 출력 = CABLE Input  /  디스코드·게임 마이크 = CABLE Output"
)
call :info "감지된 사운드 장치 !DEVCOUNT!개"

rem ==================== 5. 스마트폰 리모컨 방화벽 ====================
call :step 5 6 "스마트폰 리모컨 방화벽 (개인 네트워크 · TCP 8787-8796)"
net session >nul 2>&1
if errorlevel 1 (
    call :info "관리자 권한이 아니라 건너뜁니다 - 리모컨을 처음 켤 때 Windows 가 물으면 '개인 네트워크'만 허용"
    call :info "미리 규칙을 만들려면 setup.bat 을 마우스 오른쪽 → 관리자 권한으로 실행"
) else (
    netsh advfirewall firewall delete rule name="VoiceChanger Remote" >nul 2>&1
    netsh advfirewall firewall add rule name="VoiceChanger Remote" dir=in action=allow protocol=TCP localport=8787-8796 profile=private >nul 2>&1
    if errorlevel 1 (
        call :warn "방화벽 규칙을 만들지 못했습니다"
    ) else (
        call :ok "방화벽 규칙 'VoiceChanger Remote' 등록 - 개인 네트워크 전용"
    )
)

rem ==================== 6. 48kHz 안내 ====================
call :step 6 6 "샘플레이트 48kHz 맞추기 (끊김·로봇 소리 예방)"
call :info "사운드 제어판 → 마이크·스피커·CABLE 장치 → 속성 → 고급 → '2채널, 24비트, 48000Hz'"
echo.
choice /c YN /n /t 15 /d N /m "    사운드 제어판을 지금 열까요? [Y/N] (15초 후 자동 N): "
if not errorlevel 2 (
    start "" control mmsys.cpl
    call :ok "사운드 제어판을 열었습니다"
)

rem ==================== 요약 ====================
call :clock TEND
call :elapsed TSTART TEND TOTAL
echo.
if !WARNS! equ 0 (
    echo  %GRN%━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━%RST%
    echo  %GRN%%BLD%  ● 설정 완료%RST%  %DIM%확인할 항목 없음 !TOTAL!%RST%
) else (
    echo  %YEL%━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━%RST%
    echo  %YEL%%BLD%  ▲ 설정 완료%RST%  %DIM%노란 표시 !WARNS!건을 확인하세요 !TOTAL!%RST%
)
echo.
echo     %BLD%다음 단계%RST%   build.bat 실행  →  Output\VoiceChanger.exe
echo     %BLD%설명서%RST%      Docs\사용설명서.html   %DIM%(앱 안에서는 F1)%RST%
echo.
echo     %DIM%알아두면 좋은 것%RST%
echo     %DIM%· AI 모델은 선택 사항 - Models\*.onnx, Models\Encoders\contentvec.onnx (없어도 DSP 효과는 모두 동작)%RST%
echo     %DIM%· 한국어 TTS 음성 - Windows 설정 → 시간 및 언어 → 음성 → 음성 추가%RST%
echo     %DIM%· 발로란트 HUD - 게임 화면 모드를 '창 모드 전체 화면'으로%RST%
echo     %DIM%· 화면이 깨지면 - 앱 창에서 Ctrl+Shift+R, 어디서든 Ctrl+Alt+Shift+R%RST%
echo     %DIM%· 새 버전으로 바꿀 때 - 기존 폴더 이름 뒤에 _old 를 붙이고 같은 자리에 새 zip 을 푼 뒤 setup.bat%RST%
echo     %DIM%  (이전 폴더의 AI 모델·프리셋·사운드·설정을 가져올지 물어봐요)%RST%
echo.
goto :end

rem =====================================================================
rem  공용 서브루틴
rem =====================================================================

:fail
echo.
echo  %RED%━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━%RST%
echo  %RED%%BLD%  ■ 설정을 끝내지 못했습니다%RST%
echo.
echo     %DIM%· 위의 빨간 표시와 안내를 확인한 뒤 setup.bat 을 다시 실행하세요%RST%
echo     %DIM%· 전체 기록: Logs\setup_last.log  (AI 에게 보여 주면 원인을 찾아 줘요)%RST%
echo.
call :finish 1
exit /b 1

:end
call :finish 0
exit /b 0

:finish
if not defined NOPAUSE (
    <nul set /p "=    아무 키나 누르면 창이 닫힙니다 . . ."
    pause >nul
    echo.
)
if defined OLDCP chcp !OLDCP! >nul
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
    echo       %DIM%… 외 !_more!건 - Logs\setup_last.log%RST%
)
if !_n! equ 0 echo       %DIM%자세한 내용: Logs\setup_last.log%RST%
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

:import_old
rem 이전 버전 폴더에서 사용자 데이터 가져오기(AI 모델·프리셋·사운드·매크로·플러그인·도구·Output 의 앱 설정)
rem  찾는 곳: 바로 위 폴더 / 같은 위치의 '이 폴더 이름_old' '.old' '_backup' / C:\VoiceChanger(_old) / 그 밖의 C:\VoiceChanger* 폴더
rem  덮어쓰지 않음: 새 폴더에 없는 파일과 더 새로운 파일만 복사(robocopy /XO). 한 번 가져오면 Logs\imported_from.txt 로 기억
rem  새로 푼 폴더(아직 Output\Config\settings.json 이 없는 곳)에서만 물어본다
set "OLDROOT="
if exist "%ROOT%\Logs\imported_from.txt" exit /b 0
rem 이 폴더에 이미 앱 설정이 있으면(제자리 덮어쓰기 업데이트) 가져올 필요가 없다
if exist "%ROOT%\Output\Config\settings.json" exit /b 0
for %%c in ("%ROOT%\.." "%ROOT%_old" "%ROOT%.old" "%ROOT%_backup" "C:\VoiceChanger" "C:\VoiceChanger_old") do (
    if not defined OLDROOT (
        if /i not "%%~fc"=="%ROOT%" if exist "%%~fc\VoiceChanger.csproj" set "OLDROOT=%%~fc"
    )
)
rem 그래도 없으면 C:\VoiceChanger* 폴더(예: C:\VoiceChanger_inuki) 중 앱 설정이 있는 곳 → 프로젝트만 있는 곳 순서로
if not defined OLDROOT for /d %%d in ("C:\VoiceChanger*") do (
    if not defined OLDROOT if /i not "%%~fd"=="%ROOT%" if exist "%%~fd\VoiceChanger.csproj" if exist "%%~fd\Output\Config\settings.json" set "OLDROOT=%%~fd"
)
if not defined OLDROOT for /d %%d in ("C:\VoiceChanger*") do (
    if not defined OLDROOT if /i not "%%~fd"=="%ROOT%" if exist "%%~fd\VoiceChanger.csproj" set "OLDROOT=%%~fd"
)
if not defined OLDROOT exit /b 0
if "%OLDROOT:~-1%"=="\" set "OLDROOT=%OLDROOT:~0,-1%"
set /a "_omr=0, _omo=0, _opr=0, _opo=0"
if exist "%OLDROOT%\Models\" for /r "%OLDROOT%\Models" %%m in (*.onnx) do set /a "_omr+=1"
if exist "%OLDROOT%\Output\Models\" for /r "%OLDROOT%\Output\Models" %%m in (*.onnx) do set /a "_omo+=1"
for %%p in ("%OLDROOT%\Presets\*.json") do set /a "_opr+=1"
for %%p in ("%OLDROOT%\Output\Presets\*.json") do set /a "_opo+=1"
set /a "_om=_omr, _op=_opr"
if !_omo! gtr !_om! set /a "_om=_omo"
if !_opo! gtr !_op! set /a "_op=_opo"
set "_os=없음"
if exist "%OLDROOT%\Output\Config\settings.json" set "_os=있음"
if !_om! equ 0 if !_op! equ 0 if "!_os!"=="없음" exit /b 0

call :ok "이전 버전 폴더 발견 - %OLDROOT%"
call :info "AI 모델 !_om!개 · 프리셋 !_op!개 · 앱 설정 !_os!"
echo.
choice /c YN /n /t 20 /d Y /m "    모델·프리셋·사운드·설정을 새 버전으로 가져올까요? [Y/N] (20초 후 자동 Y): "
if errorlevel 2 (
    call :info "가져오지 않았습니다 - setup.bat 을 다시 실행하면 또 물어봐요"
    exit /b 0
)
call :info "복사 중… 이미 있는 파일은 건너뛰며, AI 모델이 크면 몇 분 걸릴 수 있어요"
call :clock T0
set /a "_ifail=0"
for %%d in (Models Presets Sounds Scripts Tools Plugins) do (
    if exist "%OLDROOT%\%%d\" (
        robocopy "%OLDROOT%\%%d" "%ROOT%\%%d" /E /XO /R:1 /W:1 /NFL /NDL /NJH /NJS /NP >> "%LOG%" 2>&1
        if errorlevel 8 set /a "_ifail+=1"
    )
)
if exist "%OLDROOT%\Output\" (
    robocopy "%OLDROOT%\Output" "%ROOT%\Output" /E /XO /R:1 /W:1 /XF VoiceChanger.exe *.pdb README.txt /XD "%OLDROOT%\Output\Logs" "%OLDROOT%\Output\Docs" /NFL /NDL /NJH /NJS /NP >> "%LOG%" 2>&1
    if errorlevel 8 set /a "_ifail+=1"
)
call :clock T1
call :elapsed T0 T1 EL
if not exist "%ROOT%\Logs\" mkdir "%ROOT%\Logs" >nul 2>&1
> "%ROOT%\Logs\imported_from.txt" echo %OLDROOT%
if !_ifail! gtr 0 (
    call :warn "일부 파일을 가져오지 못했습니다 - 사용 중인 파일일 수 있어요 - Logs\setup_last.log"
) else (
    call :ok "이전 버전 데이터 가져오기 완료 !EL!"
)
call :info "앱 설정·사운드보드·리플레이는 Output 으로, 모델·프리셋은 build.bat 때 함께 들어갑니다"
exit /b 0
