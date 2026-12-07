// 파일경로: C:\VoiceChanger\MainWindow.Audio.cs
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Shapes;
using NAudio.CoreAudioApi;
using VoiceChanger.Config;
using VoiceChanger.Core;
using VoiceChanger.Core.Effects;
using VoiceChanger.Maintenance;
using VoiceChanger.Modules.Gaming;
using VoiceChanger.UI;
using VoiceChanger.Modules;

namespace VoiceChanger
{
    /// <summary>메인 창 '오디오' 화면: 입력(마이크)·송출(가상 케이블) 장치와 상태 안내 · 볼륨 슬라이더 · 모니터링 스위치.</summary>
    public sealed partial class MainWindow
    {
        private readonly ComboBox _inputCombo = new ComboBox();
        private readonly ComboBox _outputCombo = new ComboBox();
        private readonly ProgressBar _audioMicMeter = new ProgressBar { Height = 6, Maximum = 100, VerticalAlignment = VerticalAlignment.Center };
        private readonly TextBlock _audioMicText = new TextBlock { Width = 60, TextAlignment = TextAlignment.Right, FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
        private readonly Border _deviceHintBox = new Border { Padding = new Thickness(12, 9, 12, 10), Margin = new Thickness(0, 14, 0, 10) };
        private readonly Ellipse _deviceHintDot = AppleUi.Dot("Theme.Muted", 8);
        private readonly TextBlock _deviceHint = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center };

