// 파일경로: C:\VoiceChanger\README_먼저읽기.txt
VoiceChanger Suite v4.5.1 - 설치·업데이트 안내 (먼저 읽어 주세요)
=====================================================================

[1] 이 zip 이 새 버전인지 확인
  - 압축을 풀었을 때 이 파일과 setup.bat, build.bat, VoiceChanger.csproj,
    source-manifest.txt 가 한 폴더 안에 바로 보이면 정상입니다.
    (VoiceChanger\VoiceChanger\... 처럼 폴더가 두 번 겹치면 안쪽 폴더의 내용을 바깥으로 옮기세요.
     setup.bat 이 이런 '이중 폴더'를 발견하면 화면에 알려 줍니다)
  - setup.bat 을 실행하면 첫 줄에 "◆ VoiceChanger Suite · 환경 설정  v4.5.1" 이 보여야 합니다.
  - 영어로 "[1/5] Checking .NET 10 SDK..." 가 나오거나 NU1510 경고가 보이면
    예전 setup.bat 이 실행된 것입니다. 새 파일이 그 폴더에 들어가지 않은 상태예요.

[2] 처음 설치
  1. 이 zip 을 C:\VoiceChanger 처럼 짧은 경로에 풉니다.
     (압축 파일을 연 채로 setup.bat 을 바로 실행하면 안 됩니다 - 임시 폴더에서 실행되어 빌드가 실패해요)
  2. setup.bat 실행 → .NET 10 SDK, 패키지, 가상 케이블, 리모컨 방화벽을 점검합니다.
  3. build.bat 실행 → Output\VoiceChanger.exe 가 만들어집니다.
  4. Output\VoiceChanger.exe 실행 → 첫 실행 마법사와 홈 화면의 '시작하기' 목록이
     마이크 → 송출(CABLE Input) → 엔진 → 내 목소리 듣기 → 디스코드 설정 순서로 안내합니다.

[3] 이전 버전에서 업데이트 (추천)
  1. 기존 폴더 이름 뒤에 _old 를 붙입니다.
       예) C:\VoiceChanger_inuki  →  C:\VoiceChanger_inuki_old
  2. 원래 자리(C:\VoiceChanger_inuki)에 이 zip 을 풉니다.
  3. setup.bat 실행 → "이전 버전 폴더 발견" 이 나오면 Y
     (AI 모델·프리셋·사운드·매크로·앱 설정을 가져옵니다. 이미 있는 파일은 덮어쓰지 않아요)
  4. build.bat 실행 → 화면 끝에 "● 빌드 성공  v4.5.1" 확인
  5. Output\VoiceChanger.exe 실행 → 오른쪽 아래 "업데이트 완료" 알림,
     왼쪽 사이드바 맨 위 'VoiceChanger' 아래의 'Suite v4.5.1' 표시 확인
     (v4.5 부터 왼쪽 사이드바로 홈·목소리·사운드보드·오디오 화면을 오갑니다.
      오른쪽 위 노랑 = 최소화, 초록 = 최대화/복원, 빨강 = 닫기)
  6. 문제가 없으면 _old 폴더는 지워도 됩니다.

[4] 기존 폴더에 그대로 덮어쓰는 경우
  - Windows 가 "이름이 같은 파일이 있습니다"라고 물으면 반드시
    "대상 폴더의 파일 덮어쓰기" 를 고르세요. "건너뛰기" 를 고르면 아무것도 바뀌지 않습니다.
  - 덮어쓴 뒤 setup.bat 을 실행하면, 이전 버전에서 남은 소스 파일(App.xaml 등)을
    Backup\old_날짜시간\ 으로 옮겨 빌드 충돌을 막습니다(지우지 않으므로 되찾을 수 있어요).

[5] 예전 빌드에서 보이던 경고 3가지 (새 파일이면 나오지 않습니다)
  - NU1510 (System.Security.Cryptography.ProtectedData 패키지)
      원인: 예전 VoiceChanger.csproj 가 .NET 10 에 이미 들어 있는 패키지를 따로 참조.
      해결: 새 csproj 에서 참조를 지웠습니다. 계속 보이면 csproj 가 바뀌지 않은 것입니다.
  - WFO0003 (app.manifest 의 DPI 설정)
      원인: 예전 app.manifest 에 dpiAware 설정이 있어 WinForms 가 경고.
      해결: 매니페스트의 DPI 줄을 지우고 프로그램 시작 코드에서 같은 설정(Per-Monitor V2)을 적용합니다.
  - IL3000 (PluginLoader 의 Assembly.Location)
      원인: 단일 파일 exe 에서는 Assembly.Location 이 빈 문자열이라 경고.
      해결: 실행 폴더는 AppContext.BaseDirectory(AppPaths), 플러그인 참조는 메모리의 어셈블리 정보를 씁니다.
  → 셋 중 하나라도 보이면 [3] 순서대로 '새 폴더에 풀기' 를 다시 해 주세요.
    build.bat 은 빌드 전에 csproj·manifest 가 새 버전인지 검사해서 알려 줍니다.

