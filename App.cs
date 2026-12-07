// 파일경로: C:\VoiceChanger\App.cs
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using NAudio.Wave;
using VoiceChanger.Config;
using VoiceChanger.Core;
using VoiceChanger.Core.Effects;
using VoiceChanger.Core.Input;
using VoiceChanger.Core.Tools;
using VoiceChanger.Diagnostics;
using VoiceChanger.Maintenance;
using VoiceChanger.Modules.Gaming;
using VoiceChanger.Modules.VoiceLab;
using VoiceChanger.UI;

namespace VoiceChanger
{
    /// <summary>프로세스 진입점(XAML 없이 코드로 App 을 구성).</summary>
    public static class Program
    {
        private static readonly IntPtr DpiAwarenessContextPerMonitorV2 = new IntPtr(-4);

        [STAThread]
        public static int Main(string[] args)
        {
            // 고DPI: 매니페스트 대신 API 로 모니터별 DPI(PMv2) 선언 → WinForms 분석기 WFO0003 경고 없이
            // WPF 창·트레이 메뉴가 모니터마다 선명하게 표시된다. 반드시 첫 창을 만들기 전에 호출해야 한다.
            EnablePerMonitorDpi();
            var app = new App();
            return app.Run();
        }

        private static void EnablePerMonitorDpi()
        {
            try
            {
                if (SetProcessDpiAwarenessContext(DpiAwarenessContextPerMonitorV2))
                {
                    return;
                }
            }
            catch (EntryPointNotFoundException)
            {
                // Windows 10 1703 이전
            }

            try
            {
                if (SetProcessDpiAwareness(2) == 0)
                {
                    return;
                }
            }
            catch (DllNotFoundException)
            {
                // Windows 8.1 이전
            }
            catch (EntryPointNotFoundException)
            {
                // Windows 8.1 이전
            }

            try
            {
                SetProcessDPIAware();
            }
            catch (EntryPointNotFoundException)
            {
                // 매우 오래된 OS - 기본값 사용
            }
        }

