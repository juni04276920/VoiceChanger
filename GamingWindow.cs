// 파일경로: C:\VoiceChanger\GamingWindow.cs
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using NAudio.CoreAudioApi;
using VoiceChanger.Core;
using VoiceChanger.Core.Input;
using VoiceChanger.Modules.Gaming;
using VoiceChanger.UI;

namespace VoiceChanger
{
    /// <summary>3단계 게이밍 창(코드 전용 WPF): 사운드보드 / 유튜브 추출 / 게이밍 / TTS·STT / 리플레이·배치.</summary>
    public sealed class GamingWindow : ChromeWindow
    {
        private readonly GamingSuite _suite;
        private readonly DispatcherTimer _timer;
        private readonly WrapPanel _soundPanel = new WrapPanel();
        private readonly StackPanel _editor = new StackPanel { Margin = new Thickness(8) };
        private readonly TextBlock _gamingStatus = new TextBlock { FontSize = 14, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
        private readonly TextBlock _hotkeyStatus = new TextBlock { FontFamily = new FontFamily("Consolas, Malgun Gothic"), TextWrapping = TextWrapping.Wrap };
        private readonly TextBlock _extractStatus = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
        private readonly TextBlock _batchStatus = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
        private readonly TextBlock _replayStatus = new TextBlock { TextWrapping = TextWrapping.Wrap };
        private readonly TextBlock _ttsStatus = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.DarkOrange };
        private readonly TextBlock _sbStatus = new TextBlock { Foreground = Brushes.Gray };
        private readonly TextBox _sttLog = new TextBox { IsReadOnly = true, Height = 180, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, TextWrapping = TextWrapping.Wrap, FontFamily = new FontFamily("Consolas, Malgun Gothic") };
        private readonly ListBox _macroList = new ListBox { Height = 150 };
        private CancellationTokenSource? _extractCts;
        private CancellationTokenSource? _batchCts;
        private Guid _selectedSound;

        public GamingWindow(GamingSuite suite) : base(showTitleBar: true, buttons: CaptionButtons.All)
        {
            _suite = suite;
            Title = "Gaming Suite - Soundboard · Extractor · Valorant · TTS/STT · Replay";
            Width = 1080;
            Height = 760;
            MinWidth = 900;
            MinHeight = 600;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;

            var tabs = new TabControl { Margin = new Thickness(8) };
            tabs.Items.Add(new TabItem { Header = AppleUi.TabHeader(Icons.Music, "사운드보드"), Content = BuildSoundboardTab() });
            tabs.Items.Add(new TabItem { Header = AppleUi.TabHeader(Icons.Download, "유튜브 추출"), Content = BuildExtractorTab() });
            tabs.Items.Add(new TabItem { Header = AppleUi.TabHeader(Icons.Game, "발동 모드·단축키"), Content = BuildGamingTab() });
            tabs.Items.Add(new TabItem { Header = AppleUi.TabHeader(Icons.Microphone, "TTS · 자막 · 파일 재생"), Content = BuildTtsTab() });
            tabs.Items.Add(new TabItem { Header = AppleUi.TabHeader(Icons.History, "리플레이 · 일괄 변환"), Content = BuildReplayTab() });
            Body = tabs;

            _suite.Soundboard.SoundsChanged += OnSoundsChanged;
            _suite.Stt.LineRecognized += OnSttLine;
            _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(250) };
            _timer.Tick += (_, _) => RefreshStatus();
            Loaded += (_, _) =>
            {
                RebuildSoundButtons();
                _timer.Start();
            };
            Closed += (_, _) =>
            {
                _timer.Stop();
                _suite.Soundboard.SoundsChanged -= OnSoundsChanged;
                _suite.Stt.LineRecognized -= OnSttLine;
                _extractCts?.Cancel();
            };
        }

        private GamingSettings S => _suite.Settings.Current;

        /// <summary>메인 화면에서 효과음을 우클릭했을 때: 사운드보드 탭을 열고 그 효과음 편집기를 바로 보여 준다.</summary>
        public void EditSound(Guid id)
        {
            if (Content is TabControl tabs && tabs.Items.Count > 0)
            {
                tabs.SelectedIndex = 0;
            }

            if (_suite.Soundboard.Find(id) != null)
            {
                ShowEditor(id);
            }
        }

        // ======================= 사운드보드 =======================

