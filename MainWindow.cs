// 파일경로: C:\VoiceChanger\MainWindow.cs
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using VoiceChanger.Core;
using VoiceChanger.Core.Effects;
using VoiceChanger.Maintenance;
using VoiceChanger.Modules;
using VoiceChanger.Modules.Gaming;
using VoiceChanger.Modules.VoiceLab;
using VoiceChanger.UI;

namespace VoiceChanger
{
    /// <summary>
    /// 메인 창(v4.5 Apple 스타일, 코드 전용 구성).
    /// 왼쪽 사이드바 = 화면 이동(홈·목소리·사운드보드·오디오) · 도구(Voice Lab·Gaming·HUD·리모컨·미니 모드) · 지원(문제 해결·설정·도움말)
    /// + 맨 아래 엔진 상태/시작·정지/패닉. 오른쪽 = 큰 제목 + 카드로 정리된 화면.
    /// 창이 좁으면 사이드바가 아이콘만 남고, 아주 작으면 미니 리모컨으로 바뀐다.
    /// 화면별 코드는 MainWindow.Home / Voice / Sounds / Audio / Compact.cs 에 나뉘어 있다.
    /// </summary>
    public sealed partial class MainWindow : ChromeWindow
    {
        private const double CompactWidthThreshold = 760;
        private const double CompactHeightThreshold = 460;
        private const double SidebarWideWidth = 236;
        private const double SidebarNarrowWidth = 68;
        private const double SidebarCollapseWidth = 1040;
        private const double BadgesFullContentWidth = 900;
        private const double BadgesDotContentWidth = 560;
        private const int MaxLogChars = 60000;

        private enum Page
        {
            Home,
            Voice,
            Sounds,
            Audio
        }

        private static readonly (Page Page, string Id, string Glyph, string Title, string Subtitle)[] PageInfo =
        {
            (Page.Home, "home", Icons.Home, "홈", "지금 목소리와 연결 상태를 한눈에 확인하세요"),
            (Page.Voice, "voice", Icons.Microphone, "목소리", "프리셋을 고르고 효과 체인을 켜고 끄세요"),
            (Page.Sounds, "sounds", Icons.Music, "사운드보드", "효과음을 재생하고 유튜브 구간으로 새 효과음을 만드세요"),
            (Page.Audio, "audio", Icons.Volume, "오디오", "마이크·송출 장치와 볼륨, 모니터링을 맞추세요")
        };