        [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
        [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
        private static extern bool SetProcessDpiAwarenessContext(IntPtr value);

        [System.Runtime.InteropServices.DllImport("shcore.dll")]
        private static extern int SetProcessDpiAwareness(int value);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
        private static extern bool SetProcessDPIAware();
    }

    /// <summary>프리셋 적용 결과.</summary>
    public sealed record PresetLoadResult(bool Success, string Message, IReadOnlyList<string> Warnings);

    /// <summary>
    /// 앱 본체: 1~3단계 엔진 + 4단계 UI 서비스(테마, 상태 모니터, HUD, 웹 리모컨, 트레이, 유지보수, 자가 치유, 오류 알림) 통합.
    /// 창을 최소화/숨겨도 엔진·단축키·HUD·리모컨은 백그라운드에서 계속 동작한다.
    /// </summary>
    public sealed class App : Application
    {
        private const string MutexName = "Local\\VoiceChanger_SingleInstance_7F3A";
        private const string ActivateEventName = "Local\\VoiceChanger_Activate_7F3A";
        private const string GlobalResetHotkeyId = "ui:emergency-reset";
        private static readonly SemaphoreSlim PresetGate = new SemaphoreSlim(1, 1);
        private static int _presetBusy;
        private Mutex? _singleInstance;
        private bool _ownsMutex;
        private EventWaitHandle? _activateEvent;
        private RegisteredWaitHandle? _activateWait;
        private Timer? _autoSyncTimer;

        public App()
        {
            // 창을 닫아도(트레이 숨김) 프로세스가 유지되도록 명시적 종료만 허용
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            ThemeResources.Install(Resources);
        }

        /// <summary>화면에 보여 줄 버전(예: v4.4.0). 창 제목·트레이·도움말·업데이트 알림에 같은 값을 쓴다.</summary>
        public static string VersionText { get; } = FormatVersion(typeof(App).Assembly.GetName().Version);

        public static ConfigManager Config { get; private set; } = null!;

        public static ModuleHost Modules { get; private set; } = null!;

        public static AudioEngine Engine { get; private set; } = null!;

        public static DiagnosticsEngine Diagnostics { get; private set; } = null!;

        public static UiSettingsStore Ui { get; private set; } = null!;

        public static StatusMonitor Status { get; private set; } = null!;

        public static ExternalToolManager Tools { get; private set; } = null!;

        public static EngineUpdater Updater { get; private set; } = null!;

        public static ProfileBackupService Backup { get; private set; } = null!;

        public static SelfHealingService Healer { get; private set; } = null!;

        public static GlobalHotkeyManager? UiHotkeys { get; private set; }

        public static MobileRemoteServer? Remote { get; private set; }

        public static InGameHudWindow? Hud { get; private set; }

        public static TrayIconManager? Tray { get; private set; }

        /// <summary>종료가 시작되었는지(창 닫기 처리에서 트레이 숨김 대신 종료를 허용).</summary>
        public static bool IsShuttingDown { get; private set; }

        public static bool IsPresetBusy => Volatile.Read(ref _presetBusy) > 0;

        public static event EventHandler? PresetChanged;

        /// <summary>프리셋 로딩 시작(true)/끝(false). UI 의 "불러오는 중" 표시용.</summary>
        public static event EventHandler<bool>? PresetBusyChanged;

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            ErrorReporter.Initialize(Dispatcher);
            DispatcherUnhandledException += OnDispatcherUnhandledException;
            AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
            TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;

            bool diagOnly = e.Args.Any(a => string.Equals(a, "--diag", StringComparison.OrdinalIgnoreCase));
            bool restarting = e.Args.Any(a => string.Equals(a, "--restart", StringComparison.OrdinalIgnoreCase));

            if (!diagOnly && !AcquireSingleInstance(restarting))
            {
                Shutdown(0);
                return;
            }

            // ---- 필수 코어(실패 시 종료) ----
            try
            {
                AppPaths.EnsureDirectories();
                Logger.Info($"==== VoiceChanger Suite v{typeof(App).Assembly.GetName().Version} start (base: {AppPaths.BaseDirectory}) ====");

                Config = new ConfigManager();
                AppConfig cfg = Config.Load();
                WaveFormat engineFormat = WaveFormat.CreateIeeeFloatWaveFormat(cfg.SampleRate, cfg.Channels);
                Modules = new ModuleHost(Config);
                Modules.DiscoverAndLoad(new ModuleContext(engineFormat, Config, Modules.ModulesDirectory));
                Engine = new AudioEngine(Config, Modules);
                Diagnostics = new DiagnosticsEngine(Config, Modules);

                Ui = new UiSettingsStore();
                Status = new StatusMonitor(() => Ui.Current.CurrentPreset);
                Tools = GamingSuite.Instance?.Tools ?? new ExternalToolManager(AppPaths.ToolsDirectory, Path.Combine(AppPaths.ModelsDirectory, "Whisper"));
                Updater = new EngineUpdater(Tools, () => Ui.Current.ModelCatalogUrl, () => GamingSuite.Instance?.Settings.Current.WhisperModel ?? "base");
                Backup = new ProfileBackupService(Ui);
                Healer = new SelfHealingService(Status);
            }
            catch (Exception ex)
            {
                Logger.Error("Fatal startup error.", ex);
                ErrorReporter.WriteCrashFile(ex);
                MessageBox.Show(
                    $"프로그램을 시작하지 못했습니다.\n\n원인: {ErrorReporter.Summarize(ex)}\n\n자세한 내용: {ex.Message}\n\n로그 폴더: {AppPaths.LogsDirectory}\n(로그의 crash_*.md 파일을 AI 에게 보여주면 해결 방법을 알 수 있습니다)",
                    "VoiceChanger — 시작 실패",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
                Shutdown(2);
                return;
            }

            if (diagOnly)
            {
                DiagnosticReport report = Diagnostics.RunDiagnostics();
                string path = Diagnostics.SaveReport(report);
                Logger.Info($"Diagnostics report saved: {path}");
                Shutdown(report.HasFailures ? 1 : 0);
                return;
            }

            // ---- 선택 서비스(하나가 실패해도 나머지는 계속) ----
            ToastNotifier.Initialize(Dispatcher, () => Ui.Current.ShowToasts);
            InitStep("테마", () => ThemeManager.Initialize(Dispatcher));
            InitStep("인터페이스 효과(효과음·애니메이션·창 모양)", () =>
            {
                ApplyInterfaceSettings();
                Ui.Changed += (_, _) =>
                {
                    if (Dispatcher.CheckAccess())
                    {
                        ApplyInterfaceSettings();
                    }
                    else
                    {
                        Dispatcher.BeginInvoke(new Action(ApplyInterfaceSettings));
                    }
                };
                Motion.RegisterTabTransitions();
                EventManager.RegisterClassHandler(typeof(System.Windows.Controls.Primitives.ButtonBase),
                    System.Windows.Controls.Primitives.ButtonBase.ClickEvent, new RoutedEventHandler(OnAnyButtonClick));
            });
            InitStep("장치 상태 점검(상단 뱃지)", () =>
                DeviceHealthMonitor.Start(() => Config.Snapshot().InputDeviceId, () => Config.Snapshot().OutputDeviceId));
            InitStep("엔진 오류 알림", () => Engine.EngineError += (_, ex) => ErrorReporter.Report(ex, "오디오 엔진"));
            InitStep("단축키", () =>
            {
                UiHotkeys = new GlobalHotkeyManager(Dispatcher);
                ApplyGlobalResetHotkey();
            });
            InitStep("창 공통 단축키", () =>
                EventManager.RegisterClassHandler(typeof(Window), UIElement.PreviewKeyDownEvent, new KeyEventHandler(OnAnyWindowPreviewKeyDown), true));
            InitStep("AI 모델 감시 알림", () =>
            {
                Core.AI.VoiceModelManager? models = VoiceLabServices.Models;
                if (models != null)
                {
                    models.ModelsChanged += OnModelsChanged;
                    if (models.UnsupportedFiles.Count > 0)
                    {
                        Logger.Warn($"Unsupported model files at startup: {string.Join(", ", models.UnsupportedFiles)}");
                    }
                }
            });
            InitStep("엔진 꺼짐 보호(효과음·TTS·파일 재생)", () =>
            {
                // 엔진이 꺼진 채로 누른 효과음/TTS 가 쌓였다가 엔진을 켤 때 한꺼번에 튀어나오지 않게 하고,
                // 단축키·리모컨처럼 화면이 없는 경로에서도 왜 소리가 안 났는지 알림으로 알려 준다.
                GamingSuite? suite = GamingSuite.Instance;
                if (suite == null)
                {
                    return;
                }

                suite.Soundboard.EngineRunning = () => Engine.IsRunning;
                suite.Soundboard.PlayRejected += msg => ToastNotifier.Warning(msg, "🔇 사운드보드");
                suite.Injector.EngineRunning = () => Engine.IsRunning;
                suite.Injector.Rejected += msg => ToastNotifier.Warning(msg, "🔇 음성 송출");
            });
            InitStep("웹 리모컨", () =>
            {
                Remote = new MobileRemoteServer(Ui, Status, Dispatcher, name => _ = LoadPresetAsync(name, notify: true), ListPresets);
                if (Ui.Current.RemoteEnabled)
                {
                    TryStartRemote();
                }
            });

            VoiceChanger.MainWindow main;
            try
            {
                main = new VoiceChanger.MainWindow();
                MainWindow = main;
            }
            catch (Exception ex)
            {
                Logger.Error("Main window creation failed.", ex);
                ErrorReporter.WriteCrashFile(ex);
                MessageBox.Show(
                    $"메인 화면을 만들지 못했습니다.\n원인: {ErrorReporter.Summarize(ex)}\n\n{ex.Message}\n\n해결: Config\\ui.json 과 Config\\theme.json 을 지우고 다시 실행해 보세요.\n로그: {AppPaths.LogsDirectory}",
                    "VoiceChanger",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
                Shutdown(3);
                return;
            }

            InitStep("트레이 아이콘", () => Tray = new TrayIconManager(new TrayMenuActions(
                ShowMainWindow,
                ToggleEngine,
                () => GamingSuite.Instance?.Controller.TogglePanic(),
                () => SetHudVisible(!Ui.Current.HudVisible),
                () => OpenSettings(SettingsTabs.Layout),
                ResetUi,
                ShowHelp,
                ExitApp)));

            if (Ui.Current.HudVisible)
            {
                InitStep("인게임 HUD", () => SetHudVisible(true));
            }

            if (Ui.Current.StartMinimized && Tray?.IsAvailable == true)
            {
                Tray.NotifyMinimized();
            }
            else
            {
                main.Show();
                if (Ui.Current.StartMinimized)
                {
                    main.WindowState = WindowState.Minimized;
                }
            }

            InitStep("업데이트 안내", NotifyIfUpdated);
            _autoSyncTimer = new Timer(_ => AutoSync(), null, TimeSpan.FromMinutes(5), TimeSpan.FromHours(3));
        }

        private static string FormatVersion(Version? v)
        {
            if (v == null)
            {
                return "v?";
            }

            return v.Build >= 0 ? $"v{v.Major}.{v.Minor}.{v.Build}" : $"v{v.Major}.{v.Minor}";
        }

        /// <summary>
        /// 새 버전으로 처음 실행했을 때 한 번 알려 준다. 사용자가 "정말 새 버전이 깔렸나?"를 바로 확인할 수 있고,
        /// 무엇이 바뀌었는지는 [새 기능 보기] → 도움말 맨 위에서 본다. 완전히 처음 설치한 경우(마법사 전)에는 띄우지 않는다.
        /// </summary>
        private static void NotifyIfUpdated()
        {
            string current = VersionText;
            string last = (Ui.Current.LastRunVersion ?? string.Empty).Trim();
            bool upgraded = last.Length > 0
                ? !string.Equals(last, current, StringComparison.OrdinalIgnoreCase)
                : Ui.Current.FirstRunCompleted;
            if (!string.Equals(last, current, StringComparison.OrdinalIgnoreCase))
            {
                Ui.Update(x => x.LastRunVersion = current);
            }

            if (!upgraded)
            {
                return;
            }

            string from = last.Length > 0 ? $"{last} → " : string.Empty;
            Logger.Info($"Updated: {from}{current}");
            ToastNotifier.Show(
                ToastKind.Success,
                $"✨ {from}{current} 업데이트 완료",
                "단축키를 눌러서 바로 입력, 단축키 겹침 경고, 효과음 누르면 엔진 자동 켜기, 프리셋 덮어쓰기 선택 등이 추가됐어요.",
                "새 기능 보기",
                ShowHelp);
        }

        protected override void OnExit(ExitEventArgs e)
        {
            IsShuttingDown = true;
            _autoSyncTimer?.Dispose();
            _activateWait?.Unregister(null);
            _activateEvent?.Dispose();
            SafeRun(DeviceHealthMonitor.Stop, "device health");
            SafeRun(UiSounds.StopAll, "ui sounds");
            SafeRun(() => Remote?.Dispose(), "remote");
            SafeRun(() => Hud?.Close(), "hud");
            SafeRun(() => Tray?.Dispose(), "tray");
            SafeRun(() => Status?.Dispose(), "status");
            SafeRun(() => UiHotkeys?.Dispose(), "ui hotkeys");
            SafeRun(() => Engine?.Dispose(), "engine");
            SafeRun(() => Config?.TrySave(), "config");
            SafeRun(() => Ui?.Save(), "ui settings");
            SafeRun(() => Modules?.Dispose(), "modules");
            Logger.Info($"==== VoiceChanger exit (code {e.ApplicationExitCode}) ====");

            if (_singleInstance != null)
            {
                if (_ownsMutex)
                {
                    try
                    {
                        _singleInstance.ReleaseMutex();
                    }
                    catch (ApplicationException)
                    {
                        // 다른 스레드 소유
                    }
                }

                _singleInstance.Dispose();
            }

            base.OnExit(e);
        }

        // ---------------- 단일 인스턴스 ----------------

        /// <summary>
        /// 이미 실행 중이면 기존 창을 앞으로 불러오고 false 를 돌려준다(오류 창 없이 조용히).
        /// --restart 는 이전 프로세스가 끝날 때까지 최대 15초 기다린다.
        /// </summary>
        private bool AcquireSingleInstance(bool restarting)
        {
            try
            {
                if (restarting)
                {
                    _singleInstance = new Mutex(false, MutexName);
                    try
                    {
                        _ownsMutex = _singleInstance.WaitOne(TimeSpan.FromSeconds(15));
                    }
                    catch (AbandonedMutexException)
                    {
                        _ownsMutex = true;
                    }
                }
                else
                {
                    _singleInstance = new Mutex(true, MutexName, out _ownsMutex);
                }
            }
            catch (Exception ex)
            {
                // 뮤텍스 생성 실패 시 단일 인스턴스 보장 없이 계속(드문 경우)
                Logger.Warn($"Single-instance mutex failed: {ex.Message}");
                _ownsMutex = true;
            }

            if (!_ownsMutex)
            {
                bool signaled = false;
                try
                {
                    if (EventWaitHandle.TryOpenExisting(ActivateEventName, out EventWaitHandle? existing))
                    {
                        using (existing)
                        {
                            signaled = existing.Set();
                        }
                    }
                }
                catch (Exception ex)
                {
                    Logger.Warn($"Activate signal failed: {ex.Message}");
                }

                if (!signaled)
                {
                    MessageBox.Show("VoiceChanger 가 이미 실행 중입니다.\n작업 표시줄 오른쪽 아래 트레이(^) 아이콘을 더블클릭하세요.", "VoiceChanger", MessageBoxButton.OK, MessageBoxImage.Information);
                }

                return false;
            }

            try
            {
                _activateEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ActivateEventName);
                _activateWait = ThreadPool.RegisterWaitForSingleObject(
                    _activateEvent,
                    (_, _) => Dispatcher.BeginInvoke(new Action(ShowMainWindow)),
                    null,
                    Timeout.Infinite,
                    false);
            }
            catch (Exception ex)
            {
                Logger.Warn($"Activate listener failed: {ex.Message}");
            }

            return true;
        }

        // ---------------- 공용 동작 ----------------

        public static IReadOnlyList<string> ListPresets()
        {
            try
            {
                return VoiceLabServices.Presets?.ListPresets() ?? (IReadOnlyList<string>)Array.Empty<string>();
            }
            catch (Exception ex)
            {
                Logger.Warn($"Preset list failed: {ex.Message}");
                return Array.Empty<string>();
            }
        }

        /// <summary>
        /// 프리셋 적용(UI 스레드에서 호출). AI 모델 로딩처럼 오래 걸리는 작업은 백그라운드에서 수행해 화면이 멈추지 않는다.
        /// 동시에 여러 번 눌러도 순서대로 하나씩 처리된다. notify=true 면 결과를 토스트로 알린다(게임 중 단축키/리모컨용).
        /// </summary>
        public static Task<PresetLoadResult> LoadPresetAsync(string name, bool notify = false)
        {
            return RunPresetAsync(name, () =>
            {
                PresetManager? presets = VoiceLabServices.Presets;
                if (presets == null)
                {
                    return (null, "Voice Lab 이 로드되지 않았습니다.");
                }

                return presets.TryLoad(name, out ChainPreset? preset, out string? error) && preset != null
                    ? (preset, null)
                    : (null, error ?? "프리셋을 불러올 수 없습니다.");
            }, notify);
        }

        /// <summary>황금 기본값(스튜디오 정리 체인) 적용.</summary>
        public static Task<PresetLoadResult> ApplyGoldenAsync()
        {
            return RunPresetAsync(PresetManager.GoldenPresetName, () => (PresetManager.CreateGolden(), null), notify: false);
        }

        private static async Task<PresetLoadResult> RunPresetAsync(string name, Func<(ChainPreset? Preset, string? Error)> source, bool notify)
        {
            VoiceLabChain? chain = VoiceLabModule.Instance?.Chain;
            if (chain == null)
            {
                return new PresetLoadResult(false, "Voice Lab 모듈이 꺼져 있습니다 (설정 > 레이아웃·일반 > 오디오 모듈).", Array.Empty<string>());
            }

            await PresetGate.WaitAsync().ConfigureAwait(true);
            Interlocked.Increment(ref _presetBusy);
            RaisePresetBusy(true);
            PresetLoadResult result;
            try
            {
                result = await Task.Run(() =>
                {
                    (ChainPreset? preset, string? error) = source();
                    if (preset == null)
                    {
                        return new PresetLoadResult(false, error ?? "프리셋을 불러올 수 없습니다.", Array.Empty<string>());
                    }

                    IReadOnlyList<string> warnings = chain.LoadPreset(preset);
                    string msg = warnings.Count == 0
                        ? $"목소리 적용: {name}"
                        : $"목소리 적용: {name} (주의 {warnings.Count}건: {string.Join(", ", warnings)})";
                    return new PresetLoadResult(true, msg, warnings);
                }).ConfigureAwait(true);

                if (result.Success)
                {
                    Ui.Update(x => x.CurrentPreset = name);
                    PresetChanged?.Invoke(null, EventArgs.Empty);
                }
            }
            catch (Exception ex)
            {
                ErrorReporter.Report(ex, $"프리셋 적용: {name}");
                result = new PresetLoadResult(false, $"프리셋 적용 실패: {ex.Message}", Array.Empty<string>());
            }
            finally
            {
                Interlocked.Decrement(ref _presetBusy);
                PresetGate.Release();
                RaisePresetBusy(false);
            }

            Logger.Info(result.Message);
            if (notify)
            {
                ToastNotifier.Show(result.Success ? (result.Warnings.Count > 0 ? ToastKind.Warning : ToastKind.Info) : ToastKind.Error, "🎭 목소리 변경", result.Message);
            }

            return result;
        }

        private static void RaisePresetBusy(bool busy)
        {
            try
            {
                PresetBusyChanged?.Invoke(null, busy);
            }
            catch (Exception ex)
            {
                Logger.Error("PresetBusyChanged handler failed.", ex);
            }
        }

        /// <summary>이미 알린 '바로 쓸 수 없는 모델' 파일(UI 스레드 전용).</summary>
        private static readonly HashSet<string> AnnouncedUnsupported = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Models 폴더에 새 음성 모델이 들어오면 알림 → [바로 써 보기] 한 번으로 체인에 적용.
        /// .pth 처럼 바로 쓸 수 없는 파일이면 변환 방법을 안내한다.
        /// </summary>
        private static void OnModelsChanged(object? sender, Core.AI.ModelsChangedEventArgs e)
        {
            if (e.IsInitialScan || IsShuttingDown)
            {
                return;
            }

            Current?.Dispatcher.BeginInvoke(new Action(() =>
            {
                foreach (string name in e.Added.Take(3))
                {
                    string captured = name;
                    ToastNotifier.Show(
                        ToastKind.Success,
                        "🧠 새 AI 목소리 모델 감지",
                        $"'{captured}' 을(를) 찾았습니다. 지금 목소리에 적용해 볼까요?",
                        "▶ 바로 써 보기",
                        () => _ = UseVoiceModelAsync(captured),
                        force: true);
                }

                if (e.AuxChanged && e.Added.Count == 0)
                {
                    ToastNotifier.Info("보조 모델(인코더/F0/노이즈 제거)이 바뀌어 AI 블록을 자동으로 다시 불러옵니다.", "🧠 AI 모델");
                }

                // 새로 들어온 것만 한 번씩 알림(다른 모델이 바뀔 때마다 같은 .pth 를 또 알리지 않음)
                foreach (string bad in e.Unsupported.Where(x => AnnouncedUnsupported.Add(x)).Take(2))
                {
                    string full = Path.Combine(AppPaths.ModelsDirectory, bad);
                    if (bad.EndsWith(".pth", StringComparison.OrdinalIgnoreCase))
                    {
                        ToastNotifier.Show(
                            ToastKind.Warning,
                            "RVC .pth 모델이 들어왔어요",
                            $"'{bad}' 는 PyTorch 형식이라 그대로는 못 써요. 버튼 한 번이면 ONNX 로 바꿔서 바로 쓸 수 있게 해 드려요(RVC 설치 폴더 필요).",
                            "⚙ ONNX 로 변환",
                            () => _ = RvcConvertFlow.ConvertManyAsync(new[] { full }, Path.GetDirectoryName(full) ?? AppPaths.ModelsDirectory, Current?.MainWindow),
                            force: true);
                    }
                    else
                    {
                        ToastNotifier.Show(
                            ToastKind.Warning,
                            "바로 쓸 수 없는 모델 형식",
                            $"'{bad}' 는 바로 쓸 수 없는 형식이에요. .onnx 모델(또는 RVC .pth)을 넣어 주세요.",
                            force: true);
                    }
                }
            }));
        }

        /// <summary>
        /// 음성 모델을 현재 체인에 적용: AI Voice Converter 블록이 있으면 모델만 바꾸고, 없으면 노이즈 제거 다음에 추가한다.
        /// 모델 로딩은 블록의 백그라운드 워커가 하므로 화면·오디오가 멈추지 않는다(그동안 DSP 음높이로 이어 들려줌).
        /// </summary>
        public static Task<string> UseVoiceModelAsync(string modelName)
        {
            VoiceLabChain? chain = VoiceLabModule.Instance?.Chain;
            if (chain == null)
            {
                ToastNotifier.Warning("Voice Lab 모듈이 꺼져 있어 모델을 적용할 수 없습니다.");
                return Task.FromResult("Voice Lab 꺼짐");
            }

            try
            {
                EffectSlot? slot = chain.Slots.FirstOrDefault(x => x.TypeId == "ai.voiceconvert");
                if (slot == null)
                {
                    int insertAt = 0;
                    IReadOnlyList<EffectSlot> slots = chain.Slots;
                    for (int i = 0; i < slots.Count; i++)
                    {
                        if (slots[i].TypeId is "ai.denoise" or "dsp.noisegate")
                        {
                            insertAt = i + 1;
                        }
                    }

                    slot = chain.AddBlock("ai.voiceconvert", insertAt);
                }

                slot.Enabled = true;
                slot.Block.SetText("model", modelName);
                chain.NotifyChanged();
                Logger.Info($"Voice model applied from notification: {modelName}");
                ToastNotifier.Info($"'{modelName}' 을(를) 불러오는 중입니다. 준비되면 자동으로 AI 목소리로 바뀌어요(보통 수 초).", "🧠 AI 모델");
                PresetChanged?.Invoke(null, EventArgs.Empty);
                return Task.FromResult("적용 중");
            }
            catch (Exception ex)
            {
                ErrorReporter.Report(ex, $"AI 모델 적용: {modelName}");
                return Task.FromResult($"실패: {ex.Message}");
            }
        }

        public static void ToggleEngine()
        {
            bool running = Engine.IsRunning;
            Task.Run(() =>
            {
                try
                {
                    if (running)
                    {
                        Engine.Stop();
                    }
                    else
                    {
                        Engine.Start();
                    }
                }
                catch (Exception ex)
                {
                    ErrorReporter.Report(ex, running ? "엔진 정지" : "엔진 시작");
                }
            });
        }

        /// <summary>엔진이 꺼져 있으면 켠다. 이미 켜져 있으면 아무것도 하지 않는다(토글과 달리 실수로 끄는 일이 없음).</summary>
        public static void EnsureEngineStarted()
        {
            if (Engine.IsRunning)
            {
                return;
            }

            Task.Run(() =>
            {
                try
                {
                    Engine.Start();
                }
                catch (Exception ex)
                {
                    ErrorReporter.Report(ex, "엔진 시작");
                }
            });
        }

        /// <summary>
        /// 엔진이 켜져 있으면 바로, 꺼져 있으면 켠 뒤(백그라운드) UI 스레드에서 action 을 실행한다.
        /// 효과음 버튼처럼 "누르면 바로 소리가 나야 하는" 동작에서 엔진을 먼저 켜야 하는 번거로움을 없앤다.
        /// </summary>
        public static void RunWithEngine(Action action, string? startingNotice = null)
        {
            if (Engine.IsRunning)
            {
                action();
                return;
            }

            Dispatcher dispatcher = Current.Dispatcher;
            ToastNotifier.Info(startingNotice ?? "오디오 엔진을 켜는 중이에요. 켜지면 바로 실행합니다.", "▶ 엔진 시작");
            Task.Run(() =>
            {
                try
                {
                    Engine.Start();
                    for (int i = 0; i < 100 && !Engine.IsRunning && Engine.State == EngineState.Starting; i++)
                    {
                        Thread.Sleep(50);
                    }
                }
                catch (Exception ex)
                {
                    ErrorReporter.Report(ex, "엔진 시작");
                    return;
                }

                if (!Engine.IsRunning)
                {
                    return;
                }

                dispatcher.BeginInvoke(new Action(() =>
                {
                    try
                    {
                        action();
                    }
                    catch (Exception ex)
                    {
                        ErrorReporter.Report(ex, "엔진 시작 후 동작", false);
                    }
                }));
            });
        }

        public static void SetHudVisible(bool visible)
        {
            Ui.Update(x =>
            {
                x.HudVisible = visible;
                if (visible)
                {
                    x.QuickStartHudTried = true;
                }
            });
            if (visible)
            {
                if (Hud == null)
                {
                    Hud = new InGameHudWindow(Ui, Status);
                    Hud.Closed += (_, _) => Hud = null;
                }

                Hud.Show();
                Hud.ApplySettings();
            }
            else
            {
                Hud?.Close();
                Hud = null;
            }
        }

        public static void SetRemoteEnabled(bool enabled)
        {
            Ui.Update(x => x.RemoteEnabled = enabled);
            if (enabled)
            {
                TryStartRemote();
            }
            else
            {
                Remote?.Stop();
            }
        }

        /// <summary>설정의 전역 UI 초기화 단축키(기본 Ctrl+Alt+Shift+R)를 (재)등록. 결과 문구를 돌려준다.</summary>
        public static string ApplyGlobalResetHotkey()
        {
            GlobalHotkeyManager? hk = UiHotkeys;
            if (hk == null)
            {
                return "단축키 관리자가 없습니다.";
            }

            hk.Unregister(GlobalResetHotkeyId);
            string combo = Ui.Current.GlobalResetHotkey;
            if (string.IsNullOrWhiteSpace(combo))
            {
                return "전역 초기화 단축키 꺼짐";
            }

            string status = hk.Register(GlobalResetHotkeyId, combo, HotkeyTrigger.Press, ResetUi);
            Logger.Info($"Global UI reset hotkey {combo}: {status}");
            return status;
        }

        /// <summary>
        /// UI 긴급 공장 초기화: 창 위치·크기·첫 화면·HUD 위치·테마만 기본값으로(오디오/프리셋/사운드는 그대로).
        /// 앱 창에서 Ctrl+Shift+R, 어디서든 Ctrl+Alt+Shift+R, 트레이 메뉴에서 실행.
        /// </summary>
        public static void ResetUi()
        {
            try
            {
                Ui.Update(x => x.ResetLayout());
                ThemeManager.ResetToDefault();
                Hud?.ApplySettings();
                if (Current.MainWindow is VoiceChanger.MainWindow main)
                {
                    main.ApplyEmergencyLayout();
                }

                foreach (Window w in Current.Windows.OfType<Window>().ToArray())
                {
                    if (w is VoiceChanger.MainWindow || w is InGameHudWindow || w is ToastHostWindow)
                    {
                        continue;
                    }

                    if (w.WindowState == WindowState.Minimized)
                    {
                        w.WindowState = WindowState.Normal;
                    }

                    WindowPlacement.EnsureOnScreen(w);
                }

                Logger.Warn("Emergency UI reset applied.");
                ToastNotifier.Show(ToastKind.Success, "UI 초기화 완료", "창 위치·크기·첫 화면·테마를 기본값으로 되돌렸습니다. 오디오 설정과 프리셋은 그대로입니다.", force: true);
            }
            catch (Exception ex)
            {
                ErrorReporter.Report(ex, "UI 긴급 초기화");
            }
        }

        public static void ShowMainWindow()
        {
            if (Current?.MainWindow is not Window w)
            {
                return;
            }

            if (!w.IsVisible)
            {
                w.Show();
            }

            if (w.WindowState == WindowState.Minimized)
            {
                w.WindowState = WindowState.Normal;
            }

            WindowPlacement.EnsureOnScreen(w);
            w.Activate();
            w.Topmost = true;
            w.Topmost = false;
        }

        public static void OpenSettings(int tab)
        {
            if (Current?.MainWindow is VoiceChanger.MainWindow main)
            {
                ShowMainWindow();
                main.OpenSettings(tab);
                return;
            }

            var settings = new SettingsWindow(tab);
            settings.Show();
        }

        public static void ShowHelp()
        {
            if (Current?.MainWindow is VoiceChanger.MainWindow main && main.IsVisible)
            {
                main.ShowHelp();
                return;
            }

            var help = new HelpWindow();
            help.Show();
        }

        /// <summary>오프라인 사용설명서(Docs\사용설명서.html)를 기본 브라우저로 연다.</summary>
        public static string OpenManual()
        {
            try
            {
                string manual = AppPaths.ManualPath;
                if (!File.Exists(manual))
                {
                    // 오래된 압축 프로그램이 한글 파일 이름을 깨뜨려 풀었을 수 있다 → Docs 폴더의 html 을 대신 연다
                    string? fallback = Directory.Exists(AppPaths.DocsDirectory)
                        ? Directory.EnumerateFiles(AppPaths.DocsDirectory, "*.htm*").OrderByDescending(f => new FileInfo(f).Length).FirstOrDefault()
                        : null;
                    if (fallback == null)
                    {
                        return $"설명서 파일이 없습니다: {manual}\n(build.bat 으로 다시 빌드하면 Output\\Docs 에 복사됩니다)";
                    }

                    Logger.Warn($"Manual not found at '{manual}', opening '{fallback}' instead.");
                    manual = fallback;
                }

                Process.Start(new ProcessStartInfo(manual) { UseShellExecute = true });
                return "설명서를 열었습니다.";
            }
            catch (Exception ex)
            {
                return $"설명서 열기 실패: {ex.Message}";
            }
        }

        public static void OpenFolder(string path)
        {
            try
            {
                Directory.CreateDirectory(path);
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                ErrorReporter.Report(ex, "폴더 열기", showDialog: false);
                ToastNotifier.Warning($"폴더를 열 수 없습니다: {ex.Message}");
            }
        }

        public static void ExitApp()
        {
            IsShuttingDown = true;
            Current?.Shutdown(0);
        }

        public static void RestartApp()
        {
            try
            {
                string? exe = Environment.ProcessPath;
                if (string.IsNullOrEmpty(exe))
                {
                    throw new InvalidOperationException("실행 파일 경로를 알 수 없습니다.");
                }

                Process.Start(new ProcessStartInfo(exe, "--restart") { UseShellExecute = false });
                ExitApp();
            }
            catch (Exception ex)
            {
                ErrorReporter.Report(ex, "앱 재시작");
            }
        }

        private static void TryStartRemote()
        {
            try
            {
                Remote?.Start();
            }
            catch (Exception ex)
            {
                Logger.Warn($"Remote start failed: {ex.Message}");
                ErrorReporter.Report(ex, "웹 리모컨 시작");
            }
        }

        private static void OnAnyWindowPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Handled)
            {
                return;
            }

            Key key = e.Key == Key.System ? e.SystemKey : e.Key;
            ModifierKeys mods = Keyboard.Modifiers;
            if (key == Key.R && (mods & (ModifierKeys.Control | ModifierKeys.Shift)) == (ModifierKeys.Control | ModifierKeys.Shift))
            {
                e.Handled = true;
                ResetUi();
            }
            else if (key == Key.F1 && mods == ModifierKeys.None && sender is not HelpWindow)
            {
                e.Handled = true;
                ShowHelp();
            }
            else if (key == Key.K && mods == ModifierKeys.Control && Keyboard.FocusedElement is not HotkeyBox && sender is not CommandPalette)
            {
                e.Handled = true;
                ShowCommandPalette(sender as Window);
            }
        }