        private UIElement BuildSoundboardTab()
        {
            var root = new Grid();
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(340) });

            var left = new DockPanel { Margin = new Thickness(8) };
            var toolbar = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
            toolbar.Children.Add(Btn("＋ 파일 추가", AddFilesAsync));
            toolbar.Children.Add(Btn("■ 전체 정지", () => _suite.Soundboard.StopAll()));
            toolbar.Children.Add(_sbStatus);
            DockPanel.SetDock(toolbar, Dock.Top);
            left.Children.Add(toolbar);

            var bus = new GroupBox { Header = HelpTip.Label("듀얼 버스 / 사이드톤 / BGM 덕킹", "듀얼 버스") };
            var busStack = new StackPanel();
            busStack.Children.Add(SliderRow("송출 볼륨(상대방)", 0, 200, S.SendVolume * 100, "%", v => _suite.Settings.Update(s => s.SendVolume = v / 100f, false)));
            busStack.Children.Add(SliderRow("모니터 볼륨(내 헤드셋)", 0, 200, S.MonitorVolume * 100, "%", v => _suite.Settings.Update(s => s.MonitorVolume = v / 100f, false)));

            var monitorRow = new WrapPanel { Margin = new Thickness(0, 4, 0, 4) };
            var deviceCombo = new ComboBox { MinWidth = 260, Margin = new Thickness(0, 0, 6, 0) };
            var devices = new List<AudioDeviceInfo> { new AudioDeviceInfo(string.Empty, "(시스템 기본 출력)", DataFlow.Render, false) };
            try
            {
                devices.AddRange(AudioDeviceService.GetDevices(DataFlow.Render));
            }
            catch (Exception ex)
            {
                Logger.Warn($"Monitor device list failed: {ex.Message}");
            }

            deviceCombo.ItemsSource = devices;
            deviceCombo.SelectedItem = devices.FirstOrDefault(d => d.Id == S.MonitorDeviceId) ?? devices[0];
            deviceCombo.SelectionChanged += (_, _) =>
            {
                if (deviceCombo.SelectedItem is AudioDeviceInfo d)
                {
                    _suite.Settings.Update(s => s.MonitorDeviceId = d.Id);
                    if (_suite.Monitor.IsRunning)
                    {
                        RestartMonitor();
                    }
                }
            };
            var monitorCheck = new CheckBox { Content = "모니터 출력 켜기", IsChecked = S.MonitorEnabled, VerticalAlignment = VerticalAlignment.Center };
            monitorCheck.Checked += (_, _) => { _suite.Settings.Update(s => s.MonitorEnabled = true); RestartMonitor(); };
            monitorCheck.Unchecked += (_, _) => { _suite.Settings.Update(s => s.MonitorEnabled = false); RunBackground(() => _suite.Monitor.Stop(), "모니터 출력 끄기"); };
            monitorRow.Children.Add(new TextBlock { Text = "헤드셋: ", VerticalAlignment = VerticalAlignment.Center });
            monitorRow.Children.Add(deviceCombo);
            monitorRow.Children.Add(monitorCheck);
            busStack.Children.Add(monitorRow);

            busStack.Children.Add(Check("내 변조 목소리 듣기(사이드톤)", S.SidetoneEnabled, on =>
            {
                _suite.Settings.Update(s => s.SidetoneEnabled = on);
                _suite.Monitor.ApplySettings();
            }));
            busStack.Children.Add(SliderRow("사이드톤 볼륨", 0, 200, S.SidetoneVolume * 100, "%", v => _suite.Settings.Update(s => s.SidetoneVolume = v / 100f, false)));
            busStack.Children.Add(Check("BGM 오토 덕킹", S.DuckingEnabled, on => _suite.Settings.Update(s => s.DuckingEnabled = on)));
            busStack.Children.Add(SliderRow("덕킹 임계값", -80, 0, S.DuckThresholdDb, "dB", v => _suite.Settings.Update(s => s.DuckThresholdDb = v, false)));
            busStack.Children.Add(SliderRow("덕킹 비율(BGM 남는 양)", 0, 100, S.DuckRatio * 100, "%", v => _suite.Settings.Update(s => s.DuckRatio = v / 100f, false)));
            busStack.Children.Add(SliderRow("페이드 다운", 5, 2000, S.DuckAttackMs, "ms", v => _suite.Settings.Update(s => s.DuckAttackMs = (int)v, false)));
            busStack.Children.Add(SliderRow("페이드 업(복구)", 10, 5000, S.DuckReleaseMs, "ms", v => _suite.Settings.Update(s => s.DuckReleaseMs = (int)v, false)));
            busStack.Children.Add(Btn("버스 설정 저장", () => _suite.Settings.Save()));
            bus.Content = busStack;
            DockPanel.SetDock(bus, Dock.Bottom);
            left.Children.Add(bus);

            left.Children.Add(new ScrollViewer { Content = _soundPanel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            Grid.SetColumn(left, 0);
            root.Children.Add(left);

            var editorBox = new GroupBox { Header = "선택한 효과음 설정", Content = new ScrollViewer { Content = _editor } };
            Grid.SetColumn(editorBox, 1);
            root.Children.Add(editorBox);
            return root;
        }

        private void RebuildSoundButtons()
        {
            _soundPanel.Children.Clear();
            foreach (SoundItem item in SoundboardMixer.DisplayOrder(_suite.Soundboard.Sounds, false))
            {
                Guid id = item.Id;
                var content = new StackPanel();
                content.Children.Add(new TextBlock { Text = item.Icon, FontSize = 22, HorizontalAlignment = HorizontalAlignment.Center });
                content.Children.Add(new TextBlock { Text = item.Favorite ? $"★ {item.Name}" : item.Name, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 120, HorizontalAlignment = HorizontalAlignment.Center });
                string flags = (item.Loop ? "🔁" : string.Empty) + (item.IsBgm ? "🎼" : string.Empty) + (string.IsNullOrEmpty(item.Hotkey) ? string.Empty : $" [{item.Hotkey}]");
                content.Children.Add(new TextBlock { Text = flags, FontSize = 10, HorizontalAlignment = HorizontalAlignment.Center });
                var button = new Button
                {
                    Content = content,
                    Width = 132,
                    Height = 84,
                    Margin = new Thickness(4),
                    Background = ParseBrush(item.Color),
                    Foreground = Brushes.White,
                    ToolTip = $"{item.FilePath}\n{item.DurationSeconds:0.0}s · 클릭=재생/정지(루프) · 우클릭=편집"
                };
                button.Click += (_, _) => App.RunWithEngine(() =>
                {
                    string? err = _suite.Soundboard.PlayOrToggle(id);
                    if (err != null)
                    {
                        _sbStatus.Text = err;
                    }
                    else if (!App.Ui.Current.QuickStartSoundTried)
                    {
                        App.Ui.Update(x => x.QuickStartSoundTried = true);
                    }
                }, "오디오 엔진을 켜는 중이에요. 켜지면 바로 효과음을 재생합니다.");
                button.MouseRightButtonUp += (_, _) => ShowEditor(id);
                _soundPanel.Children.Add(button);
            }

            if (_selectedSound != Guid.Empty)
            {
                ShowEditor(_selectedSound);
            }
        }

        private void ShowEditor(Guid id)
        {
            _selectedSound = id;
            _editor.Children.Clear();
            SoundItem? found = _suite.Soundboard.Find(id);
            if (found == null)
            {
                _editor.Children.Add(new TextBlock { Text = "효과음을 우클릭하면 설정이 표시됩니다.", Foreground = Brushes.Gray });
                return;
            }

            SoundItem edit = found.Clone();
            var name = new TextBox { Text = edit.Name };
            var hotkey = new HotkeyBox(edit.Hotkey);
            var color = new TextBox { Text = edit.Color };
            var icon = new TextBox { Text = edit.Icon };
            _editor.Children.Add(Labeled("이름", name));
            _editor.Children.Add(SliderRow("볼륨", 0, 200, edit.Volume * 100, "%", v => { edit.Volume = v / 100f; found.Volume = edit.Volume; }));
            _editor.Children.Add(SliderRow("재생 속도", 50, 200, edit.Speed * 100, "%", v => { edit.Speed = v / 100f; found.Speed = edit.Speed; }));
            _editor.Children.Add(Check("무한 루프", edit.Loop, on => edit.Loop = on));
            _editor.Children.Add(Check("중복 재생 허용(Polyphony)", edit.Polyphony, on => edit.Polyphony = on));
            _editor.Children.Add(Check("BGM 트랙(덕킹 대상)", edit.IsBgm, on => edit.IsBgm = on));
            _editor.Children.Add(Check("★ 즐겨찾기 (사운드보드 화면·빠른 실행에서 맨 앞에 표시)", edit.Favorite, on => edit.Favorite = on));
            _editor.Children.Add(Labeled("전역 단축키", hotkey));
            _editor.Children.Add(Labeled("버튼 색상(#RRGGBB)", color));
            _editor.Children.Add(Labeled("아이콘(이모지)", icon));
            _editor.Children.Add(new TextBlock { Text = $"파일: {edit.FilePath}", TextWrapping = TextWrapping.Wrap, Foreground = Brushes.Gray, Margin = new Thickness(0, 6, 0, 6) });
            var row = new WrapPanel();
            row.Children.Add(Btn("저장", () =>
            {
                edit.Name = name.Text;
                edit.Hotkey = hotkey.HotkeyText;
                edit.Color = color.Text.Trim();
                edit.Icon = icon.Text.Trim();
                string? conflict = HotkeyConflicts.Check(new[]
                {
                    new HotkeyConflicts.Binding(HotkeyConflicts.SoundId(id), $"효과음 '{edit.Name}'", edit.Hotkey)
                });
                if (conflict != null)
                {
                    ThemedMessageBox.Show(this, conflict, "Soundboard - 단축키 겹침", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                _suite.Soundboard.Update(edit);
                _sbStatus.Text = string.IsNullOrEmpty(edit.Hotkey) ? $"'{edit.Name}' 저장됨" : $"'{edit.Name}' 저장됨 · 단축키 {edit.Hotkey}";
            }));
            row.Children.Add(Btn("▶ 재생", () => App.RunWithEngine(() =>
            {
                string? err = _suite.Soundboard.Play(id);
                if (err != null)
                {
                    _sbStatus.Text = err;
                }
            })));
            row.Children.Add(Btn("■ 정지", () => _suite.Soundboard.Stop(id)));
            row.Children.Add(Btn("삭제", () =>
            {
                if (ThemedMessageBox.Show(this, $"'{edit.Name}' 을(를) 삭제할까요?", "Soundboard", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes)
                {
                    _selectedSound = Guid.Empty;
                    _suite.Soundboard.Remove(id);
                }
            }));
            _editor.Children.Add(row);
        }

        private async Task AddFilesAsync()
        {
            var dialog = new OpenFileDialog
            {
                Multiselect = true,
                Filter = "오디오 파일|*.wav;*.mp3;*.ogg;*.oga;*.flac;*.m4a;*.aac;*.wma;*.aiff;*.aif;*.opus;*.webm;*.mp4;*.mkv|모든 파일|*.*"
            };
            if (dialog.ShowDialog(this) != true)
            {
                return;
            }

            var progress = new Progress<string>(m => _sbStatus.Text = m);
            foreach (string file in dialog.FileNames)
            {
                try
                {
                    await _suite.Soundboard.AddAsync(file, null, progress, CancellationToken.None);
                }
                catch (Exception ex)
                {
                    _sbStatus.Text = $"추가 실패({Path.GetFileName(file)}): {ex.Message}";
                }
            }
        }

        /// <summary>장치/스레드 시작·정지처럼 잠시 걸릴 수 있는 작업을 화면 멈춤 없이 실행.</summary>
        private static void RunBackground(Action action, string what)
        {
            Task.Run(() =>
            {
                try
                {
                    action();
                }
                catch (Exception ex)
                {
                    VoiceChanger.Maintenance.ErrorReporter.Report(ex, what);
                }
            });
        }

        private void RestartMonitor()
        {
            Task.Run(() =>
            {
                try
                {
                    _suite.Monitor.Stop();
                    _suite.Monitor.Start();
                }
                catch (Exception ex)
                {
                    Dispatcher.BeginInvoke(new Action(() => _sbStatus.Text = $"모니터 출력 실패: {ex.Message}"));
                }
            });
        }

        private void OnSoundsChanged(object? sender, EventArgs e)
        {
            Dispatcher.BeginInvoke(new Action(RebuildSoundButtons));
        }

        // ======================= 유튜브 추출 =======================

        private UIElement BuildExtractorTab()
        {
            var stack = new StackPanel { Margin = new Thickness(12) };
            var url = new TextBox();
            var start = new TextBox { Width = 90, ToolTip = "예: 0:15 (비우면 처음부터)" };
            var end = new TextBox { Width = 90, ToolTip = "예: 0:22 (비우면 끝까지)" };
            var name = new TextBox { Width = 220 };
            stack.Children.Add(Labeled("유튜브/미디어 URL", url));
            var times = new WrapPanel { Margin = new Thickness(0, 4, 0, 4) };
            times.Children.Add(new TextBlock { Text = "시작 ", VerticalAlignment = VerticalAlignment.Center });
            times.Children.Add(start);
            times.Children.Add(new TextBlock { Text = "  끝 ", VerticalAlignment = VerticalAlignment.Center });
            times.Children.Add(end);
            times.Children.Add(new TextBlock { Text = "  버튼 이름 ", VerticalAlignment = VerticalAlignment.Center });
            times.Children.Add(name);
            stack.Children.Add(times);

            var buttons = new WrapPanel();
            buttons.Children.Add(Btn("⬇ 추출 → 사운드보드 등록", async () =>
            {
                _extractCts?.Cancel();
                _extractCts = new CancellationTokenSource();
                var progress = new Progress<string>(m => _extractStatus.Text = m);
                _extractStatus.Text = "시작...";
                ExtractResult r = await _suite.Extractor.ExtractAsync(url.Text, start.Text, end.Text, name.Text, progress, _extractCts.Token);
                _extractStatus.Text = r.Message;
                _extractStatus.Foreground = r.Success ? Brushes.ForestGreen : Brushes.Firebrick;
            }));
            buttons.Children.Add(Btn("취소", () => _extractCts?.Cancel()));
            buttons.Children.Add(Btn("도구 미리 설치(yt-dlp/ffmpeg)", async () =>
            {
                var progress = new Progress<string>(m => _extractStatus.Text = m);
                try
                {
                    await _suite.Tools.EnsureYtDlpAsync(progress, CancellationToken.None);
                    await _suite.Tools.EnsureFfmpegAsync(progress, CancellationToken.None);
                    _extractStatus.Text = "yt-dlp / ffmpeg 준비 완료";
                }
                catch (Exception ex)
                {
                    _extractStatus.Text = ex.Message;
                }
            }));
            stack.Children.Add(buttons);
            stack.Children.Add(_extractStatus);
            stack.Children.Add(new TextBlock
            {
                Text = "※ 본인이 사용 권한을 가진 콘텐츠만 추출하세요. 추출본은 Sounds\\Extracted 에 48kHz WAV 로 저장됩니다.",
                Foreground = Brushes.Gray,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 12, 0, 0)
            });
            return stack;
        }

        // ======================= 게이밍 =======================

        private UIElement BuildGamingTab()
        {
            var stack = new StackPanel { Margin = new Thickness(12) };
            stack.Children.Add(_gamingStatus);

            var modes = new[] { "항상 켜기(Always On)", "푸시투토크(PTT)", "토글", "보이스 감지" };
            var mode = new ComboBox { ItemsSource = modes, SelectedIndex = (int)S.Mode, Width = 240, HorizontalAlignment = HorizontalAlignment.Left };
            mode.SelectionChanged += (_, _) => _suite.Settings.Update(s => s.Mode = (ActivationMode)Math.Max(0, mode.SelectedIndex));
            stack.Children.Add(Labeled("발동 모드", mode, "발동 모드"));

            var ptt = new HotkeyBox(S.PushToTalkKey);
            var toggle = new HotkeyBox(S.ToggleKey);
            var panic = new HotkeyBox(S.PanicKey);
            var replay = new HotkeyBox(S.ReplayKey);
            var stopSounds = new HotkeyBox(S.StopSoundsKey);
            stack.Children.Add(Labeled("푸시투토크 키", ptt, "PTT"));
            stack.Children.Add(Labeled("토글 키", toggle));
            stack.Children.Add(Labeled("패닉 키", panic, "패닉"));
            stack.Children.Add(Labeled("리플레이 저장 키", replay, "리플레이"));
            stack.Children.Add(Labeled("사운드 전체 정지 키", stopSounds));
            stack.Children.Add(HelpTip.Label("보이스 감지 설정", "보이스 감지", 0, true));
            stack.Children.Add(SliderRow("보이스 감지 임계값", -80, 0, S.VadThresholdDb, "dB", v => _suite.Settings.Update(s => s.VadThresholdDb = v, false)));
            stack.Children.Add(SliderRow("보이스 감지 유지", 50, 3000, S.VadHangMs, "ms", v => _suite.Settings.Update(s => s.VadHangMs = (int)v, false)));

            var row = new WrapPanel { Margin = new Thickness(0, 6, 0, 6) };
            row.Children.Add(Btn("단축키 적용/저장", () =>
            {
                string? conflict = HotkeyConflicts.Check(new[]
                {
                    new HotkeyConflicts.Binding(HotkeyConflicts.PushToTalkId, "푸시투토크", ptt.HotkeyText),
                    new HotkeyConflicts.Binding(HotkeyConflicts.ToggleId, "토글", toggle.HotkeyText),
                    new HotkeyConflicts.Binding(HotkeyConflicts.PanicId, "패닉", panic.HotkeyText),
                    new HotkeyConflicts.Binding(HotkeyConflicts.ReplayId, "리플레이 저장", replay.HotkeyText),
                    new HotkeyConflicts.Binding(HotkeyConflicts.StopSoundsId, "효과음 전체 정지", stopSounds.HotkeyText)
                });
                if (conflict != null)
                {
                    ThemedMessageBox.Show(this, conflict, "단축키 겹침", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                _suite.Settings.Update(s =>
                {
                    s.PushToTalkKey = ptt.HotkeyText;
                    s.ToggleKey = toggle.HotkeyText;
                    s.PanicKey = panic.HotkeyText;
                    s.ReplayKey = replay.HotkeyText;
                    s.StopSoundsKey = stopSounds.HotkeyText;
                });
                _suite.Controller.ApplyHotkeys();
                ToastNotifier.Success("단축키를 저장하고 바로 적용했어요. 아래 '단축키 상태'에서 등록 결과를 확인하세요.", "🎮 단축키");
            }));
            row.Children.Add(Btn("단축키 강제 재등록", () => _suite.Hotkeys.ReRegisterAll()));
            var panicBtn = Btn("⛔ 패닉 (원래 목소리)", () => _suite.Controller.TogglePanic());
            panicBtn.Background = Brushes.Firebrick;
            panicBtn.Foreground = Brushes.White;
            row.Children.Add(panicBtn);
            stack.Children.Add(row);
            stack.Children.Add(new GroupBox { Header = "단축키 상태", Content = _hotkeyStatus });
            stack.Children.Add(new TextBlock
            {
                Text = "단축키는 표준 Windows API(RegisterHotKey/GetAsyncKeyState)만 사용합니다. 키보드 후킹·게임 메모리 접근이 없어 안티치트(뱅가드)와 충돌할 가능성을 낮췄습니다. 키 이름 예: Ctrl+Alt+P, F9, XButton1(마우스 옆 버튼).",
                Foreground = Brushes.Gray,
                TextWrapping = TextWrapping.Wrap
            });
            return new ScrollViewer { Content = stack };
        }

        // ======================= TTS / STT =======================

        private UIElement BuildTtsTab()
        {
            var stack = new StackPanel { Margin = new Thickness(12) };
            var text = new TextBox { Height = 60, TextWrapping = TextWrapping.Wrap, AcceptsReturn = false };
            stack.Children.Add(HelpTip.Label("채팅 TTS (Voice Lab 체인을 통과해 캐릭터 목소리로 송출)", "TTS", 0, true));
            stack.Children.Add(text);

            var voices = new List<string> { string.Empty };
            voices.AddRange(_suite.Tts.GetVoices());
            var voiceCombo = new ComboBox { ItemsSource = voices, SelectedItem = voices.Contains(S.TtsVoice) ? S.TtsVoice : string.Empty, Width = 280 };
            voiceCombo.SelectionChanged += (_, _) => _suite.Settings.Update(s => s.TtsVoice = voiceCombo.SelectedItem as string ?? string.Empty);
            var ttsRow = new WrapPanel { Margin = new Thickness(0, 4, 0, 4) };
            ttsRow.Children.Add(Btn("🔊 말하기", async () => await SpeakAsync(text.Text)));
            ttsRow.Children.Add(Btn("중지", () => _suite.Tts.Cancel()));
            ttsRow.Children.Add(new TextBlock { Text = "  음성 ", VerticalAlignment = VerticalAlignment.Center });
            ttsRow.Children.Add(voiceCombo);
            stack.Children.Add(ttsRow);
            stack.Children.Add(SliderRow("말하기 속도", -10, 10, S.TtsRate, "", v => _suite.Settings.Update(s => s.TtsRate = (int)Math.Round(v), false)));
            stack.Children.Add(Check("TTS 중 내 마이크 음소거", S.TtsMuteMic, on => _suite.Settings.Update(s => s.TtsMuteMic = on)));
            stack.Children.Add(_ttsStatus);

            stack.Children.Add(new TextBlock { Text = "브리핑 매크로 (더블클릭 = 송출)", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 10, 0, 2) });
            _macroList.ItemsSource = _suite.Macros.Macros;
            _macroList.MouseDoubleClick += async (_, _) =>
            {
                if (_macroList.SelectedItem is string m)
                {
                    await SpeakAsync(m);
                }
            };
            stack.Children.Add(_macroList);
            var macroRow = new WrapPanel();
            macroRow.Children.Add(Btn("입력란 내용을 매크로로 추가", () =>
            {
                _suite.Macros.Add(text.Text);
                _macroList.ItemsSource = _suite.Macros.Macros;
            }));
            macroRow.Children.Add(Btn("선택 매크로 삭제", () =>
            {
                _suite.Macros.RemoveAt(_macroList.SelectedIndex);
                _macroList.ItemsSource = _suite.Macros.Macros;
            }));
            stack.Children.Add(macroRow);

            stack.Children.Add(BuildFilePlayerSection());
            FrameworkElement sttTitle = HelpTip.Label("실시간 자막(STT) · OBS 연동", "STT", 0, true);
            sttTitle.Margin = new Thickness(0, 14, 0, 2);
            stack.Children.Add(sttTitle);
            var engine = new ComboBox { ItemsSource = new[] { "Whisper (whisper.cpp, 한국어 권장)", "Windows SAPI" }, SelectedIndex = (int)S.SttEngine, Width = 260 };
            engine.SelectionChanged += (_, _) => _suite.Settings.Update(s => s.SttEngine = (SttEngineKind)Math.Max(0, engine.SelectedIndex));
            var source = new ComboBox { ItemsSource = new[] { "변조 전(원본)", "변조 후", "둘 다" }, SelectedIndex = (int)S.SttSource, Width = 160 };
            source.SelectionChanged += (_, _) =>
            {
                _suite.Settings.Update(s => s.SttSource = (SttSourceKind)Math.Max(0, source.SelectedIndex));
                if (_suite.Stt.IsRunning)
                {
                    // 자막 스레드 종료 대기(최대 3초)가 화면을 멈추지 않도록 백그라운드에서
                    RunBackground(() =>
                    {
                        _suite.Stt.Stop();
                        _suite.Stt.Start();
                    }, "자막 재시작");
                }
            };
            var lang = new TextBox { Text = S.SttLanguage, Width = 60 };
            lang.LostFocus += (_, _) => _suite.Settings.Update(s => s.SttLanguage = lang.Text);
            var sttRow = new WrapPanel();
            sttRow.Children.Add(engine);
            sttRow.Children.Add(new TextBlock { Text = "  소스 ", VerticalAlignment = VerticalAlignment.Center });
            sttRow.Children.Add(source);
            sttRow.Children.Add(new TextBlock { Text = "  언어 ", VerticalAlignment = VerticalAlignment.Center });
            sttRow.Children.Add(lang);
            stack.Children.Add(sttRow);

            var sttButtons = new WrapPanel { Margin = new Thickness(0, 4, 0, 4) };
            sttButtons.Children.Add(Check("자막 켜기", S.SttEnabled, on =>
            {
                _suite.Settings.Update(s => s.SttEnabled = on);
                RunBackground(() =>
                {
                    if (on)
                    {
                        _suite.Stt.Start();
                    }
                    else
                    {
                        _suite.Stt.Stop();
                    }
                }, on ? "자막 켜기" : "자막 끄기");
            }));
            sttButtons.Children.Add(Btn("Whisper 설치(base 모델 ~150MB)", async () =>
            {
                var progress = new Progress<string>(m => _ttsStatus.Text = m);
                try
                {
                    await _suite.Tools.EnsureWhisperAsync(S.WhisperModel, progress, CancellationToken.None);
                    _ttsStatus.Text = "Whisper 준비 완료";
                }
                catch (Exception ex)
                {
                    _ttsStatus.Text = $"Whisper 설치 실패: {ex.Message}";
                }
            }));
            sttButtons.Children.Add(Btn("자막 파일 위치 열기", () => OpenFolder(Path.GetDirectoryName(_suite.Stt.SubtitlePath) ?? AppPaths.BaseDirectory)));
            stack.Children.Add(sttButtons);
            stack.Children.Add(new TextBlock { Text = $"OBS: 텍스트(GDI+) 소스 → '파일에서 읽기' → {_suite.Stt.SubtitlePath}", Foreground = Brushes.Gray, TextWrapping = TextWrapping.Wrap });
            stack.Children.Add(_sttLog);
            return new ScrollViewer { Content = stack };
        }

        /// <summary>음성 파일을 마이크처럼 재생(현재 체인으로 변조) - 끌어다 놓기 / 파일 선택 / 정지.</summary>
        private UIElement BuildFilePlayerSection()
        {
            var box = new StackPanel { Margin = new Thickness(0, 14, 0, 0) };
            box.Children.Add(HelpTip.Label("🎙 음성 파일을 마이크처럼 재생 (변조 적용)", "파일 재생", 0, true));
            var status = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
            status.SetResourceReference(TextBlock.ForegroundProperty, "Theme.Muted");
            status.Text = "녹음 파일을 끌어다 놓거나 [파일 선택]을 누르세요. 말하지 않고도 AI 모델·프리셋을 시험할 수 있어요.";
            var mute = new CheckBox { Content = "재생하는 동안 실제 마이크 소리는 내보내지 않기", IsChecked = true, Margin = new Thickness(0, 4, 0, 4) };
            var drop = new Border
            {
                AllowDrop = true,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(12),
                Background = Brushes.Transparent,
                Child = new TextBlock { Text = "여기에 음성/오디오 파일을 끌어다 놓기", HorizontalAlignment = HorizontalAlignment.Center }
            };
            drop.SetResourceReference(Border.BorderBrushProperty, "Theme.Border");

            async Task PlayAsync(string file)
            {
                if (!App.Engine.IsRunning)
                {
                    App.EnsureEngineStarted();
                    status.Text = "엔진을 켜는 중...";
                }

                var progress = new Progress<string>(m => status.Text = m);
                bool muteMic = mute.IsChecked == true;
                string result = await Task.Run(() => _suite.FilePlayer.PlayAsync(file, muteMic, progress));
                status.Text = result;
            }

            drop.DragOver += (_, e) =>
            {
                e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
                e.Handled = true;
            };
            drop.Drop += async (_, e) =>
            {
                if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
                {
                    await PlayAsync(files[0]);
                }
            };

            var row = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
            row.Children.Add(Btn("📂 파일 선택", async () =>
            {
                var dlg = new Microsoft.Win32.OpenFileDialog
                {
                    Title = "변조해서 재생할 음성/오디오 파일",
                    Filter = "오디오·영상|*.wav;*.mp3;*.ogg;*.oga;*.flac;*.m4a;*.aac;*.wma;*.aiff;*.aif;*.opus;*.webm;*.mp4;*.mkv|모든 파일|*.*"
                };
                if (dlg.ShowDialog(this) == true)
                {
                    await PlayAsync(dlg.FileName);
                }
            }));
            row.Children.Add(Btn("⏹ 정지", () =>
            {
                _suite.FilePlayer.Stop();
                status.Text = "재생을 멈췄습니다.";
            }));
            box.Children.Add(drop);
            box.Children.Add(mute);
            box.Children.Add(row);
            box.Children.Add(status);
            return box;
        }

        private async Task SpeakAsync(string text)
        {
            if (!App.Engine.IsRunning)
            {
                App.EnsureEngineStarted();
                _ttsStatus.Text = "엔진을 켜는 중... 켜지면 바로 송출합니다.";
            }
            else
            {
                _ttsStatus.Text = "합성 중...";
            }

            string? warn = await _suite.Tts.SpeakAsync(text);
            _ttsStatus.Text = warn ?? "송출 완료";
        }

        private void OnSttLine(SttLine line)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                _sttLog.AppendText(line + Environment.NewLine);
                if (_sttLog.Text.Length > 30000)
                {
                    _sttLog.Text = _sttLog.Text.Substring(_sttLog.Text.Length - 15000);
                }

                _sttLog.ScrollToEnd();
            }));
        }

        // ======================= 리플레이 / 배치 =======================

        private UIElement BuildReplayTab()
        {
            var stack = new StackPanel { Margin = new Thickness(12) };
            stack.Children.Add(HelpTip.Label("30초 리플레이 버퍼(변조된 내 목소리)", "리플레이", 0, true));
            var row = new WrapPanel { Margin = new Thickness(0, 4, 0, 4) };
            row.Children.Add(Btn("⏺ 지금 저장", async () => _replayStatus.Text = await _suite.SaveReplayAsync()));
            row.Children.Add(Btn("녹음 폴더 열기", () => OpenFolder(AppPaths.RecordingsDirectory)));
            stack.Children.Add(row);
            stack.Children.Add(_replayStatus);

            FrameworkElement batchTitle = HelpTip.Label("파일 일괄 변조 (현재 Voice Lab 프리셋 적용)", "배치 변환", 0, true);
            batchTitle.Margin = new Thickness(0, 16, 0, 4);
            stack.Children.Add(batchTitle);
            var drop = new Border
            {
                Height = 140,
                BorderBrush = Brushes.SteelBlue,
                BorderThickness = new Thickness(2),
                Background = new SolidColorBrush(Color.FromArgb(0x20, 0x46, 0x82, 0xB4)),
                AllowDrop = true,
                Child = new TextBlock
                {
                    Text = "여기에 오디오/비디오 파일을 끌어다 놓으세요\n(결과: Exports 폴더, 비디오는 영상 유지 + 변조 오디오 MP4)",
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    TextAlignment = TextAlignment.Center
                }
            };
            drop.Drop += async (_, e) =>
            {
                if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
                {
                    await RunBatchAsync(files);
                }
            };
            stack.Children.Add(drop);
            var batchRow = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
            batchRow.Children.Add(Btn("파일 선택...", async () =>
            {
                var dialog = new OpenFileDialog { Multiselect = true, Filter = "미디어|*.wav;*.mp3;*.ogg;*.flac;*.m4a;*.mp4;*.mkv;*.mov;*.avi;*.webm|모든 파일|*.*" };
                if (dialog.ShowDialog(this) == true)
                {
                    await RunBatchAsync(dialog.FileNames);
                }
            }));
            batchRow.Children.Add(Btn("취소", () => _batchCts?.Cancel()));
            batchRow.Children.Add(Btn("내보내기 폴더 열기", () => OpenFolder(AppPaths.ExportsDirectory)));
            stack.Children.Add(batchRow);
            stack.Children.Add(_batchStatus);
            stack.Children.Add(new TextBlock
            {
                Text = "※ 오디오 트랙 전체에 체인을 적용합니다(배경음 분리 없음). AI 블록이 포함되면 실시간 속도로 변환됩니다.",
                Foreground = Brushes.Gray,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 8, 0, 0)
            });
            return stack;
        }

        private async Task RunBatchAsync(string[] files)
        {
            _batchCts?.Cancel();
            _batchCts = new CancellationTokenSource();
            var progress = new Progress<string>(m => _batchStatus.Text = m);
            try
            {
                IReadOnlyList<string> outputs = await _suite.Batch.ConvertAsync(files, progress, _batchCts.Token);
                _batchStatus.Text = $"완료: {outputs.Count}/{files.Length}개 → {AppPaths.ExportsDirectory}";
            }
            catch (OperationCanceledException)
            {
                _batchStatus.Text = "배치 변환 취소됨";
            }
            catch (Exception ex)
            {
                _batchStatus.Text = $"배치 변환 실패: {ex.Message}";
            }
        }

        // ======================= 상태 =======================

        private void RefreshStatus()
        {
            _gamingStatus.Text = _suite.Controller.Describe();
            _gamingStatus.Foreground = _suite.Controller.IsPanic ? Brushes.Firebrick : (_suite.Controller.ModulationActive ? Brushes.ForestGreen : Brushes.Gray);
            IEnumerable<string> lines = _suite.Controller.HotkeyStatus.Select(kv => $"{kv.Key,-14}: {kv.Value}");
            int soundKeys = _suite.Hotkeys.Bindings.Count(b => b.Id.StartsWith(GamingSuite.SoundHotkeyPrefix, StringComparison.Ordinal));
            _hotkeyStatus.Text = string.Join(Environment.NewLine, lines) + $"{Environment.NewLine}효과음 단축키: {soundKeys}개";
            _replayStatus.Text = _replayStatus.Text.StartsWith("리플레이", StringComparison.Ordinal)
                ? _replayStatus.Text
                : $"버퍼: {_suite.Replay.BufferedSeconds:0.0}/{_suite.Replay.Seconds}초";
            string monitor = _suite.Monitor.IsRunning ? $"모니터: {_suite.Monitor.DeviceName}" : (_suite.Monitor.LastError != null ? $"모니터 오류: {_suite.Monitor.LastError}" : "모니터: 꺼짐");
            if (!_sbStatus.Text.Contains("실패") && !_sbStatus.Text.Contains('%'))
            {
                _sbStatus.Text = $"  재생 중 {_suite.Soundboard.ActiveVoiceCount}  |  덕킹 {_suite.Soundboard.DuckGain * 100:0}%  |  {monitor}  |  엔진 {(App.Engine.IsRunning ? "실행 중" : "정지(재생하려면 Start)")}";
            }

            if (_suite.Stt.LastWarning != null && string.IsNullOrEmpty(_ttsStatus.Text))
            {
                _ttsStatus.Text = _suite.Stt.LastWarning;
            }
        }

        // ======================= UI 헬퍼 =======================

        private static Button Btn(string text, Action onClick)
        {
            var b = new Button { Content = text, Margin = new Thickness(0, 0, 6, 4), Padding = new Thickness(10, 4, 10, 4), MinWidth = 0 };
            b.Click += (_, _) => onClick();
            return b;
        }

        private Button Btn(string text, Func<Task> onClick)
        {
            var b = new Button { Content = text, Margin = new Thickness(0, 0, 6, 4), Padding = new Thickness(10, 4, 10, 4), MinWidth = 0 };
            b.Click += async (_, _) =>
            {
                b.IsEnabled = false;
                try
                {
                    await onClick();
                }
                catch (Exception ex)
                {
                    Logger.Error("UI action failed.", ex);
                    ThemedMessageBox.Show(this, ex.Message, "Gaming Suite", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
                finally
                {
                    b.IsEnabled = true;
                }
            };
            return b;
        }

        private static CheckBox Check(string text, bool value, Action<bool> onChange)
        {
            var c = new CheckBox { Content = text, IsChecked = value, Margin = new Thickness(0, 3, 12, 3), VerticalAlignment = VerticalAlignment.Center };
            c.Checked += (_, _) => onChange(true);
            c.Unchecked += (_, _) => onChange(false);
            return c;
        }

        private static UIElement Labeled(string label, FrameworkElement control, string? helpKey = null)
        {
            var grid = new Grid { Margin = new Thickness(0, 3, 0, 3) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(170) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            FrameworkElement t = helpKey == null ? new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center } : HelpTip.Label(label, helpKey);
            grid.Children.Add(t);
            Grid.SetColumn(control, 1);
            grid.Children.Add(control);
            return grid;
        }

        private static UIElement SliderRow(string label, double min, double max, double value, string unit, Action<float> onChange)
        {
            var grid = new Grid { Margin = new Thickness(0, 2, 0, 2) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(70) });
            var name = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center };
            var valueText = new TextBlock { Text = $"{value:0} {unit}", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0) };
            var slider = new Slider { Minimum = min, Maximum = max, Value = Math.Clamp(value, min, max), VerticalAlignment = VerticalAlignment.Center };
            slider.ValueChanged += (_, e) =>
            {
                valueText.Text = $"{e.NewValue:0} {unit}";
                onChange((float)e.NewValue);
            };
            grid.Children.Add(name);
            Grid.SetColumn(slider, 1);
            grid.Children.Add(slider);
            Grid.SetColumn(valueText, 2);
            grid.Children.Add(valueText);
            return grid;
        }

        private static Brush ParseBrush(string color)
        {
            try
            {
                object? c = ColorConverter.ConvertFromString(color);
                if (c is Color col)
                {
                    var b = new SolidColorBrush(col);
                    b.Freeze();
                    return b;
                }
            }
            catch (FormatException)
            {
                // 기본색 사용
            }

            return Brushes.SteelBlue;
        }

        private static void OpenFolder(string path)
        {
            try
            {
                Directory.CreateDirectory(path);
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                Logger.Warn($"Open folder failed: {ex.Message}");
            }
        }
    }
}
