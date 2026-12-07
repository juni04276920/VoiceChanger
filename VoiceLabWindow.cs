// 파일경로: C:\VoiceChanger\VoiceLabWindow.cs
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using VoiceChanger.Core;
using VoiceChanger.Core.AI;
using VoiceChanger.Core.Effects;
using VoiceChanger.Maintenance;
using VoiceChanger.Modules.VoiceLab;
using VoiceChanger.Modules.VoiceLab.Blocks;
using VoiceChanger.UI;

namespace VoiceChanger
{
    /// <summary>VoiceLab 체인 편집 창(코드 전용 WPF): 순서/추가/삭제/ON·OFF/Wet·Dry/파라미터/프리셋/AI 모델.</summary>
    public sealed class VoiceLabWindow : ChromeWindow
    {
        private static readonly Brush WarnBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xC7, 0x7C, 0x00)));
        private static readonly Brush FaultBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xC6, 0x28, 0x28)));
        private static readonly Brush OkBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x2E, 0x7D, 0x32)));

        private readonly VoiceLabChain _chain;
        private readonly PresetManager _presets;
        private readonly BlockFactory _factory;
        private readonly VoiceModelManager? _models;
        private readonly ListBox _slotList = new ListBox { MinHeight = 200 };
        private readonly ComboBox _presetCombo = new ComboBox { MinWidth = 160 };
        private readonly TextBox _presetName = new TextBox { MinWidth = 160 };
        private readonly ComboBox _addCombo = new ComboBox { MinWidth = 200 };
        private readonly StackPanel _paramPanel = new StackPanel { Margin = new Thickness(8) };
        private readonly TextBlock _footer = new TextBlock { Margin = new Thickness(8, 4, 8, 4), Foreground = Brushes.Gray };
        private readonly Dictionary<Guid, TextBlock> _statusLabels = new Dictionary<Guid, TextBlock>();
        private readonly DispatcherTimer _timer;
        private TextBlock? _aiStatus;
        private TextBlock? _slotWarning;
        private ComboBox? _modelCombo;

        public VoiceLabWindow(VoiceLabModule module) : base(showTitleBar: true, buttons: CaptionButtons.All)
        {
            _chain = module.Chain ?? throw new InvalidOperationException("VoiceLab chain not initialized.");
            _presets = module.Presets ?? throw new InvalidOperationException("Preset manager not initialized.");
            _factory = module.Factory ?? throw new InvalidOperationException("Block factory not initialized.");
            _models = module.Models;

            Title = "Voice Lab — 목소리 체인 조립기 (DSP + AI)";
            Width = 1000;
            Height = 720;
            MinWidth = 820;
            MinHeight = 560;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Body = BuildLayout();

            _slotList.SelectionChanged += (_, _) => BuildParamPanel();
            _factory.RegistryChanged += OnRegistryChanged;
            if (_models != null)
            {
                _models.ModelsChanged += OnModelsChanged;
            }

            _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(300) };
            _timer.Tick += (_, _) => RefreshStatus();
            Loaded += (_, _) =>
            {
                RefreshPresets();
                RefreshAddList();
                RebuildSlots(0);
                _timer.Start();
            };
            Closed += (_, _) =>
            {
                _timer.Stop();
                _factory.RegistryChanged -= OnRegistryChanged;
                if (_models != null)
                {
                    _models.ModelsChanged -= OnModelsChanged;
                }
            };
        }

        private UIElement BuildLayout()
        {
            var root = new Grid { Margin = new Thickness(10) };
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(400) });
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // 좌측
            var left = new DockPanel { Margin = new Thickness(0, 0, 10, 0) };

            var presetBox = new GroupBox { Header = "🎭 프리셋(저장된 목소리)" };
            var presetStack = new StackPanel();
            var row1 = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
            row1.Children.Add(_presetCombo);
            row1.Children.Add(MakeButton("불러오기", LoadPreset, "선택한 프리셋을 지금 체인에 적용"));
            row1.Children.Add(MakeButton("삭제", DeletePreset, "선택한 프리셋 파일 삭제(확인 후)"));
            var row2 = new StackPanel { Orientation = Orientation.Horizontal };
            row2.Children.Add(_presetName);
            row2.Children.Add(MakeButton("다른 이름 저장", SavePreset, "왼쪽 칸의 이름으로 현재 체인을 저장"));
            row2.Children.Add(MakeButton("✨ 황금 기본값", ApplyGolden, "잡음 제거·EQ·컴프레서로 구성된 깨끗한 스튜디오 체인으로 되돌리기"));
            presetStack.Children.Add(row1);
            presetStack.Children.Add(row2);
            presetBox.Content = presetStack;
            DockPanel.SetDock(presetBox, Dock.Top);
            left.Children.Add(presetBox);

            var addBox = new GroupBox { Header = "＋ 블록 추가" };
            var addRow = new StackPanel { Orientation = Orientation.Horizontal };
            addRow.Children.Add(_addCombo);
            addRow.Children.Add(MakeButton("추가", AddBlock, "선택한 효과 블록을 체인 맨 아래에 추가"));
            addBox.Content = addRow;
            DockPanel.SetDock(addBox, Dock.Top);
            left.Children.Add(addBox);

            var buttons = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
            buttons.Children.Add(MakeButton("▲ 위로", () => MoveSelected(-1), "선택 블록을 한 칸 앞으로(먼저 처리)"));
            buttons.Children.Add(MakeButton("▼ 아래로", () => MoveSelected(1), "선택 블록을 한 칸 뒤로"));
            buttons.Children.Add(MakeButton("제거", RemoveSelected, "선택 블록을 체인에서 빼기"));
            buttons.Children.Add(MakeButton("오류 해제", ClearFault, "오류로 자동 우회된 블록을 다시 켜기"));
            DockPanel.SetDock(buttons, Dock.Bottom);
            left.Children.Add(buttons);

            var chainBox = new GroupBox { Header = "⛓ 체인 (위 → 아래 순서로 처리, 체크=켜짐)", Content = _slotList };
            left.Children.Add(chainBox);

            Grid.SetColumn(left, 0);
            root.Children.Add(left);

            var right = new GroupBox
            {
                Header = "🎚 블록 설정",
                Content = new ScrollViewer { Content = _paramPanel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }
            };
            Grid.SetColumn(right, 1);
            root.Children.Add(right);

            Grid.SetRow(_footer, 1);
            Grid.SetColumnSpan(_footer, 2);
            root.Children.Add(_footer);
            return root;
        }

        // ---------------- 체인 목록 ----------------

        private void RebuildSlots(int selectIndex)
        {
            _slotList.Items.Clear();
            _statusLabels.Clear();
            IReadOnlyList<EffectSlot> slots = _chain.Slots;
            for (int i = 0; i < slots.Count; i++)
            {
                EffectSlot slot = slots[i];
                var check = new CheckBox
                {
                    Content = $"{i + 1}. {slot.DisplayName}",
                    IsChecked = slot.Enabled,
                    FontWeight = FontWeights.SemiBold
                };
                check.Checked += (_, _) => _chain.SetEnabled(slot.Id, true);
                check.Unchecked += (_, _) => _chain.SetEnabled(slot.Id, false);

                var status = new TextBlock { FontSize = 11, Margin = new Thickness(20, 0, 0, 0), TextWrapping = TextWrapping.Wrap };
                _statusLabels[slot.Id] = status;
                var panel = new StackPanel { Margin = new Thickness(2, 3, 2, 3) };
                panel.Children.Add(check);
                panel.Children.Add(status);
                _slotList.Items.Add(new ListBoxItem { Content = panel, Tag = slot });
            }

            if (slots.Count > 0)
            {
                _slotList.SelectedIndex = Math.Clamp(selectIndex, 0, slots.Count - 1);
            }
            else
            {
                BuildParamPanel();
            }

            RefreshStatus();
        }

        private EffectSlot? SelectedSlot => (_slotList.SelectedItem as ListBoxItem)?.Tag as EffectSlot;

        private void AddBlock()
        {
            if (_addCombo.SelectedItem is not BlockDescriptor desc)
            {
                return;
            }

            try
            {
                int insertAt = _slotList.SelectedIndex >= 0 ? _slotList.SelectedIndex + 1 : -1;
                EffectSlot slot = _chain.AddBlock(desc.TypeId, insertAt);
                int index = _chain.Slots.ToList().FindIndex(s => s.Id == slot.Id);
                RebuildSlots(index);
            }
            catch (Exception ex)
            {
                ThemedMessageBox.Show(this, $"블록 추가 실패:\n{ex.Message}", "Voice Lab", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void MoveSelected(int delta)
        {
            EffectSlot? slot = SelectedSlot;
            if (slot == null)
            {
                return;
            }

            int index = _slotList.SelectedIndex + delta;
            if (_chain.Move(slot.Id, index))
            {
                RebuildSlots(index);
            }
        }

        private void RemoveSelected()
        {
            EffectSlot? slot = SelectedSlot;
            if (slot == null)
            {
                return;
            }

            int index = _slotList.SelectedIndex;
            _chain.Remove(slot.Id);
            RebuildSlots(index);
        }

        private void ClearFault()
        {
            EffectSlot? slot = SelectedSlot;
            if (slot != null)
            {
                slot.ClearFault();
                RefreshStatus();
            }
        }

        // ---------------- 블록 설정 ----------------

        private void BuildParamPanel()
        {
            _paramPanel.Children.Clear();
            _aiStatus = null;
            _slotWarning = null;
            _modelCombo = null;

            EffectSlot? slot = SelectedSlot;
            if (slot == null)
            {
                _paramPanel.Children.Add(new TextBlock { Text = "블록을 선택하세요.", Foreground = Brushes.Gray });
                return;
            }

            IAudioEffectBlock block = slot.Block;
            var titleRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 2) };
            titleRow.Children.Add(new TextBlock
            {
                Text = block.DisplayName,
                FontSize = 16,
                FontWeight = FontWeights.Bold,
                VerticalAlignment = VerticalAlignment.Center
            });
            FrameworkElement? blockHelp = HelpTip.Create(block.TypeId);
            if (blockHelp != null)
            {
                titleRow.Children.Add(blockHelp);
            }

            _paramPanel.Children.Add(titleRow);
            var meta = new TextBlock
            {
                Text = $"{block.TypeId}  ·  처리 지연 {block.LatencySamples} 샘플 ({block.LatencySamples * 1000.0 / Math.Max(1, _chain.SampleRate):0.#}ms)",
                Margin = new Thickness(0, 0, 0, 4)
            };
            meta.SetResourceReference(TextBlock.ForegroundProperty, "Theme.Muted");
            _paramPanel.Children.Add(meta);
            Glossary.Entry? guide = Glossary.Find(block.TypeId);
            if (guide != null && (guide.When.Length > 0 || guide.Tip.Length > 0))
            {
                var beginner = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 0, 0, 8) };
                beginner.Text = guide.When.Length > 0 && guide.Tip.Length > 0
                    ? $"🕒 언제: {guide.When}\n💡 처음 추천: {guide.Tip}"
                    : (guide.When.Length > 0 ? $"🕒 언제: {guide.When}" : $"💡 처음 추천: {guide.Tip}");
                beginner.SetResourceReference(TextBlock.ForegroundProperty, "Theme.Muted");
                _paramPanel.Children.Add(beginner);
            }

            _slotWarning = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };
            _paramPanel.Children.Add(_slotWarning);

            if (block is OnnxVoiceConverter)
            {
                _aiStatus = new TextBlock { Margin = new Thickness(0, 0, 0, 8), FontFamily = new FontFamily("Consolas, Malgun Gothic") };
                _paramPanel.Children.Add(_aiStatus);
            }

            _paramPanel.Children.Add(MakeSliderRow("Wet / Dry", 0, 100, slot.Mix * 100f, 1f, "%", 100f, v =>
            {
                _chain.SetMix(slot.Id, v / 100f);
            }, "Wet/Dry"));

            foreach (string key in block.TextKeys)
            {
                _paramPanel.Children.Add(MakeTextRow(slot, key));
            }

            if (block is OnnxVoiceConverter aiBlock)
            {
                _paramPanel.Children.Add(BuildModelCheckPanel(aiBlock));
            }

            foreach (BlockParameter p in block.Parameters)
            {
                float current = block.GetParameter(p.Id);
                UIElement row = p.IsChoice
                    ? MakeChoiceRow(p.Name, p.Choices!, (int)Math.Round(current), i =>
                    {
                        block.SetParameter(p.Id, i);
                        _chain.NotifyChanged();
                    })
                    : MakeSliderRow(p.Name, p.Min, p.Max, current, p.Step, p.Unit, p.Default, v =>
                    {
                        block.SetParameter(p.Id, v);
                        _chain.NotifyChanged();
                    });
                _paramPanel.Children.Add(row);
            }

            _paramPanel.Children.Add(MakeButton("블록 상태 초기화", () => slot.RequestReset(), "끊김·잡음이 생겼을 때 이 블록의 내부 버퍼를 비움"));
            RefreshStatus();
        }

        private UIElement MakeTextRow(EffectSlot slot, string key)
        {
            var grid = NewRowGrid();
            AddLabel(grid, key == "model" ? "AI Model" : key);

            if (key == "model")
            {
                var combo = new ComboBox { Margin = new Thickness(0, 0, 6, 0) };
                var names = new List<string> { string.Empty };
                if (_models != null)
                {
                    names.AddRange(_models.Models.Select(m => m.Name));
                }

                string current = slot.Block.GetText(key);
                if (!string.IsNullOrEmpty(current) && !names.Contains(current))
                {
                    names.Add(current);
                }

                combo.ItemsSource = names;
                combo.SelectedItem = current;
                combo.SelectionChanged += (_, _) =>
                {
                    string value = combo.SelectedItem as string ?? string.Empty;
                    if (value == slot.Block.GetText(key))
                    {
                        return;
                    }

                    slot.Block.SetText(key, value);
                    _chain.NotifyChanged();
                    Dispatcher.BeginInvoke(new Action(BuildParamPanel), DispatcherPriority.Background);
                };
                Grid.SetColumn(combo, 1);
                grid.Children.Add(combo);
                _modelCombo = combo;

                FrameworkElement hint = HelpTip.Create("AI 모델") ?? new TextBlock { Text = "Models\\*.onnx", VerticalAlignment = VerticalAlignment.Center };
                hint.HorizontalAlignment = HorizontalAlignment.Left;
                Grid.SetColumn(hint, 2);
                grid.Children.Add(hint);
            }
            else
            {
                var box = new TextBox { Text = slot.Block.GetText(key), Margin = new Thickness(0, 0, 6, 0) };
                box.LostFocus += (_, _) =>
                {
                    slot.Block.SetText(key, box.Text);
                    _chain.NotifyChanged();
                };
                Grid.SetColumn(box, 1);
                grid.Children.Add(box);
            }

            return grid;
        }

        /// <summary>슬라이더 행. 더블클릭하면 기본값으로 돌아간다.</summary>
        private static UIElement MakeSliderRow(string name, float min, float max, float value, float step, string unit, float defaultValue, Action<float> onChange, string? helpKey = null)
        {
            var grid = NewRowGrid();
            if (helpKey != null)
            {
                FrameworkElement label = HelpTip.Label(Glossary.Label(name), helpKey);
                Grid.SetColumn(label, 0);
                grid.Children.Add(label);
            }
            else
            {
                AddLabel(grid, name);
            }

            var valueText = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Text = Format(value, unit) };
            var slider = new Slider
            {
                Minimum = min,
                Maximum = max,
                Value = value,
                SmallChange = step > 0 ? step : (max - min) / 100.0,
                LargeChange = (max - min) / 10.0,
                IsSnapToTickEnabled = step > 0,
                TickFrequency = step > 0 ? step : (max - min) / 100.0,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0)
            };
            slider.ValueChanged += (_, e) =>
            {
                float v = (float)e.NewValue;
                valueText.Text = Format(v, unit);
                onChange(v);
            };
            slider.ToolTip = $"기본값 {Format(defaultValue, unit)} (더블클릭하면 기본값으로)";
            slider.MouseDoubleClick += (_, e) =>
            {
                slider.Value = Math.Clamp(defaultValue, min, max);
                e.Handled = true;
            };
            Grid.SetColumn(slider, 1);
            Grid.SetColumn(valueText, 2);
            grid.Children.Add(slider);
            grid.Children.Add(valueText);
            return grid;
        }

        /// <summary>
        /// AI 모델 점검 패널: 목록이 비었을 때 안내, 선택한 모델의 준비 상태(파일 크기·인코더·F0), 바로 쓸 수 없는 .pth 안내,
        /// [Models 폴더 열기] [다시 검색] [음성 파일로 시험] 버튼.
        /// </summary>
        private UIElement BuildModelCheckPanel(OnnxVoiceConverter block)
        {
            var card = new Border
            {
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(10, 8, 10, 8),
                Margin = new Thickness(0, 4, 0, 8)
            };
            card.SetResourceReference(Border.BorderBrushProperty, "Theme.Border");
            card.SetResourceReference(Border.BackgroundProperty, "Theme.SurfaceAlt");
            var stack = new StackPanel();
            card.Child = stack;
            stack.Children.Add(new TextBlock { Text = "🧠 모델 점검", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) });

            VoiceModelManager? models = _models;
            if (models == null)
            {
                stack.Children.Add(new TextBlock { Text = "AI 서비스가 초기화되지 않았습니다.", TextWrapping = TextWrapping.Wrap });
                return card;
            }

            if (models.Models.Count == 0)
            {
                stack.Children.Add(CheckLine(ModelCheckLevel.Info, "Models 폴더에 .onnx 음성 모델이 없습니다. 파일(또는 모델 폴더)을 넣으면 재시작 없이 바로 목록에 나타나요. 그동안은 '목표 음높이'만큼 DSP 로 바꿔 들려줍니다."));
            }

            string selected = block.SelectedModel;
            VoiceModelInfo? info = string.IsNullOrWhiteSpace(selected) ? null : models.Find(selected);
            if (info != null)
            {
                foreach (ModelCheck c in models.Diagnose(info))
                {
                    stack.Children.Add(CheckLine(c.Level, c.Message));
                }
            }
            else if (!string.IsNullOrWhiteSpace(selected))
            {
                stack.Children.Add(CheckLine(ModelCheckLevel.Error, $"'{selected}' 모델 파일을 찾을 수 없습니다. 이름을 바꿨거나 옮겼다면 위 목록에서 다시 고르세요."));
            }
            else if (models.Models.Count > 0)
            {
                stack.Children.Add(CheckLine(ModelCheckLevel.Info, $"모델 {models.Models.Count}개를 찾았습니다. 위 'AI 모델' 목록에서 고르면 백그라운드에서 불러옵니다."));
            }

            var pthFiles = new List<string>();
            foreach (string bad in models.UnsupportedFiles)
            {
                if (bad.EndsWith(".pth", StringComparison.OrdinalIgnoreCase))
                {
                    pthFiles.Add(System.IO.Path.Combine(models.ModelsDirectory, bad));
                    stack.Children.Add(CheckLine(ModelCheckLevel.Warning, $"'{bad}' 는 RVC PyTorch 형식이라 그대로는 못 써요 → 아래 [⚙ .pth 변환] 한 번이면 ONNX 로 바꿔 드려요."));
                }
                else
                {
                    stack.Children.Add(CheckLine(ModelCheckLevel.Warning, $"'{bad}' 는 바로 쓸 수 없는 형식이에요. .onnx 모델(또는 RVC .pth)을 넣어 주세요."));
                }
            }

            if (RvcConvertFlow.IsRunning && RvcConvertFlow.CurrentStatus is string converting)
            {
                stack.Children.Add(CheckLine(ModelCheckLevel.Info, $"변환 중: {converting}"));
            }

            var row = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
            row.Children.Add(MakeButton("➕ 모델 추가", () => RvcConvertFlow.AddModels(this), ".onnx 는 Models 폴더로 복사, RVC .pth 는 ONNX 로 변환해서 넣어요"));
            if (pthFiles.Count > 0)
            {
                string[] captured = pthFiles.ToArray();
                row.Children.Add(MakeButton($"⚙ .pth 변환 ({captured.Length})", () => _ = RvcConvertFlow.ConvertManyAsync(captured, models.ModelsDirectory, this),
                    "Models 폴더의 .pth 를 VoiceChanger 용 ONNX 로 바꿔요(RVC 설치 폴더의 PyTorch 사용)"));
            }

            row.Children.Add(MakeButton("📁 Models 폴더 열기", () => App.OpenFolder(models.ModelsDirectory), "모델 파일을 넣을 폴더(하위 폴더째 넣어도 인식)"));
            row.Children.Add(MakeButton("🔄 다시 검색", () =>
            {
                models.Refresh();
                _chain.NotifyModelsChanged();
                BuildParamPanel();
            }, "복사가 끝났는데 목록에 안 보일 때"));
            row.Children.Add(MakeButton("🎙 음성 파일로 시험", PlayTestFile, "녹음 파일을 마이크처럼 흘려 지금 체인(이 모델 포함)으로 바뀐 소리를 들어 봅니다"));
            stack.Children.Add(row);
            return card;
        }

        private static UIElement CheckLine(ModelCheckLevel level, string text)
        {
            string icon = level switch
            {
                ModelCheckLevel.Ok => "✅",
                ModelCheckLevel.Info => "ℹ",
                ModelCheckLevel.Warning => "⚠",
                _ => "⛔"
            };
            var t = new TextBlock { Text = $"{icon} {text}", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 1, 0, 1) };
            t.SetResourceReference(TextBlock.ForegroundProperty, level switch
            {
                ModelCheckLevel.Ok => "Theme.Success",
                ModelCheckLevel.Warning => "Theme.Warning",
                ModelCheckLevel.Error => "Theme.Danger",
                _ => "Theme.Muted"
            });
            return t;
        }

        private void PlayTestFile()
        {
            Modules.Gaming.GamingSuite? suite = Modules.Gaming.GamingSuite.Instance;
            if (suite == null)
            {
                ThemedMessageBox.Show(this, "게이밍 모듈이 꺼져 있어 파일 재생을 할 수 없습니다.", "Voice Lab", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = "시험해 볼 음성/오디오 파일",
                Filter = "오디오·영상|*.wav;*.mp3;*.ogg;*.oga;*.flac;*.m4a;*.aac;*.wma;*.aiff;*.aif;*.opus;*.webm;*.mp4;*.mkv|모든 파일|*.*"
            };
            if (dlg.ShowDialog(this) != true)
            {
                return;
            }

            if (!App.Engine.IsRunning)
            {
                App.EnsureEngineStarted();
            }

            string file = dlg.FileName;
            _footer.Text = "음성 파일 불러오는 중...";
            Task.Run(async () =>
            {
                string result = await suite.FilePlayer.PlayAsync(file, true, null).ConfigureAwait(false);
                _ = Dispatcher.BeginInvoke(new Action(() =>
                {
                    _footer.Text = result;
                    ToastNotifier.Info(result + " · 내 귀로 들으려면 메인 창 '오디오' 화면의 '모니터 출력'과 '사이드톤'을 켜세요.", "🎙 음성 파일로 시험");
                }));
            });
        }

        private static UIElement MakeChoiceRow(string name, string[] choices, int selected, Action<int> onChange)
        {
            var grid = NewRowGrid();
            AddLabel(grid, name);
            var combo = new ComboBox { ItemsSource = choices, SelectedIndex = Math.Clamp(selected, 0, choices.Length - 1), Margin = new Thickness(0, 0, 6, 0) };
            combo.SelectionChanged += (_, _) =>
            {
                if (combo.SelectedIndex >= 0)
                {
                    onChange(combo.SelectedIndex);
                }
            };
            Grid.SetColumn(combo, 1);
            grid.Children.Add(combo);
            return grid;
        }

        private static Grid NewRowGrid()
        {
            var grid = new Grid { Margin = new Thickness(0, 3, 0, 3) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(90) });
            return grid;
        }

        /// <summary>파라미터 이름 → 한국어 라벨 + [?] 설명(용어 사전에 있을 때).</summary>
        private static void AddLabel(Grid grid, string text)
        {
            FrameworkElement label = HelpTip.Label(Glossary.Label(text), text);
            label.ToolTip ??= text;
            Grid.SetColumn(label, 0);
            grid.Children.Add(label);
        }

        private static string Format(float v, string unit)
        {
            return $"{v.ToString(Math.Abs(v) >= 100 ? "0" : "0.0", CultureInfo.InvariantCulture)} {unit}".TrimEnd();
        }

        // ---------------- 프리셋 ----------------

        private void RefreshPresets()
        {
            string? selected = _presetCombo.SelectedItem as string;
            IReadOnlyList<string> list = _presets.ListPresets();
            _presetCombo.ItemsSource = list;
            string? pick = selected != null && list.Contains(selected) ? selected : list.FirstOrDefault();
            if (pick != null)
            {
                _presetCombo.SelectedItem = pick;
            }
            else
            {
                _presetCombo.SelectedIndex = -1;
            }
        }

        private async void LoadPreset()
        {
            if (_presetCombo.SelectedItem is not string name)
            {
                return;
            }

            IsEnabled = false;
            Cursor = System.Windows.Input.Cursors.Wait;
            try
            {
                PresetLoadResult result = await App.LoadPresetAsync(name);
                if (result.Success)
                {
                    _presetName.Text = name;
                    RebuildSlots(0);
                    if (result.Warnings.Count > 0)
                    {
                        ThemedMessageBox.Show(this, string.Join(Environment.NewLine, result.Warnings), "Voice Lab — 일부 블록 주의", MessageBoxButton.OK, MessageBoxImage.Information);
                    }
                }
                else
                {
                    ThemedMessageBox.Show(this, $"{result.Message}\n\n손상된 파일은 *.corrupt_* 로 격리되었습니다.", "Voice Lab", MessageBoxButton.OK, MessageBoxImage.Warning);
                    RefreshPresets();
                }
            }
            catch (Exception ex)
            {
                ErrorReporter.Report(ex, $"프리셋 불러오기: {name}");
            }
            finally
            {
                ClearValue(CursorProperty);
                IsEnabled = true;
            }
        }

        private void SavePreset()
        {
            string name = string.IsNullOrWhiteSpace(_presetName.Text) ? (_presetCombo.SelectedItem as string ?? "My Preset") : _presetName.Text;
            if (name.StartsWith("_", StringComparison.Ordinal))
            {
                name = name.TrimStart('_');
            }

            if (_presets.Exists(name))
            {
                string alt = _presets.UniqueName(name);
                MessageBoxResult choice = ThemedMessageBox.Show(
                    this,
                    $"'{PresetManager.SanitizeName(name)}' 프리셋이 이미 있습니다.\n\n[예] 지금 설정으로 덮어쓰기\n[아니요] '{alt}' 새 이름으로 저장\n[취소] 저장하지 않기",
                    "Voice Lab — 프리셋 저장",
                    MessageBoxButton.YesNoCancel,
                    MessageBoxImage.Question,
                    MessageBoxResult.Cancel);
                if (choice == MessageBoxResult.Cancel || choice == MessageBoxResult.None)
                {
                    return;
                }

                if (choice == MessageBoxResult.No)
                {
                    name = alt;
                }
            }

            try
            {
                string saved = _presets.Save(_chain.ToPreset(name), name);
                RefreshPresets();
                _presetCombo.SelectedItem = saved;
                _presetName.Text = saved;
                App.Ui.Update(x => x.CurrentPreset = saved);
                Logger.Info($"Preset saved: {saved}");
                ToastNotifier.Success($"'{saved}' 프리셋을 저장했습니다.", "Voice Lab");
            }
            catch (Exception ex)
            {
                ThemedMessageBox.Show(this, $"저장 실패:\n{ex.Message}", "Voice Lab", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void DeletePreset()
        {
            if (_presetCombo.SelectedItem is not string name)
            {
                return;
            }

            if (ThemedMessageBox.Show(this, $"'{name}' 프리셋을 삭제할까요?", "Voice Lab", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes)
            {
                _presets.Delete(name);
                RefreshPresets();
            }
        }

        private async void ApplyGolden()
        {
            IsEnabled = false;
            try
            {
                PresetLoadResult r = await App.ApplyGoldenAsync();
                RebuildSlots(0);
                if (!r.Success)
                {
                    ToastNotifier.Warning(r.Message, "황금 기본값");
                }
            }
            catch (Exception ex)
            {
                ErrorReporter.Report(ex, "황금 기본값 적용");
            }
            finally
            {
                IsEnabled = true;
            }
        }

        // ---------------- 상태 ----------------

        private void RefreshAddList()
        {
            _addCombo.ItemsSource = _factory.Descriptors;
            if (_addCombo.SelectedIndex < 0 && _addCombo.Items.Count > 0)
            {
                _addCombo.SelectedIndex = 0;
            }
        }

        private void RefreshStatus()
        {
            foreach (EffectSlot slot in _chain.Slots)
            {
                if (!_statusLabels.TryGetValue(slot.Id, out TextBlock? label))
                {
                    continue;
                }

                string? warning = slot.Warning;
                if (slot.IsFaulted)
                {
                    label.Text = $"⛔ {warning}";
                    label.Foreground = FaultBrush;
                }
                else if (!string.IsNullOrEmpty(warning))
                {
                    label.Text = $"⚠ {warning}";
                    label.Foreground = WarnBrush;
                }
                else
                {
                    label.Text = slot.Enabled ? $"OK · Mix {slot.Mix * 100f:0}%" : "OFF";
                    label.Foreground = slot.Enabled ? OkBrush : Brushes.Gray;
                }
            }

            EffectSlot? selected = SelectedSlot;
            if (selected != null && _slotWarning != null)
            {
                string? w = selected.Warning;
                _slotWarning.Text = string.IsNullOrEmpty(w) ? string.Empty : (selected.IsFaulted ? "⛔ " : "⚠ ") + w;
                _slotWarning.Foreground = selected.IsFaulted ? FaultBrush : WarnBrush;
            }

            if (selected?.Block is OnnxVoiceConverter ai && _aiStatus != null)
            {
                _aiStatus.Text = $"가속: {ai.Provider}   모델 준비: {(ai.IsModelReady ? "예" : (ai.IsLoading ? "불러오는 중…" : "아니오"))}   대체(DSP) 동작: {(ai.IsFallback ? "예" : "아니오")}   " +
                                 $"추론: {ai.LastInferenceMs:0} ms";
            }

            int latency = _chain.TotalLatencySamples;
            double ms = _chain.SampleRate > 0 ? latency * 1000.0 / _chain.SampleRate : 0;
            int pluginErrors = VoiceLabServices.Plugins?.Errors.Count ?? 0;
            _footer.Text = $"블록 {_chain.Slots.Count}개   체인 지연 {ms:0.0} ms   " +
                           $"엔진 {(App.Engine.IsRunning ? "실행 중" : "정지")}   플러그인 오류 {pluginErrors}건" +
                           (App.IsPresetBusy ? "   ⏳ 프리셋 불러오는 중..." : string.Empty);
        }

        private void OnRegistryChanged(object? sender, EventArgs e)
        {
            Dispatcher.BeginInvoke(new Action(RefreshAddList));
        }

        private void OnModelsChanged(object? sender, EventArgs e)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (_modelCombo != null)
                {
                    BuildParamPanel();
                }
            }));
        }

        private static Button MakeButton(string text, Action onClick, string? tooltip = null)
        {
            var b = new Button { Content = text, Margin = new Thickness(6, 0, 0, 0), Padding = new Thickness(10, 3, 10, 3), MinWidth = 0 };
            if (!string.IsNullOrEmpty(tooltip))
            {
                b.ToolTip = tooltip;
            }

            b.Click += (_, _) =>
            {
                try
                {
                    onClick();
                }
                catch (Exception ex)
                {
                    VoiceChanger.Maintenance.ErrorReporter.Report(ex, $"Voice Lab: {text}");
                }
            };
            return b;
        }

        private static Brush Freeze(SolidColorBrush brush)
        {
            brush.Freeze();
            return brush;
        }
    }
}