        /// <summary>UI 효과음·애니메이션·Windows 10 둥근 창 설정을 즉시 반영(UI 스레드).</summary>
        private static void ApplyInterfaceSettings()
        {
            UiSettings s = Ui.Current;
            UiSounds.Configure(s.UiSoundsEnabled, s.UiSoundVolume, s.UiSoundsWhenInactive);
            Motion.Configure(s.AnimationsEnabled);
            if (NativeWindowStyle.UseRegionRounding != s.RoundedWindowsOnWin10)
            {
                NativeWindowStyle.UseRegionRounding = s.RoundedWindowsOnWin10;
                foreach (Window w in Current.Windows)
                {
                    if (w is ChromeWindow cw)
                    {
                        cw.Frame.RefreshShape();
                    }
                }
            }
        }

        /// <summary>모든 버튼 클릭에 작은 클릭음, 체크박스·토글에는 켜짐/꺼짐 소리(콤보박스 펼치기·스크롤 화살표는 제외).</summary>
        private static void OnAnyButtonClick(object sender, RoutedEventArgs e)
        {
            if (!ReferenceEquals(sender, e.OriginalSource) || sender is System.Windows.Controls.Primitives.RepeatButton)
            {
                return;
            }

            if (sender is System.Windows.Controls.Primitives.ToggleButton toggle)
            {
                if (toggle.TemplatedParent is System.Windows.Controls.ComboBox)
                {
                    return;
                }

                UiSounds.Play(toggle.IsChecked == true ? UiSound.ToggleOn : UiSound.ToggleOff);
                return;
            }

            UiSounds.Play(UiSound.Click);
        }

