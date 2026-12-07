// 파일경로: C:\VoiceChanger\MainWindow.Compact.cs
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using VoiceChanger.Modules.Gaming;
using VoiceChanger.UI;

namespace VoiceChanger
{
    /// <summary>
    /// 미니 리모컨: 창을 아주 작게 줄이거나(자동) 사이드바의 '미니 모드'를 누르면 나타나는 한 장짜리 카드.
    /// 지금 목소리 · 엔진 시작/정지 · 이전/다음 목소리 · 패닉 · HUD · 전체 화면 · 마이크 레벨.
    /// </summary>
    public sealed partial class MainWindow
    {
        private const double CompactWindowWidth = 380;
        private const double CompactWindowHeight = 380;

        private readonly Grid _compactPanel = new Grid { Visibility = Visibility.Collapsed, Margin = new Thickness(12, 2, 12, 12) };
        private readonly StackPanel _compactBody = new StackPanel { VerticalAlignment = VerticalAlignment.Center, MaxWidth = 400 };
        private readonly TextBlock _compactPreset = new TextBlock { FontSize = 18, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        private readonly Button _compactEngine = new Button { HorizontalAlignment = HorizontalAlignment.Stretch };
        private readonly ProgressBar _compactMeter = new ProgressBar { Height = 6, Maximum = 100, Margin = new Thickness(0, 12, 0, 0) };

        private void BuildCompactPanel()
        {
            var stack = new StackPanel();
            TextBlock caption = MutedText("지금 목소리");
            caption.HorizontalAlignment = HorizontalAlignment.Center;
            caption.TextAlignment = TextAlignment.Center;
            stack.Children.Add(caption);
            stack.Children.Add(_compactPreset);
            _compactEngine.Click += (_, _) => App.ToggleEngine();
            stack.Children.Add(_compactEngine);

            var voices = new UniformGrid { Columns = 2 };
            Button prev = MakeButton("이전 목소리", () => _ = StepPresetAsync(-1), "이전 프리셋", Icons.ChevronLeft);
            Button next = MakeButton("다음 목소리", () => _ = StepPresetAsync(1), "다음 프리셋", Icons.ChevronRight);
            prev.Margin = new Thickness(0, 0, 4, 8);
            next.Margin = new Thickness(4, 0, 0, 8);
            voices.Children.Add(prev);
            voices.Children.Add(next);
            stack.Children.Add(voices);

            var tools = new UniformGrid { Columns = 3 };
            Button panic = MakeButton("패닉", () => GamingSuite.Instance?.Controller.TogglePanic(), "모든 변조·효과음을 즉시 끄고 원래 목소리로 (다시 누르면 해제)", Icons.Shield, "DangerButton");
            Button hud = MakeButton("HUD", () => App.SetHudVisible(!App.Ui.Current.HudVisible), "게임 화면 위 HUD 켜기/끄기", Icons.Monitor);
            Button full = MakeButton("전체 화면", () =>
            {
                if (App.Ui.Current.CompactMode)
                {
                    ToggleCompactManual();
                }
                else
                {
                    Width = Math.Max(Width, CompactWidthThreshold + 240);
                    Height = Math.Max(Height, CompactHeightThreshold + 200);
                    WindowPlacement.EnsureOnScreen(this);
                }
            }, "원래 크기의 전체 화면으로", Icons.FullScreen);
            panic.Margin = new Thickness(0, 0, 4, 0);
            hud.Margin = new Thickness(4, 0, 4, 0);
            full.Margin = new Thickness(4, 0, 0, 0);
            tools.Children.Add(panic);
            tools.Children.Add(hud);
            tools.Children.Add(full);
            stack.Children.Add(tools);
            stack.Children.Add(_compactMeter);
            TextBlock hint = MutedText("창을 크게 늘리면 전체 화면으로 돌아가요.");
            hint.HorizontalAlignment = HorizontalAlignment.Center;
            hint.TextAlignment = TextAlignment.Center;
            hint.Margin = new Thickness(0, 10, 0, 0);
            stack.Children.Add(hint);

            Border card = AppleUi.Card(stack);
            card.Margin = new Thickness(0);
            card.Padding = new Thickness(18, 16, 18, 14);
            _compactBody.Children.Add(card);
        }

        private void ToggleCompactManual()
        {
            bool toCompact = !App.Ui.Current.CompactMode;
            if (toCompact)
            {
                SavePlacement();
                App.Ui.Update(x => x.CompactMode = true);
                WindowState = WindowState.Normal;
                Width = CompactWindowWidth;
                Height = CompactWindowHeight;
            }
            else
            {
                App.Ui.Update(x => x.CompactMode = false);
                Width = App.Ui.Current.WindowWidth;
                Height = App.Ui.Current.WindowHeight;
            }

            WindowPlacement.EnsureOnScreen(this);
            ApplyLayout();
            if (!toCompact)
            {
                Navigate(_currentPage, animate: true, save: false);
            }
        }
    }
}