[6] 처음 빌드할 때 자주 하는 실수
  - 압축 파일 안에서 바로 실행 → 꼭 '모두 압축 풀기' 후 실행
  - 경로에 OneDrive·바탕 화면·아주 긴 한글 폴더 → C:\VoiceChanger 처럼 짧은 경로 추천
  - .NET 10 SDK 대신 '런타임'만 설치 → setup.bat 이 SDK 설치 페이지를 열어 줍니다
  - 빌드 중 VoiceChanger.exe 가 실행 중 → 트레이(^) 아이콘 오른쪽 클릭 > 완전 종료 후 다시 빌드
  - 백신이 Output 폴더를 막음 → 백신에서 C:\VoiceChanger 를 예외로 추가

[7] 막혔을 때
  - 설정·빌드 기록: Logs\setup_last.log, Logs\build_last.log
    (AI 에게 그대로 보여 주면 원인을 찾아 줍니다)
  - 앱 안: F1 = 도움말(용어 사전·문제 해결), Ctrl+K = 빠른 실행, 오류 알림의 [AI용 로그 복사]
  - 자세한 설명서: Docs\사용설명서.html

[8] v4.5 에서 달라진 화면 (처음 보면 헷갈릴 수 있는 곳)
  - 왼쪽 사이드바: 홈 · 목소리 · 사운드보드 · 오디오 (Ctrl+1~4 로도 이동)
      홈       = 지금 목소리(이전/다음) · 시작하기 목록 · 실시간 모니터 · 내 목소리 들어보기
      목소리   = 프리셋 목록·저장 · A/B 비교 · 발동 모드 · 효과 체인(스위치로 켜고 끄기)
      사운드보드 = 효과음 타일(끌어다 놓기) · 음성 파일 테스트 · 유튜브 구간 → 효과음
      오디오   = 입력(마이크)·송출(CABLE Input) 장치 · 볼륨 · 모니터링
  - 엔진 [시작]/[정지] 와 [패닉] 은 사이드바 맨 아래에 항상 있습니다.
  - 기본 테마는 '시스템 설정 따르기': Windows 가 밝게면 Apple 라이트, 어둡게면 Apple 다크.
    (설정 > 테마 에서 라이트/다크 고정이나 다른 테마로 바꿀 수 있어요)
  - 창이 좁으면 사이드바가 아이콘만 남고, 아주 작게 줄이면 미니 리모컨으로 바뀝니다.
  - 아래쪽 [기록 보기] 를 누르면 동작 기록(로그)을 바로 볼 수 있어요.

[9] RVC .pth 모델을 쓰고 싶을 때 (v4.5.1 새 기능)
  - .pth 는 그대로는 못 쓰고 ONNX 로 바꿔야 합니다. 이제 프로그램이 직접 바꿔 줍니다.
      방법 1) 앱 → 목소리 화면 'AI 목소리 모델' → [모델 추가] → .pth(여러 개 가능) 선택
      방법 2) Models 폴더에 .pth 를 넣으면 뜨는 알림의 [⚙ ONNX 로 변환]
      방법 3) 앱 밖에서: RVC_ONNX_변환.bat 위에 .pth 파일이나 폴더를 끌어다 놓기
  - 변환은 RVC 설치 폴더(runtime\python.exe)의 PyTorch 를 빌려 씁니다. 인터넷·추가 설치는 필요 없어요.
    C:\RVC 처럼 이름에 RVC 가 들어간 폴더는 자동으로 찾고, 못 찾으면 한 번만 골라 달라고 합니다.
  - 최신 RVC 처럼 'Onnx 내보내기' 탭(models_onnx.py)이 없어도 됩니다. 모델 구조가 변환기 안에 들어 있어요.
  - 만든 모델은 길이가 자유로운 형식이라 'l_sin_gen/Unsqueeze', 'Pad_2', 'Slice_2' 오류가 나지 않고,
    공식 RVC 와 같은 소리를 내는지 실제로 돌려 본 뒤 저장합니다(모델 하나에 30초~2분).
  - RVC 모델은 Models\Encoders\contentvec.onnx 가 함께 있어야 합니다.