        /// <summary>도움말의 용어 사전 탭을 열고 그 용어를 보여 준다([?] 팝업·빠른 실행에서 사용).</summary>
        public static void ShowHelpTerm(string key)
        {
            if (Current?.MainWindow is VoiceChanger.MainWindow main && main.IsVisible)
            {
                main.ShowHelpTerm(key);
                return;
            }

            var help = new HelpWindow();
            help.Show();
            help.ShowTerm(key);
        }

        /// <summary>홈 화면 '시작하기'(빠른 시작) 체크리스트를 다시 보이게 한다.</summary>
        public static void ShowQuickStartAgain()
        {
            Ui.Update(x => x.QuickStartDismissed = false);
            ShowMainWindow();
            if (Current?.MainWindow is VoiceChanger.MainWindow main)
            {
                main.RefreshQuickStart();
            }
        }

        /// <summary>빠른 실행(Ctrl+K) 창 열기.</summary>
        public static void ShowCommandPalette(Window? owner)
        {
            try
            {
                CommandPalette.Open(BuildPaletteCommands(), owner ?? Current?.MainWindow);
            }
            catch (Exception ex)
            {
                ErrorReporter.Report(ex, "빠른 실행", false);
            }
        }

        /// <summary>빠른 실행 목록: 기능·창·폴더·효과음·프리셋·용어. 열 때마다 새로 만들어 효과음/프리셋 변경이 바로 반영된다.</summary>
        private static List<PaletteCommand> BuildPaletteCommands()
        {
            var list = new List<PaletteCommand>();
            VoiceChanger.MainWindow? main = Current?.MainWindow as VoiceChanger.MainWindow;
            void Add(string icon, string title, string category, string keywords, Action run, int priority = 0)
            {
                list.Add(new PaletteCommand(icon, title, category, keywords, run, priority));
            }

            Add("▶", Engine.IsRunning ? "엔진 끄기" : "엔진 켜기", "기능", "엔진 시작 정지 켜기 끄기 start stop engine", ToggleEngine, 60);
            Add("🎧", "내 목소리 비교 테스트 (4초)", "기능", "비교 테스트 원래 바뀐 목소리 듣기 확인 미리듣기 루프백", () => main?.StartVoiceCheck(), 58);
            Add("⛔", "패닉 (모든 변조·효과음 끄기)", "기능", "패닉 원래 목소리 끄기 panic", () => GamingSuite.Instance?.Controller.TogglePanic(), 50);
            Add("■", "효과음 전체 정지", "사운드보드", "정지 멈춤 stop all sounds", () => GamingSuite.Instance?.Soundboard.StopAll(), 48);
            Add("🎯", "HUD 켜기/끄기", "기능", "hud 오버레이 게임 화면", () => SetHudVisible(!Ui.Current.HudVisible), 46);
            Add("⇄", "프리셋 A/B 전환", "목소리", "에이비 비교 전환 ab compare", () => main?.TogglePresetAB(), 44);
            Add("🧪", "Voice Lab 열기 (체인 조립기)", "창", "보이스랩 체인 블록 효과 voicelab", () => main?.OpenVoiceLabWindow(), 42);
            Add("🎮", "Gaming 열기 (사운드보드·PTT·TTS·자막)", "창", "게이밍 사운드보드 ptt tts 자막 리플레이 배치", () => main?.OpenGamingWindow(), 40);
            Add("⚙", "설정 열기", "창", "설정 테마 레이아웃 settings", () => OpenSettings(SettingsTabs.Theme), 38);
            Add("🏠", "홈 화면 (Ctrl+1)", "화면", "홈 처음 메인 지금 목소리 모니터 home", () => main?.ShowPage("home"), 33);
            Add("🎭", "목소리 화면 · 프리셋·효과 체인 (Ctrl+2)", "화면", "목소리 프리셋 체인 발동 모드 voice preset", () => main?.ShowPage("voice"), 32);
            Add("🎵", "사운드보드 화면 (Ctrl+3)", "화면", "사운드보드 효과음 유튜브 추출 sounds", () => main?.ShowPage("sounds"), 31);
            Add("🎚", "오디오 화면 · 장치·볼륨 (Ctrl+4)", "화면", "오디오 장치 볼륨 마이크 송출 게인 모니터 audio device", () => main?.ShowPage("audio"), 30);
            Add("📜", "동작 기록(로그) 보기/숨기기", "창", "로그 기록 동작 log", () => Ui.Update(x => x.ShowLog = !x.ShowLog), 9);
            Add("🌗", "테마: 시스템 설정 따르기", "설정", "테마 시스템 자동 라이트 다크 밝게 어둡게 theme", ThemeManager.ApplyFollowSystem, 15);
            Add("☀", "테마: Apple 라이트", "설정", "테마 라이트 밝게 흰색 light theme", () => ThemeManager.ApplyPreset(ThemeManager.AppleLight), 14);
            Add("🌙", "테마: Apple 다크", "설정", "테마 다크 어둡게 검정 dark theme", () => ThemeManager.ApplyPreset(ThemeManager.AppleDark), 13);
            Add("🎨", "설정 > 인터페이스 (효과음·애니메이션)", "설정", "인터페이스 효과음 소리 애니메이션 둥근 창", () => OpenSettings(SettingsTabs.Interface), 20);
            Add("🩺", "원클릭 문제 해결", "설정", "문제 해결 진단 고치기 heal diagnostics", () => OpenSettings(SettingsTabs.Heal), 36);
            Add("📱", "스마트폰 리모컨 (QR)", "설정", "리모컨 휴대폰 qr remote", () => OpenSettings(SettingsTabs.Remote), 27);
            Add("🎚", "48kHz 맞추기 (사운드 제어판)", "설정", "샘플레이트 48000 48k 사운드 제어판 mmsys", OpenSoundControlPanel, 28);
            Add("❓", "도움말 (F1)", "도움말", "도움말 help f1 사용법", ShowHelp, 34);
            Add("📋", "빠른 시작 체크리스트 다시 보기", "도움말", "빠른 시작 처음 시작 체크리스트 온보딩", ShowQuickStartAgain, 26);
            Add("🧭", "첫 실행 마법사", "도움말", "마법사 처음 설정 wizard", () => FirstRunWizard.ShowWizard(Current?.MainWindow), 24);
            Add("📘", "사용설명서 열기", "도움말", "설명서 manual 문서", () => ToastNotifier.Info(OpenManual()), 22);
            Add("🗗", "미니 모드 전환", "창", "미니 작게 compact", () => main?.ToggleCompactMode(), 18);
            Add("🧹", "UI 긴급 초기화", "기능", "초기화 리셋 화면 복구 reset", ResetUi, 16);
            Add("📁", "AI 모델 폴더 열기", "폴더", "모델 models onnx 폴더", () => OpenFolder(AppPaths.ModelsDirectory), 14);
            Add("➕", "AI 목소리 모델 추가 (.onnx · RVC .pth)", "목소리", "모델 추가 넣기 onnx pth rvc 불러오기 add model", () => RvcConvertFlow.AddModels(Current?.MainWindow), 37);
            Add("🔁", "RVC 모델 변환 (.pth → .onnx)", "목소리", "rvc pth onnx 변환 내보내기 export convert 모델", () => RvcConvertFlow.PickAndConvert(Current?.MainWindow), 35);
            Add("📁", "효과음 폴더 열기", "폴더", "사운드 sounds 폴더", () => OpenFolder(AppPaths.SoundsDirectory), 12);
            Add("📁", "로그 폴더 열기", "폴더", "로그 logs 폴더", () => OpenFolder(AppPaths.LogsDirectory), 10);
            Add("📋", "AI에게 물어보기용 로그 복사", "도움말", "로그 복사 오류 ai 질문", () => ToastNotifier.Info(ErrorReporter.CopyAiReport()), 8);

            GamingSuite? suite = GamingSuite.Instance;
            if (suite != null)
            {
                foreach (SoundItem s in SoundboardMixer.DisplayOrder(suite.Soundboard.Sounds, false))
                {
                    Guid id = s.Id;
                    string star = s.Favorite ? "★ " : string.Empty;
                    Add(s.Icon, $"{star}효과음: {s.Name}", "사운드보드", $"효과음 사운드 재생 {s.Name} {s.Hotkey}", () => RunWithEngine(() =>
                    {
                        string? err = suite.Soundboard.PlayOrToggle(id);
                        if (err != null)
                        {
                            ToastNotifier.Warning(err);
                        }
                    }), s.Favorite ? 6 : 0);
                }
            }

            foreach (string preset in ListPresets())
            {
                string name = preset;
                Add("🎭", $"프리셋: {name}", "목소리", $"프리셋 목소리 {name}", () => _ = LoadPresetAsync(name), 0);
            }

            foreach (KeyValuePair<string, Glossary.Entry> kv in Glossary.PrimaryEntries)
            {
                string key = kv.Key;
                Add("📖", $"용어: {kv.Value.Title}", "용어 사전", $"용어 뜻 설명 {kv.Key} {kv.Value.Category}", () => ShowHelpTerm(key), -5);
            }

            return list;
        }

