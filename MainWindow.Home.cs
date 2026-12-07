// 파일경로: C:\VoiceChanger\MainWindow.Home.cs
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using VoiceChanger.Core;
using VoiceChanger.Maintenance;
using VoiceChanger.Modules.Gaming;
using VoiceChanger.UI;

namespace VoiceChanger
{
    /// <summary>
    /// 메인 창 '홈' 화면: 지금 목소리(이전/다음) · 시작하기 체크리스트 · 실시간 모니터(파형·레벨) · 내 목소리 테스트,
    /// 그리고 머리글 오른쪽의 연결 상태 뱃지(마이크·송출·48kHz·지연, 누르면 바로 고치는 곳으로).
    /// </summary>
    public sealed partial class MainWindow
    {
        // ---- 지금 목소리 ----
        private readonly TextBlock _heroVoice = new TextBlock { FontSize = 26, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, Text = "-" };
        private readonly TextBlock _heroState = new TextBlock { FontSize = 12.5, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        private readonly Ellipse _heroDot = AppleUi.Dot("Theme.Muted", 8);
        private string _heroDotKey = string.Empty;

        // ---- 실시간 모니터 ----
        private readonly AudioVisualizer _visualizer = new AudioVisualizer { Height = 170, Margin = new Thickness(0, 0, 0, 14) };
        private readonly ProgressBar _micMeter = new ProgressBar { Height = 6, Maximum = 100 };
        private readonly ProgressBar _outMeter = new ProgressBar { Height = 6, Maximum = 100 };
        private readonly TextBlock _micText = new TextBlock { Width = 64, TextAlignment = TextAlignment.Right };
        private readonly TextBlock _outText = new TextBlock { Width = 64, TextAlignment = TextAlignment.Right };
        private string _micMeterKey = string.Empty;

        // ---- 내 목소리 테스트 ----
        private readonly Button _voiceCheckButton = new Button { ToolTip = "4초 동안 말하면 ① 원래 목소리 → ② 바뀐 목소리 순서로 내 헤드셋에만 들려줘요(상대방에게는 안 감)" };
        private readonly TextBlock _voiceCheckStatus = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 10, 0, 0) };