        private UIElement BuildAudioPage()
        {
            var page = new StackPanel();

            // 입출력 장치
            var devices = new StackPanel();
            Button refresh = AppleUi.IconButton(Icons.Refresh, "장치 새로고침 (USB 헤드셋을 새로 꽂았을 때)", LoadDevices);
            devices.Children.Add(AppleUi.Header("입출력 장치", "마이크로 들어온 목소리를 바꿔서 송출 장치(가상 케이블)로 보내요.", "가상 케이블", refresh));

            var input = new StackPanel();
            FrameworkElement inLabel = HelpTip.Label("입력 · 내 마이크", "입력");
            inLabel.Margin = new Thickness(0, 0, 0, 6);
            input.Children.Add(inLabel);
            _inputCombo.ToolTip = "평소 쓰는 헤드셋/마이크";
            input.Children.Add(_inputCombo);
            var level = new DockPanel { Margin = new Thickness(0, 10, 0, 0), LastChildFill = true };
            _audioMicText.SetResourceReference(TextBlock.ForegroundProperty, "Theme.Muted");
            _audioMicText.Margin = new Thickness(10, 0, 0, 0);
            DockPanel.SetDock(_audioMicText, Dock.Right);
            level.Children.Add(_audioMicText);
            level.Children.Add(_audioMicMeter);
            level.ToolTip = "말할 때 막대가 움직이면 정상이에요. 빨갛게 꽉 차면 아래 '마이크 게인'을 내리세요.";
            input.Children.Add(level);

            var output = new StackPanel();
            FrameworkElement outLabel = HelpTip.Label("송출 · 가상 케이블(CABLE Input)", "송출");
            outLabel.Margin = new Thickness(0, 0, 0, 6);
            output.Children.Add(outLabel);
            _outputCombo.ToolTip = "바뀐 목소리를 보낼 곳. 디스코드/게임 마이크는 CABLE Output 으로 설정";
            output.Children.Add(_outputCombo);
            TextBlock outNote = AppleUi.Muted("디스코드·게임의 마이크(입력 장치)는 'CABLE Output' 으로 고르세요.", 11.5);
            outNote.Margin = new Thickness(0, 8, 0, 0);
            output.Children.Add(outNote);
            devices.Children.Add(new AdaptiveColumns(input, output, threshold: 640, gap: 20));

            var hint = new DockPanel { LastChildFill = true };
            _deviceHintDot.Margin = new Thickness(0, 1, 10, 0);
            DockPanel.SetDock(_deviceHintDot, Dock.Left);
            hint.Children.Add(_deviceHintDot);
            hint.Children.Add(_deviceHint);
            _deviceHintBox.Child = hint;
            _deviceHintBox.SetResourceReference(Border.CornerRadiusProperty, "Theme.CornerRadius");
            _deviceHintBox.SetResourceReference(Border.BackgroundProperty, "Theme.Hover");
            devices.Children.Add(_deviceHintBox);
            var devButtons = new WrapPanel();
            devButtons.Children.Add(MakeButton("설정 마법사", () => FirstRunWizard.ShowWizard(this), "마이크·송출 장치·테스트를 단계별로 안내", Icons.Wizard));
            devButtons.Children.Add(MakeButton("48kHz 맞추기", App.OpenSoundControlPanel, "Windows 사운드 제어판을 열어 장치를 48000Hz 로 맞춰요(음질·지연 개선)", Icons.Equalizer));
            devButtons.Children.Add(MakeButton("문제 해결", () => OpenSettings(SettingsTabs.Heal), "장치·드라이버·권한·엔진 자동 점검", Icons.Repair, "PlainButton"));
            devices.Children.Add(devButtons);
            _inputCombo.SelectionChanged += (_, _) => OnDeviceChanged(true);
            _outputCombo.SelectionChanged += (_, _) => OnDeviceChanged(false);
            page.Children.Add(AppleUi.Card(devices));

            // 볼륨
            var volumes = new StackPanel();
            volumes.Children.Add(AppleUi.Header("볼륨", "슬라이더를 두 번 누르면 기본값(게인 0dB · 볼륨 100%)으로 돌아가요."));
            GainProcessor? gain = App.Modules.Entries.Select(e => e.Module).OfType<GainModule>().FirstOrDefault()?.Processor;
            if (gain != null)
            {
                volumes.Children.Add(SliderRow("마이크 게인", "게인", -24, 24, gain.GainDb, "dB", v =>
                {
                    gain.GainDb = (float)v;
                    _pendingGainDb = (float)v;
                    _gainSaveTimer.Stop();
                    _gainSaveTimer.Start();
                }, "마이크 소리가 작으면 올리고, 레벨 막대가 빨갛게 꽉 차면 내리세요"));
                volumes.Children.Add(AppleUi.Separator());
            }

            AppConfig cfg = App.Config.Snapshot();
            volumes.Children.Add(SliderRow("마스터 (송출 최종)", "마스터", 0, 200, cfg.MasterVolume * 100, "%", v =>
            {
                App.Engine.SetMasterVolume((float)(v / 100));
                App.Config.Update(c => c.MasterVolume = (float)(v / 100), save: false);
            }, "상대방에게 가는 최종 볼륨"));

            GamingSuite? suite = GamingSuite.Instance;
            if (suite != null)
            {
                GamingSettings g = suite.Settings.Current;
                volumes.Children.Add(AppleUi.Separator());
                volumes.Children.Add(SliderRow("효과음 송출 (상대방)", "듀얼 버스", 0, 200, g.SendVolume * 100, "%", v => suite.Settings.Update(s => s.SendVolume = (float)(v / 100), false), "효과음이 상대방에게 들리는 크기"));
                volumes.Children.Add(AppleUi.Separator());
                volumes.Children.Add(SliderRow("모니터 (내 헤드셋)", "모니터 출력", 0, 200, g.MonitorVolume * 100, "%", v => suite.Settings.Update(s => s.MonitorVolume = (float)(v / 100), false), "효과음이 내 헤드셋에 들리는 크기"));
                volumes.Children.Add(AppleUi.Separator());
                volumes.Children.Add(SliderRow("사이드톤 (내 변조 목소리)", "사이드톤", 0, 200, g.SidetoneVolume * 100, "%", v => suite.Settings.Update(s => s.SidetoneVolume = (float)(v / 100), false), "바뀐 내 목소리를 헤드셋으로 듣는 크기"));
            }

            page.Children.Add(AppleUi.Card(volumes));

            // 모니터링
            if (suite != null)
            {
                GamingSettings g = suite.Settings.Current;
                var monitor = new StackPanel();
                Button details = MakeButton("세부 설정", () => OpenGaming(), "모니터 장치·덕킹 세부값은 Gaming 창의 사운드보드 탭에서 설정", Icons.OpenWindow, "PlainButton");
                details.Margin = new Thickness(0);
                monitor.Children.Add(AppleUi.Header("모니터링", "효과음과 바뀐 내 목소리를 내 헤드셋으로 들어요. 상대방에게 가는 소리는 그대로예요.", null, details));
                monitor.Children.Add(AppleUi.SettingRow("모니터 출력", "효과음·사이드톤을 내 헤드셋으로 듣기(장치는 Gaming 창에서 선택)", AppleUi.Switch(g.MonitorEnabled, on =>
                {
                    suite.Settings.Update(s => s.MonitorEnabled = on);
                    Task.Run(() =>
                    {
                        try
                        {
                            suite.Monitor.Stop();
                            if (on)
                            {
                                suite.Monitor.Start();
                            }
                        }
                        catch (Exception ex)
                        {
                            ErrorReporter.Report(ex, "모니터 출력");
                        }
                    });
                }, "모니터 출력"), "모니터 출력", Icons.Headphone));
                monitor.Children.Add(AppleUi.Separator(34));
                monitor.Children.Add(AppleUi.SettingRow("사이드톤", "바뀐 내 목소리를 직접 듣기(모니터 출력이 켜져 있어야 해요)", AppleUi.Switch(g.SidetoneEnabled, on =>
                {
                    suite.Settings.Update(s => s.SidetoneEnabled = on);
                    suite.Monitor.ApplySettings();
                }, "사이드톤"), "사이드톤", Icons.Microphone));
                monitor.Children.Add(AppleUi.Separator(34));
                monitor.Children.Add(AppleUi.SettingRow("BGM 오토 덕킹", "말할 때 배경음악 볼륨을 자동으로 줄여요", AppleUi.Switch(g.DuckingEnabled, on => suite.Settings.Update(s => s.DuckingEnabled = on), "BGM 오토 덕킹"), "덕킹", Icons.Music));
                page.Children.Add(AppleUi.Card(monitor));
            }

            return page;
        }