        // ---- 골격 ----
        private readonly Grid _shell = new Grid();
        private readonly ColumnDefinition _sidebarColumn = new ColumnDefinition { Width = new GridLength(SidebarWideWidth) };
        private readonly Border _sidebar = new Border();
        private readonly Border _header = new Border { Padding = new Thickness(28, 14, 12, 8), Background = Brushes.Transparent };
        private readonly StackPanel _titleStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        private readonly TextBlock _pageTitle = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis };
        private readonly TextBlock _pageSubtitle = new TextBlock { FontSize = 12.5, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 2, 0, 0) };
        private readonly Grid _pageHost = new Grid();
        private readonly Dictionary<Page, FrameworkElement> _pages = new Dictionary<Page, FrameworkElement>();
        private readonly Dictionary<Page, RadioButton> _navItems = new Dictionary<Page, RadioButton>();
        private readonly List<FrameworkElement> _wideOnly = new List<FrameworkElement>();
        private readonly List<Control> _sidebarRows = new List<Control>();
        private readonly Button _searchButton = new Button();
        private readonly Ellipse _engineDot = AppleUi.Dot("Theme.Muted", 9);
        private readonly TextBlock _engineStateText = new TextBlock { FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        private readonly TextBlock _engineDetailText = new TextBlock { FontSize = 11.5, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 2, 0, 0) };
        private readonly Button _engineButton = new Button { HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 10, 0, 0), MinHeight = 34 };
        private readonly Button _panicButton = new Button { HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 6, 0, 0) };
        private readonly TextBlock _hudStateText = new TextBlock { FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center };
        private readonly Border _engineCard = new Border { Padding = new Thickness(12), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12) };
        private readonly Border _footer = new Border { BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(28, 5, 14, 6) };
        private readonly Border _logPanel = new Border { Visibility = Visibility.Collapsed, BorderThickness = new Thickness(0, 1, 0, 0), Height = 170 };
        private readonly TextBox _logBox = new TextBox
        {
            IsReadOnly = true,
            FontFamily = new FontFamily("Consolas, Malgun Gothic"),
            FontSize = 11,
            BorderThickness = new Thickness(0),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            TextWrapping = TextWrapping.NoWrap
        };
        private readonly TextBlock _rightStatusText = new TextBlock { VerticalAlignment = VerticalAlignment.Center, FontSize = 11.5, Margin = new Thickness(12, 0, 8, 0) };
        private readonly TextBlock _statusLineText = new TextBlock { VerticalAlignment = VerticalAlignment.Center, FontSize = 11.5, Text = "오디오 엔진 ⚪ | GPU 가속 ⚪ | 가상 드라이버 ⚪ | 지연시간: -ms" };
        private readonly Button _logToggle = new Button { FontSize = 11.5, MinHeight = 22, Padding = new Thickness(8, 2, 8, 3), Margin = new Thickness(0) };

        // ---- 타이머·하위 창·상태 ----
        private readonly DispatcherTimer _meterTimer;
        private readonly DispatcherTimer _statusTimer;
        private readonly DispatcherTimer _gainSaveTimer;
        private VoiceLabWindow? _voiceLab;
        private GamingWindow? _gaming;
        private SettingsWindow? _settingsWindow;
        private HelpWindow? _helpWindow;
        private Page _currentPage = Page.Home;
        private bool _suppressEvents;
        private bool _suppressNav;
        private bool _chainDirty = true;
        private bool _soundsDirty = true;
        private bool _compactActive;
        private bool _firstRunChecked;
        private bool? _sidebarNarrow;
        private EngineState? _shownEngineState;
        private float _pendingGainDb;

        public MainWindow() : base(showTitleBar: false, buttons: CaptionButtons.All)
        {
            Title = $"VoiceChanger Suite {App.VersionText}";
            Width = UiSettings.DefaultWidth;
            Height = UiSettings.DefaultHeight;
            MinWidth = 320;
            MinHeight = 220;
            WindowStartupLocation = WindowStartupLocation.Manual;
            ThemeManager.ApplyToWindow(this);

            _meterTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(60) };
            _meterTimer.Tick += (_, _) => UpdateMeters();
            _statusTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(400) };
            _statusTimer.Tick += (_, _) => UpdateStatus();
            _gainSaveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
            _gainSaveTimer.Tick += (_, _) =>
            {
                _gainSaveTimer.Stop();
                App.Config.SetModuleSetting(GainModule.ModuleId, "GainDb", _pendingGainDb.ToString("0.0", CultureInfo.InvariantCulture));
            };

            Body = BuildShell();
            AddPage(Page.Home, BuildHomePage());
            AddPage(Page.Voice, BuildVoicePage());
            AddPage(Page.Sounds, BuildSoundsPage());
            AddPage(Page.Audio, BuildAudioPage());
            BuildCompactPanel();
            // 닫기(X)를 처음 누르면 '트레이로/종료' 를 묻는다 → 묻는 동안 본문이 비어 보이지 않게 그때는 사라지는 효과 없이 바로 처리
            Frame.ShouldAnimateClose = () => App.Ui.Current.CloseAction != CloseActions.Ask;
            RestorePlacement();

            Logger.LogWritten += OnLogWritten;
            App.Engine.StateChanged += OnEngineStateChanged;
            App.Ui.Changed += OnUiChanged;
            App.PresetChanged += OnPresetChanged;
            App.PresetBusyChanged += OnPresetBusyChanged;
            VoiceLabChain? chain = VoiceLabModule.Instance?.Chain;
            if (chain != null)
            {
                chain.Changed += OnChainChanged;
            }

            GamingSuite? suite = GamingSuite.Instance;
            if (suite != null)
            {
                suite.Soundboard.SoundsChanged += OnSoundsChanged;
            }

            SizeChanged += (_, _) => ApplyLayout();
            StateChanged += OnWindowStateChanged;
            Closing += OnClosing;
            Closed += OnClosed;
            Loaded += OnLoaded;
            PreviewKeyDown += OnPreviewKeyDown;
            IsVisibleChanged += (_, _) =>
            {
                if (IsVisible)
                {
                    CheckFirstRun();
                }
            };
        }

        // ======================= 골격 =======================

        private UIElement BuildShell()
        {
            _shell.ColumnDefinitions.Add(_sidebarColumn);
            _shell.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            _shell.Children.Add(BuildSidebar());

            var content = new Grid();
            content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            content.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetColumn(content, 1);

            // 머리글: 큰 제목 + 상태 뱃지 + 창 버튼(끌어서 이동·두 번 눌러 최대화·우클릭 창 메뉴)
            var headerDock = new DockPanel { LastChildFill = true };
            FrameworkElement caption = Frame.CreateCaptionButtons();
            caption.VerticalAlignment = VerticalAlignment.Top;
            caption.Margin = new Thickness(10, -4, 2, 0);
            DockPanel.SetDock(caption, Dock.Right);
            headerDock.Children.Add(caption);
            BuildStatusBadges();
            DockPanel.SetDock(_statusBadges, Dock.Right);
            headerDock.Children.Add(_statusBadges);
            AppleUi.Apply(_pageTitle, "PageTitle");
            _pageSubtitle.SetResourceReference(TextBlock.ForegroundProperty, "Theme.Muted");
            _titleStack.Children.Add(_pageTitle);
            _titleStack.Children.Add(_pageSubtitle);
            headerDock.Children.Add(_titleStack);
            _header.Child = headerDock;
            Frame.MakeDraggable(_header);
            Grid.SetRow(_header, 0);
            content.Children.Add(_header);

            Grid.SetRow(_pageHost, 1);
            content.Children.Add(_pageHost);

            // 미니 리모컨(창이 아주 작을 때)
            _compactPanel.Children.Add(_compactBody);
            Grid.SetRow(_compactPanel, 1);
            content.Children.Add(_compactPanel);

            // 동작 기록(로그) 서랍
            _logPanel.SetResourceReference(Border.BackgroundProperty, "Theme.Surface");
            _logPanel.SetResourceReference(Border.BorderBrushProperty, "Theme.Separator");
            var logDock = new DockPanel();
            var logHead = new DockPanel { Margin = new Thickness(16, 6, 8, 4) };
            Button closeLog = AppleUi.IconButton(Icons.Cancel, "기록 숨기기", () => App.Ui.Update(x => x.ShowLog = false));
            closeLog.Width = 26;
            closeLog.Height = 26;
            DockPanel.SetDock(closeLog, Dock.Right);
            logHead.Children.Add(closeLog);
            Button copyLog = AppleUi.Button("AI 에게 물어볼 로그 복사", () => ToastNotifier.Info(ErrorReporter.CopyAiReport()), "오류 내용과 최근 로그를 클립보드에 복사(개인 경로는 가려짐)", Icons.Paste, "PlainButton");
            copyLog.Margin = new Thickness(0, 0, 4, 0);
            copyLog.MinHeight = 24;
            copyLog.Padding = new Thickness(8, 2, 8, 3);
            DockPanel.SetDock(copyLog, Dock.Right);
            logHead.Children.Add(copyLog);
            var logTitle = new TextBlock { Text = "동작 기록", FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
            logHead.Children.Add(logTitle);
            DockPanel.SetDock(logHead, Dock.Top);
            logDock.Children.Add(logHead);
            _logBox.Margin = new Thickness(10, 0, 4, 4);
            _logBox.SetResourceReference(Control.BackgroundProperty, "Theme.Surface");
            logDock.Children.Add(_logBox);
            _logPanel.Child = logDock;
            Grid.SetRow(_logPanel, 2);
            content.Children.Add(_logPanel);

            // 아래 상태 줄
            _footer.SetResourceReference(Border.BorderBrushProperty, "Theme.Separator");
            var footDock = new DockPanel { LastChildFill = true };
            AppleUi.Apply(_logToggle, "SubtleButton");
            _logToggle.FontSize = 11.5;
            _logToggle.MinHeight = 22;
            _logToggle.Padding = new Thickness(8, 2, 8, 3);
            _logToggle.Margin = new Thickness(0);
            _logToggle.Content = "기록 보기";
            _logToggle.ToolTip = "아래쪽에 동작 기록(로그)을 열고 닫아요";
            _logToggle.Click += (_, _) => App.Ui.Update(x => x.ShowLog = !x.ShowLog);
            DockPanel.SetDock(_logToggle, Dock.Right);
            footDock.Children.Add(_logToggle);
            _rightStatusText.SetResourceReference(TextBlock.ForegroundProperty, "Theme.Muted");
            DockPanel.SetDock(_rightStatusText, Dock.Right);
            footDock.Children.Add(_rightStatusText);
            _statusLineText.SetResourceReference(TextBlock.ForegroundProperty, "Theme.Muted");
            _statusLineText.TextTrimming = TextTrimming.CharacterEllipsis;
            footDock.Children.Add(_statusLineText);
            _footer.Child = footDock;
            Grid.SetRow(_footer, 3);
            content.Children.Add(_footer);

            _shell.Children.Add(content);
            return _shell;
        }

        private UIElement BuildSidebar()
        {
            _sidebar.SetResourceReference(Border.BackgroundProperty, "Theme.Sidebar");
            _sidebar.SetResourceReference(Border.BorderBrushProperty, "Theme.Separator");
            _sidebar.BorderThickness = new Thickness(0, 0, 1, 0);
            var dock = new DockPanel { LastChildFill = true };

            // 브랜드(끌어서 창 이동)
            var brand = new DockPanel { Margin = new Thickness(16, 18, 12, 12), Background = Brushes.Transparent, LastChildFill = true };
            ImageSource? logo = AppIcon.GetFrame(32);
            if (logo != null)
            {
                var logoImage = new Image { Source = logo, Width = 28, Height = 28, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
                RenderOptions.SetBitmapScalingMode(logoImage, BitmapScalingMode.HighQuality);
                DockPanel.SetDock(logoImage, Dock.Left);
                brand.Children.Add(logoImage);
            }

            var brandText = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            brandText.Children.Add(new TextBlock { Text = "VoiceChanger", FontSize = 15, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
            var version = new TextBlock { Text = $"Suite {App.VersionText}", FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis };
            version.SetResourceReference(TextBlock.ForegroundProperty, "Theme.Muted");
            brandText.Children.Add(version);
            brand.Children.Add(brandText);
            _wideOnly.Add(brandText);
            Frame.MakeDraggable(brand);
            DockPanel.SetDock(brand, Dock.Top);
            dock.Children.Add(brand);

            // 검색(빠른 실행)
            var searchContent = new DockPanel { LastChildFill = true };
            var kbd = new TextBlock { Text = "Ctrl K", FontSize = 11, VerticalAlignment = VerticalAlignment.Center };
            kbd.SetResourceReference(TextBlock.ForegroundProperty, "Theme.Muted");
            DockPanel.SetDock(kbd, Dock.Right);
            searchContent.Children.Add(kbd);
            _wideOnly.Add(kbd);
            TextBlock searchIcon = AppleUi.Glyph(Icons.Search, 13, "Theme.Muted");
            searchIcon.Margin = new Thickness(0, 1, 8, 0);
            DockPanel.SetDock(searchIcon, Dock.Left);
            searchContent.Children.Add(searchIcon);
            var searchText = new TextBlock { Text = "검색", VerticalAlignment = VerticalAlignment.Center };
            searchText.SetResourceReference(TextBlock.ForegroundProperty, "Theme.Muted");
            searchContent.Children.Add(searchText);
            _wideOnly.Add(searchText);
            _searchButton.Content = searchContent;
            _searchButton.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            _searchButton.Margin = new Thickness(12, 0, 12, 10);
            _searchButton.Padding = new Thickness(10, 6, 10, 7);
            _searchButton.SetResourceReference(BackgroundProperty, "Theme.Hover");
            _searchButton.ToolTip = "기능·효과음·프리셋·용어를 이름(초성도 가능)으로 찾아 바로 실행 (Ctrl+K)";
            System.Windows.Automation.AutomationProperties.SetName(_searchButton, "빠른 실행 검색");
            _searchButton.Click += (_, _) => App.ShowCommandPalette(this);
            DockPanel.SetDock(_searchButton, Dock.Top);
            dock.Children.Add(_searchButton);

            // 맨 아래: 엔진 상태 + 시작/정지 + 패닉
            _engineCard.SetResourceReference(Border.BackgroundProperty, "Theme.Surface");
            _engineCard.SetResourceReference(Border.BorderBrushProperty, "Theme.CardBorder");
            var engineStack = new StackPanel();
            var stateRow = new DockPanel { LastChildFill = true };
            _engineDot.Margin = new Thickness(0, 1, 8, 0);
            DockPanel.SetDock(_engineDot, Dock.Left);
            stateRow.Children.Add(_engineDot);
            stateRow.Children.Add(_engineStateText);
            engineStack.Children.Add(stateRow);
            _engineDetailText.SetResourceReference(TextBlock.ForegroundProperty, "Theme.Muted");
            engineStack.Children.Add(_engineDetailText);
            _wideOnly.Add(_engineStateText);
            _wideOnly.Add(_engineDetailText);
            _engineButton.ToolTip = "마이크 → 변조 → 송출 처리를 켜고 끕니다";
            System.Windows.Automation.AutomationProperties.SetName(_engineButton, "오디오 엔진 시작/정지");
            _engineButton.Click += (_, _) => App.ToggleEngine();
            engineStack.Children.Add(_engineButton);
            AppleUi.Apply(_panicButton, "SubtleButton");
            _panicButton.HorizontalAlignment = HorizontalAlignment.Stretch;
            _panicButton.Margin = new Thickness(0, 6, 0, 0);
            _panicButton.SetResourceReference(ForegroundProperty, "Theme.Danger");
            _panicButton.Content = AppleUi.Content(Icons.Shield, "패닉 · 원래 목소리");
            _panicButton.ToolTip = "모든 변조·효과음을 즉시 끄고 원래 목소리로 (다시 누르면 해제)";
            System.Windows.Automation.AutomationProperties.SetName(_panicButton, "패닉");
            _panicButton.Click += (_, _) => GamingSuite.Instance?.Controller.TogglePanic();
            engineStack.Children.Add(_panicButton);
            _engineCard.Child = engineStack;
            var footerHost = new Border { Padding = new Thickness(12, 6, 12, 14), Child = _engineCard };
            DockPanel.SetDock(footerHost, Dock.Bottom);
            dock.Children.Add(footerHost);

            // 가운데: 탐색 목록
            var nav = new StackPanel { Margin = new Thickness(10, 0, 10, 8) };
            foreach ((Page page, string _, string glyph, string title, string _) in PageInfo)
            {
                nav.Children.Add(NavItem(page, glyph, title));
            }

            nav.Children.Add(SidebarCaption("도구"));
            nav.Children.Add(SidebarAction(Icons.Equalizer, "Voice Lab", OpenVoiceLab, "효과 블록을 쌓아 나만의 목소리를 만드는 체인 조립기(새 창)", OpenWindowMark()));
            nav.Children.Add(SidebarAction(Icons.Game, "Gaming", () => OpenGaming(), "사운드보드 상세·발동 모드(PTT)·TTS·자막·리플레이·일괄 변환(새 창)", OpenWindowMark()));
            _hudStateText.SetResourceReference(TextBlock.ForegroundProperty, "Theme.Muted");
            nav.Children.Add(SidebarAction(Icons.Monitor, "인게임 HUD", () => App.SetHudVisible(!App.Ui.Current.HudVisible), "게임 화면 위에 현재 목소리·지연·마이크 레벨을 띄웁니다(클릭은 게임으로 통과)", _hudStateText));
            nav.Children.Add(SidebarAction(Icons.Phone, "스마트폰 리모컨", () => OpenSettings(SettingsTabs.Remote), "스마트폰으로 QR 을 찍어 목소리·효과음을 원격 조종"));
            nav.Children.Add(SidebarAction(Icons.MiniMode, "미니 모드", ToggleCompactManual, "작은 리모컨 창으로 전환(다시 누르면 원래 크기)"));
            nav.Children.Add(SidebarCaption("지원"));
            nav.Children.Add(SidebarAction(Icons.Repair, "문제 해결", () => OpenSettings(SettingsTabs.Heal), "장치·드라이버·권한·엔진을 자동 점검하고 고칩니다"));
            nav.Children.Add(SidebarAction(Icons.Settings, "설정", () => OpenSettings(SettingsTabs.Theme), "테마·레이아웃·HUD·리모컨·백업·인터페이스"));
            nav.Children.Add(SidebarAction(Icons.Help, "도움말", ShowHelp, "빠른 시작·용어 사전·단축키·자주 묻는 질문 (F1)"));
            dock.Children.Add(new ScrollViewer { Content = nav, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false });

            _sidebar.Child = dock;
            Grid.SetColumn(_sidebar, 0);
            return _sidebar;
        }

        private RadioButton NavItem(Page page, string glyph, string title)
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(26) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            TextBlock icon = AppleUi.Glyph(glyph, 15);
            icon.HorizontalAlignment = HorizontalAlignment.Left;
            grid.Children.Add(icon);
            var text = new TextBlock { Text = title, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            Grid.SetColumn(text, 1);
            grid.Children.Add(text);
            _wideOnly.Add(text);

            var item = new RadioButton { Content = grid, GroupName = "MainNav", ToolTip = $"{title} (Ctrl+{(int)page + 1})" };
            AppleUi.Apply(item, "SidebarItem");
            System.Windows.Automation.AutomationProperties.SetName(item, title);
            ToolTipService.SetInitialShowDelay(item, 600);
            item.Checked += (_, _) =>
            {
                if (!_suppressNav)
                {
                    Navigate(page, animate: true, save: true);
                }
            };
            _navItems[page] = item;
            _sidebarRows.Add(item);
            return item;
        }

        private Button SidebarAction(string glyph, string title, Action onClick, string tooltip, UIElement? trailing = null)
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(26) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            TextBlock icon = AppleUi.Glyph(glyph, 15);
            icon.HorizontalAlignment = HorizontalAlignment.Left;
            grid.Children.Add(icon);
            var text = new TextBlock { Text = title, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            Grid.SetColumn(text, 1);
            grid.Children.Add(text);
            _wideOnly.Add(text);
            if (trailing is FrameworkElement fe)
            {
                Grid.SetColumn(fe, 2);
                fe.Margin = new Thickness(6, 0, 0, 0);
                grid.Children.Add(fe);
                _wideOnly.Add(fe);
            }

            var b = new Button { Content = grid, ToolTip = tooltip };
            AppleUi.Apply(b, "SidebarAction");
            System.Windows.Automation.AutomationProperties.SetName(b, title);
            ToolTipService.SetInitialShowDelay(b, 600);
            b.Click += (_, _) =>
            {
                try
                {
                    onClick();
                }
                catch (Exception ex)
                {
                    ErrorReporter.Report(ex, title);
                }
            };
            _sidebarRows.Add(b);
            return b;
        }

        private static TextBlock OpenWindowMark()
        {
            TextBlock t = AppleUi.Glyph(Icons.OpenWindow, 11, "Theme.Muted");
            t.ToolTip = "새 창으로 열려요";
            return t;
        }

        private TextBlock SidebarCaption(string text)
        {
            var t = new TextBlock { Text = text };
            AppleUi.Apply(t, "CaptionText");
            t.Margin = new Thickness(10, 16, 0, 4);
            _wideOnly.Add(t);
            return t;
        }

        /// <summary>창 폭이 좁으면 사이드바를 아이콘만 남긴다(글자·설명 숨김, 항목 가운데 정렬).</summary>
        private void SetSidebarNarrow(bool narrow)
        {
            if (_sidebarNarrow == narrow)
            {
                return;
            }

            _sidebarNarrow = narrow;
            Visibility v = narrow ? Visibility.Collapsed : Visibility.Visible;
            foreach (FrameworkElement e in _wideOnly)
            {
                e.Visibility = v;
            }

            foreach (Control row in _sidebarRows)
            {
                row.HorizontalContentAlignment = narrow ? HorizontalAlignment.Center : (row is RadioButton ? HorizontalAlignment.Left : HorizontalAlignment.Stretch);
                if (row is ContentControl cc && cc.Content is Grid g && g.ColumnDefinitions.Count > 0)
                {
                    g.ColumnDefinitions[0].Width = narrow ? GridLength.Auto : new GridLength(26);
                }
            }

            _engineCard.Padding = narrow ? new Thickness(6) : new Thickness(12);
            _engineCard.BorderThickness = narrow ? new Thickness(0) : new Thickness(1);
            if (narrow)
            {
                _engineCard.Background = Brushes.Transparent;
            }
            else
            {
                _engineCard.SetResourceReference(Border.BackgroundProperty, "Theme.Surface");
            }

            _engineDot.Margin = narrow ? new Thickness(0) : new Thickness(0, 1, 8, 0);
            _engineDot.HorizontalAlignment = narrow ? HorizontalAlignment.Center : HorizontalAlignment.Left;
            _searchButton.Margin = narrow ? new Thickness(10, 0, 10, 10) : new Thickness(12, 0, 12, 10);
            _searchButton.HorizontalContentAlignment = narrow ? HorizontalAlignment.Center : HorizontalAlignment.Stretch;
            _shownEngineState = null;
            UpdateEngineButtons();
        }

        private void AddPage(Page page, UIElement content)
        {
            var host = new StackPanel { Margin = new Thickness(28, 6, 28, 28), MaxWidth = 1180, HorizontalAlignment = HorizontalAlignment.Stretch };
            host.Children.Add(content);
            var scroll = new ScrollViewer
            {
                Content = host,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Focusable = false,
                Visibility = Visibility.Collapsed
            };
            _pages[page] = scroll;
            _pageHost.Children.Add(scroll);
        }

        /// <summary>화면 이동(사이드바·Ctrl+1~4·빠른 실행). 마지막으로 본 화면은 다음 실행 때 다시 열린다.</summary>
        private void Navigate(Page page, bool animate, bool save)
        {
            if (!_pages.TryGetValue(page, out FrameworkElement? target))
            {
                return;
            }

            bool changed = _currentPage != page || target.Visibility != Visibility.Visible;
            _currentPage = page;
            foreach (KeyValuePair<Page, FrameworkElement> kv in _pages)
            {
                kv.Value.Visibility = kv.Key == page ? Visibility.Visible : Visibility.Collapsed;
            }

            if (_navItems.TryGetValue(page, out RadioButton? item) && item.IsChecked != true)
            {
                _suppressNav = true;
                try
                {
                    item.IsChecked = true;
                }
                finally
                {
                    _suppressNav = false;
                }
            }

            (Page _, string id, string _, string title, string subtitle) = PageInfo.First(p => p.Page == page);
            _pageTitle.Text = title;
            _pageSubtitle.Text = subtitle;
            if (page == Page.Voice && _chainDirty)
            {
                RebuildChain();
            }

            if (page == Page.Sounds && _soundsDirty)
            {
                RebuildSounds();
            }

            if (animate && changed)
            {
                Motion.Reveal(target, offsetX: 0, offsetY: 6, scaleFrom: 1.0, milliseconds: 180);
            }

            if (save && !string.Equals(App.Ui.Current.MainPage, id, StringComparison.Ordinal))
            {
                App.Ui.Update(x => x.MainPage = id);
            }
        }

        private static Page PageFromId(string? id)
        {
            foreach ((Page page, string pid, string _, string _, string _) in PageInfo)
            {
                if (string.Equals(pid, id, StringComparison.OrdinalIgnoreCase))
                {
                    return page;
                }
            }

            return Page.Home;
        }

        private void OnPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (Keyboard.Modifiers != ModifierKeys.Control || _compactActive)
            {
                return;
            }

            Key key = e.Key == Key.System ? e.SystemKey : e.Key;
            int index = key switch
            {
                Key.D1 or Key.NumPad1 => 0,
                Key.D2 or Key.NumPad2 => 1,
                Key.D3 or Key.NumPad3 => 2,
                Key.D4 or Key.NumPad4 => 3,
                _ => -1
            };
            if (index >= 0)
            {
                Navigate(PageInfo[index].Page, animate: true, save: true);
                e.Handled = true;
            }
        }

        // ======================= 수명 주기 =======================

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            _suppressEvents = true;
            try
            {
                LoadDevices();
                RefreshPresets();
                RebuildChain();
                RebuildSounds();
            }
            finally
            {
                _suppressEvents = false;
            }

            Navigate(PageFromId(App.Ui.Current.MainPage), animate: false, save: false);
            ApplyLayout();
            UpdateEngineButtons();
            UpdateStatus();
            _meterTimer.Start();
            _statusTimer.Start();
            Logger.Info("Dashboard ready. F1 = 도움말, Ctrl+K = 빠른 실행, Ctrl+1~4 = 화면 이동, Ctrl+Shift+R = 긴급 UI 초기화");
            CheckFirstRun();
        }

        private void CheckFirstRun()
        {
            if (_firstRunChecked || !IsLoaded || !IsVisible || App.Ui.Current.FirstRunCompleted)
            {
                return;
            }

            _firstRunChecked = true;
            Dispatcher.BeginInvoke(new Action(() => FirstRunWizard.ShowWizard(this)), DispatcherPriority.ApplicationIdle);
        }

        private void OnClosing(object? sender, CancelEventArgs e)
        {
            if (!App.IsShuttingDown)
            {
                string action = App.Ui.Current.CloseAction;
                if (action == CloseActions.Ask)
                {
                    action = AskCloseAction();
                    if (action == string.Empty)
                    {
                        e.Cancel = true;
                        return;
                    }
                }

                if (action == CloseActions.Tray)
                {
                    e.Cancel = true;
                    SavePlacement();
                    if (App.Tray?.IsAvailable == true)
                    {
                        Hide();
                        App.Tray.NotifyMinimized();
                    }
                    else
                    {
                        WindowState = WindowState.Minimized;
                    }

                    Logger.Info("Main window hidden (close → tray). Engine/hotkeys/HUD/remote keep running.");
                    return;
                }
            }

            SavePlacement();
            _meterTimer.Stop();
            _statusTimer.Stop();
            if (_gainSaveTimer.IsEnabled)
            {
                _gainSaveTimer.Stop();
                App.Config.SetModuleSetting(GainModule.ModuleId, "GainDb", _pendingGainDb.ToString("0.0", CultureInfo.InvariantCulture));
            }

            _extractCts?.Cancel();
            GamingSuite.Instance?.VoiceCheck.Cancel();
            _voiceLab?.Close();
            _gaming?.Close();
            _settingsWindow?.Close();
            _helpWindow?.Close();
            Logger.LogWritten -= OnLogWritten;
            App.Engine.StateChanged -= OnEngineStateChanged;
            App.Ui.Changed -= OnUiChanged;
            App.PresetChanged -= OnPresetChanged;
            App.PresetBusyChanged -= OnPresetBusyChanged;
            VoiceLabChain? chain = VoiceLabModule.Instance?.Chain;
            if (chain != null)
            {
                chain.Changed -= OnChainChanged;
            }

            GamingSuite? suite = GamingSuite.Instance;
            if (suite != null)
            {
                suite.Soundboard.SoundsChanged -= OnSoundsChanged;
            }
        }

        private void OnClosed(object? sender, EventArgs e)
        {
            // 메인 창이 실제로 닫히면(=종료 선택) 앱 전체 종료
            if (!App.IsShuttingDown)
            {
                App.ExitApp();
            }
        }

        /// <summary>창 닫기(X) 처음 누를 때 묻기. 반환: Tray / Exit / ""(취소).</summary>
        private string AskCloseAction()
        {
            string result = string.Empty;
            var dlg = new ChromeWindow(showTitleBar: true, buttons: CaptionButtons.CloseOnly)
            {
                Title = "창 닫기",
                Width = 460,
                SizeToContent = SizeToContent.Height,
                ResizeMode = ResizeMode.NoResize,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Owner = this,
                ShowInTaskbar = false
            };
            ThemeManager.ApplyToWindow(dlg);
            var stack = new StackPanel { Margin = new Thickness(22, 18, 22, 18) };
            stack.Children.Add(new TextBlock { Text = "창을 닫으면 어떻게 할까요?", FontSize = 16, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 8) });
            TextBlock info = AppleUi.Muted("트레이로 숨기면 목소리 변조·단축키·HUD·리모컨이 계속 동작해요. 작업 표시줄 오른쪽 아래(^)의 트레이 아이콘을 두 번 누르면 다시 열려요.", 12.5);
            info.Margin = new Thickness(0, 0, 0, 12);
            stack.Children.Add(info);
            var remember = new CheckBox { Content = "다음부터 묻지 않기 (설정 > 레이아웃·일반에서 바꿀 수 있어요)", IsChecked = true, Margin = new Thickness(0, 0, 0, 16) };
            stack.Children.Add(remember);
            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            Button cancel = AppleUi.Button("취소", () => dlg.Close());
            cancel.IsCancel = true;
            Button exit = AppleUi.Button("완전 종료", () =>
            {
                result = CloseActions.Exit;
                dlg.Close();
            });
            Button tray = AppleUi.Button("트레이로 숨기기", () =>
            {
                result = CloseActions.Tray;
                dlg.Close();
            }, null, null, "PrimaryButton");
            tray.IsDefault = true;
            row.Children.Add(cancel);
            row.Children.Add(exit);
            row.Children.Add(tray);
            stack.Children.Add(row);
            dlg.Body = stack;
            dlg.ShowDialog();

            if (result != string.Empty && remember.IsChecked == true)
            {
                string chosen = result;
                App.Ui.Update(x => x.CloseAction = chosen);
            }

            return result;
        }

        private void OnWindowStateChanged(object? sender, EventArgs e)
        {
            if (WindowState == WindowState.Minimized && App.Ui.Current.MinimizeToTray && App.Tray?.IsAvailable == true)
            {
                SavePlacement();
                Hide();
                App.Tray.NotifyMinimized();
                Logger.Info("Minimized to tray — engine/hotkeys/HUD/remote keep running.");
            }
        }

        /// <summary>UI 긴급 초기화: 창을 기본 크기로 주 모니터 가운데에 복구.</summary>
        public void ApplyEmergencyLayout()
        {
            if (!IsVisible)
            {
                Show();
            }

            WindowState = WindowState.Normal;
            Rect work = SystemParameters.WorkArea;
            Width = Math.Min(UiSettings.DefaultWidth, work.Width);
            Height = Math.Min(UiSettings.DefaultHeight, work.Height);
            Left = work.Left + (work.Width - Width) / 2;
            Top = work.Top + (work.Height - Height) / 2;
            _compactActive = false;
            Navigate(Page.Home, animate: false, save: true);
            ApplyLayout();
            Activate();
        }

        private void RestorePlacement()
        {
            UiSettings s = App.Ui.Current;
            Rect work = SystemParameters.WorkArea;
            Rect vs = WindowPlacement.VirtualScreen;
            Width = Math.Min(s.WindowWidth, Math.Max(320, vs.Width));
            Height = Math.Min(s.WindowHeight, Math.Max(220, vs.Height));
            if (WindowPlacement.IsReachable(s.WindowLeft, s.WindowTop, Width, Height))
            {
                Left = s.WindowLeft;
                Top = s.WindowTop;
            }
            else
            {
                Width = Math.Min(Width, work.Width);
                Height = Math.Min(Height, work.Height);
                Left = work.Left + (work.Width - Width) / 2;
                Top = work.Top + (work.Height - Height) / 2;
            }

            if (s.CompactMode)
            {
                Width = CompactWindowWidth;
                Height = CompactWindowHeight;
            }

            if (s.WindowMaximized && !s.CompactMode)
            {
                WindowState = WindowState.Maximized;
            }
        }

        private void SavePlacement()
        {
            if (WindowState == WindowState.Minimized && !IsVisible)
            {
                return;
            }

            Rect bounds = WindowState == WindowState.Normal ? new Rect(Left, Top, ActualWidth, ActualHeight) : RestoreBounds;
            if (bounds.IsEmpty || !double.IsFinite(bounds.Width) || bounds.Width < 100)
            {
                return;
            }

            bool maximized = WindowState == WindowState.Maximized;
            bool compactManual = App.Ui.Current.CompactMode;
            App.Ui.Update(x =>
            {
                x.WindowLeft = bounds.Left;
                x.WindowTop = bounds.Top;
                if (!compactManual)
                {
                    x.WindowWidth = bounds.Width;
                    x.WindowHeight = bounds.Height;
                }

                x.WindowMaximized = maximized;
            });
        }

        // ======================= 레이아웃 =======================

        private void ApplyLayout()
        {
            UiSettings s = App.Ui.Current;
            bool autoCompact = s.AutoCompact && IsLoaded && (ActualWidth < CompactWidthThreshold || ActualHeight < CompactHeightThreshold);
            _compactActive = s.CompactMode || autoCompact;
            bool narrow = !_compactActive && IsLoaded && ActualWidth < SidebarCollapseWidth;
            SetSidebarNarrow(narrow);

            Visibility full = _compactActive ? Visibility.Collapsed : Visibility.Visible;
            _pageHost.Visibility = full;
            _sidebar.Visibility = full;
            _footer.Visibility = full;
            _titleStack.Visibility = full;
            _compactPanel.Visibility = _compactActive ? Visibility.Visible : Visibility.Collapsed;
            double sidebarWidth = _compactActive ? 0 : (narrow ? SidebarNarrowWidth : SidebarWideWidth);
            if (_sidebarColumn.Width.Value != sidebarWidth)
            {
                _sidebarColumn.Width = new GridLength(sidebarWidth);
            }

            _header.Padding = _compactActive ? new Thickness(14, 10, 10, 0) : new Thickness(28, 14, 12, 8);
            double contentWidth = (IsLoaded ? ActualWidth : Width) - sidebarWidth;
            if (_compactActive || contentWidth < BadgesDotContentWidth)
            {
                _statusBadges.Visibility = Visibility.Collapsed;
            }
            else
            {
                _statusBadges.Visibility = Visibility.Visible;
                SetBadgesCompact(contentWidth < BadgesFullContentWidth);
            }

            _logPanel.Visibility = s.ShowLog && !_compactActive ? Visibility.Visible : Visibility.Collapsed;
            string logText = s.ShowLog ? "기록 숨기기" : "기록 보기";
            if (!Equals(_logToggle.Content, logText))
            {
                _logToggle.Content = logText;
            }

            UpdateQuickStartVisibility();
        }

        // ======================= 상태 =======================

        private void UpdateStatus()
        {
            StatusSnapshot st = App.Status.Current;
            _statusLineText.Text = st.StatusLine;
            _statusLineText.ToolTip = $"엔진: {st.EngineText}\nGPU: {st.GpuText}\n드라이버: {st.DriverText}\n(🟢 정상 · 🟡 주의 · 🔴 문제 · ⚪ 꺼짐)";
            string remote = App.Remote?.IsRunning == true ? $"리모컨 :{App.Remote.Port} ({App.Remote.ClientCount}대)" : "리모컨 꺼짐";
            _rightStatusText.Text = $"{remote}  ·  HUD {(App.Ui.Current.HudVisible ? "켜짐" : "꺼짐")}  ·  F1 도움말";
            _compactPreset.Text = st.VoiceName;
            App.Tray?.SetTooltip($"VoiceChanger {App.VersionText} · {st.VoiceName}");

            GamingSuite? suite = GamingSuite.Instance;
            if (suite != null)
            {
                string describe = suite.Controller.Describe();
                _modeStatus.Text = describe;
                _modeStatus.SetResourceReference(TextBlock.ForegroundProperty, suite.Controller.IsPanic ? "Theme.Danger" : "Theme.Muted");
                if (!_modeCombo.IsDropDownOpen && _modeCombo.SelectedIndex != (int)suite.Settings.Current.Mode)
                {
                    bool old = _suppressEvents;
                    _suppressEvents = true;
                    _modeCombo.SelectedIndex = (int)suite.Settings.Current.Mode;
                    _suppressEvents = old;
                }
            }

            // 숨겨진 화면은 다시 그리지 않고, 그 화면으로 이동할 때 그린다(불필요한 재구성 방지)
            if (_chainDirty && _currentPage == Page.Voice && !_compactActive)
            {
                RebuildChain();
            }

            if (_soundsDirty && _currentPage == Page.Sounds && !_compactActive)
            {
                RebuildSounds();
            }

            UpdateEngineButtons();
            UpdateEngineDetail(st);
            UpdateHero(st);
            UpdateBadges(st);
            UpdateQuickStart();
        }

        /// <summary>사이드바·미니 모드의 엔진 버튼과 상태 점. 상태가 바뀔 때만 다시 그린다.</summary>
        private void UpdateEngineButtons()
        {
            string hud = App.Ui.Current.HudVisible ? "켜짐" : "꺼짐";
            if (!string.Equals(_hudStateText.Text, hud, StringComparison.Ordinal))
            {
                _hudStateText.Text = hud;
            }

            EngineState st = App.Engine.State;
            if (_shownEngineState == st)
            {
                return;
            }

            _shownEngineState = st;
            (string glyph, string text, string state, string dot) = st switch
            {
                EngineState.Running => (Icons.Stop, "정지", "변조 켜짐", "Theme.Success"),
                EngineState.Starting => (Icons.Refresh, "시작 중…", "켜는 중…", "Theme.Warning"),
                EngineState.Stopping => (Icons.Refresh, "정지 중…", "끄는 중…", "Theme.Warning"),
                EngineState.Faulted => (Icons.Refresh, "다시 시작", "문제가 생겼어요", "Theme.Danger"),
                _ => (Icons.Play, "시작", "꺼짐", "Theme.Muted")
            };
            bool busy = st == EngineState.Starting || st == EngineState.Stopping;
            bool narrow = _sidebarNarrow == true;
            _engineButton.Content = narrow ? AppleUi.Glyph(glyph, 14) : AppleUi.Content(glyph, text);
            _engineButton.ToolTip = narrow ? $"오디오 엔진 {text}" : "마이크 → 변조 → 송출 처리를 켜고 끕니다";
            AppleUi.Apply(_engineButton, st == EngineState.Running ? "SubtleButton" : (st == EngineState.Faulted ? "DangerButton" : "PrimaryButton"));
            if (st == EngineState.Running)
            {
                _engineButton.SetResourceReference(BackgroundProperty, "Theme.Fill");
            }
            else
            {
                _engineButton.ClearValue(BackgroundProperty);
            }

            _engineButton.HorizontalAlignment = HorizontalAlignment.Stretch;
            _engineButton.Margin = narrow ? new Thickness(0, 8, 0, 0) : new Thickness(0, 10, 0, 0);
            _engineButton.Padding = narrow ? new Thickness(0, 6, 0, 7) : new Thickness(14, 6, 14, 7);
            _engineButton.IsEnabled = !busy;
            _panicButton.Content = narrow ? AppleUi.Glyph(Icons.Shield, 14) : AppleUi.Content(Icons.Shield, "패닉 · 원래 목소리");
            _panicButton.Padding = narrow ? new Thickness(0, 6, 0, 7) : new Thickness(10, 6, 10, 7);
            _engineStateText.Text = state;
            _engineDot.SetResourceReference(Shape.FillProperty, dot);
            _engineDot.ToolTip = $"오디오 엔진: {state}";

            _compactEngine.Content = AppleUi.Content(glyph, st == EngineState.Running ? "엔진 정지" : (st == EngineState.Faulted ? "엔진 다시 시작" : (busy ? text : "엔진 시작")), 14);
            AppleUi.Apply(_compactEngine, st == EngineState.Running ? "SubtleButton" : (st == EngineState.Faulted ? "DangerButton" : "PrimaryButton"));
            if (st == EngineState.Running)
            {
                _compactEngine.SetResourceReference(BackgroundProperty, "Theme.Fill");
            }
            else
            {
                _compactEngine.ClearValue(BackgroundProperty);
            }

            _compactEngine.MinHeight = 44;
            _compactEngine.Margin = new Thickness(0, 12, 0, 8);
            _compactEngine.IsEnabled = !busy;
        }

        private void UpdateEngineDetail(StatusSnapshot st)
        {
            string detail;
            if (App.Engine.IsRunning)
            {
                double ms = double.IsFinite(st.LatencyMs) ? Math.Max(0, st.LatencyMs) : 0;
                detail = $"지연 {ms:0}ms · {st.VoiceName}";
            }
            else
            {
                detail = "마이크 → 변조 → 송출";
            }

            if (!string.Equals(_engineDetailText.Text, detail, StringComparison.Ordinal))
            {
                _engineDetailText.Text = detail;
            }
        }

        private void OnEngineStateChanged(object? sender, EngineState state)
        {
            Dispatcher.BeginInvoke(new Action(UpdateEngineButtons));
            if (state == EngineState.Running || state == EngineState.Faulted)
            {
                DeviceHealthMonitor.Refresh();
            }
        }

        private void OnUiChanged(object? sender, EventArgs e)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                ApplyLayout();
                UpdateEngineButtons();
            }));
        }

        private void OnPresetChanged(object? sender, EventArgs e)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                RefreshPresets();
                UpdateAbLabel();
                _chainDirty = true;
            }));
        }

        private void OnPresetBusyChanged(object? sender, bool busy)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                bool active = App.IsPresetBusy;
                _presetBusy.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
                _presetList.IsEnabled = !active;
                if (active)
                {
                    Cursor = Cursors.AppStarting;
                }
                else
                {
                    ClearValue(CursorProperty);
                }
            }));
        }

        private void OnChainChanged(object? sender, EventArgs e)
        {
            _chainDirty = true;
        }

        private void OnSoundsChanged(object? sender, EventArgs e)
        {
            _soundsDirty = true;
        }

        private void OnLogWritten(LogLevel level, string line)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (_logPanel.Visibility != Visibility.Visible && level < LogLevel.Warning)
                {
                    return;
                }

                _logBox.AppendText(line + Environment.NewLine);
                if (_logBox.Text.Length > MaxLogChars)
                {
                    _logBox.Text = _logBox.Text.Substring(_logBox.Text.Length - MaxLogChars / 2);
                }

                _logBox.ScrollToEnd();
            }), DispatcherPriority.Background);
        }

        // ======================= 하위 창 =======================

        private void OpenVoiceLab()
        {
            VoiceLabModule? module = VoiceLabModule.Instance;
            if (module?.Chain == null)
            {
                ThemedMessageBox.Show(this, "Voice Lab 모듈이 꺼져 있습니다.\n설정 > 레이아웃·일반 > 오디오 모듈에서 켠 뒤 앱을 다시 시작하세요.", "VoiceChanger", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (_voiceLab != null)
            {
                Reactivate(_voiceLab);
                return;
            }

            _voiceLab = new VoiceLabWindow(module) { Owner = this };
            ThemeManager.ApplyToWindow(_voiceLab);
            _voiceLab.Closed += (_, _) =>
            {
                _voiceLab = null;
                _chainDirty = true;
                RefreshPresets();
            };
            _voiceLab.Show();
        }

        private void OpenGaming(Guid? editSoundId = null)
        {
            GamingSuite? suite = GamingSuite.Instance;
            if (suite == null)
            {
                ThemedMessageBox.Show(this, "게이밍 모듈이 꺼져 있습니다.\n설정 > 레이아웃·일반 > 오디오 모듈에서 켠 뒤 앱을 다시 시작하세요.", "VoiceChanger", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (_gaming != null)
            {
                Reactivate(_gaming);
                if (editSoundId.HasValue)
                {
                    _gaming.EditSound(editSoundId.Value);
                }

                return;
            }

            _gaming = new GamingWindow(suite) { Owner = this };
            ThemeManager.ApplyToWindow(_gaming);
            _gaming.Closed += (_, _) =>
            {
                _gaming = null;
                _soundsDirty = true;
            };
            _gaming.Show();
            if (editSoundId.HasValue)
            {
                _gaming.EditSound(editSoundId.Value);
            }
        }

        /// <summary>설정창 열기(이미 열려 있으면 해당 탭으로 다시 연다).</summary>
        public void OpenSettings(int tab)
        {
            _settingsWindow?.Close();
            _settingsWindow = new SettingsWindow(tab);
            if (IsVisible)
            {
                _settingsWindow.Owner = this;
            }
            else
            {
                _settingsWindow.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            }

            _settingsWindow.Closed += (_, _) => _settingsWindow = null;
            _settingsWindow.Show();
        }

        public void ShowHelp()
        {
            if (_helpWindow != null)
            {
                Reactivate(_helpWindow);
                return;
            }

            _helpWindow = new HelpWindow();
            if (IsVisible)
            {
                _helpWindow.Owner = this;
            }

            _helpWindow.Closed += (_, _) => _helpWindow = null;
            _helpWindow.Show();
        }

        private static void Reactivate(Window w)
        {
            if (w.WindowState == WindowState.Minimized)
            {
                w.WindowState = WindowState.Normal;
            }

            WindowPlacement.EnsureOnScreen(w);
            w.Activate();
        }

        // ======================= 다른 창·빠른 실행에서 부르는 공개 동작 =======================

        /// <summary>도움말을 열고 용어 사전에서 그 용어를 보여 준다([?] 팝업의 '크게 보기', 상태 뱃지).</summary>
        public void ShowHelpTerm(string key)
        {
            ShowHelp();
            _helpWindow?.ShowTerm(key);
        }

        public void OpenVoiceLabWindow()
        {
            if (!IsVisible)
            {
                App.ShowMainWindow();
            }

            OpenVoiceLab();
        }

        public void OpenGamingWindow(Guid? editSoundId = null)
        {
            if (!IsVisible)
            {
                App.ShowMainWindow();
            }

            OpenGaming(editSoundId);
        }

        public void ToggleCompactMode()
        {
            if (!IsVisible)
            {
                App.ShowMainWindow();
            }

            ToggleCompactManual();
        }

        /// <summary>빠른 실행(Ctrl+K)의 '화면 이동': home / voice / sounds / audio.</summary>
        public void ShowPage(string id)
        {
            if (!IsVisible)
            {
                App.ShowMainWindow();
            }

            if (App.Ui.Current.CompactMode)
            {
                ToggleCompactManual();
            }

            Navigate(PageFromId(id), animate: true, save: true);
        }

        // ======================= UI 헬퍼 =======================

        private static Button MakeButton(string text, Action onClick, string? tooltip = null, string? glyph = null, string? styleKey = null)
        {
            return AppleUi.Button(text, onClick, tooltip, glyph, styleKey);
        }

        private static TextBlock MutedText(string text)
        {
            return AppleUi.Muted(text, 12);
        }

        private static StackPanel Stack(params UIElement[] children)
        {
            var s = new StackPanel();
            foreach (UIElement c in children)
            {
                s.Children.Add(c);
            }

            return s;
        }

        private static WrapPanel Row(params UIElement[] children)
        {
            var w = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
            foreach (UIElement c in children)
            {
                w.Children.Add(c);
            }

            return w;
        }

        private static Brush ParseBrush(string color)
        {
            if (ThemeSettings.TryParseColor(color, out Color c))
            {
                var b = new SolidColorBrush(c);
                b.Freeze();
                return b;
            }

            return Brushes.SteelBlue;
        }
    }
}