        /// <summary>Windows 사운드 제어판(재생/녹음 장치 속성 → 고급 → 48000Hz)을 연다.</summary>
        public static void OpenSoundControlPanel()
        {
            try
            {
                Process.Start(new ProcessStartInfo("control.exe", "mmsys.cpl") { UseShellExecute = true });
                ToastNotifier.Info("장치를 두 번 클릭 → '고급' 탭 → '2채널, 24비트, 48000Hz' 로 바꾸고 확인. 녹음 탭의 마이크·CABLE Output 도 같게 맞추세요.", "🎚 48kHz 맞추기");
            }
            catch (Exception ex)
            {
                ErrorReporter.Report(ex, "사운드 제어판 열기", false);
            }
        }

        private void InitStep(string name, Action action)
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                Logger.Error($"Startup step failed: {name}", ex);
                ErrorReporter.Report(ex, $"시작 단계: {name} (나머지 기능은 정상 동작)", showDialog: false);
                ToastNotifier.Show(ToastKind.Warning, "일부 기능을 시작하지 못했습니다", $"{name}: {ErrorReporter.Summarize(ex)}", force: true);
            }
        }

        private void AutoSync()
        {
            if (IsShuttingDown || Ui == null || !Ui.Current.GitHubAutoSync || !Backup.IsGitHubConfigured(out _))
            {
                return;
            }

            try
            {
                string result = Backup.UploadToGitHubAsync(Ui.Current.BackupIncludeSounds, null, CancellationToken.None, onlyIfChanged: true).GetAwaiter().GetResult();
                Logger.Info($"GitHub auto-sync: {result}");
            }
            catch (Exception ex)
            {
                Logger.Warn($"GitHub auto-sync failed: {ex.Message}");
            }
        }

        private static void SafeRun(Action action, string what)
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                Logger.Error($"Shutdown step failed: {what}", ex);
            }
        }

        private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            ErrorReporter.Report(e.Exception, "화면(UI) 동작");
            e.Handled = true;
        }

        private static void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
        {
            Exception? ex = e.ExceptionObject as Exception;
            Logger.Error($"Unhandled domain exception (terminating={e.IsTerminating}).", ex);
            if (e.IsTerminating)
            {
                ErrorReporter.WriteCrashFile(ex);
            }
            else if (ex != null)
            {
                ErrorReporter.Report(ex, "백그라운드 작업");
            }
        }

        private static void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
        {
            e.SetObserved();
            ErrorReporter.Report(e.Exception, "비동기 작업", showDialog: false);
        }
    }
}