        private void LoadDevices()
        {
            bool old = _suppressEvents;
            _suppressEvents = true;
            try
            {
                AppConfig cfg = App.Config.Snapshot();
                FillCombo(_inputCombo, DataFlow.Capture, cfg.InputDeviceId);
                FillCombo(_outputCombo, DataFlow.Render, cfg.OutputDeviceId);
                App.Status.ForceDeviceRescan();
                DeviceHealthMonitor.Refresh();
            }
            catch (Exception ex)
            {
                ErrorReporter.Report(ex, "장치 목록", showDialog: false);
                ToastNotifier.Warning($"오디오 장치 목록을 읽지 못했습니다: {ErrorReporter.Summarize(ex)}");
            }
            finally
            {
                _suppressEvents = old;
            }

            UpdateDeviceHint();
        }

        private static void FillCombo(ComboBox combo, DataFlow flow, string selectedId)
        {
            var items = new List<AudioDeviceInfo> { new AudioDeviceInfo(string.Empty, "(시스템 기본)", flow, false) };
            items.AddRange(AudioDeviceService.GetDevices(flow));
            AudioDeviceInfo? selected = items.FirstOrDefault(d => d.Id == selectedId);
            if (selected == null && !string.IsNullOrEmpty(selectedId))
            {
                // 저장된 장치가 지금 없으면(분리됨) 목록에 표시해 사용자가 알 수 있게
                selected = new AudioDeviceInfo(selectedId, "⚠ 연결 안 됨(저장된 장치)", flow, false);
                items.Add(selected);
            }

            combo.ItemsSource = items;
            combo.SelectedItem = selected ?? items[0];
        }

        /// <summary>송출 장치 안내(색 상자 + 점): 가상 케이블로 보내는 중 / 스피커로 나감 / 케이블 없음 / 저장된 장치 분리.</summary>
        private void UpdateDeviceHint()
        {
            if (_outputCombo.SelectedItem is not AudioDeviceInfo output || _outputCombo.ItemsSource is not IEnumerable<AudioDeviceInfo> all)
            {
                SetDeviceHint(string.Empty, "Theme.Muted", "Theme.Hover");
                return;
            }

            bool hasCable = all.Any(d => !d.Name.StartsWith("⚠", StringComparison.Ordinal) && AudioDeviceService.IsVirtualCableName(d.Name));
            bool isCable = AudioDeviceService.IsVirtualCableName(output.Name);
            if (output.Name.StartsWith("⚠", StringComparison.Ordinal))
            {
                SetDeviceHint("저장된 송출 장치가 연결되어 있지 않아요. 다른 장치를 고르거나 [문제 해결]을 눌러 주세요.", "Theme.Danger", "Theme.DangerSoft");
            }
            else if (isCable)
            {
                SetDeviceHint("가상 케이블로 송출 중이에요 — 디스코드/게임 마이크를 'CABLE Output' 으로 설정하면 끝!", "Theme.Success", "Theme.SuccessSoft");
            }
            else if (hasCable)
            {
                SetDeviceHint("지금은 스피커/헤드셋으로 나가서 상대방에게는 안 들려요. 송출을 'CABLE Input' 으로 바꾸세요(오른쪽 위 '송출' 뱃지를 누르면 자동).", "Theme.Warning", "Theme.WarningSoft");
            }
            else
            {
                SetDeviceHint("가상 케이블(VB-CABLE)이 없어 상대방에게 보낼 수 없어요. [설정 마법사]에서 설치 안내를 확인하세요.", "Theme.Warning", "Theme.WarningSoft");
            }
        }