        // ---- 머리글 상태 뱃지 ----
        private readonly StackPanel _statusBadges = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 4, 0) };
        private readonly StatusBadge _micBadge = new StatusBadge("마이크 상태");
        private readonly StatusBadge _cableBadge = new StatusBadge("송출 장치 상태");
        private readonly StatusBadge _rateBadge = new StatusBadge("샘플레이트 상태");
        private readonly StatusBadge _latencyBadge = new StatusBadge("지연시간");
        private bool? _badgesCompact;

        // ---- 시작하기(빠른 시작) ----
        private readonly Border _quickStartCard = new Border { Visibility = Visibility.Collapsed };
        private readonly StackPanel _quickStartSteps = new StackPanel();
        private readonly TextBlock _quickStartProgress = new TextBlock { FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
        private readonly ProgressBar _quickStartBar = new ProgressBar { Height = 4, Maximum = 1, Margin = new Thickness(0, 10, 0, 6) };
        private readonly List<(Button Row, TextBlock Mark, TextBlock Title, Func<bool> Done)> _quickChecks = new List<(Button Row, TextBlock Mark, TextBlock Title, Func<bool> Done)>();
        private bool _quickStartCelebrated;

        private UIElement BuildHomePage()
        {
            var page = new StackPanel();
            page.Children.Add(BuildHeroCard());
            BuildQuickStartCard();
            page.Children.Add(_quickStartCard);

            // 실시간 모니터
            var monitor = new StackPanel();
            monitor.Children.Add(AppleUi.Header("실시간 모니터", "말하면 파형과 레벨이 움직여요. 막대가 빨갛게 꽉 차면 오디오 화면에서 마이크 게인을 내리세요."));
            monitor.Children.Add(_visualizer);
            monitor.Children.Add(MeterRow("마이크", _micMeter, _micText, "입력"));
            monitor.Children.Add(MeterRow("송출", _outMeter, _outText, "송출"));
            Border monitorCard = AppleUi.Card(monitor);

            // 내 목소리 테스트
            var check = new StackPanel();
            check.Children.Add(AppleUi.Header("내 목소리 들어보기", "4초 동안 말하면 ① 원래 목소리 → ② 바뀐 목소리 순서로 내 헤드셋에만 들려줘요. 상대방에게는 가지 않아요.", "비교 테스트"));
            _voiceCheckButton.Content = AppleUi.Content(Icons.Headphone, "비교 테스트 시작 (4초)");
            AppleUi.Apply(_voiceCheckButton, "PrimaryButton");
            _voiceCheckButton.HorizontalAlignment = HorizontalAlignment.Left;
            _voiceCheckButton.Click += (_, _) => StartVoiceCheck();
            check.Children.Add(_voiceCheckButton);
            _voiceCheckStatus.SetResourceReference(TextBlock.ForegroundProperty, "Theme.Muted");
            _voiceCheckStatus.Text = "테스트 중에는 같은 버튼을 다시 누르면 멈춰요.";
            check.Children.Add(_voiceCheckStatus);
            check.Children.Add(AppleUi.Separator());
            var shortcuts = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
            shortcuts.Children.Add(MakeButton("A/B 번갈아 듣기", TogglePresetAB, "목소리 화면에서 A·B 로 지정한 두 프리셋을 번갈아 적용", Icons.Switch));
            shortcuts.Children.Add(MakeButton("음성 파일로 테스트", PlayVoiceFileDialog, "녹음/음성 파일을 마이크처럼 흘려 현재 목소리로 바꿔 들어 봐요", Icons.Record));
            check.Children.Add(shortcuts);
            Border checkCard = AppleUi.Card(check);

            page.Children.Add(new AdaptiveColumns(monitorCard, checkCard, threshold: 860, firstWeight: 1.35, secondWeight: 1));
            return page;
        }

        private UIElement BuildHeroCard()
        {
            var dock = new DockPanel { LastChildFill = true };
            var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
            Button prev = MakeButton("이전", () => _ = StepPresetAsync(-1), "이전 목소리 프리셋", Icons.ChevronLeft);
            Button next = MakeButton("다음", () => _ = StepPresetAsync(1), "다음 목소리 프리셋", Icons.ChevronRight);
            Button all = MakeButton("목소리 고르기", () => Navigate(Page.Voice, animate: true, save: true), "프리셋 목록과 효과 체인 보기 (Ctrl+2)", null, "PlainButton");
            prev.Margin = new Thickness(0, 0, 6, 0);
            next.Margin = new Thickness(0, 0, 6, 0);
            all.Margin = new Thickness(0);
            actions.Children.Add(prev);
            actions.Children.Add(next);
            actions.Children.Add(all);
            DockPanel.SetDock(actions, Dock.Right);
            dock.Children.Add(actions);

            var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            left.Children.Add(MutedText("지금 목소리"));
            left.Children.Add(_heroVoice);
            var stateRow = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 4, 0, 0) };
            _heroDot.Margin = new Thickness(0, 1, 8, 0);
            DockPanel.SetDock(_heroDot, Dock.Left);
            stateRow.Children.Add(_heroDot);
            _heroState.SetResourceReference(TextBlock.ForegroundProperty, "Theme.Muted");
            stateRow.Children.Add(_heroState);
            left.Children.Add(stateRow);
            dock.Children.Add(left);
            Border card = AppleUi.Card(dock);
            card.Padding = new Thickness(22, 18, 18, 18);
            return card;
        }

        /// <summary>지금 목소리 카드: 이름과 상태(꺼짐 / 변조 중 · 발동 모드 / 패닉). 바뀐 값만 다시 그린다.</summary>
        private void UpdateHero(StatusSnapshot st)
        {
            if (!string.Equals(_heroVoice.Text, st.VoiceName, StringComparison.Ordinal))
            {
                _heroVoice.Text = st.VoiceName;
            }

            GamingSuite? suite = GamingSuite.Instance;
            string text;
            string key;
            if (!App.Engine.IsRunning)
            {
                text = App.Engine.State == EngineState.Faulted
                    ? "엔진에 문제가 생겼어요. 왼쪽 아래 [다시 시작]을 누르거나 문제 해결을 열어 보세요."
                    : "엔진이 꺼져 있어요. 왼쪽 아래 [시작]을 누르면 마이크 → 변조 → 송출이 켜져요.";
                key = App.Engine.State == EngineState.Faulted ? "Theme.Danger" : "Theme.Muted";
            }
            else if (suite?.Controller.IsPanic == true)
            {
                text = "패닉 모드 — 원래 목소리로 나가고 있어요(패닉을 다시 누르면 해제).";
                key = "Theme.Danger";
            }
            else
            {
                string mode = (suite?.Settings.Current.Mode ?? ActivationMode.AlwaysOn) switch
                {
                    ActivationMode.PushToTalk => "푸시투토크(키를 누르는 동안만)",
                    ActivationMode.Toggle => "토글(키로 켜고 끄기)",
                    ActivationMode.VoiceActivation => "보이스 감지(말할 때만)",
                    _ => "항상 켜기"
                };
                text = $"변조 중 · {mode}";
                key = "Theme.Success";
            }

            if (!string.Equals(_heroState.Text, text, StringComparison.Ordinal))
            {
                _heroState.Text = text;
            }

            if (!string.Equals(_heroDotKey, key, StringComparison.Ordinal))
            {
                _heroDotKey = key;
                _heroDot.SetResourceReference(Shape.FillProperty, key);
            }
        }

        private async Task StepPresetAsync(int delta)
        {
            IReadOnlyList<string> list = App.ListPresets();
            if (list.Count == 0 || App.IsPresetBusy)
            {
                return;
            }

            int index = list.ToList().IndexOf(App.Ui.Current.CurrentPreset);
            index = ((index < 0 ? 0 : index + delta) % list.Count + list.Count) % list.Count;
            PresetLoadResult r = await App.LoadPresetAsync(list[index]);
            if (!r.Success)
            {
                ToastNotifier.Warning(r.Message, "목소리 바꾸기");
            }
        }

        /// <summary>레벨 막대(홈 2개 + 오디오 화면 입력 1개 + 미니 모드 1개). 보이는 것만 갱신하고, 크게 차면 노랑/빨강으로 경고.</summary>
        private void UpdateMeters()
        {
            if (!IsVisible || WindowState == WindowState.Minimized)
            {
                return;
            }

            bool running = App.Engine.IsRunning;
            float micDb = running ? GamingSuite.Instance?.InputMeter.LevelDb ?? -120f : -120f;
            double micPct = Math.Clamp((micDb + 60) / 60 * 100, 0, 100);
            string key = micDb >= -3 ? "Theme.Danger" : (micDb >= -9 ? "Theme.Warning" : "Theme.Accent");
            if (!string.Equals(_micMeterKey, key, StringComparison.Ordinal))
            {
                _micMeterKey = key;
                _micMeter.SetResourceReference(ForegroundProperty, key);
                _audioMicMeter.SetResourceReference(ForegroundProperty, key);
                _compactMeter.SetResourceReference(ForegroundProperty, key);
            }

            string micText = micDb <= -100 ? "-∞ dB" : $"{micDb:0} dB";
            if (_compactActive)
            {
                _compactMeter.Value = micPct;
                return;
            }

            if (_currentPage == Page.Home)
            {
                _micMeter.Value = micPct;
                _micText.Text = micText;
                float peakDb = running ? AudioBufferHelper.LinearToDb(App.Engine.OutputPeak) : -120f;
                _outMeter.Value = Math.Clamp((peakDb + 60) / 60 * 100, 0, 100);
                _outText.Text = peakDb <= -100 ? "-∞ dB" : $"{peakDb:0} dB";
            }
            else if (_currentPage == Page.Audio)
            {
                _audioMicMeter.Value = micPct;
                _audioMicText.Text = micText;
            }
        }

        private static UIElement MeterRow(string label, ProgressBar bar, TextBlock value, string helpKey)
        {
            var grid = new Grid { Margin = new Thickness(0, 4, 0, 4) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(90) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.Children.Add(HelpTip.Label(label, helpKey));
            bar.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(bar, 1);
            grid.Children.Add(bar);
            value.Margin = new Thickness(10, 0, 0, 0);
            value.VerticalAlignment = VerticalAlignment.Center;
            value.FontSize = 12;
            value.SetResourceReference(TextBlock.ForegroundProperty, "Theme.Muted");
            Grid.SetColumn(value, 2);
            grid.Children.Add(value);
            return grid;
        }

        // ======================= 머리글 상태 뱃지 =======================

        /// <summary>머리글 오른쪽 알약 뱃지 4개(마이크·송출·48kHz·지연). 문제가 있으면 노랑/빨강, 누르면 바로 고치는 곳으로 이동.</summary>
        private void BuildStatusBadges()
        {
            _micBadge.Button.Click += (_, _) => OnBadgeClick(_micBadge);
            _cableBadge.Button.Click += (_, _) => OnBadgeClick(_cableBadge);
            _rateBadge.Button.Click += (_, _) => OnBadgeClick(_rateBadge);
            _latencyBadge.Button.Click += (_, _) => OnBadgeClick(_latencyBadge);
            _statusBadges.Children.Add(_micBadge.Button);
            _statusBadges.Children.Add(_cableBadge.Button);
            _statusBadges.Children.Add(_rateBadge.Button);
            _statusBadges.Children.Add(_latencyBadge.Button);
            _micBadge.Set("마이크", "Theme.Muted", "마이크 상태를 확인하고 있어요…");
            _cableBadge.Set("송출", "Theme.Muted", "송출(가상 케이블) 상태를 확인하고 있어요…");
            _rateBadge.Set("48kHz", "Theme.Muted", "샘플레이트(48kHz)를 확인하고 있어요…");
            _latencyBadge.Set("엔진 꺼짐", "Theme.Muted", "오디오 엔진이 꺼져 있어요. 누르면 켭니다.");
        }

        /// <summary>창이 좁으면 뱃지 글자를 숨기고 색 점만 남긴다(툴팁은 그대로).</summary>
        private void SetBadgesCompact(bool compact)
        {
            if (_badgesCompact == compact)
            {
                return;
            }

            _badgesCompact = compact;
            _micBadge.SetCompact(compact);
            _cableBadge.SetCompact(compact);
            _rateBadge.SetCompact(compact);
            _latencyBadge.SetCompact(compact);
        }

        private void UpdateBadges(StatusSnapshot st)
        {
            if (_statusBadges.Visibility != Visibility.Visible)
            {
                return;
            }

            DeviceHealth? h = DeviceHealthMonitor.Current;
            if (h == null)
            {
                _micBadge.Set("마이크", "Theme.Muted", "마이크 상태를 확인하고 있어요…");
                _cableBadge.Set("송출", "Theme.Muted", "송출(가상 케이블) 상태를 확인하고 있어요…");
                _rateBadge.Set("48kHz", "Theme.Muted", "샘플레이트(48kHz)를 확인하고 있어요…");
            }
            else
            {
                if (h.InputFound)
                {
                    _micBadge.Set("마이크", "Theme.Success", $"마이크: {h.InputName}{RateSuffix(h.InputRate)}\n누르면 '입력' 설명을 보여 줘요.");
                }
                else
                {
                    _micBadge.Set("마이크 없음", "Theme.Danger", "마이크를 찾지 못했어요.\n헤드셋을 꽂은 뒤 누르면 장치를 다시 찾고 설정 마법사를 열어요.");
                }

                if (!h.OutputFound)
                {
                    _cableBadge.Set("송출 장치 없음", "Theme.Danger", "저장된 송출 장치가 연결되어 있지 않아요.\n누르면 송출을 가상 케이블(CABLE Input)로 바꾸거나 설치 안내를 보여 줘요.");
                }
                else if (h.OutputIsCable)
                {
                    _cableBadge.Set("CABLE 송출", "Theme.Success", $"바뀐 목소리를 '{h.OutputName}' 로 보내는 중이에요.\n디스코드/게임의 마이크(입력 장치)는 'CABLE Output' 으로 설정하세요.");
                }
                else if (h.CableInstalled)
                {
                    _cableBadge.Set("스피커로 송출", "Theme.Warning", $"지금은 '{h.OutputName}' 로 나가서 상대방에게는 안 들려요.\n누르면 송출을 'CABLE Input' 으로 바로 바꿔요.");
                }
                else
                {
                    _cableBadge.Set("CABLE 없음", "Theme.Danger", "가상 케이블(VB-CABLE)이 없어 상대방에게 보낼 수 없어요.\n누르면 설치 방법을 보여 줘요.");
                }

                if (h.RatesOk)
                {
                    _rateBadge.Set("48kHz", "Theme.Success", "마이크·송출 장치가 48kHz 예요(권장 설정).");
                }
                else
                {
                    int rate = h.InputRate != 0 && h.InputRate != DeviceHealth.RequiredRate ? h.InputRate : h.OutputRate;
                    _rateBadge.Set($"{rate / 1000.0:0.#}kHz", "Theme.Warning", $"{h.RateProblem} 예요. 48kHz 로 맞추면 음질과 지연이 좋아져요.\n누르면 Windows 사운드 제어판을 열어요(장치 → 속성 → 고급 → 48000Hz).");
                }
            }

            if (!App.Engine.IsRunning)
            {
                _latencyBadge.Set("엔진 꺼짐", "Theme.Muted", "오디오 엔진이 꺼져 있어요. 누르면 켭니다.");
            }
            else
            {
                double ms = double.IsFinite(st.LatencyMs) ? Math.Max(0, st.LatencyMs) : 0;
                string key = ms <= 150 ? "Theme.Success" : (ms <= 450 ? "Theme.Warning" : "Theme.Danger");
                _latencyBadge.Set($"{ms:0}ms", key,
                    $"마이크 → 송출 지연 약 {ms:0}ms\n· DSP 효과만 쓰면 보통 30~120ms\n· AI 목소리 모델은 블록 크기(기본 300ms)만큼 늘어나요\n소리가 끊기지 않으면 정상이에요. 누르면 '지연시간' 설명을 보여 줘요.");
            }
        }

        private static string RateSuffix(int rate)
        {
            return rate > 0 ? $" ({rate / 1000.0:0.#}kHz)" : string.Empty;
        }

        private void OnBadgeClick(StatusBadge badge)
        {
            DeviceHealth? h = DeviceHealthMonitor.Current;
            if (ReferenceEquals(badge, _latencyBadge))
            {
                if (!App.Engine.IsRunning)
                {
                    App.EnsureEngineStarted();
                }
                else
                {
                    ShowHelpTerm("지연시간");
                }

                return;
            }

            if (h == null)
            {
                DeviceHealthMonitor.Refresh();
                ShowHelpTerm(ReferenceEquals(badge, _micBadge) ? "입력" : (ReferenceEquals(badge, _cableBadge) ? "가상 케이블" : "샘플레이트"));
                return;
            }

            if (ReferenceEquals(badge, _micBadge))
            {
                if (h.InputFound)
                {
                    ShowHelpTerm("입력");
                }
                else
                {
                    LoadDevices();
                    Navigate(Page.Audio, animate: true, save: true);
                    FirstRunWizard.ShowWizard(this);
                }
            }
            else if (ReferenceEquals(badge, _cableBadge))
            {
                if (h.OutputIsCable || !h.CableInstalled || !SelectCableOutput())
                {
                    ShowHelpTerm("가상 케이블");
                }
            }
            else if (ReferenceEquals(badge, _rateBadge))
            {
                if (h.RatesOk)
                {
                    ShowHelpTerm("샘플레이트");
                }
                else
                {
                    App.OpenSoundControlPanel();
                }
            }
        }

        /// <summary>상태 뱃지 하나(알약 버튼 + 색 점 + 글자). 값이 바뀔 때만 화면을 갱신한다.</summary>
        private sealed class StatusBadge
        {
            private string _brushKey = string.Empty;
            private string _tooltip = string.Empty;

            public StatusBadge(string accessibleName)
            {
                Dot = new Ellipse { Width = 7, Height = 7, Margin = new Thickness(0, 1, 6, 0), VerticalAlignment = VerticalAlignment.Center };
                Text = new TextBlock { FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center };
                var content = new StackPanel { Orientation = Orientation.Horizontal };
                content.Children.Add(Dot);
                content.Children.Add(Text);
                Button = new Button { Content = content, VerticalAlignment = VerticalAlignment.Center, Focusable = true };
                AppleUi.Apply(Button, "PillButton");
                System.Windows.Automation.AutomationProperties.SetName(Button, accessibleName);
                ToolTipService.SetInitialShowDelay(Button, 250);
            }

            public Button Button { get; }

            public Ellipse Dot { get; }

            public TextBlock Text { get; }

            public void Set(string text, string brushKey, string tooltip)
            {
                if (!string.Equals(Text.Text, text, StringComparison.Ordinal))
                {
                    Text.Text = text;
                }

                if (!string.Equals(_brushKey, brushKey, StringComparison.Ordinal))
                {
                    _brushKey = brushKey;
                    Dot.SetResourceReference(Shape.FillProperty, brushKey);
                }

                if (!string.Equals(_tooltip, tooltip, StringComparison.Ordinal))
                {
                    _tooltip = tooltip;
                    Button.ToolTip = tooltip;
                }
            }

            public void SetCompact(bool compact)
            {
                Text.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
                Dot.Margin = compact ? new Thickness(0) : new Thickness(0, 1, 6, 0);
                Button.Padding = compact ? new Thickness(8, 4, 8, 4) : new Thickness(10, 3, 12, 4);
                Button.MinWidth = compact ? 24 : 0;
            }
        }

        // ======================= 시작하기(빠른 시작) =======================

        /// <summary>처음 쓰는 사람을 위한 7단계 목록. 행을 누르면 그 단계를 바로 실행하고, 다 끝나면 축하 후 자동으로 사라진다.</summary>
        private void BuildQuickStartCard()
        {
            AppleUi.Apply(_quickStartCard, "Card");
            var stack = new StackPanel();
            var actions = new StackPanel { Orientation = Orientation.Horizontal };
            Button more = MakeButton("자세히", ShowHelp, "도움말의 '1분 빠른 시작' 을 크게 보기 (F1)", null, "PlainButton");
            more.Margin = new Thickness(0, 0, 2, 0);
            actions.Children.Add(more);
            Button close = AppleUi.IconButton(Icons.Cancel, "시작하기 숨기기 (도움말·설정 > 인터페이스·Ctrl+K 에서 다시 볼 수 있어요)", DismissQuickStart);
            actions.Children.Add(close);
            stack.Children.Add(AppleUi.Header("시작하기", "행을 차례로 누르면 그 단계를 바로 해 줘요. 모두 끝나면 이 카드는 저절로 사라져요.", null, actions));
            _quickStartProgress.SetResourceReference(TextBlock.ForegroundProperty, "Theme.Accent");
            _quickStartProgress.FontWeight = FontWeights.SemiBold;
            var progressRow = new DockPanel { Margin = new Thickness(0, -4, 0, 4) };
            DockPanel.SetDock(_quickStartProgress, Dock.Right);
            _quickStartProgress.Margin = new Thickness(12, 0, 0, 0);
            progressRow.Children.Add(_quickStartProgress);
            _quickStartBar.Margin = new Thickness(0);
            _quickStartBar.VerticalAlignment = VerticalAlignment.Center;
            progressRow.Children.Add(_quickStartBar);
            stack.Children.Add(progressRow);
            stack.Children.Add(_quickStartSteps);
            _quickStartCard.Child = stack;

            AddQuickStep("마이크 연결", "헤드셋 마이크가 보이면 자동으로 완료돼요. 안 보이면 눌러서 설정 마법사를 여세요.",
                () => DeviceHealthMonitor.Current?.InputFound == true,
                () =>
                {
                    LoadDevices();
                    FirstRunWizard.ShowWizard(this);
                });
            AddQuickStep("송출을 CABLE Input 으로", "바뀐 목소리를 가상 케이블로 보내요. 누르면 자동으로 바꿔 줘요(없으면 설치 안내).",
                () => DeviceHealthMonitor.Current?.OutputIsCable == true,
                () =>
                {
                    if (!SelectCableOutput())
                    {
                        ShowHelpTerm("가상 케이블");
                    }
                });
            AddQuickStep("엔진 켜기", "마이크 → 변조 → 송출 처리를 시작해요.", () => App.Engine.IsRunning, App.EnsureEngineStarted);
            AddQuickStep("내 목소리 들어보기", "4초 동안 말하면 원래/바뀐 목소리를 내 헤드셋으로만 비교해서 들려줘요(상대방에게는 안 감).",
                () => App.Ui.Current.QuickStartVoiceTested, StartVoiceCheck);
            AddQuickStep("디스코드·게임 마이크 설정", "디스코드/게임의 입력 장치(마이크)를 'CABLE Output' 으로 바꾸는 방법을 보여 줘요.",
                () => App.Ui.Current.QuickStartDiscordConfirmed, ConfirmDiscordStep);
            AddQuickStep("효과음 재생", "사운드보드 효과음을 한 번 재생해 봐요(없으면 파일 추가 창을 열어요).",
                () => App.Ui.Current.QuickStartSoundTried, TryFirstSound);
            AddQuickStep("HUD 켜 보기", "게임 화면 위에 현재 목소리·지연·마이크 레벨을 띄워요(클릭은 게임으로 통과).",
                () => App.Ui.Current.QuickStartHudTried, () => App.SetHudVisible(true));
        }

        private void AddQuickStep(string title, string description, Func<bool> done, Action run)
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            TextBlock mark = AppleUi.Glyph(Icons.CircleRing, 16, "Theme.Muted");
            mark.HorizontalAlignment = HorizontalAlignment.Left;
            grid.Children.Add(mark);
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var titleText = new TextBlock { Text = $"{_quickChecks.Count + 1}. {title}", TextTrimming = TextTrimming.CharacterEllipsis };
            text.Children.Add(titleText);
            TextBlock desc = AppleUi.Muted(description, 11.5);
            desc.Margin = new Thickness(0, 1, 0, 0);
            text.Children.Add(desc);
            Grid.SetColumn(text, 1);
            grid.Children.Add(text);
            TextBlock chevron = AppleUi.Glyph(Icons.ChevronRight, 11, "Theme.Muted");
            chevron.Margin = new Thickness(10, 0, 0, 0);
            Grid.SetColumn(chevron, 2);
            grid.Children.Add(chevron);

            var row = new Button { Content = grid };
            AppleUi.Apply(row, "ListRowButton");
            System.Windows.Automation.AutomationProperties.SetName(row, title);
            row.Click += (_, _) =>
            {
                try
                {
                    run();
                }
                catch (Exception ex)
                {
                    ErrorReporter.Report(ex, title);
                }

                UpdateQuickStart();
            };
            if (_quickChecks.Count > 0)
            {
                _quickStartSteps.Children.Add(AppleUi.Separator(42));
            }

            _quickStartSteps.Children.Add(row);
            _quickChecks.Add((row, mark, titleText, done));
        }

        private bool ShouldShowQuickStart()
        {
            return !App.Ui.Current.QuickStartDismissed && !_compactActive;
        }

        private void UpdateQuickStartVisibility()
        {
            bool show = ShouldShowQuickStart();
            bool visible = _quickStartCard.Visibility == Visibility.Visible;
            if (show == visible)
            {
                return;
            }

            if (show)
            {
                UiSettings s = App.Ui.Current;
                // 직접 해야 하는 단계를 이미 다 해 둔 상태에서 다시 열었으면 '축하 후 자동 닫기' 를 하지 않는다
                _quickStartCelebrated = s.QuickStartVoiceTested && s.QuickStartDiscordConfirmed && s.QuickStartSoundTried && s.QuickStartHudTried;
                _quickStartCard.Visibility = Visibility.Visible;
                UpdateQuickStart();
                Motion.Reveal(_quickStartCard, offsetX: 0, offsetY: -6, scaleFrom: 0.99, milliseconds: 200);
            }
            else
            {
                Motion.Conceal(_quickStartCard, () =>
                {
                    if (ShouldShowQuickStart())
                    {
                        Motion.Reset(_quickStartCard);
                    }
                    else
                    {
                        _quickStartCard.Visibility = Visibility.Collapsed;
                    }
                }, 160);
            }
        }

        private void UpdateQuickStart()
        {
            if (_quickStartCard.Visibility != Visibility.Visible)
            {
                return;
            }

            int doneCount = 0;
            foreach ((Button row, TextBlock mark, TextBlock title, Func<bool> done) in _quickChecks)
            {
                bool ok;
                try
                {
                    ok = done();
                }
                catch (Exception)
                {
                    ok = false;
                }

                if (ok)
                {
                    doneCount++;
                }

                if (row.Tag is bool previous && previous == ok)
                {
                    continue;
                }

                row.Tag = ok;
                mark.Text = ok ? Icons.CheckCircleFill : Icons.CircleRing;
                mark.SetResourceReference(TextBlock.ForegroundProperty, ok ? "Theme.Success" : "Theme.Muted");
                if (ok)
                {
                    title.SetResourceReference(TextBlock.ForegroundProperty, "Theme.Muted");
                }
                else
                {
                    title.ClearValue(TextBlock.ForegroundProperty);
                }
            }

            string progress = $"{doneCount}/{_quickChecks.Count} 완료";
            if (!string.Equals(_quickStartProgress.Text, progress, StringComparison.Ordinal))
            {
                _quickStartProgress.Text = progress;
                _quickStartBar.Value = _quickChecks.Count == 0 ? 0 : (double)doneCount / _quickChecks.Count;
            }

            if (doneCount == _quickChecks.Count && _quickChecks.Count > 0 && !_quickStartCelebrated)
            {
                _quickStartCelebrated = true;
                ToastNotifier.Success("모든 준비가 끝났어요! 이제 디스코드/게임에서 바뀐 목소리로 말해 보세요. 시작하기는 도움말(F1)·Ctrl+K 에서 다시 볼 수 있어요.", "준비 완료");
                App.Ui.Update(x => x.QuickStartDismissed = true);
            }
        }

        private void DismissQuickStart()
        {
            App.Ui.Update(x => x.QuickStartDismissed = true);
            ToastNotifier.Info("시작하기를 숨겼어요. 도움말(F1) 또는 Ctrl+K → '빠른 시작' 으로 다시 볼 수 있어요.", "시작하기");
        }

        /// <summary>도움말/빠른 실행의 '빠른 시작 다시 보기' 에서 호출.</summary>
        public void RefreshQuickStart()
        {
            if (App.Ui.Current.CompactMode)
            {
                ToggleCompactManual();
            }

            Navigate(Page.Home, animate: true, save: true);
            ApplyLayout();
            UpdateQuickStart();
            if (_quickStartCard.Visibility == Visibility.Visible)
            {
                _quickStartCard.BringIntoView();
            }
        }

        private void ConfirmDiscordStep()
        {
            MessageBoxResult r = ThemedMessageBox.Show(
                this,
                "디스코드(또는 게임)에서 마이크를 가상 케이블로 바꿔 주세요.\n\n" +
                "1) 디스코드 ⚙ 사용자 설정 → 음성 및 비디오\n" +
                "2) 입력 장치 → 'CABLE Output (VB-Audio Virtual Cable)'\n" +
                "3) 출력 장치 → 평소 쓰는 헤드셋 (CABLE 이 아님!)\n" +
                "4) '입력 감도 자동 조절' 과 '소음 억제(Krisp)' 는 끄는 것을 추천해요\n" +
                "   (이 앱의 노이즈 게이트·AI 노이즈 제거와 겹치면 말끝이 잘릴 수 있어요)\n\n" +
                "게임도 같은 방법으로 음성 채팅 입력 장치를 CABLE Output 으로 고르면 돼요.\n\n" +
                "설정을 마쳤나요?",
                "디스코드 / 게임 마이크 설정",
                MessageBoxButton.YesNo,
                MessageBoxImage.Information,
                MessageBoxResult.Yes);
            if (r == MessageBoxResult.Yes)
            {
                App.Ui.Update(x => x.QuickStartDiscordConfirmed = true);
            }
        }

        private void TryFirstSound()
        {
            GamingSuite? suite = GamingSuite.Instance;
            if (suite == null)
            {
                ToastNotifier.Warning("게이밍 모듈이 꺼져 있어 효과음을 재생할 수 없어요.");
                return;
            }

            SoundItem? first = SoundboardMixer.DisplayOrder(suite.Soundboard.Sounds, false).FirstOrDefault();
            if (first == null)
            {
                ToastNotifier.Info("아직 효과음이 없어요. 오디오 파일을 골라 추가해 보세요(사운드보드 화면에 끌어다 놓아도 돼요).", "효과음");
                Navigate(Page.Sounds, animate: true, save: true);
                AddSoundFiles();
                return;
            }

            PlaySound(suite, first.Id);
        }

        // ======================= 내 목소리 비교 테스트 =======================

        /// <summary>4초 녹음 → ① 원래 목소리 → ② 바뀐 목소리를 내 헤드셋으로만 재생. 진행 중에 다시 누르면 취소.</summary>
        public void StartVoiceCheck()
        {
            if (!IsVisible)
            {
                App.ShowMainWindow();
            }

            GamingSuite? suite = GamingSuite.Instance;
            if (suite == null)
            {
                ToastNotifier.Warning("게이밍 모듈이 꺼져 있어 비교 테스트를 할 수 없어요(설정 > 레이아웃·일반 > 오디오 모듈).");
                return;
            }

            VoiceCheckService check = suite.VoiceCheck;
            if (check.IsBusy)
            {
                check.Cancel();
                return;
            }

            if (!_compactActive && _currentPage != Page.Home)
            {
                Navigate(Page.Home, animate: true, save: true);
            }

            _voiceCheckStatus.Text = App.Engine.IsRunning ? "준비 중…" : "오디오 엔진을 켜는 중…";
            App.RunWithEngine(() => _ = RunVoiceCheckAsync(check), "오디오 엔진을 켜는 중이에요. 켜지면 바로 비교 테스트를 시작합니다.");
        }

        private async Task RunVoiceCheckAsync(VoiceCheckService check)
        {
            if (check.IsBusy)
            {
                // 엔진이 켜지는 동안 버튼을 두 번 눌러 예약이 두 개 생긴 경우: 먼저 시작한 테스트가 화면을 맡는다
                return;
            }

            _voiceCheckButton.Content = AppleUi.Content(Icons.Stop, "비교 테스트 멈추기");
            _voiceCheckStatus.SetResourceReference(TextBlock.ForegroundProperty, "Theme.Foreground");
            var progress = new Progress<string>(m => _voiceCheckStatus.Text = m);
            try
            {
                (bool ok, string message) = await check.RunAsync(progress);
                _voiceCheckStatus.Text = message;
                _voiceCheckStatus.SetResourceReference(TextBlock.ForegroundProperty, ok ? "Theme.Success" : "Theme.Warning");
                if (ok && !App.Ui.Current.QuickStartVoiceTested)
                {
                    App.Ui.Update(x => x.QuickStartVoiceTested = true);
                }

                if (!IsActive || _compactActive)
                {
                    ToastNotifier.Show(ok ? ToastKind.Success : ToastKind.Warning, "비교 테스트", message);
                }
            }
            catch (Exception ex)
            {
                _voiceCheckStatus.Text = $"비교 테스트 실패: {ErrorReporter.Summarize(ex)}";
                _voiceCheckStatus.SetResourceReference(TextBlock.ForegroundProperty, "Theme.Danger");
                ErrorReporter.Report(ex, "비교 테스트", showDialog: false);
            }
            finally
            {
                _voiceCheckButton.Content = AppleUi.Content(Icons.Headphone, "비교 테스트 시작 (4초)");
            }
        }
    }
}
