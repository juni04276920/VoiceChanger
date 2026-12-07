// 파일경로: C:\VoiceChanger\MainWindow.Voice.cs
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using VoiceChanger.Config;
using VoiceChanger.Core;
using VoiceChanger.Modules.Gaming;
using VoiceChanger.Modules.VoiceLab;
using VoiceChanger.UI;
using VoiceChanger.Core.Effects;
using VoiceChanger.Modules;
using VoiceChanger.Maintenance;

namespace VoiceChanger
{
    /// <summary>메인 창 '목소리' 화면: 프리셋 목록·저장 · A/B 비교 · 발동 모드 · 효과 체인(스위치로 블록 켜고 끄기).</summary>
    public sealed partial class MainWindow
    {
        private readonly ListBox _presetList = new ListBox { Height = 300 };
        private readonly TextBlock _presetBusy = new TextBlock { Text = "목소리를 불러오는 중이에요… (AI 모델은 몇 초 걸릴 수 있어요)", Visibility = Visibility.Collapsed, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 8, 0, 0), FontSize = 12 };
        private readonly StackPanel _chainList = new StackPanel();
        private readonly TextBox _presetNameBox = new TextBox { ToolTip = "저장할 프리셋 이름(같은 이름이 있으면 덮어쓸지 물어봐요)" };
        private readonly TextBlock _abLabel = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 8, 0, 0) };
        private readonly ComboBox _modeCombo = new ComboBox { Margin = new Thickness(0, 0, 0, 2) };
        private readonly TextBlock _modeStatus = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0), FontSize = 12 };
        private readonly TextBlock _modelConvertStatus = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 8, 0, 0), FontSize = 12, Visibility = Visibility.Collapsed };

        private UIElement BuildVoicePage()
        {
            var page = new StackPanel();

            // 프리셋
            var presets = new StackPanel();
            presets.Children.Add(AppleUi.Header("목소리 프리셋", "누르면 바로 그 목소리로 바뀌어요.", "프리셋"));
            _presetList.ToolTip = "클릭하면 바로 그 목소리로 바뀝니다";
            _presetList.SelectionChanged += async (_, _) =>
            {
                if (_suppressEvents || _presetList.SelectedItem is not string name)
                {
                    return;
                }

                _presetNameBox.Text = name;
                PresetLoadResult r = await App.LoadPresetAsync(name);
                if (!r.Success)
                {
                    ToastNotifier.Show(ToastKind.Warning, "프리셋을 적용하지 못했습니다", r.Message);
                    RefreshPresets();
                }
                else if (r.Warnings.Count > 0)
                {
                    ToastNotifier.Show(ToastKind.Warning, name, r.Message);
                }
            };
            presets.Children.Add(_presetList);
            _presetBusy.SetResourceReference(TextBlock.ForegroundProperty, "Theme.Warning");
            presets.Children.Add(_presetBusy);
            var saveRow = new DockPanel { Margin = new Thickness(0, 12, 0, 0), LastChildFill = true };
            Button save = MakeButton("저장", SaveCurrentPreset, "지금 체인을 왼쪽 이름으로 저장(같은 이름이면 덮어쓰기 확인)", Icons.Save);
            save.Margin = new Thickness(8, 0, 0, 0);
            DockPanel.SetDock(save, Dock.Right);
            saveRow.Children.Add(save);
            saveRow.Children.Add(_presetNameBox);
            presets.Children.Add(saveRow);

            // A/B 비교
            var ab = new StackPanel();
            ab.Children.Add(AppleUi.Header("A/B 비교", "프리셋 두 개를 A·B 로 정해 두고 번갈아 들어 보세요.", "A/B 비교"));
            var abRow = new WrapPanel();
            abRow.Children.Add(MakeButton("A로 지정", () => SetCompareSlot(true), "목록에서 고른 프리셋을 A 로 지정"));
            abRow.Children.Add(MakeButton("B로 지정", () => SetCompareSlot(false), "목록에서 고른 프리셋을 B 로 지정"));
            abRow.Children.Add(MakeButton("번갈아 적용", TogglePresetAB, "A 와 B 를 번갈아 적용해 비교(홈의 '내 목소리 들어보기'와 함께 쓰면 좋아요)", Icons.Switch, "PrimaryButton"));
            ab.Children.Add(abRow);
            _abLabel.SetResourceReference(TextBlock.ForegroundProperty, "Theme.Muted");
            ab.Children.Add(_abLabel);
            UpdateAbLabel();

            // 발동 모드
            var mode = new StackPanel();
            mode.Children.Add(AppleUi.Header("발동 모드", "언제 목소리를 바꿀지 정해요. 키는 Gaming 창에서 바꿀 수 있어요.", "발동 모드"));
            _modeCombo.ItemsSource = new[] { "항상 켜기", "푸시투토크(PTT)", "토글", "보이스 감지" };
            _modeCombo.SelectedIndex = (int)(GamingSuite.Instance?.Settings.Current.Mode ?? ActivationMode.AlwaysOn);
            _modeCombo.ToolTip = "항상 켜기: 계속 변조 · PTT: 키를 누르는 동안만 · 토글: 키로 켜고 끄기 · 보이스 감지: 말할 때만";
            _modeCombo.SelectionChanged += (_, _) =>
            {
                if (!_suppressEvents && _modeCombo.SelectedIndex >= 0)
                {
                    GamingSuite.Instance?.Settings.Update(s => s.Mode = (ActivationMode)_modeCombo.SelectedIndex);
                }
            };
            mode.Children.Add(_modeCombo);
            mode.Children.Add(_modeStatus);

            var right = new StackPanel();
            right.Children.Add(AppleUi.Card(ab));
            right.Children.Add(AppleUi.Card(mode));
            page.Children.Add(new AdaptiveColumns(AppleUi.Card(presets), right, threshold: 880, firstWeight: 1.2, secondWeight: 1));

            // AI 목소리 모델: 추가(.onnx 복사 · RVC .pth 자동 변환) + 변환 진행 상황
            var aiActions = new StackPanel { Orientation = Orientation.Horizontal };
            Button addModel = MakeButton("모델 추가", () => RvcConvertFlow.AddModels(this), ".onnx 는 Models 폴더로 복사, RVC .pth 는 ONNX 로 변환해서 넣어요(여러 개 한 번에 가능)", Icons.Add);
            addModel.Margin = new Thickness(0, 0, 6, 0);
            aiActions.Children.Add(addModel);
            Button modelsFolder = MakeButton("폴더", () => App.OpenFolder(AppPaths.ModelsDirectory), "Models 폴더 열기 — 파일을 직접 넣어도 재시작 없이 인식해요", Icons.Folder, "PlainButton");
            modelsFolder.Margin = new Thickness(0);
            aiActions.Children.Add(modelsFolder);
            var ai = new StackPanel();
            ai.Children.Add(AppleUi.Header("AI 목소리 모델", "RVC .pth 도 넣기만 하면 버튼 한 번으로 ONNX 로 바꿔 드려요.", "AI 모델", aiActions));
            var aiHint = new TextBlock
            {
                Text = "넣은 모델은 '새 AI 목소리 모델' 알림의 [바로 써 보기]로 곧장 적용돼요. RVC 모델은 Models\\Encoders\\contentvec.onnx 가 함께 있어야 해요. 변환은 모델 하나에 30초~2분쯤 걸리고, 그동안 앱은 그대로 써도 돼요.",
                TextWrapping = TextWrapping.Wrap,
                FontSize = 12
            };
            aiHint.SetResourceReference(TextBlock.ForegroundProperty, "Theme.Muted");
            ai.Children.Add(aiHint);
            _modelConvertStatus.SetResourceReference(TextBlock.ForegroundProperty, "Theme.Accent");
            ai.Children.Add(_modelConvertStatus);
            RvcConvertFlow.StatusChanged += OnRvcConvertStatus;
            Closed += (_, _) => RvcConvertFlow.StatusChanged -= OnRvcConvertStatus;
            page.Children.Add(AppleUi.Card(ai));

            // 효과 체인
            var chainActions = new StackPanel { Orientation = Orientation.Horizontal };
            Button golden = MakeButton("황금 기본값", () => _ = ApplyGoldenAsync(), "잡음 제거·EQ·컴프레서로 구성된 깨끗한 스튜디오 목소리로 되돌리기", Icons.Sparkle, "PlainButton");
            golden.Margin = new Thickness(0, 0, 6, 0);
            chainActions.Children.Add(golden);
            Button lab = MakeButton("Voice Lab 열기", OpenVoiceLab, "블록 순서·세부값·AI 모델을 바꾸는 체인 조립기(새 창)", Icons.OpenWindow);
            lab.Margin = new Thickness(0);
            chainActions.Children.Add(lab);
            var chain = new StackPanel();
            chain.Children.Add(AppleUi.Header("효과 체인", "위에서 아래 순서로 처리돼요. 스위치로 블록을 켜고 끌 수 있어요.", "체인", chainActions));
            chain.Children.Add(_chainList);
            page.Children.Add(AppleUi.Card(chain));
            return page;
        }

        private void OnRvcConvertStatus(object? sender, string? text)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                _modelConvertStatus.Text = text == null ? string.Empty : "⏳ " + text;
                _modelConvertStatus.Visibility = text == null ? Visibility.Collapsed : Visibility.Visible;
            }));
        }

        private async Task ApplyGoldenAsync()
        {
            PresetLoadResult r = await App.ApplyGoldenAsync();
            if (r.Success)
            {
                ToastNotifier.Success("황금 기본값(스튜디오 정리 체인)을 적용했습니다.");
            }
            else
            {
                ToastNotifier.Warning(r.Message);
            }
        }

        private void RefreshPresets()
        {
            bool old = _suppressEvents;
            _suppressEvents = true;
            try
            {
                IReadOnlyList<string> list = App.ListPresets();
                _presetList.ItemsSource = list;
                string current = App.Ui.Current.CurrentPreset;
                string? match = list.FirstOrDefault(p => p == current);
                if (match != null)
                {
                    _presetList.SelectedItem = match;
                    _presetList.ScrollIntoView(match);
                }
                else
                {
                    _presetList.SelectedIndex = -1;
                }

                _presetNameBox.Text = current;
            }
            finally
            {
                _suppressEvents = old;
            }
        }

        private void SaveCurrentPreset()
        {
            VoiceLabChain? chain = VoiceLabModule.Instance?.Chain;
            PresetManager? presets = VoiceLabServices.Presets;
            if (chain == null || presets == null)
            {
                ToastNotifier.Warning("Voice Lab 모듈이 꺼져 있어 저장할 수 없습니다.");
                return;
            }

            string name = string.IsNullOrWhiteSpace(_presetNameBox.Text) ? $"My Voice {DateTime.Now:MMdd_HHmm}" : _presetNameBox.Text.Trim().TrimStart('_');
            if (name.Length == 0)
            {
                name = $"My Voice {DateTime.Now:MMdd_HHmm}";
            }

            if (presets.Exists(name))
            {
                string alt = presets.UniqueName(name);
                MessageBoxResult choice = ThemedMessageBox.Show(
                    this,
                    $"'{PresetManager.SanitizeName(name)}' 프리셋이 이미 있습니다.\n\n[예] 지금 설정으로 덮어쓰기\n[아니요] '{alt}' 새 이름으로 저장\n[취소] 저장하지 않기",
                    "프리셋 저장",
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

            string saved = presets.Save(chain.ToPreset(name), name);
            App.Ui.Update(x => x.CurrentPreset = saved);
            RefreshPresets();
            Logger.Info($"Preset saved: {saved}");
            ToastNotifier.Success($"'{saved}' 프리셋을 저장했습니다.");
        }

        /// <summary>효과 체인 목록: 블록마다 [번호. 이름 (?)] + 상태 설명(적용량/주의/오류) + 오른쪽 스위치.</summary>
        private void RebuildChain()
        {
            _chainDirty = false;
            _chainList.Children.Clear();
            VoiceLabChain? chain = VoiceLabModule.Instance?.Chain;
            if (chain == null)
            {
                _chainList.Children.Add(MutedText("Voice Lab 모듈이 꺼져 있어요(설정 > 레이아웃·일반 > 오디오 모듈에서 켜고 다시 시작)."));
                return;
            }

            int i = 1;
            foreach (EffectSlot slot in chain.Slots)
            {
                Guid id = slot.Id;
                var grid = new Grid { Margin = new Thickness(0, 6, 0, 6), Background = System.Windows.Media.Brushes.Transparent };
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) };
                var head = new StackPanel { Orientation = Orientation.Horizontal };
                head.Children.Add(new TextBlock { Text = $"{i++}. {slot.DisplayName}", VerticalAlignment = VerticalAlignment.Center });
                FrameworkElement? blockHelp = HelpTip.Create(slot.TypeId);
                if (blockHelp != null)
                {
                    head.Children.Add(blockHelp);
                }

                text.Children.Add(head);
                string? warning = slot.Warning;
                var info = new TextBlock { FontSize = 11.5, Margin = new Thickness(0, 2, 0, 0), TextWrapping = TextWrapping.Wrap };
                info.Text = slot.IsFaulted
                    ? $"오류: {warning} — Voice Lab 에서 '오류 해제'를 눌러 주세요"
                    : (warning != null ? $"주의: {warning}" : $"적용량 {slot.Mix * 100:0}%");
                info.SetResourceReference(TextBlock.ForegroundProperty, slot.IsFaulted ? "Theme.Danger" : (warning != null ? "Theme.Warning" : "Theme.Muted"));
                text.Children.Add(info);
                grid.Children.Add(text);
                CheckBox toggle = AppleUi.Switch(slot.Enabled, on => chain.SetEnabled(id, on), $"{slot.DisplayName} 켜기/끄기", "켜면 이 블록이 목소리에 적용돼요");
                Grid.SetColumn(toggle, 1);
                grid.Children.Add(toggle);
                if (_chainList.Children.Count > 0)
                {
                    _chainList.Children.Add(AppleUi.Separator());
                }

                _chainList.Children.Add(grid);
            }

            if (chain.Slots.Count == 0)
            {
                _chainList.Children.Add(MutedText("체인이 비어 있어요 — [황금 기본값]을 누르거나 위 목록에서 프리셋을 고르세요."));
            }
        }

        // ======================= 프리셋 A/B 빠른 비교 =======================

        private void SetCompareSlot(bool slotA)
        {
            string name = _presetList.SelectedItem as string ?? App.Ui.Current.CurrentPreset;
            if (string.IsNullOrWhiteSpace(name) || !App.ListPresets().Contains(name))
            {
                ToastNotifier.Info("목록에서 프리셋을 먼저 고른 뒤 눌러 주세요.", "A/B 비교");
                return;
            }

            App.Ui.Update(x =>
            {
                if (slotA)
                {
                    x.PresetCompareA = name;
                }
                else
                {
                    x.PresetCompareB = name;
                }
            });
            UpdateAbLabel();
        }

        /// <summary>A 와 B 프리셋을 번갈아 적용(빠른 실행·리모컨에서도 호출).</summary>
        public void TogglePresetAB()
        {
            UiSettings s = App.Ui.Current;
            IReadOnlyList<string> list = App.ListPresets();
            string a = s.PresetCompareA;
            string b = s.PresetCompareB;
            bool hasA = a.Length > 0 && list.Contains(a);
            bool hasB = b.Length > 0 && list.Contains(b);
            if (!hasA || !hasB || string.Equals(a, b, StringComparison.Ordinal))
            {
                ToastNotifier.Info("목소리 화면에서 프리셋 하나를 고르고 [A로 지정], 다른 프리셋을 고르고 [B로 지정]을 누른 뒤 [번갈아 적용]으로 비교해 보세요.", "A/B 비교");
                UpdateAbLabel();
                return;
            }

            if (App.IsPresetBusy)
            {
                return;
            }

            bool toB = string.Equals(s.CurrentPreset, a, StringComparison.Ordinal);
            _ = ApplyCompareAsync(toB ? b : a, toB ? "B" : "A");
        }

        private async Task ApplyCompareAsync(string name, string slot)
        {
            PresetLoadResult r = await App.LoadPresetAsync(name);
            if (!r.Success)
            {
                ToastNotifier.Warning(r.Message, "A/B 비교");
            }
            else if (!IsActive)
            {
                ToastNotifier.Info($"{slot}: {name}", "A/B 비교");
            }

            UpdateAbLabel();
        }

        private void UpdateAbLabel()
        {
            UiSettings s = App.Ui.Current;
            string a = s.PresetCompareA.Length > 0 ? s.PresetCompareA : "(지정 안 함)";
            string b = s.PresetCompareB.Length > 0 ? s.PresetCompareB : "(지정 안 함)";
            string now = string.Equals(s.CurrentPreset, s.PresetCompareA, StringComparison.Ordinal) && s.PresetCompareA.Length > 0
                ? "  · 지금 A"
                : (string.Equals(s.CurrentPreset, s.PresetCompareB, StringComparison.Ordinal) && s.PresetCompareB.Length > 0 ? "  · 지금 B" : string.Empty);
            string text = $"A: {a}   B: {b}{now}";
            if (!string.Equals(_abLabel.Text, text, StringComparison.Ordinal))
            {
                _abLabel.Text = text;
            }
        }
    }
}