        private void SetDeviceHint(string text, string dotKey, string backgroundKey)
        {
            _deviceHint.Text = text;
            _deviceHintBox.Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            _deviceHintDot.SetResourceReference(Shape.FillProperty, dotKey);
            _deviceHintBox.SetResourceReference(Border.BackgroundProperty, backgroundKey);
        }

        private void OnDeviceChanged(bool input)
        {
            if (_suppressEvents)
            {
                return;
            }

            ComboBox combo = input ? _inputCombo : _outputCombo;
            if (combo.SelectedItem is not AudioDeviceInfo dev)
            {
                return;
            }

            App.Config.Update(c =>
            {
                if (input)
                {
                    c.InputDeviceId = dev.Id;
                }
                else
                {
                    c.OutputDeviceId = dev.Id;
                }
            });
            Logger.Info($"{(input ? "Input" : "Output")} device: {dev.Name}");
            App.Status.ForceDeviceRescan();
            DeviceHealthMonitor.Refresh();
            UpdateDeviceHint();
            if (App.Engine.IsRunning)
            {
                Task.Run(() =>
                {
                    try
                    {
                        App.Engine.Restart();
                    }
                    catch (Exception ex)
                    {
                        ErrorReporter.Report(ex, "장치 변경 후 엔진 재시작");
                    }
                });
            }
        }

        /// <summary>송출 출력을 설치된 가상 케이블(CABLE Input 우선)로 바꾼다. 바꿨으면 true(저장·엔진 재시작은 OnDeviceChanged 가 처리).</summary>
        private bool SelectCableOutput()
        {
            if (_outputCombo.ItemsSource is not IEnumerable<AudioDeviceInfo> all)
            {
                return false;
            }

            AudioDeviceInfo? cable = all
                .Where(d => !string.IsNullOrEmpty(d.Id) && !d.Name.StartsWith("⚠", StringComparison.Ordinal) && AudioDeviceService.IsVirtualCableName(d.Name))
                .OrderByDescending(d => d.Name.IndexOf("CABLE Input", StringComparison.OrdinalIgnoreCase) >= 0)
                .FirstOrDefault();
            if (cable == null)
            {
                return false;
            }

            if (ReferenceEquals(_outputCombo.SelectedItem, cable))
            {
                return true;
            }

            _outputCombo.SelectedItem = cable;
            ToastNotifier.Success($"송출 출력을 '{cable.Name}' 로 바꿨어요. 디스코드/게임의 마이크는 'CABLE Output' 으로 설정하세요.", "송출 장치");
            return true;
        }

        /// <summary>볼륨 행: [이름 (?)] [슬라이더] [값]. 두 번 누르면 기본값(게인 0dB / 볼륨 100%).</summary>
        private static UIElement SliderRow(string label, string helpKey, double min, double max, double value, string unit, Action<double> onChange, string? tooltip = null)
        {
            var grid = new Grid { Margin = new Thickness(0, 6, 0, 6) };
            if (!string.IsNullOrEmpty(tooltip))
            {
                grid.ToolTip = tooltip;
            }

            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(210) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(70) });
            double initial = double.IsFinite(value) ? Math.Clamp(value, min, max) : min;
            var valueText = new TextBlock { Text = $"{initial:0} {unit}", VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Right, FontSize = 12.5 };
            valueText.SetResourceReference(TextBlock.ForegroundProperty, "Theme.Muted");
            var slider = new Slider { Minimum = min, Maximum = max, Value = initial, VerticalAlignment = VerticalAlignment.Center, IsMoveToPointEnabled = true, Margin = new Thickness(0, 0, 4, 0) };
            System.Windows.Automation.AutomationProperties.SetName(slider, label);
            slider.ValueChanged += (_, e) =>
            {
                valueText.Text = $"{e.NewValue:0} {unit}";
                try
                {
                    onChange(e.NewValue);
                }
                catch (Exception ex)
                {
                    ErrorReporter.Report(ex, label);
                }
            };
            // 더블클릭 = 기본값(게인 0dB / 볼륨 100%)으로
            double reset = min < 0 ? 0 : Math.Min(max, 100);
            slider.MouseDoubleClick += (_, _) => slider.Value = reset;
            FrameworkElement title = HelpTip.Label(label, helpKey);
            title.VerticalAlignment = VerticalAlignment.Center;
            grid.Children.Add(title);
            Grid.SetColumn(slider, 1);
            grid.Children.Add(slider);
            Grid.SetColumn(valueText, 2);
            grid.Children.Add(valueText);
            return grid;
        }
    }
}
