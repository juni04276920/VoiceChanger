// 파일경로: C:\VoiceChanger\MainWindow.Sounds.cs
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Microsoft.Win32;
using VoiceChanger.Core;
using VoiceChanger.Maintenance;
using VoiceChanger.Modules.Gaming;
using VoiceChanger.UI;

namespace VoiceChanger
{
    /// <summary>메인 창 '사운드보드' 화면: 효과음 타일(끌어다 놓기·★ 즐겨찾기·우클릭 메뉴) · 음성 파일 테스트 · 유튜브 구간 → 효과음.</summary>
    public sealed partial class MainWindow
    {
        private readonly Border _soundDropZone = new Border { AllowDrop = true, Padding = new Thickness(12, 12, 4, 4), MinHeight = 180, BorderThickness = new Thickness(1) };
        private readonly WrapPanel _soundPanel = new WrapPanel();
        private readonly TextBlock _sbStatus = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 10), FontSize = 12 };
        private readonly TextBlock _extractStatus = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0), FontSize = 12 };
        private readonly CheckBox _favoritesOnly = new CheckBox { Content = "즐겨찾기만", ToolTip = "즐겨찾기(★)한 효과음만 보기" };
        private CancellationTokenSource? _extractCts;

        private UIElement BuildSoundsPage()
        {
            var page = new StackPanel();

            // 효과음
            AppleUi.Apply(_favoritesOnly, "Switch");
            _favoritesOnly.IsChecked = App.Ui.Current.SoundboardFavoritesOnly;
            _favoritesOnly.Click += (_, _) =>
            {
                bool on = _favoritesOnly.IsChecked == true;
                App.Ui.Update(x => x.SoundboardFavoritesOnly = on);
                _soundsDirty = true;
                RebuildSounds();
            };
            var board = new StackPanel();
            board.Children.Add(AppleUi.Header("효과음", "클릭 = 재생/정지 · 우클릭 = 즐겨찾기·상세 편집 · 오디오 파일을 아래 영역에 끌어다 놓으면 추가돼요.", "즐겨찾기", _favoritesOnly));
            var toolbar = new WrapPanel { Margin = new Thickness(0, 0, 0, 4) };
            toolbar.Children.Add(MakeButton("파일 추가", AddSoundFiles, "WAV/MP3/OGG/FLAC 등 오디오 파일 선택", Icons.Add, "PrimaryButton"));
            toolbar.Children.Add(MakeButton("전체 정지", () => GamingSuite.Instance?.Soundboard.StopAll(), "재생 중인 효과음 모두 멈추기", Icons.Stop));
            toolbar.Children.Add(MakeButton("상세 편집", () => OpenGaming(), "볼륨·속도·반복·단축키·색 편집(Gaming 창)", Icons.Edit));
            toolbar.Children.Add(MakeButton("음성 파일로 테스트", PlayVoiceFileDialog, "녹음/음성 파일을 마이크처럼 흘려 현재 목소리 체인(AI 모델 포함)으로 바뀐 소리를 들어 보고 송출합니다", Icons.Record));
            board.Children.Add(toolbar);
            _sbStatus.SetResourceReference(TextBlock.ForegroundProperty, "Theme.Muted");
            board.Children.Add(_sbStatus);
            _soundDropZone.SetResourceReference(Border.BackgroundProperty, "Theme.Hover");
            _soundDropZone.SetResourceReference(Border.BorderBrushProperty, "Theme.Separator");
            _soundDropZone.SetResourceReference(Border.CornerRadiusProperty, "Theme.CardRadius");
            _soundDropZone.Child = _soundPanel;
            _soundDropZone.DragEnter += (_, e) => SetDropHighlight(e.Data.GetDataPresent(DataFormats.FileDrop));
            _soundDropZone.DragLeave += (_, _) => SetDropHighlight(false);
            _soundDropZone.DragOver += OnSoundDragOver;
            _soundDropZone.Drop += OnSoundDrop;
            board.Children.Add(_soundDropZone);
            page.Children.Add(AppleUi.Card(board));

            // 유튜브 → 효과음
            page.Children.Add(AppleUi.Card(BuildExtractor()));
            return page;
        }

        private void SetDropHighlight(bool on)
        {
            _soundDropZone.SetResourceReference(Border.BorderBrushProperty, on ? "Theme.Accent" : "Theme.Separator");
            _soundDropZone.SetResourceReference(Border.BackgroundProperty, on ? "Theme.AccentSoft" : "Theme.Hover");
        }

        private UIElement BuildExtractor()
        {
            var stack = new StackPanel();
            stack.Children.Add(AppleUi.Header("유튜브에서 효과음 만들기", "링크를 붙여 넣고 필요하면 시작·끝 시간을 적으세요. 여러 링크는 줄바꿈으로 넣으면 차례대로 모두 만들어요(최대 20개).", "구간 다운로드"));
            var url = new TextBox
            {
                ToolTip = "유튜브 또는 미디어 주소를 붙여넣으세요(Ctrl+V). 여러 개를 줄바꿈으로 넣으면 차례대로 모두 효과음으로 만들어요(최대 20개).",
                AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap,
                MinHeight = 34,
                MaxHeight = 90,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            };
            var clipName = new TextBox { Width = 180, ToolTip = "효과음 이름(비우면 영상 제목)" };
            var start = new TextBox { Width = 90, ToolTip = "시작 시각 (예: 0:15, 비우면 처음부터)" };
            var end = new TextBox { Width = 90, ToolTip = "끝 시각 (예: 0:22, 비우면 끝까지)" };

            var urlRow = new DockPanel { Margin = new Thickness(0, 0, 0, 10), LastChildFill = true };
            Button paste = MakeButton("붙여넣기", () =>
            {
                try
                {
                    string clip = Clipboard.ContainsText() ? Clipboard.GetText().Trim() : string.Empty;
                    IReadOnlyList<string> links = MediaExtractor.ParseLinks(clip);
                    if (links.Count > 0)
                    {
                        url.Text = string.Join(Environment.NewLine, links);
                        _extractStatus.Text = links.Count == 1
                            ? "링크를 붙여 넣었어요. 필요하면 시작/끝 시간을 적고 [추출]을 누르세요."
                            : $"링크 {links.Count}개를 붙여 넣었어요. [추출]을 누르면 차례대로 모두 효과음으로 만들어요.";
                    }
                    else
                    {
                        _extractStatus.Text = "클립보드에 http(s) 링크가 없어요. 브라우저 주소창에서 복사(Ctrl+C)한 뒤 다시 눌러 주세요.";
                    }

                    _extractStatus.SetResourceReference(TextBlock.ForegroundProperty, "Theme.Muted");
                }
                catch (Exception ex)
                {
                    _extractStatus.Text = $"클립보드를 읽지 못했어요: {ex.Message}";
                }
            }, "클립보드의 링크를 붙여넣기", Icons.Paste);
            paste.Margin = new Thickness(8, 0, 0, 0);
            paste.VerticalAlignment = VerticalAlignment.Top;
            DockPanel.SetDock(paste, Dock.Right);
            urlRow.Children.Add(paste);
            urlRow.Children.Add(url);
            stack.Children.Add(urlRow);
            url.GotKeyboardFocus += (_, _) =>
            {
                // 입력란이 비어 있고 클립보드에 링크가 있으면 자동으로 채워 클릭 한 번을 줄인다
                try
                {
                    if (url.Text.Length == 0 && Clipboard.ContainsText())
                    {
                        string clip = Clipboard.GetText().Trim();
                        if (clip.Length < 40000)
                        {
                            IReadOnlyList<string> links = MediaExtractor.ParseLinks(clip);
                            if (links.Count > 0)
                            {
                                url.Text = string.Join(Environment.NewLine, links);
                                url.SelectAll();
                            }
                        }
                    }
                }
                catch (Exception)
                {
                    // 클립보드 잠김 등은 무시
                }
            };

            var fields = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
            fields.Children.Add(Field("이름", clipName));
            fields.Children.Add(Field("시작", start));
            fields.Children.Add(Field("끝", end));
            stack.Children.Add(fields);

            var buttons = new WrapPanel();
            var extract = new Button
            {
                Content = AppleUi.Content(Icons.Download, "추출"),
                ToolTip = "구간을 잘라 효과음으로 등록(처음 한 번 yt-dlp/ffmpeg 자동 다운로드). 링크가 여러 개면 차례대로 모두 추출하고, 시작/끝 시간은 모두에 똑같이 적용돼요."
            };
            AppleUi.Apply(extract, "PrimaryButton");
            extract.Click += async (_, _) => await RunExtractAsync(extract, url, clipName, start, end);
            buttons.Children.Add(extract);
            buttons.Children.Add(MakeButton("취소", () => _extractCts?.Cancel(), "진행 중인 추출 멈추기"));
            stack.Children.Add(buttons);
            _extractStatus.SetResourceReference(TextBlock.ForegroundProperty, "Theme.Muted");
            stack.Children.Add(_extractStatus);
            return stack;
        }

        private static UIElement Field(string label, TextBox box)
        {
            var s = new StackPanel { Margin = new Thickness(0, 0, 12, 6) };
            TextBlock l = AppleUi.Muted(label, 11.5);
            l.Margin = new Thickness(2, 0, 0, 4);
            s.Children.Add(l);
            s.Children.Add(box);
            return s;
        }

        private async Task RunExtractAsync(Button extract, TextBox url, TextBox clipName, TextBox start, TextBox end)
        {
            GamingSuite? suite = GamingSuite.Instance;
            if (suite == null)
            {
                _extractStatus.Text = "게이밍 모듈이 꺼져 있어요.";
                return;
            }

            IReadOnlyList<string> links = MediaExtractor.ParseLinks(url.Text);
            if (links.Count == 0)
            {
                _extractStatus.Text = "주소를 확인하세요 (https:// 로 시작하는 유튜브/미디어 링크, 여러 개는 줄바꿈으로).";
                _extractStatus.SetResourceReference(TextBlock.ForegroundProperty, "Theme.Warning");
                return;
            }

            extract.IsEnabled = false;
            _extractCts?.Cancel();
            var cts = new CancellationTokenSource();
            _extractCts = cts;
            _extractStatus.SetResourceReference(TextBlock.ForegroundProperty, "Theme.Foreground");
            string baseName = clipName.Text.Trim();
            int succeeded = 0;
            var failed = new List<string>();
            string lastMessage = string.Empty;
            try
            {
                for (int i = 0; i < links.Count; i++)
                {
                    if (cts.IsCancellationRequested)
                    {
                        break;
                    }

                    string prefix = links.Count > 1 ? $"[{i + 1}/{links.Count}] " : string.Empty;
                    string? wantedName = baseName.Length == 0 ? null : (links.Count > 1 ? $"{baseName} {i + 1}" : baseName);
                    ExtractResult r = await suite.Extractor.ExtractAsync(links[i], start.Text, end.Text, wantedName, new Progress<string>(m => _extractStatus.Text = prefix + m), cts.Token);
                    lastMessage = r.Message;
                    _extractStatus.Text = prefix + r.Message;
                    if (r.Success)
                    {
                        succeeded++;
                    }
                    else if (!cts.IsCancellationRequested)
                    {
                        failed.Add($"{i + 1}번: {r.Message}");
                    }
                }

                if (cts.IsCancellationRequested)
                {
                    _extractStatus.Text = succeeded > 0 ? $"추출을 취소했어요(그 전에 {succeeded}개는 추가됨)." : "추출을 취소했어요.";
                    _extractStatus.SetResourceReference(TextBlock.ForegroundProperty, "Theme.Warning");
                }
                else if (links.Count == 1)
                {
                    _extractStatus.SetResourceReference(TextBlock.ForegroundProperty, succeeded == 1 ? "Theme.Success" : "Theme.Danger");
                    if (succeeded == 1)
                    {
                        ToastNotifier.Success(lastMessage, "효과음 추가");
                    }
                }
                else
                {
                    _extractStatus.Text = failed.Count == 0
                        ? $"링크 {links.Count}개를 모두 효과음으로 추가했어요."
                        : $"{succeeded}개 추가 · {failed.Count}개 실패 — {string.Join(" / ", failed.Take(2))}{(failed.Count > 2 ? " …" : string.Empty)}";
                    _extractStatus.SetResourceReference(TextBlock.ForegroundProperty, failed.Count == 0 ? "Theme.Success" : (succeeded > 0 ? "Theme.Warning" : "Theme.Danger"));
                    if (succeeded > 0)
                    {
                        ToastNotifier.Show(failed.Count == 0 ? ToastKind.Success : ToastKind.Warning, "효과음 추가", _extractStatus.Text);
                    }
                }

                if (succeeded > 0 && failed.Count == 0 && !cts.IsCancellationRequested)
                {
                    url.Text = string.Empty;
                    clipName.Text = string.Empty;
                }
            }
            catch (OperationCanceledException)
            {
                _extractStatus.Text = "추출을 취소했어요.";
            }
            catch (Exception ex)
            {
                _extractStatus.Text = $"추출 실패: {ErrorReporter.Summarize(ex)}";
                _extractStatus.SetResourceReference(TextBlock.ForegroundProperty, "Theme.Danger");
                ErrorReporter.Report(ex, "유튜브 추출", showDialog: false);
            }
            finally
            {
                extract.IsEnabled = true;
                if (ReferenceEquals(_extractCts, cts))
                {
                    _extractCts = null;
                }

                cts.Dispose();
            }
        }

        private void RebuildSounds()
        {
            _soundsDirty = false;
            _soundPanel.Children.Clear();
            GamingSuite? suite = GamingSuite.Instance;
            if (suite == null)
            {
                _soundPanel.Children.Add(MutedText("게이밍 모듈이 꺼져 있어요."));
                return;
            }

            IReadOnlyList<SoundItem> all = suite.Soundboard.Sounds;
            bool favoritesOnly = App.Ui.Current.SoundboardFavoritesOnly;
            IReadOnlyList<SoundItem> sounds = SoundboardMixer.DisplayOrder(all, favoritesOnly);
            if (all.Count == 0)
            {
                _soundPanel.Children.Add(EmptyState(Icons.Music, "아직 효과음이 없어요", "오디오 파일을 여기로 끌어다 놓거나 [파일 추가], 또는 아래에서 유튜브 구간을 추출하세요."));
            }
            else if (sounds.Count == 0)
            {
                _soundPanel.Children.Add(EmptyState(Icons.Star, "즐겨찾기한 효과음이 없어요", "효과음을 우클릭 → '즐겨찾기에 추가' 를 누르거나, 오른쪽 위 [즐겨찾기만] 을 끄세요."));
            }

            foreach (SoundItem item in sounds)
            {
                Guid id = item.Id;
                var content = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
                content.Children.Add(new TextBlock { Text = item.Icon, FontSize = 22, HorizontalAlignment = HorizontalAlignment.Center });
                content.Children.Add(new TextBlock
                {
                    Text = item.Favorite ? $"★ {item.Name}" : item.Name,
                    MaxWidth = 100,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    FontSize = 12,
                    Margin = new Thickness(0, 4, 0, 0),
                    FontWeight = item.Favorite ? FontWeights.SemiBold : FontWeights.Normal
                });
                if (!string.IsNullOrEmpty(item.Hotkey))
                {
                    content.Children.Add(new TextBlock { Text = item.Hotkey, FontSize = 10, Opacity = 0.8, HorizontalAlignment = HorizontalAlignment.Center });
                }

                var b = new Button
                {
                    Content = content,
                    Width = 116,
                    Height = 86,
                    Margin = new Thickness(0, 0, 8, 8),
                    Padding = new Thickness(6),
                    Foreground = Brushes.White,
                    Background = ParseBrush(item.Color),
                    ToolTip = $"{(item.Favorite ? "★ " : string.Empty)}{item.Name} ({item.DurationSeconds:0.0}초){(string.IsNullOrEmpty(item.Hotkey) ? string.Empty : $" · 단축키 {item.Hotkey}")}\n클릭=재생/정지 · 우클릭=메뉴(★ 즐겨찾기·상세 편집)"
                };
                System.Windows.Automation.AutomationProperties.SetName(b, $"효과음 {item.Name}");
                b.Click += (_, _) => PlaySound(suite, id);
                b.MouseRightButtonUp += (_, e) =>
                {
                    e.Handled = true;
                    OpenSoundMenu(suite, id, b);
                };
                _soundPanel.Children.Add(b);
            }
        }

        private static UIElement EmptyState(string glyph, string title, string text)
        {
            var s = new StackPanel { Margin = new Thickness(8, 18, 8, 18), MaxWidth = 460, HorizontalAlignment = HorizontalAlignment.Left };
            TextBlock icon = AppleUi.Glyph(glyph, 26, "Theme.Muted");
            icon.HorizontalAlignment = HorizontalAlignment.Left;
            s.Children.Add(icon);
            s.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 10, 0, 2) });
            s.Children.Add(AppleUi.Muted(text, 12));
            return s;
        }

        /// <summary>효과음 우클릭 메뉴: 재생/정지 · 즐겨찾기 · 상세 편집(볼륨·속도·단축키·색).</summary>
        private void OpenSoundMenu(GamingSuite suite, Guid id, Button target)
        {
            SoundItem? item = suite.Soundboard.Sounds.FirstOrDefault(s => s.Id == id);
            if (item == null)
            {
                _soundsDirty = true;
                return;
            }

            var menu = new ContextMenu { PlacementTarget = target, Placement = PlacementMode.MousePoint };

            void Add(string header, Action action)
            {
                var mi = new MenuItem { Header = header };
                mi.Click += (_, _) =>
                {
                    try
                    {
                        action();
                    }
                    catch (Exception ex)
                    {
                        ErrorReporter.Report(ex, header);
                    }
                };
                menu.Items.Add(mi);
            }

            Add("재생 / 정지", () => PlaySound(suite, id));
            bool favorite = item.Favorite;
            Add(favorite ? "즐겨찾기 해제" : "즐겨찾기에 추가 (★)", () =>
            {
                if (suite.Soundboard.SetFavorite(id, !favorite))
                {
                    RebuildSounds();
                }
            });
            menu.Items.Add(new Separator());
            Add("상세 편집 (볼륨·속도·반복·단축키·색)", () => OpenGaming(id));
            menu.IsOpen = true;
        }

        /// <summary>음성 파일을 마이크처럼 재생(현재 체인으로 변조) - 말하지 않고 모델/프리셋 시험.</summary>
        private void PlayVoiceFileDialog()
        {
            GamingSuite? suite = GamingSuite.Instance;
            if (suite == null)
            {
                ToastNotifier.Warning("게이밍 모듈이 꺼져 있어 파일 재생을 할 수 없습니다.");
                return;
            }

            if (suite.FilePlayer.IsPlaying)
            {
                suite.FilePlayer.Stop();
                SetSoundStatus("음성 파일 재생을 멈췄어요.");
                return;
            }

            var dlg = new OpenFileDialog
            {
                Title = "변조해서 들어 볼 음성/오디오 파일 선택",
                Filter = "오디오·영상|*.wav;*.mp3;*.ogg;*.oga;*.flac;*.m4a;*.aac;*.wma;*.aiff;*.aif;*.opus;*.webm;*.mp4;*.mkv|모든 파일|*.*"
            };
            if (dlg.ShowDialog(this) != true)
            {
                return;
            }

            if (!App.Engine.IsRunning)
            {
                ToastNotifier.Info("엔진이 꺼져 있어 먼저 켭니다.", "음성 파일로 테스트");
                App.EnsureEngineStarted();
            }

            if (!suite.Settings.Current.MonitorEnabled || !suite.Settings.Current.SidetoneEnabled)
            {
                SetSoundStatus("팁: 내 귀로 들으려면 오디오 화면의 '모니터 출력'과 '사이드톤'을 켜세요(상대방에게는 그대로 송출).");
            }

            string file = dlg.FileName;
            var progress = new Progress<string>(SetSoundStatus);
            _ = Task.Run(async () =>
            {
                string result = await suite.FilePlayer.PlayAsync(file, muteMic: true, progress).ConfigureAwait(false);
                _ = Dispatcher.BeginInvoke(new Action(() => SetSoundStatus(result + "  (같은 버튼을 다시 누르면 정지)")));
            });
        }

        /// <summary>음성 파일 테스트 상태 글자. 홈 화면에서 실행했으면 홈의 '내 목소리 들어보기' 카드에도 보여 준다.</summary>
        private void SetSoundStatus(string text)
        {
            _sbStatus.Text = text;
            if (_currentPage == Page.Home && !string.IsNullOrWhiteSpace(text))
            {
                _voiceCheckStatus.SetResourceReference(TextBlock.ForegroundProperty, "Theme.Muted");
                _voiceCheckStatus.Text = text;
            }
        }

        private void AddSoundFiles()
        {
            var dlg = new OpenFileDialog
            {
                Multiselect = true,
                Title = "효과음으로 쓸 오디오 파일 선택",
                Filter = "오디오|*.wav;*.mp3;*.ogg;*.oga;*.flac;*.m4a;*.aac;*.wma;*.aiff;*.aif;*.opus;*.webm;*.mp4;*.mkv|모든 파일|*.*"
            };
            if (dlg.ShowDialog(this) == true)
            {
                _ = AddFilesAsync(dlg.FileNames);
            }
        }

        private void OnSoundDragOver(object sender, DragEventArgs e)
        {
            e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        }

        private void OnSoundDrop(object sender, DragEventArgs e)
        {
            SetDropHighlight(false);
            if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
            {
                _ = AddFilesAsync(files);
            }
        }

        private async Task AddFilesAsync(IEnumerable<string> files)
        {
            GamingSuite? suite = GamingSuite.Instance;
            if (suite == null)
            {
                ToastNotifier.Warning("게이밍 모듈이 꺼져 있어 효과음을 추가할 수 없습니다.");
                return;
            }

            var progress = new Progress<string>(m => _sbStatus.Text = m);
            int added = 0;
            var skipped = new List<string>();
            foreach (string f in files)
            {
                if (Directory.Exists(f) || !AudioFileLoader.IsSupported(f))
                {
                    skipped.Add(Path.GetFileName(f));
                    continue;
                }

                try
                {
                    await suite.Soundboard.AddAsync(f, null, progress, CancellationToken.None);
                    added++;
                }
                catch (Exception ex)
                {
                    skipped.Add(Path.GetFileName(f));
                    ErrorReporter.Report(ex, $"효과음 추가: {Path.GetFileName(f)}", showDialog: false);
                }
            }

            _sbStatus.Text = skipped.Count == 0
                ? $"{added}개 효과음을 추가했어요"
                : $"{added}개 추가 · {skipped.Count}개 건너뜀(지원하지 않거나 읽기 실패): {string.Join(", ", skipped.Take(3))}{(skipped.Count > 3 ? " …" : string.Empty)}";
            if (added > 0)
            {
                ToastNotifier.Success(_sbStatus.Text, "효과음 추가");
            }
            else if (skipped.Count > 0)
            {
                ToastNotifier.Warning(_sbStatus.Text, "효과음 추가 실패");
            }
        }

        /// <summary>효과음 재생(엔진이 꺼져 있으면 켜고 재생) + 빠른 시작 기록.</summary>
        private void PlaySound(GamingSuite suite, Guid id)
        {
            App.RunWithEngine(() =>
            {
                string? err = suite.Soundboard.PlayOrToggle(id);
                _sbStatus.Text = err ?? string.Empty;
                if (err != null && _currentPage != Page.Sounds)
                {
                    ToastNotifier.Warning(err, "효과음");
                }

                if (err == null && !App.Ui.Current.QuickStartSoundTried)
                {
                    App.Ui.Update(x => x.QuickStartSoundTried = true);
                }
            }, "오디오 엔진을 켜는 중이에요. 켜지면 바로 효과음을 재생합니다.");
        }
    }
}
