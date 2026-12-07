using Microsoft.Web.WebView2.WinForms;
using Microsoft.Web.WebView2.Core;
using QRCoder;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace LanMirror;

internal sealed class MainForm : Form
{
    private static readonly JsonSerializerOptions WebMessageJson = new() { PropertyNameCaseInsensitive = true };
    private static readonly int[] BrowsePresets = [8, 12, 15, 25, 45, 60];

    private readonly ReceiverEngine engine = new();
    private readonly WebView2 player = new() { Dock = DockStyle.Fill, DefaultBackgroundColor = Color.FromArgb(20, 24, 32) };
    private readonly Label placeholder = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, Text = "等待手机画面\n\n请在手机 App 内扫码、一键直连，或使用左侧 USB 极速通道。", ForeColor = Color.White, BackColor = Color.FromArgb(20, 24, 32) };
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 1000 };
    private string displayedPair = "";
    private string playerPath = "";
    private (int Width, int Height) lastSentScreen;
    private bool wasMinimized;
    private bool polling;

    // Left sidebar containers
    private readonly Panel left = new() { Dock = DockStyle.Left, Width = 308, BackColor = Color.FromArgb(248, 250, 252) };
    private readonly FlowLayoutPanel connectCard = new() { Width = 274, MinimumSize = new Size(274, 355), AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(10), BackColor = Color.White };
    private readonly Panel liveStatusCard = new() { Width = 274, Height = 106, Padding = new Padding(10, 8, 10, 8), BackColor = Color.White, Visible = false };
    private readonly Button tabCommonButton = new() { Text = "常用操控", Width = 136, Height = 32 };
    private readonly Button tabMoreButton = new() { Text = "传输与更多", Width = 136, Height = 32 };
    private readonly FlowLayoutPanel commonTabPanel = new() { Width = 276, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = Padding.Empty };
    private readonly FlowLayoutPanel moreTabPanel = new() { Width = 276, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = Padding.Empty, Visible = false };
    private int activeSidebarTab;

    // Connection & live telemetry controls
    private readonly PictureBox qr = new() { SizeMode = PictureBoxSizeMode.Zoom, Width = 220, Height = 220, BackColor = Color.White };
    private readonly ComboBox addresses = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 250 };
    private readonly Label status = new() { AutoSize = false, Width = 250, Height = 38, TextAlign = ContentAlignment.MiddleCenter, ForeColor = Color.FromArgb(51, 65, 85) };
    private readonly Label liveBadge = new() { Text = "● 正在投屏", AutoSize = true, Font = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold), ForeColor = Color.FromArgb(22, 163, 74) };
    private readonly Label controlStatus = new() { AutoSize = true, ForeColor = Color.FromArgb(100, 116, 139), Text = "反控等待中" };
    private readonly Label phoneTelemetry = new() { Width = 250, Height = 20, ForeColor = Color.FromArgb(71, 85, 105), Text = "手机：等待连接" };
    private readonly Label playbackStatus = new() { Width = 250, Height = 20, ForeColor = Color.FromArgb(71, 85, 105), Text = "画面：等待连接" };
    private readonly Button reconnectMiniButton = new() { Text = "重连", Width = 54, Height = 24, Enabled = false };
    private readonly Button reconnectMoreButton = new() { Text = "重连画面（清缓冲）", Width = 272, Height = 34, Enabled = false };
    private readonly Button usbConnectButton = new() { Text = "USB 极速通道：关", Width = 250, Height = 32 };
    private readonly Button usbMoreButton = new() { Text = "USB 极速通道：关", Width = 272, Height = 34 };
    private readonly Button footerSettingsButton = new() { Text = "⚙ 更多设置", Width = 128, Height = 34 };
    private readonly Button footerResetButton = new() { Text = "刷新二维码", Width = 136, Height = 34 };

    // Common controls (Tab 1)
    private readonly Button back = new() { Text = "返回", Width = 64, Height = 34, Enabled = false };
    private readonly Button home = new() { Text = "主页", Width = 64, Height = 34, Enabled = false };
    private readonly Button recents = new() { Text = "多任务", Width = 68, Height = 34, Enabled = false };
    private readonly Button notifications = new() { Text = "通知", Width = 64, Height = 34, Enabled = false };
    private readonly Button screenshotButton = new() { Text = "截屏", Width = 86, Height = 34, Enabled = false };
    private readonly Button freeRecordButton = new() { Text = "自由录屏", Width = 88, Height = 34, Enabled = false };
    private readonly Button dimPhone = new() { Text = "模拟息屏", Width = 88, Height = 34, Enabled = false };
    private readonly Button miniModeButton = new() { Text = "精简小窗", Width = 133, Height = 32 };
    private readonly Button topMostButton = new() { Text = "置顶：关", Width = 133, Height = 32 };
    private readonly ComboBox sound = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 272, Enabled = false };
    private readonly Label volumeLabel = new() { Text = "电脑音量：100%", AutoSize = true };
    private readonly TrackBar volumeBar = new() { Minimum = 0, Maximum = 100, Value = 100, TickStyle = TickStyle.None, Width = 272, Height = 26 };
    private readonly Button volDown = new() { Text = "手机音量 -", Width = 133, Height = 30, Enabled = false };
    private readonly Button volUp = new() { Text = "手机音量 +", Width = 133, Height = 30, Enabled = false };
    private readonly ComboBox qualityBox = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 272, Enabled = false };

    // More tools (Tab 2)
    private readonly TextBox textInput = new() { Width = 272, PlaceholderText = "输入文字发到手机（回车发送）", Enabled = false };
    private readonly Button sendTextButton = new() { Text = "发送文字", Width = 86, Height = 32, Enabled = false };
    private readonly Button pasteClipboardButton = new() { Text = "发剪贴板", Width = 86, Height = 32, Enabled = false };
    private readonly Button sendFileButton = new() { Text = "传文件", Width = 88, Height = 32, Enabled = false };
    private readonly Button historyButton = new() { Text = "保存记录", Width = 133, Height = 34 };
    private readonly Button batchSaveButton = new() { Text = "批量链接", Width = 133, Height = 34, Enabled = false };
    private readonly Button apkMoreButton = new() { Text = "打开安装包文件夹", Width = 272, Height = 34 };

    // Top Douyin save bar (3 sleek rows)
    private readonly TableLayoutPanel saveBar = new() { Dock = DockStyle.Top, Height = 122, Padding = new Padding(12, 8, 12, 6), ColumnCount = 1, RowCount = 3, BackColor = Color.FromArgb(248, 250, 252) };
    private readonly Button smartSave = new() { Text = "★ 智能保存", Width = 108, Enabled = false };
    private readonly Button pauseBrowseButton = new() { Text = "⏸ 暂停", Width = 76, Enabled = false };
    private readonly Button nextVideoButton = new() { Text = "⏭ 下一条", Width = 86, Enabled = false };
    private readonly Button queueBadgeButton = new() { Text = "⬇ 队列：空闲", Width = 178 };
    private readonly Button openSaved = new() { Text = "📂 打开目录", Width = 102 };
    private readonly Button fullScreenButton = new() { Text = "⛶ 全屏", Width = 78 };

    private readonly Button quickToggle = new() { Text = "快捷刷存：关", Width = 114 };
    private readonly Button quickKeyButton = new() { Width = 96 };
    private readonly ComboBox browseIntervalBox = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 74 };
    private readonly Label quickStatus = new() { Dock = DockStyle.Fill, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft, ForeColor = Color.FromArgb(51, 65, 85), Text = "开启后按快捷键秒采入队，自动划走下一条。" };
    private readonly Button savePathChip = new() { Text = "📁 ...", Width = 165, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
    private readonly Button chooseSave = new() { Text = "改", Width = 42 };

    private readonly ProgressBar saveProgress = new() { Width = 116, Height = 14, Style = ProgressBarStyle.Continuous, Minimum = 0, Maximum = 100, Visible = false, Margin = new Padding(0, 6, 8, 4) };
    private readonly Label saveStatus = new() { Dock = DockStyle.Fill, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft, ForeColor = Color.FromArgb(82, 96, 109), Text = "视频/图集秒采入队后台并发下载，直播自动清屏录屏。" };
    private readonly Button retryFailedButton = new() { Text = "重试失败", Width = 88, Height = 24, Visible = false };
    private readonly Button openLastSavedButton = new() { Text = "打开上次", Width = 76, Height = 24, Visible = false };

    // Fullscreen, Mini & Reorient bars
    private readonly Panel fullScreenBar = new() { Dock = DockStyle.Top, Height = 40, Padding = new Padding(12, 4, 12, 4), BackColor = Color.FromArgb(15, 23, 42), Visible = false };
    private readonly Button fullScreenSmartSave = new() { Text = "★ 智能保存", Width = 104, Height = 30, Dock = DockStyle.Left, Enabled = false };
    private readonly Button fullScreenFillButton = new() { Text = "画面：铺满", Width = 96, Height = 30, Dock = DockStyle.Right };
    private readonly Button exitFullScreen = new() { Text = "退出全屏（Esc）", Width = 136, Height = 30, Dock = DockStyle.Right };
    private readonly System.Windows.Forms.Timer fullScreenHideTimer = new() { Interval = 1800 };

    private readonly Panel miniBar = new() { Dock = DockStyle.Top, Height = 34, Padding = new Padding(4, 3, 4, 3), BackColor = Color.FromArgb(15, 23, 42), Visible = false };
    private readonly Button miniSmartSave = new() { Text = "★ 智能保存", Width = 86, Height = 26, Dock = DockStyle.Left, Enabled = false };
    private readonly Label miniDragGrip = new() { Text = "  ⋮⋮ 拖动", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, ForeColor = Color.FromArgb(148, 163, 184), Cursor = Cursors.SizeAll };
    private readonly Button miniScreenshot = new() { Text = "截屏", Width = 46, Height = 26, Dock = DockStyle.Right };
    private readonly Button miniFillButton = new() { Text = "铺满", Width = 46, Height = 26, Dock = DockStyle.Right };
    private readonly Button miniFullScreenButton = new() { Text = "全屏", Width = 46, Height = 26, Dock = DockStyle.Right };
    private readonly Button miniTopMost = new() { Text = "置顶", Width = 46, Height = 26, Dock = DockStyle.Right };
    private readonly Button exitMiniButton = new() { Text = "还原", Width = 46, Height = 26, Dock = DockStyle.Right };
    private readonly Panel reorientBar = new() { Dock = DockStyle.Top, Height = 36, Padding = new Padding(12, 4, 12, 4), BackColor = Color.FromArgb(30, 58, 138), Visible = false };
    private readonly Label reorientLabel = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, ForeColor = Color.White, Text = "检测到手机横竖屏切换 · 点击切换原生高清编码" };
    private readonly Button reorientApplyButton = new() { Text = "切换原生高清", Width = 108, Height = 26, Dock = DockStyle.Right };
    private readonly Button reorientDismissButton = new() { Text = "忽略", Width = 54, Height = 26, Dock = DockStyle.Right };
    private readonly Button updatePillButton = new() { Text = "", AutoSize = true, Visible = false, Location = new Point(206, 10), Height = 26 };
    private string updateReleaseUrl = "";

    // Hotkeys, tray, state
    private readonly GlobalHotkey hotkey = new();
    private readonly GlobalHotkey nextHotkey = new();
    private readonly GlobalHotkey pauseHotkey = new();
    private readonly GlobalHotkey bossHotkey = new();
    private readonly NotifyIcon tray = new() { Icon = SystemIcons.Application, Text = "局域网投屏 · LanMirror 1.1.0", Visible = false };
    private readonly ToolTip hints = new() { ShowAlways = true, AutoPopDelay = 15000 };
    private Keys quickKey = Keys.Enter;
    private bool quickMode, stoppingRecording, autoDimApplied, bitrateSynced, usbMode, updatingBrowseBox, wasStreaming;
    private DateTimeOffset streamingStartedAt;
    private DateTimeOffset quickEnabledAt;
    private DateTimeOffset lastAbrSampleAt;
    private int orientMismatchStreak;
    private bool orientMismatchDismissed;
    private string lastWatchedClipboard = "";
    private readonly AbrController abr;
    private bool fullScreen, miniMode, fillViewport, savedTopMost;
    private Rectangle windowBounds;
    private FormWindowState windowState;
    private Size windowMinimumSize;

    [DllImport("user32.dll")] private static extern bool ReleaseCapture();
    [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr hWnd, int msg, int wParam, int lParam);

    // Storage & background download queue
    private readonly DouyinDownload downloader = new();
    private readonly DouyinSaveQueue saveQueue;
    private readonly string settingsDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LanMirror");
    private readonly string saveSettings;
    private readonly string appSettingsPath;
    private readonly AppSettings settings;
    private readonly SaveHistory saveHistory;
    private readonly TrustedDevices trustedDevices;
    private string saveRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "LanMirror");
    private string savedDirectory = "";
    private string lastSavedFile = "";
    private CancellationTokenSource? captureCancellation;
    private Task? captureTask;
    private bool closing;

    public MainForm()
    {
        saveSettings = Path.Combine(settingsDir, "save-directory.txt");
        appSettingsPath = Path.Combine(settingsDir, "settings.json");
        settings = AppSettings.Load(appSettingsPath);
        engine.LowLatencyMode = settings.LowLatencyMode;
        engine.PreferUdpLan = settings.PreferUdpLan;
        abr = new AbrController(settings.Bitrate);
        saveHistory = new SaveHistory(Path.Combine(settingsDir, "save-history.json"));
        trustedDevices = new TrustedDevices(Path.Combine(settingsDir, "trusted-devices.json"));

        saveQueue = new DouyinSaveQueue(
            resolveAsync: (share, ct) => engine.ResolveContentAsync(share, ct),
            downloadAsync: (media, share, progress, onPercent, ct) =>
                downloader.SaveAsync(media, GetSaveTargetDirectory(media.Kind == "images" ? "图集" : "视频"),
                    progress, ct, settings.IncludeTitleInFilename, settings.SaveCaptionTxt, share, onPercent),
            findExisting: saveHistory.FindExisting,
            shouldSkipDuplicates: () => settings.SkipDuplicates,
            recordSaved: record =>
            {
                saveHistory.Add(record);
                if (record.Files.Length > 0)
                {
                    lastSavedFile = record.Files[0];
                    savedDirectory = Path.GetDirectoryName(record.Files[0]) ?? savedDirectory;
                }
            },
            onLiveLink: _ => BeginInvoke(new Action(() =>
            {
                if (!closing && !IsDisposed) saveStatus.Text = "检测到直播链接：请直接在直播画面按智能保存启动录屏。";
            })),
            maxConcurrency: 2);
        saveQueue.Changed += () =>
        {
            if (!closing && !IsDisposed && IsHandleCreated)
                BeginInvoke(new Action(UpdateQueueUi));
        };

        engine.IsDeviceTrusted = trustedDevices.IsTrusted;
        engine.TrustDevice = trustedDevices.Trust;
        engine.UploadDirectoryProvider = () => GetSaveTargetDirectory("接收文件");
        engine.FileReceived += path => BeginInvoke(new Action(() =>
        {
            if (closing || IsDisposed) return;
            var name = Path.GetFileName(path);
            lastSavedFile = path;
            savedDirectory = Path.GetDirectoryName(path) ?? saveRoot;
            saveHistory.Add(new SaveRecord("file-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"), "file", name, [path], DateTimeOffset.UtcNow));
            saveStatus.Text = $"已收到手机文件：{name}";
            UpdateQueueUi();
        }));
        engine.ClipboardReceived += text => BeginInvoke(new Action(() =>
        {
            if (closing || IsDisposed || !settings.SyncPhoneClipboard || string.IsNullOrEmpty(text)) return;
            try
            {
                Clipboard.SetText(text);
                if (settings.WatchClipboardLinks && DouyinDownload.TryShareUri(text, out _))
                {
                    lastWatchedClipboard = text;
                    var (enqueued, msg) = saveQueue.Enqueue(text);
                    saveStatus.Text = enqueued ? "已同步手机剪贴板并自动入队下载抖音链接。" : msg;
                    UpdateQueueUi();
                }
                else
                {
                    lastWatchedClipboard = text;
                    saveStatus.Text = $"已同步手机剪贴板到电脑（{text.Length} 字）。";
                }
            }
            catch { }
        }));
        engine.PairApprovalHandler = (_, name, ct) =>
        {
            var tcs = new TaskCompletionSource<(bool, bool)>(TaskCreationOptions.RunContinuationsAsynchronously);
            ct.Register(() => tcs.TrySetCanceled());
            if (IsDisposed || !IsHandleCreated) { tcs.TrySetResult((false, false)); return tcs.Task; }
            BeginInvoke(new Action(() =>
            {
                if (ct.IsCancellationRequested || closing || IsDisposed) { tcs.TrySetResult((false, false)); return; }
                tcs.TrySetResult(SettingsDialogs.ConfirmDirectConnect(this, name));
            }));
            return tcs.Task;
        };

        Text = "局域网投屏 · LanMirror 1.1.0";
        Width = 1140; Height = 800; MinimumSize = new Size(920, 650);
        Font = new Font("Microsoft YaHei UI", 9.5f);
        AllowDrop = true;
        DragEnter += (_, e) => { if (e.Data?.GetDataPresent(DataFormats.FileDrop) == true && engine.Status == "正在投屏") e.Effect = DragDropEffects.Copy; };
        DragDrop += (_, e) => { if (e.Data?.GetData(DataFormats.FileDrop) is string[] files) SendFilesToPhone(files); };

        SetupTrayAndHotkeys();
        LoadSaveRootAndQuickKey();
        BuildLeftSidebar();
        BuildTopSaveBar();
        BuildViewerArea();
        WireWindowEvents();
        UpdateQueueUi();
    }

    private void SetupTrayAndHotkeys()
    {
        var trayMenu = new ContextMenuStrip();
        trayMenu.Items.Add("显示 / 隐藏窗口", null, (_, _) => ToggleWindowVisibility());
        trayMenu.Items.Add("一键截屏", null, (_, _) => RequestScreenshot());
        trayMenu.Items.Add("停止录屏", null, (_, _) => _ = RunUiAsync(StopAndAdvanceAsync, "停止录屏"));
        trayMenu.Items.Add(new ToolStripSeparator());
        trayMenu.Items.Add("退出 LanMirror", null, (_, _) => { ShowWindowFromTray(); Close(); });
        tray.ContextMenuStrip = trayMenu;
        tray.DoubleClick += (_, _) => ToggleWindowVisibility();
        bossHotkey.Pressed += () => BeginInvoke(new Action(ToggleWindowVisibility));
        ApplyBossHotkey();

        hotkey.Pressed += () => BeginInvoke(new Action(() => _ = RunUiAsync(QuickActionAsync, "快捷保存")));
        nextHotkey.Pressed += () => BeginInvoke(new Action(() => { if (engine.CanControl) engine.SendControl(new ControlCommand("next")); }));
        pauseHotkey.Pressed += () => BeginInvoke(new Action(() => { if (quickMode && engine.CanControl) engine.SendControl(new ControlCommand("browse-toggle-pause")); }));
    }

    private void LoadSaveRootAndQuickKey()
    {
        try { if (File.Exists(saveSettings)) saveRoot = Path.GetFullPath(File.ReadAllText(saveSettings).Trim()); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        { MessageBox.Show("无法读取保存位置，将使用默认视频文件夹：" + e.Message, "保存位置"); }
        UpdateSavePathChip();

        var keyFile = Path.Combine(settingsDir, "quick-key.txt");
        try { if (File.Exists(keyFile) && int.TryParse(File.ReadAllText(keyFile), out var stored) && GlobalHotkey.Valid((Keys)stored)) quickKey = (Keys)stored; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { quickStatus.Text = "快捷键设置未能读取，请重新设置。"; }
        quickKeyButton.Text = "键：" + GlobalHotkey.Describe(quickKey);
    }

    private void BuildLeftSidebar()
    {
        left.Paint += (_, e) =>
        {
            using var pen = new Pen(Color.FromArgb(226, 232, 240));
            e.Graphics.DrawLine(pen, left.Width - 1, 0, left.Width - 1, left.Height);
        };

        // Compact header
        var header = new Panel { Dock = DockStyle.Top, Height = 50, Padding = new Padding(14, 10, 14, 4) };
        header.Controls.Add(new Label
        {
            Text = "LanMirror",
            Font = new Font("Microsoft YaHei UI", 13.5f, FontStyle.Bold),
            ForeColor = Color.FromArgb(15, 23, 42),
            AutoSize = true,
            Location = new Point(14, 8)
        });
        header.Controls.Add(new Label
        {
            Text = "低延迟无线 / USB",
            Font = new Font("Microsoft YaHei UI", 8.5f),
            ForeColor = Color.FromArgb(100, 116, 139),
            AutoSize = true,
            Location = new Point(114, 14)
        });
        updatePillButton.FlatStyle = FlatStyle.Flat;
        updatePillButton.BackColor = Color.FromArgb(219, 234, 254);
        updatePillButton.ForeColor = Color.FromArgb(29, 78, 216);
        updatePillButton.FlatAppearance.BorderColor = Color.FromArgb(147, 197, 253);
        updatePillButton.Font = new Font("Microsoft YaHei UI", 8f, FontStyle.Bold);
        updatePillButton.Click += (_, _) =>
        {
            if (!string.IsNullOrEmpty(updateReleaseUrl))
                Process.Start(new ProcessStartInfo(updateReleaseUrl) { UseShellExecute = true });
        };
        header.Controls.Add(updatePillButton);

        // Pinned footer
        var footer = new Panel { Dock = DockStyle.Bottom, Height = 52, Padding = new Padding(14, 8, 14, 8), BackColor = Color.FromArgb(241, 245, 249) };
        var footerRow = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, Margin = Padding.Empty };
        StyleSecondaryButton(footerSettingsButton);
        StyleSecondaryButton(footerResetButton);
        footerSettingsButton.Margin = new Padding(0, 0, 8, 0);
        footerResetButton.Margin = Padding.Empty;
        footerSettingsButton.Click += (_, _) => OpenMoreSettings();
        footerResetButton.Click += (_, _) => Reset();
        footerRow.Controls.AddRange([footerSettingsButton, footerResetButton]);
        footer.Controls.Add(footerRow);

        // Scrollable middle body
        var body = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(14, 4, 10, 10),
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoScroll = true
        };

        // 1A. Connect card (shown when disconnected)
        connectCard.Paint += DrawCardBorder;
        qr.Margin = new Padding(16, 2, 0, 6);
        status.Margin = new Padding(0, 0, 0, 6);
        StyleSecondaryButton(usbConnectButton);
        usbConnectButton.Margin = new Padding(0, 0, 0, 8);
        usbConnectButton.Click += (_, _) => _ = RunUiAsync(ToggleUsbModeAsync, "USB 极速通道");
        hints.SetToolTip(usbConnectButton, "插上 USB 数据线并开启 USB 调试后，通过 adb reverse 走有线直连。");
        var netLabel = new Label { Text = "局域网地址", AutoSize = true, ForeColor = Color.FromArgb(100, 116, 139), Font = new Font("Microsoft YaHei UI", 8.5f), Margin = new Padding(0, 0, 0, 2) };
        addresses.Margin = new Padding(0, 0, 0, 4);
        connectCard.Controls.AddRange([qr, status, usbConnectButton, netLabel, addresses]);
        connectCard.Margin = new Padding(0, 0, 0, 10);

        // 1B. Live status card (shown when streaming — folds QR away!)
        liveStatusCard.Paint += DrawCardBorder;
        liveBadge.Location = new Point(10, 9);
        controlStatus.Location = new Point(104, 11);
        StyleSecondaryButton(reconnectMiniButton);
        reconnectMiniButton.Font = new Font("Microsoft YaHei UI", 8.5f);
        reconnectMiniButton.Location = new Point(210, 7);
        reconnectMiniButton.Click += (_, _) => ReconnectPlayer();
        hints.SetToolTip(reconnectMiniButton, "仅重连本地画面以清除缓冲，不中断手机。");
        phoneTelemetry.Location = new Point(10, 40);
        playbackStatus.Location = new Point(10, 68);
        liveStatusCard.Controls.AddRange([liveBadge, controlStatus, reconnectMiniButton, phoneTelemetry, playbackStatus]);
        liveStatusCard.Margin = new Padding(0, 0, 0, 10);

        // 2. Segmented 2-tab switcher
        var tabBar = new FlowLayoutPanel { Width = 276, Height = 36, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, Margin = new Padding(0, 0, 0, 8) };
        StyleTabButton(tabCommonButton, true);
        StyleTabButton(tabMoreButton, false);
        tabCommonButton.Margin = new Padding(0, 0, 2, 0);
        tabMoreButton.Margin = Padding.Empty;
        tabCommonButton.Click += (_, _) => SwitchSidebarTab(0);
        tabMoreButton.Click += (_, _) => SwitchSidebarTab(1);
        tabBar.Controls.AddRange([tabCommonButton, tabMoreButton]);

        // 3A. Common Tab (High-frequency controls — fits cleanly in one screen)
        commonTabPanel.Controls.Add(MakeSectionHeader("手机按键"));
        var navRow = new FlowLayoutPanel { Width = 276, Height = 38, WrapContents = false, Margin = new Padding(0, 0, 0, 6) };
        foreach (var b in new[] { back, home, recents, notifications })
        {
            StyleSecondaryButton(b);
            b.Margin = new Padding(0, 0, 4, 0);
        }
        back.Click += (_, _) => engine.SendControl(new ControlCommand("back"));
        home.Click += (_, _) => engine.SendControl(new ControlCommand("home"));
        recents.Click += (_, _) => engine.SendControl(new ControlCommand("recents"));
        notifications.Click += (_, _) => engine.SendControl(new ControlCommand("notifications"));
        navRow.Controls.AddRange([back, home, recents, notifications]);
        commonTabPanel.Controls.Add(navRow);

        commonTabPanel.Controls.Add(MakeSectionHeader("画面与快捷"));
        var actionRow1 = new FlowLayoutPanel { Width = 276, Height = 38, WrapContents = false, Margin = new Padding(0, 0, 0, 4) };
        foreach (var b in new[] { screenshotButton, freeRecordButton, dimPhone })
        {
            StyleSecondaryButton(b);
            b.Margin = new Padding(0, 0, 5, 0);
        }
        screenshotButton.Click += (_, _) => RequestScreenshot();
        freeRecordButton.Click += (_, _) => _ = RunUiAsync(ToggleFreeRecordingAsync, "自由录屏");
        dimPhone.Click += (_, _) => { if (engine.PhoneDimmed is bool current) engine.SendControl(new ControlCommand("dim", Enabled: !current)); };
        hints.SetToolTip(screenshotButton, "自动去黑边截取当前手机画面，保存 PNG 并复制到剪贴板。");
        hints.SetToolTip(freeRecordButton, "录制当前任意手机画面，停止后自动去黑边保存。");
        hints.SetToolTip(dimPhone, "调至手机最低亮度省电，再点一次恢复。");
        actionRow1.Controls.AddRange([screenshotButton, freeRecordButton, dimPhone]);
        commonTabPanel.Controls.Add(actionRow1);

        var actionRow2 = new FlowLayoutPanel { Width = 276, Height = 36, WrapContents = false, Margin = new Padding(0, 0, 0, 8) };
        foreach (var b in new[] { miniModeButton, topMostButton })
        {
            StyleSecondaryButton(b);
            b.Margin = new Padding(0, 0, 6, 0);
        }
        miniModeButton.Click += (_, _) => ToggleMiniMode();
        topMostButton.Click += (_, _) => SetTopMost(!TopMost);
        actionRow2.Controls.AddRange([miniModeButton, topMostButton]);
        commonTabPanel.Controls.Add(actionRow2);

        commonTabPanel.Controls.Add(MakeSectionHeader("声音与画质"));
        sound.Items.AddRange(new object[] { "声音：手机播放", "声音：电脑播放" });
        sound.SelectedIndex = 1;
        sound.Margin = new Padding(0, 0, 0, 6);
        sound.SelectedIndexChanged += (_, _) =>
        {
            engine.SetAudioRoute(sound.SelectedIndex == 0 ? "phone" : "computer");
            _ = RunUiAsync(ApplySoundAsync, "切换声音路由");
        };
        commonTabPanel.Controls.Add(sound);

        volumeBar.Value = Math.Clamp((int)Math.Round(settings.Volume * 100), 0, 100);
        volumeLabel.Text = $"电脑音量：{volumeBar.Value}%";
        volumeLabel.ForeColor = Color.FromArgb(71, 85, 105);
        volumeLabel.Margin = new Padding(0, 2, 0, 0);
        volumeBar.Margin = new Padding(0, 0, 0, 4);
        volumeBar.ValueChanged += (_, _) =>
        {
            settings.Volume = volumeBar.Value / 100.0;
            volumeLabel.Text = $"电脑音量：{volumeBar.Value}%";
            settings.Save(appSettingsPath);
            ApplyVolume();
        };
        commonTabPanel.Controls.Add(volumeLabel);
        commonTabPanel.Controls.Add(volumeBar);

        var volRow = new FlowLayoutPanel { Width = 276, Height = 34, WrapContents = false, Margin = new Padding(0, 0, 0, 8) };
        foreach (var b in new[] { volDown, volUp })
        {
            StyleSecondaryButton(b);
            b.Margin = new Padding(0, 0, 6, 0);
        }
        volDown.Click += (_, _) => engine.SendControl(new ControlCommand("vol-down"));
        volUp.Click += (_, _) => engine.SendControl(new ControlCommand("vol-up"));
        volRow.Controls.AddRange([volDown, volUp]);
        commonTabPanel.Controls.Add(volRow);

        qualityBox.Items.AddRange(new object[] { "画质：流畅省电 (2 Mbps)", "画质：均衡高清 (4 Mbps)", "画质：超清高码 (6.5 Mbps)", "画质：极清原画 (10 Mbps)" });
        qualityBox.SelectedIndex = settings.Bitrate <= 2_500_000 ? 0 : settings.Bitrate < 5_500_000 ? 1 : settings.Bitrate < 8_500_000 ? 2 : 3;
        qualityBox.Margin = new Padding(0, 0, 0, 6);
        qualityBox.SelectedIndexChanged += (_, _) =>
        {
            settings.Bitrate = qualityBox.SelectedIndex switch { 0 => 2_000_000, 2 => 6_500_000, 3 => 10_000_000, _ => 4_000_000 };
            settings.Save(appSettingsPath);
            abr.SetCeiling(settings.Bitrate);
            engine.SendControl(new ControlCommand("bitrate", Bitrate: settings.Bitrate));
        };
        commonTabPanel.Controls.Add(qualityBox);

        // 3B. More Tab (Infrequent / auxiliary tools cleanly organized)
        moreTabPanel.Controls.Add(MakeSectionHeader("文字与文件传输"));
        textInput.Margin = new Padding(0, 0, 0, 6);
        textInput.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; SendInputText(textInput.Text); } };
        moreTabPanel.Controls.Add(textInput);

        var textActions = new FlowLayoutPanel { Width = 276, Height = 36, WrapContents = false, Margin = new Padding(0, 0, 0, 2) };
        foreach (var b in new[] { sendTextButton, pasteClipboardButton, sendFileButton })
        {
            StyleSecondaryButton(b);
            b.Margin = new Padding(0, 0, 5, 0);
        }
        sendTextButton.Click += (_, _) => SendInputText(textInput.Text);
        pasteClipboardButton.Click += (_, _) => SendClipboardText();
        sendFileButton.Click += (_, _) => ChooseAndSendFilesToPhone();
        textActions.Controls.AddRange([sendTextButton, pasteClipboardButton, sendFileButton]);
        moreTabPanel.Controls.Add(textActions);
        moreTabPanel.Controls.Add(new Label { Text = "提示：也可直接拖拽文件进窗口传到手机", Width = 272, Height = 20, Font = new Font("Microsoft YaHei UI", 8.5f), ForeColor = Color.FromArgb(100, 116, 139), Margin = new Padding(0, 0, 0, 10) });

        moreTabPanel.Controls.Add(MakeSectionHeader("抖音辅助工具"));
        var douyinRow = new FlowLayoutPanel { Width = 276, Height = 38, WrapContents = false, Margin = new Padding(0, 0, 0, 10) };
        foreach (var b in new[] { historyButton, batchSaveButton })
        {
            StyleSecondaryButton(b);
            b.Margin = new Padding(0, 0, 6, 0);
        }
        historyButton.Click += (_, _) => SettingsDialogs.ShowHistory(this, saveHistory);
        batchSaveButton.Click += (_, _) => _ = RunUiAsync(BatchSaveFromDialogAsync, "批量下载");
        douyinRow.Controls.AddRange([historyButton, batchSaveButton]);
        moreTabPanel.Controls.Add(douyinRow);

        moreTabPanel.Controls.Add(MakeSectionHeader("连接与维护"));
        foreach (var b in new[] { usbMoreButton, reconnectMoreButton, apkMoreButton })
        {
            StyleSecondaryButton(b);
            b.Margin = new Padding(0, 0, 0, 6);
        }
        usbMoreButton.Click += (_, _) => _ = RunUiAsync(ToggleUsbModeAsync, "USB 极速通道");
        reconnectMoreButton.Click += (_, _) => ReconnectPlayer();
        apkMoreButton.Click += (_, _) => Process.Start(new ProcessStartInfo("explorer.exe", AppContext.BaseDirectory) { UseShellExecute = true });
        moreTabPanel.Controls.AddRange([usbMoreButton, reconnectMoreButton, apkMoreButton]);

        body.Controls.AddRange([connectCard, liveStatusCard, tabBar, commonTabPanel, moreTabPanel]);
        left.Controls.Add(body);
        left.Controls.Add(header);
        left.Controls.Add(footer);
    }

    private void BuildTopSaveBar()
    {
        saveBar.Paint += (_, e) =>
        {
            using var pen = new Pen(Color.FromArgb(226, 232, 240));
            e.Graphics.DrawLine(pen, 0, saveBar.Height - 1, saveBar.Width, saveBar.Height - 1);
        };

        foreach (var b in new[] { smartSave, pauseBrowseButton, nextVideoButton, queueBadgeButton, openSaved, fullScreenButton, quickToggle, quickKeyButton, savePathChip, chooseSave })
        {
            b.Dock = DockStyle.Fill;
            b.Height = 32;
            b.Margin = new Padding(0, 3, 6, 3);
            StyleSecondaryButton(b);
        }
        foreach (var b in new[] { retryFailedButton, openLastSavedButton })
        {
            b.Dock = DockStyle.Fill;
            b.Margin = new Padding(6, 1, 0, 1);
            StyleSecondaryButton(b);
            b.Font = new Font("Microsoft YaHei UI", 8.5f);
        }
        retryFailedButton.ForeColor = Color.FromArgb(180, 83, 9);
        retryFailedButton.FlatAppearance.BorderColor = Color.FromArgb(251, 191, 36);
        retryFailedButton.BackColor = Color.FromArgb(255, 251, 235);

        smartSave.BackColor = Color.FromArgb(37, 99, 235);
        smartSave.ForeColor = Color.White;
        smartSave.FlatAppearance.BorderColor = smartSave.BackColor;
        smartSave.FlatAppearance.MouseOverBackColor = Color.FromArgb(29, 78, 216);
        smartSave.EnabledChanged += (_, _) => UpdatePrimarySaveButtonVisual();
        UpdatePrimarySaveButtonVisual();

        fullScreenButton.Margin = new Padding(0, 3, 0, 3);
        chooseSave.Margin = new Padding(0, 3, 0, 3);
        savePathChip.Margin = new Padding(6, 3, 4, 3);
        savePathChip.ForeColor = Color.FromArgb(71, 85, 105);
        savePathChip.Font = new Font("Microsoft YaHei UI", 8.5f);

        // Wire Row 1 events
        smartSave.Click += (_, _) => _ = RunUiAsync(async () =>
        {
            if (engine.Recording.Active) { await StopAndAdvanceAsync(); return; }
            captureTask = SmartSaveAsync();
            await captureTask;
        }, "智能保存");
        pauseBrowseButton.Click += (_, _) => { if (quickMode && engine.CanControl) engine.SendControl(new ControlCommand("browse-toggle-pause")); };
        nextVideoButton.Click += (_, _) => { if (engine.CanControl) engine.SendControl(new ControlCommand("next")); };
        queueBadgeButton.Click += (_, _) => SettingsDialogs.ShowSaveQueue(this, saveQueue);
        openSaved.Click += (_, _) => OpenSaveFolder();
        fullScreenButton.Click += (_, _) => ToggleFullScreen();
        exitFullScreen.Click += (_, _) => ToggleFullScreen();

        hints.SetToolTip(smartSave, "一键秒采当前抖音视频/图集并入队后台下载；遇到直播自动清屏录屏。");
        hints.SetToolTip(pauseBrowseButton, "暂停或继续自动划走倒计时。");
        hints.SetToolTip(nextVideoButton, "立刻划到下一条抖音作品。");
        hints.SetToolTip(queueBadgeButton, "点击查看后台下载队列进度、重试失败项或打开已保存文件。");

        // Row 1: Primary Actions + Queue Pill
        var row1 = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 7, RowCount = 1, Margin = Padding.Empty };
        row1.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 114));
        row1.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 82));
        row1.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 92));
        row1.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 186));
        row1.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        row1.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 108));
        row1.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 78));
        row1.Controls.Add(smartSave, 0, 0);
        row1.Controls.Add(pauseBrowseButton, 1, 0);
        row1.Controls.Add(nextVideoButton, 2, 0);
        row1.Controls.Add(queueBadgeButton, 3, 0);
        row1.Controls.Add(openSaved, 5, 0);
        row1.Controls.Add(fullScreenButton, 6, 0);

        // Row 2: Quick Browse Rhythm + Duration Selector + Compact Save Path
        quickToggle.Click += (_, _) => SetQuickMode(!quickMode);
        quickKeyButton.Click += (_, _) => ChooseQuickKey();
        PopulateBrowseIntervalBox();
        browseIntervalBox.Margin = new Padding(0, 5, 8, 3);
        browseIntervalBox.SelectedIndexChanged += (_, _) =>
        {
            if (updatingBrowseBox) return;
            var text = browseIntervalBox.Text.Replace("秒", "").Trim();
            if (int.TryParse(text, out var sec) && sec is >= 3 and <= 120)
            {
                settings.BrowseSeconds = sec;
                settings.Save(appSettingsPath);
                if (!quickMode) quickStatus.Text = $"开启后按 {GlobalHotkey.Describe(quickKey)} 秒采入队，{sec}秒未保存自动划走。";
                if (engine.CanControl) engine.SendControl(new ControlCommand("browse-config", Seconds: sec));
            }
        };
        savePathChip.Click += (_, _) => OpenSaveFolder();
        chooseSave.Click += (_, _) => ChooseSaveDirectory();

        var row2 = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 6, RowCount = 1, Margin = Padding.Empty };
        row2.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 120));
        row2.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 102));
        row2.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 82));
        row2.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        row2.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 174));
        row2.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 42));
        row2.Controls.Add(quickToggle, 0, 0);
        row2.Controls.Add(quickKeyButton, 1, 0);
        row2.Controls.Add(browseIntervalBox, 2, 0);
        row2.Controls.Add(quickStatus, 3, 0);
        row2.Controls.Add(savePathChip, 4, 0);
        row2.Controls.Add(chooseSave, 5, 0);

        // Row 3: Live Progress Bar + Status Text + Quick Retry / Open Last
        retryFailedButton.Click += (_, _) =>
        {
            var count = saveQueue.RetryFailed();
            if (count > 0) saveStatus.Text = $"已重新排队重试 {count} 条失败作品…";
        };
        openLastSavedButton.Click += (_, _) =>
        {
            if (!string.IsNullOrEmpty(lastSavedFile) && File.Exists(lastSavedFile))
                Process.Start(new ProcessStartInfo(lastSavedFile) { UseShellExecute = true });
            else
                OpenSaveFolder();
        };

        var row3 = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4, RowCount = 1, Margin = Padding.Empty };
        row3.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        row3.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        row3.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        row3.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        row3.Controls.Add(saveProgress, 0, 0);
        row3.Controls.Add(saveStatus, 1, 0);
        row3.Controls.Add(retryFailedButton, 2, 0);
        row3.Controls.Add(openLastSavedButton, 3, 0);

        saveBar.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
        saveBar.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
        saveBar.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
        saveBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        saveBar.Controls.Add(row1, 0, 0);
        saveBar.Controls.Add(row2, 0, 1);
        saveBar.Controls.Add(row3, 0, 2);

        foreach (var control in new Control[] { saveStatus, quickStatus })
        {
            hints.SetToolTip(control, control.Text);
            control.TextChanged += (_, _) => hints.SetToolTip(control, control.Text);
        }
    }

    private void BuildViewerArea()
    {
        var viewer = new Panel { Dock = DockStyle.Fill, BackColor = Color.Black };
        player.DefaultBackgroundColor = Color.Black;
        viewer.Controls.Add(player);
        viewer.Controls.Add(placeholder);
        placeholder.BringToFront();

        player.KeyDown += (_, e) =>
        {
            if (fullScreen && e.KeyCode == Keys.Escape)
            {
                e.SuppressKeyPress = true;
                BeginInvoke(new Action(() => { if (fullScreen) ToggleFullScreen(); }));
            }
        };

        void TriggerSmartSave() => _ = RunUiAsync(async () =>
        {
            if (engine.Recording.Active) { await StopAndAdvanceAsync(); return; }
            captureTask = SmartSaveAsync();
            await captureTask;
        }, "智能保存");

        // Fullscreen floating auto-hide bar
        foreach (var b in new[] { fullScreenFillButton, exitFullScreen })
        {
            b.FlatStyle = FlatStyle.Flat;
            b.BackColor = Color.FromArgb(30, 41, 59);
            b.ForeColor = Color.White;
            b.FlatAppearance.BorderColor = Color.FromArgb(71, 85, 105);
            b.Font = new Font("Microsoft YaHei UI", 8.5f);
            b.UseVisualStyleBackColor = false;
        }
        fullScreenSmartSave.FlatStyle = FlatStyle.Flat;
        fullScreenSmartSave.Font = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Bold);
        fullScreenSmartSave.UseVisualStyleBackColor = false;
        fullScreenSmartSave.Click += (_, _) => TriggerSmartSave();
        fullScreenFillButton.Click += (_, _) => SetFillViewport(!fillViewport);
        var fsHint = new Label { Text = "  鼠标移至顶部唤出操作栏 · 按 Esc 退出全屏", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, ForeColor = Color.FromArgb(148, 163, 184), Font = new Font("Microsoft YaHei UI", 8.5f) };
        fullScreenBar.Controls.Add(fsHint);
        fullScreenBar.Controls.Add(fullScreenSmartSave);
        fullScreenBar.Controls.Add(fullScreenFillButton);
        fullScreenBar.Controls.Add(exitFullScreen);
        fullScreenHideTimer.Tick += (_, _) =>
        {
            fullScreenHideTimer.Stop();
            if (fullScreen && fullScreenBar.Visible && !fullScreenBar.ClientRectangle.Contains(fullScreenBar.PointToClient(Cursor.Position)))
                fullScreenBar.Visible = false;
        };

        // Borderless Mini-window compact bar (keeps Smart Save always handy + draggable)
        foreach (var b in new[] { miniScreenshot, miniFillButton, miniFullScreenButton, miniTopMost, exitMiniButton })
        {
            b.FlatStyle = FlatStyle.Flat;
            b.BackColor = Color.FromArgb(30, 41, 59);
            b.ForeColor = Color.White;
            b.FlatAppearance.BorderColor = Color.FromArgb(51, 65, 85);
            b.Font = new Font("Microsoft YaHei UI", 8.5f);
            b.UseVisualStyleBackColor = false;
        }
        miniSmartSave.FlatStyle = FlatStyle.Flat;
        miniSmartSave.Font = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Bold);
        miniSmartSave.UseVisualStyleBackColor = false;
        miniSmartSave.Click += (_, _) => TriggerSmartSave();
        miniScreenshot.Click += (_, _) => RequestScreenshot();
        miniFillButton.Click += (_, _) => SetFillViewport(!fillViewport);
        miniFullScreenButton.Click += (_, _) => ToggleFullScreen();
        miniTopMost.Click += (_, _) => SetTopMost(!TopMost);
        exitMiniButton.Click += (_, _) => ToggleMiniMode();
        hints.SetToolTip(miniSmartSave, "一键秒采当前抖音视频/图集并后台下载；直播自动录屏。");
        hints.SetToolTip(miniFillButton, "横屏时铺满无黑边，竖屏始终保持完整画面不裁剪。");
        hints.SetToolTip(miniFullScreenButton, "切换到真正无黑边全屏。");
        void StartMiniDrag(object? s, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left && miniMode)
            {
                ReleaseCapture();
                SendMessage(Handle, 0xA1, 0x2, 0);
            }
        }
        miniBar.MouseDown += StartMiniDrag;
        miniDragGrip.MouseDown += StartMiniDrag;
        miniDragGrip.DoubleClick += (_, _) => ToggleFullScreen();

        miniBar.Controls.Add(miniDragGrip);
        miniBar.Controls.Add(miniSmartSave);
        miniBar.Controls.Add(miniScreenshot);
        miniBar.Controls.Add(miniFillButton);
        miniBar.Controls.Add(miniFullScreenButton);
        miniBar.Controls.Add(miniTopMost);
        miniBar.Controls.Add(exitMiniButton);

        foreach (var b in new[] { reorientApplyButton, reorientDismissButton })
        {
            b.FlatStyle = FlatStyle.Flat;
            b.BackColor = Color.FromArgb(37, 99, 235);
            b.ForeColor = Color.White;
            b.FlatAppearance.BorderColor = Color.FromArgb(96, 165, 250);
            b.Font = new Font("Microsoft YaHei UI", 8.5f);
        }
        reorientDismissButton.BackColor = Color.FromArgb(30, 58, 138);
        reorientApplyButton.Click += (_, _) =>
        {
            reorientBar.Visible = false;
            orientMismatchStreak = 0;
            orientMismatchDismissed = false;
            if (engine.SendControl(new ControlCommand("reorient")))
                saveStatus.Text = "正在重适配原生横竖屏高清编码…";
        };
        reorientDismissButton.Click += (_, _) =>
        {
            reorientBar.Visible = false;
            orientMismatchDismissed = true;
        };
        reorientBar.Controls.Add(reorientLabel);
        reorientBar.Controls.Add(reorientApplyButton);
        reorientBar.Controls.Add(reorientDismissButton);

        viewer.Controls.Add(reorientBar); reorientBar.SendToBack();
        viewer.Controls.Add(saveBar); saveBar.SendToBack();
        viewer.Controls.Add(fullScreenBar); fullScreenBar.SendToBack();
        viewer.Controls.Add(miniBar); miniBar.SendToBack();
        Controls.Add(viewer);
        Controls.Add(left);
    }

    private void WireWindowEvents()
    {
        Shown += (_, _) => _ = RunUiAsync(StartAsync, "启动应用");
        Resize += (_, _) =>
        {
            if (WindowState == FormWindowState.Minimized)
            {
                wasMinimized = true;
                if (settings.MinimizeToTray && !closing)
                {
                    tray.Visible = true;
                    Hide();
                }
                return;
            }
            if (!wasMinimized) return;
            wasMinimized = false;
            var latest = engine.LatestPlayback;
            if (engine.Status == "正在投屏" && latest.Stats is { JitterBufferMs: > 250 })
                ReconnectPlayer();
        };

        timer.Tick += async (_, _) =>
        {
            if (polling) return;
            polling = true;
            try
            {
                var wasRecording = engine.Recording.Active;
                await engine.PollAsync();
                status.Text = engine.Status;
                RefreshPair();
                var streaming = engine.Status == "正在投屏";
                if (player.CoreWebView2 is not null)
                {
                    var screen = engine.ScreenSize;
                    if (screen != lastSentScreen && screen.Width > 0 && screen.Height > 0)
                    {
                        lastSentScreen = screen;
                        player.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(new { action = "screen", width = screen.Width, height = screen.Height }));
                    }
                }
                player.Visible = streaming;
                placeholder.Visible = !streaming;

                // Dynamic sidebar: fold QR into sleek live telemetry card while streaming
                if (connectCard.Visible == streaming) connectCard.Visible = !streaming;
                if (liveStatusCard.Visible != streaming) liveStatusCard.Visible = streaming;
                footerResetButton.Text = streaming ? "⏹ 停止投屏" : "刷新二维码";
                footerResetButton.ForeColor = streaming ? Color.FromArgb(185, 28, 28) : Color.FromArgb(38, 50, 65);

                reconnectMiniButton.Enabled = reconnectMoreButton.Enabled = !closing && streaming && player.CoreWebView2 is not null;
                screenshotButton.Enabled = miniScreenshot.Enabled = !closing && streaming && player.CoreWebView2 is not null;
                qualityBox.Enabled = volDown.Enabled = volUp.Enabled = sendFileButton.Enabled = !closing && streaming;
                batchSaveButton.Enabled = !closing && streaming;
                freeRecordButton.Enabled = !closing && streaming && captureCancellation is null && !stoppingRecording;
                freeRecordButton.Text = engine.Recording.Active ? "停止录屏" : "自由录屏";

                UpdateTelemetryStatus(streaming);
                UpdatePlaybackStatus(streaming);

                back.Enabled = home.Enabled = recents.Enabled = notifications.Enabled =
                    textInput.Enabled = sendTextButton.Enabled = pasteClipboardButton.Enabled = engine.CanControl;
                dimPhone.Enabled = engine.CanControl && engine.PhoneDimmed.HasValue;
                dimPhone.Text = engine.PhoneDimmed == true ? "恢复亮度" : "模拟息屏";

                if (!streaming)
                {
                    wasStreaming = false;
                    autoDimApplied = false;
                    bitrateSynced = false;
                    abr.Reset();
                    orientMismatchStreak = 0;
                    orientMismatchDismissed = false;
                    reorientBar.Visible = false;
                }
                else
                {
                    if (!wasStreaming)
                    {
                        wasStreaming = true;
                        streamingStartedAt = DateTimeOffset.UtcNow;
                        // Kick player immediately on transition to streaming so MediaMTX WHEP doesn't wait in 404 retry backoff.
                        if (player.CoreWebView2 is not null && engine.LatestPlayback.Stats is null)
                            player.CoreWebView2.Reload();
                    }
                    // Wait 2s after stream start before pushing bitrate override so Keyframe #1 initializes smoothly.
                    if (!bitrateSynced && DateTimeOffset.UtcNow - streamingStartedAt >= TimeSpan.FromSeconds(2) &&
                        engine.SendControl(new ControlCommand("bitrate", Bitrate: settings.Bitrate)))
                        bitrateSynced = true;
                    if (settings.AutoDimOnConnect && !autoDimApplied && engine.CanControl && engine.PhoneDimmed == false)
                    {
                        autoDimApplied = true;
                        engine.SendControl(new ControlCommand("dim", Enabled: true));
                    }
                    // #2 Adaptive Bitrate (ABR)
                    var (latestStats, statsAt) = engine.LatestPlayback;
                    if (settings.AutoBitrate && latestStats is not null && statsAt > lastAbrSampleAt)
                    {
                        lastAbrSampleAt = statsAt;
                        var nextBps = abr.Observe(latestStats);
                        if (nextBps is int targetBps)
                            engine.SendControl(new ControlCommand("bitrate", Bitrate: targetBps));
                    }
                    // #3 Landscape/Portrait HD reorient prompt
                    var scr = engine.ScreenSize;
                    if (latestStats is not null && scr.Width > 0 && scr.Height > 0 &&
                        latestStats.VideoWidth > 0 && latestStats.VideoHeight > 0 &&
                        latestStats.VideoWidth != latestStats.VideoHeight)
                    {
                        var screenLand = scr.Width > scr.Height;
                        var videoLand = latestStats.VideoWidth > latestStats.VideoHeight;
                        if (screenLand != videoLand)
                        {
                            orientMismatchStreak++;
                            if (orientMismatchStreak >= 2 && !orientMismatchDismissed && !reorientBar.Visible)
                            {
                                reorientLabel.Text = screenLand
                                    ? "检测到手机切为横屏 · 点击一键切换原生横屏高清"
                                    : "检测到手机切回竖屏 · 点击一键切换原生竖屏高清";
                                reorientBar.Visible = true;
                            }
                        }
                        else
                        {
                            orientMismatchStreak = 0;
                            orientMismatchDismissed = false;
                            if (reorientBar.Visible) reorientBar.Visible = false;
                        }
                    }
                    // #5 Clipboard auto-watch for Douyin links
                    if (settings.WatchClipboardLinks)
                    {
                        try
                        {
                            if (Clipboard.ContainsText())
                            {
                                var clipText = Clipboard.GetText().Trim();
                                if (clipText.Length > 10 && clipText != lastWatchedClipboard)
                                {
                                    lastWatchedClipboard = clipText;
                                    if (DouyinDownload.TryShareUri(clipText, out _))
                                    {
                                        var (enqueued, msg) = saveQueue.Enqueue(clipText);
                                        saveStatus.Text = enqueued ? "剪贴板发现抖音链接，已自动加入后台队列。" : msg;
                                        UpdateQueueUi();
                                    }
                                }
                            }
                        }
                        catch { }
                    }
                }

                if (quickMode && (!engine.CanControl || DateTimeOffset.UtcNow - quickEnabledAt > TimeSpan.FromSeconds(4) && engine.Browser.State == "off"))
                    SetQuickMode(false);
                quickToggle.Enabled = !closing && engine.CanControl && engine.Browser.Supported;
                pauseBrowseButton.Enabled = !closing && quickMode && engine.CanControl;
                pauseBrowseButton.Text = engine.Browser.State is "paused" or "blocked" ? "▶ 继续" : "⏸ 暂停";
                nextVideoButton.Enabled = !closing && engine.CanControl;

                if (quickMode) quickStatus.Text = engine.Recording.Active
                    ? "● 直播录屏中，再按快捷键立刻停止并划走。"
                    : engine.Browser.State switch
                    {
                        "running" => $"{(engine.Browser.Kind == "live" ? "直播" : engine.Browser.Kind == "images" ? "图集" : "视频")} · {engine.Browser.Remaining}秒后自动划走",
                        "paused" => "已暂停倒计时（点“继续”或手动划走恢复）。",
                        "next" => "正在切下一条…",
                        "blocked" => "划动受阻已暂停，请回推荐页后点继续。",
                        _ => "等待抖音推荐流；其他页面自动暂停。"
                    };

                sound.Enabled = engine.HasAudio;
                controlStatus.Text = engine.CanControl ? "· 反控就绪" : "· 未开无障碍";
                controlStatus.ForeColor = engine.CanControl ? Color.FromArgb(22, 101, 52) : Color.FromArgb(180, 83, 9);
                UpdateSaveButtons();

                if (engine.Recording.Active)
                {
                    var elapsed = DateTimeOffset.UtcNow - engine.Recording.StartedAt;
                    var limitHint = settings.MaxRecordingMinutes > 0 ? $" / 上限 {settings.MaxRecordingMinutes}分" : "";
                    saveStatus.Text = $"● 录屏中 {elapsed:mm\\:ss}{limitHint} · {(engine.HasAudio ? "画面+声音" : "仅画面")}，再点红色按钮或按快捷键停止。";
                    if (settings.MaxRecordingMinutes > 0 && elapsed >= TimeSpan.FromMinutes(settings.MaxRecordingMinutes) && !stoppingRecording)
                    {
                        _ = RunUiAsync(async () =>
                        {
                            await StopAndAdvanceAsync();
                            saveStatus.Text = $"已达 {settings.MaxRecordingMinutes} 分钟定时上限，录屏已停止并在后台保存。";
                        }, "定时停止录屏");
                    }
                }
                else if (wasRecording)
                {
                    savedDirectory = engine.Recording.DirectoryPath;
                    saveStatus.Text = engine.Recording.Error == "" ? "投屏已断开，录屏已结束并保存在原目录。" : engine.Recording.Error;
                }
            }
            catch (Exception error) { ReceiverEngine.Log($"[UI:Poll] {error.GetType().Name}: {error.Message}"); }
            finally { polling = false; }
        };

        FormClosing += async (_, e) =>
        {
            if (closing) return;
            e.Cancel = true; closing = true; timer.Stop();
            captureCancellation?.Cancel();
            saveQueue.CancelAllPending();
            SetQuickMode(false);
            if (captureTask is not null)
            {
                try { await captureTask; }
                catch (Exception error) { ReceiverEngine.Log($"[UI:CloseCapture] {error.GetType().Name}: {error.Message}"); }
            }
            try { if (engine.Recording.Active) await StopRecordingAsync(); }
            catch (Exception error) { MessageBox.Show("录屏将保留在原目录：" + error.Message, "结束录屏"); }
            BeginInvoke(new Action(Close));
        };

        FormClosed += (_, _) =>
        {
            if (usbMode) _ = UsbTunnel.DisableAsync();
            fullScreenHideTimer.Stop(); fullScreenHideTimer.Dispose();
            tray.Visible = false; tray.Dispose();
            hints.Dispose(); hotkey.Dispose(); nextHotkey.Dispose(); pauseHotkey.Dispose(); bossHotkey.Dispose();
            saveQueue.Dispose(); player.Dispose(); engine.Dispose(); downloader.Dispose();
        };
    }

    private static Label MakeSectionHeader(string text) => new()
    {
        Text = text,
        AutoSize = true,
        Font = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Bold),
        ForeColor = Color.FromArgb(100, 116, 139),
        Margin = new Padding(0, 2, 0, 4)
    };

    private static void DrawCardBorder(object? sender, PaintEventArgs e)
    {
        if (sender is not Control c) return;
        using var pen = new Pen(Color.FromArgb(226, 232, 240));
        e.Graphics.DrawRectangle(pen, 0, 0, c.Width - 1, c.Height - 1);
    }

    private static void StyleSecondaryButton(Button b)
    {
        b.FlatStyle = FlatStyle.Flat;
        b.FlatAppearance.BorderColor = Color.FromArgb(207, 216, 227);
        b.BackColor = Color.White;
        b.ForeColor = Color.FromArgb(38, 50, 65);
        b.UseVisualStyleBackColor = false;
        b.FlatAppearance.MouseOverBackColor = Color.FromArgb(239, 246, 255);
    }

    private static void StyleTabButton(Button b, bool active)
    {
        b.FlatStyle = FlatStyle.Flat;
        b.UseVisualStyleBackColor = false;
        b.Font = new Font("Microsoft YaHei UI", 9.5f, active ? FontStyle.Bold : FontStyle.Regular);
        b.BackColor = active ? Color.FromArgb(37, 99, 235) : Color.White;
        b.ForeColor = active ? Color.White : Color.FromArgb(71, 85, 105);
        b.FlatAppearance.BorderColor = active ? Color.FromArgb(37, 99, 235) : Color.FromArgb(207, 216, 227);
        b.FlatAppearance.MouseOverBackColor = active ? Color.FromArgb(29, 78, 216) : Color.FromArgb(239, 246, 255);
    }

    private void SwitchSidebarTab(int tab)
    {
        activeSidebarTab = tab;
        commonTabPanel.Visible = tab == 0;
        moreTabPanel.Visible = tab == 1;
        StyleTabButton(tabCommonButton, tab == 0);
        StyleTabButton(tabMoreButton, tab == 1);
    }

    private void PopulateBrowseIntervalBox()
    {
        updatingBrowseBox = true;
        browseIntervalBox.Items.Clear();
        var values = BrowsePresets.ToList();
        if (!values.Contains(settings.BrowseSeconds)) { values.Add(settings.BrowseSeconds); values.Sort(); }
        foreach (var sec in values) browseIntervalBox.Items.Add($"{sec}秒");
        browseIntervalBox.SelectedItem = $"{settings.BrowseSeconds}秒";
        updatingBrowseBox = false;
    }

    private void UpdateSavePathChip()
    {
        var leaf = Path.GetFileName(saveRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        if (string.IsNullOrEmpty(leaf)) leaf = saveRoot;
        savePathChip.Text = $"📁 …\\{leaf}";
        hints.SetToolTip(savePathChip, $"保存位置：{saveRoot}\n（点击打开文件夹）");
    }

    private void OpenSaveFolder()
    {
        var directory = savedDirectory == "" ? saveRoot : savedDirectory;
        Directory.CreateDirectory(directory);
        Process.Start(new ProcessStartInfo("explorer.exe", directory) { UseShellExecute = true });
    }

    private void UpdatePrimarySaveButtonVisual()
    {
        if (engine.Recording.Active)
        {
            smartSave.Text = "⏹ 停止录屏";
            miniSmartSave.Text = "⏹ 停录";
            fullScreenSmartSave.Text = "⏹ 停止录屏";
            foreach (var b in new[] { smartSave, miniSmartSave, fullScreenSmartSave })
            {
                b.BackColor = Color.FromArgb(220, 38, 38);
                b.FlatAppearance.BorderColor = b.BackColor;
                b.FlatAppearance.MouseOverBackColor = Color.FromArgb(185, 28, 28);
                b.ForeColor = Color.White;
            }
            return;
        }
        smartSave.Text = captureCancellation is not null ? "采集中…" : "★ 智能保存";
        miniSmartSave.Text = captureCancellation is not null ? "采集中" : "★ 智能保存";
        fullScreenSmartSave.Text = smartSave.Text;
        foreach (var b in new[] { smartSave, miniSmartSave, fullScreenSmartSave })
        {
            if (b.Enabled)
            {
                b.BackColor = Color.FromArgb(37, 99, 235);
                b.FlatAppearance.BorderColor = b.BackColor;
                b.FlatAppearance.MouseOverBackColor = Color.FromArgb(29, 78, 216);
                b.ForeColor = Color.White;
            }
            else
            {
                b.BackColor = b == smartSave ? Color.FromArgb(226, 232, 240) : Color.FromArgb(30, 41, 59);
                b.FlatAppearance.BorderColor = b == smartSave ? Color.FromArgb(207, 216, 227) : Color.FromArgb(51, 65, 85);
                b.ForeColor = Color.FromArgb(100, 116, 139);
            }
        }
    }

    private void UpdateQueueUi()
    {
        var s = saveQueue.Summary();
        var pending = s.Active + s.Queued;
        if (s.Failed > 0)
        {
            queueBadgeButton.Text = pending > 0
                ? $"⚠ 下载 {s.Active} · 失败 {s.Failed}"
                : $"⚠ 失败 {s.Failed} · 已存 {s.Completed}";
            queueBadgeButton.BackColor = Color.FromArgb(255, 251, 235);
            queueBadgeButton.ForeColor = Color.FromArgb(180, 83, 9);
            queueBadgeButton.FlatAppearance.BorderColor = Color.FromArgb(251, 191, 36);
        }
        else if (pending > 0)
        {
            queueBadgeButton.Text = s.Queued > 0
                ? $"⬇ 下载 {s.Active} · 排 {s.Queued} · 存 {s.Completed}"
                : $"⬇ 下载中 {s.Active} · 已存 {s.Completed}";
            queueBadgeButton.BackColor = Color.FromArgb(239, 246, 255);
            queueBadgeButton.ForeColor = Color.FromArgb(29, 78, 216);
            queueBadgeButton.FlatAppearance.BorderColor = Color.FromArgb(147, 197, 253);
        }
        else if (s.Completed > 0 || s.Skipped > 0)
        {
            queueBadgeButton.Text = s.Skipped > 0
                ? $"✓ 已存 {s.Completed} · 跳过 {s.Skipped}"
                : $"✓ 队列空闲 · 已存 {s.Completed}";
            queueBadgeButton.BackColor = Color.FromArgb(240, 253, 244);
            queueBadgeButton.ForeColor = Color.FromArgb(22, 101, 52);
            queueBadgeButton.FlatAppearance.BorderColor = Color.FromArgb(134, 239, 172);
        }
        else
        {
            queueBadgeButton.Text = "⬇ 队列：空闲";
            queueBadgeButton.BackColor = Color.White;
            queueBadgeButton.ForeColor = Color.FromArgb(38, 50, 65);
            queueBadgeButton.FlatAppearance.BorderColor = Color.FromArgb(207, 216, 227);
        }

        if (s.Active > 0 && !engine.Recording.Active)
        {
            saveProgress.Visible = true;
            saveProgress.Value = Math.Clamp(s.CurrentPercent, 0, 100);
            var extra = s.Queued > 0 ? $"（另有 {s.Queued} 条排队）" : "";
            saveStatus.Text = $"{s.CurrentText}{extra}";
        }
        else
        {
            saveProgress.Visible = false;
            if (!engine.Recording.Active && captureCancellation is null && !stoppingRecording && s.Completed > 0 && string.IsNullOrEmpty(s.CurrentText))
                saveStatus.Text = $"后台队列已完成（本次已存 {s.Completed} 条{(s.Skipped > 0 ? $"，跳过重复 {s.Skipped} 条" : "")}）。";
        }

        retryFailedButton.Visible = s.Failed > 0;
        if (s.Failed > 0) retryFailedButton.Text = $"重试失败({s.Failed})";
        var hasLast = (!string.IsNullOrEmpty(lastSavedFile) && File.Exists(lastSavedFile)) ||
                      (!string.IsNullOrEmpty(s.LastSavedFile) && File.Exists(s.LastSavedFile));
        if (!string.IsNullOrEmpty(s.LastSavedFile) && File.Exists(s.LastSavedFile)) lastSavedFile = s.LastSavedFile;
        openLastSavedButton.Visible = hasLast;
    }

    private void SetTopMost(bool value)
    {
        TopMost = value;
        topMostButton.Text = value ? "置顶：开" : "置顶：关";
        miniTopMost.Text = value ? "置顶" : "不置顶";
        miniTopMost.BackColor = value ? Color.FromArgb(37, 99, 235) : Color.FromArgb(30, 41, 59);
    }

    private void SetFillViewport(bool fill)
    {
        fillViewport = fill;
        miniFillButton.Text = fill ? "铺满" : "完整";
        miniFillButton.BackColor = fill ? Color.FromArgb(37, 99, 235) : Color.FromArgb(30, 41, 59);
        fullScreenFillButton.Text = fill ? "画面：铺满" : "画面：完整";
        ApplyFillMode();
    }

    private void ApplyFillMode()
    {
        if (player.CoreWebView2 is null) return;
        player.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(new { action = "fillMode", fill = fillViewport }));
    }

    protected override void WndProc(ref Message m)
    {
        // Enable smooth border resizing when borderless mini-window is active.
        const int WM_NCHITTEST = 0x84;
        if (m.Msg == WM_NCHITTEST && miniMode && !fullScreen)
        {
            var pt = PointToClient(new Point((int)(m.LParam.ToInt64() & 0xFFFF), (int)((m.LParam.ToInt64() >> 16) & 0xFFFF)));
            const int grip = 7;
            bool leftEdge = pt.X <= grip, rightEdge = pt.X >= ClientSize.Width - grip;
            bool topEdge = pt.Y <= grip, bottomEdge = pt.Y >= ClientSize.Height - grip;
            if (leftEdge && topEdge) { m.Result = (IntPtr)13; return; }
            if (rightEdge && topEdge) { m.Result = (IntPtr)14; return; }
            if (leftEdge && bottomEdge) { m.Result = (IntPtr)16; return; }
            if (rightEdge && bottomEdge) { m.Result = (IntPtr)17; return; }
            if (leftEdge) { m.Result = (IntPtr)10; return; }
            if (rightEdge) { m.Result = (IntPtr)11; return; }
            if (topEdge) { m.Result = (IntPtr)12; return; }
            if (bottomEdge) { m.Result = (IntPtr)15; return; }
        }
        base.WndProc(ref m);
    }

    private void ToggleMiniMode()
    {
        if (fullScreen) ToggleFullScreen();
        SuspendLayout();
        if (!miniMode)
        {
            windowState = WindowState;
            windowBounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
            windowMinimumSize = MinimumSize;
            savedTopMost = TopMost;
            MinimumSize = new Size(320, 220);
            miniMode = true;
            left.Visible = saveBar.Visible = fullScreenBar.Visible = false;
            miniBar.Visible = true;
            WindowState = FormWindowState.Normal;
            FormBorderStyle = FormBorderStyle.None;
            BackColor = Color.Black;
            var work = Screen.FromControl(this).WorkingArea;
            var scr = engine.ScreenSize;
            int w, h;
            if (scr.Width > 0 && scr.Height > 0)
            {
                if (scr.Width > scr.Height)
                {
                    w = Math.Min(720, (int)(work.Width * 0.45));
                    h = Math.Clamp((int)Math.Round(w * (double)scr.Height / scr.Width) + miniBar.Height, 240, (int)(work.Height * 0.65));
                }
                else
                {
                    var maxH = Math.Min(820, (int)(work.Height * 0.82));
                    var videoH = maxH - miniBar.Height;
                    w = Math.Clamp((int)Math.Round(videoH * (double)scr.Width / scr.Height), 340, 440);
                    h = Math.Min(maxH, (int)Math.Round(w * (double)scr.Height / scr.Width) + miniBar.Height);
                }
            }
            else { w = 360; h = 760; }
            Bounds = new Rectangle(work.Right - w - 16, work.Bottom - h - 16, w, h);
            SetTopMost(true);
            SetFillViewport(true);
        }
        else
        {
            miniMode = false;
            miniBar.Visible = false;
            left.Visible = saveBar.Visible = true;
            FormBorderStyle = FormBorderStyle.Sizable;
            BackColor = SystemColors.Control;
            MinimumSize = windowMinimumSize;
            Bounds = windowBounds;
            WindowState = windowState;
            SetTopMost(savedTopMost);
            SetFillViewport(false);
        }
        ResumeLayout(true);
        player.Parent!.PerformLayout();
    }

    private void ToggleFullScreen()
    {
        if (miniMode) ToggleMiniMode();
        SuspendLayout();
        if (!fullScreen)
        {
            var screen = Screen.FromControl(this).Bounds;
            windowState = WindowState; windowBounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
            windowMinimumSize = MinimumSize; MinimumSize = Size.Empty;
            savedTopMost = TopMost;
            fullScreen = true;
            left.Visible = saveBar.Visible = miniBar.Visible = false;
            WindowState = FormWindowState.Normal;
            FormBorderStyle = FormBorderStyle.None;
            BackColor = Color.Black;
            TopMost = true;
            Bounds = screen;
            // True edge-to-edge fullscreen: fill viewport with zero black corners, auto-hide top bar after brief hint.
            SetFillViewport(true);
            fullScreenBar.Visible = true;
            fullScreenHideTimer.Stop();
            fullScreenHideTimer.Interval = 2200;
            fullScreenHideTimer.Start();
        }
        else
        {
            fullScreenHideTimer.Stop();
            fullScreen = false;
            fullScreenBar.Visible = false;
            left.Visible = saveBar.Visible = true;
            FormBorderStyle = FormBorderStyle.Sizable;
            BackColor = SystemColors.Control;
            MinimumSize = windowMinimumSize;
            TopMost = savedTopMost;
            Bounds = windowBounds;
            WindowState = windowState;
            SetFillViewport(false);
        }
        ResumeLayout(true);
        player.Parent!.PerformLayout();
    }

    protected override bool ProcessCmdKey(ref Message message, Keys keyData)
    {
        if (fullScreen && keyData == Keys.Escape) { ToggleFullScreen(); return true; }
        if (keyData == (Keys.Control | Keys.S) && !textInput.Focused && engine.Status == "正在投屏")
        {
            _ = RunUiAsync(async () =>
            {
                if (engine.Recording.Active) await StopAndAdvanceAsync();
                else { captureTask = SmartSaveAsync(true); await captureTask; }
            }, "快捷键保存");
            return true;
        }
        if (keyData == (Keys.Control | Keys.V) && !textInput.Focused && engine.CanControl)
        {
            SendClipboardText();
            return true;
        }
        if (!textInput.Focused && engine.CanControl && HandleKeyboardNav(keyData)) return true;
        return base.ProcessCmdKey(ref message, keyData);
    }

    private bool HandleKeyboardNav(Keys keyData)
    {
        switch (keyData)
        {
            case Keys.Down:
            case Keys.PageDown:
                return engine.SendControl(new ControlCommand("scroll", X: 0.5, Y: 0.5, Dy: 1));
            case Keys.Up:
            case Keys.PageUp:
                return engine.SendControl(new ControlCommand("scroll", X: 0.5, Y: 0.5, Dy: -1));
            case Keys.Space:
                return TapCenter();
            case Keys.Escape when !fullScreen:
                return engine.SendControl(new ControlCommand("back"));
            case Keys.Home:
                return engine.SendControl(new ControlCommand("home"));
            case Keys.Oemplus:
            case Keys.Add:
                return engine.SendControl(new ControlCommand("vol-up"));
            case Keys.OemMinus:
            case Keys.Subtract:
                return engine.SendControl(new ControlCommand("vol-down"));
            default:
                return false;
        }
    }

    private bool TapCenter()
    {
        var id = Environment.TickCount64 & 0x7FFF_FFFFL;
        if (id <= 0) id = 1;
        return engine.SendControl(new ControlCommand("down", X: 0.5, Y: 0.5, TouchId: id)) &&
               engine.SendControl(new ControlCommand("up", X: 0.5, Y: 0.5, TouchId: id));
    }

    private void UpdateSaveButtons()
    {
        var canSave = !closing && !stoppingRecording && (engine.Recording.Active || (captureCancellation is null && engine.Status == "正在投屏"));
        smartSave.Enabled = miniSmartSave.Enabled = fullScreenSmartSave.Enabled = canSave;
        chooseSave.Enabled = !closing && !engine.Recording.Active;
        quickKeyButton.Enabled = !closing && !engine.Recording.Active && !stoppingRecording;
        UpdatePrimarySaveButtonVisual();
        engine.ReportSaveStatus(saveStatus.Text, captureCancellation is not null || stoppingRecording || saveQueue.Summary().Active > 0);
    }

    private void ChooseSaveDirectory()
    {
        if (engine.Recording.Active) return;
        using var dialog = new FolderBrowserDialog { Description = "选择视频、图集和直播录屏的保存文件夹", UseDescriptionForTitle = true, SelectedPath = saveRoot };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            var directory = dialog.SelectedPath;
            if (directory.Contains('%')) throw new IOException("直播录屏暂不支持含 % 字符的保存路径，请选择其他文件夹。");
            Directory.CreateDirectory(directory);
            var probe = Path.Combine(directory, ".lanmirror-write-" + Guid.NewGuid().ToString("N"));
            using (File.Create(probe)) { }
            File.Delete(probe);
            Directory.CreateDirectory(Path.GetDirectoryName(saveSettings)!);
            File.WriteAllText(saveSettings, directory);
            saveRoot = directory; savedDirectory = "";
            UpdateSavePathChip();
            saveStatus.Text = "保存位置已更新，后续下载和录屏将使用此文件夹。";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        { MessageBox.Show("无法使用此保存文件夹：" + e.Message, "保存位置未修改"); }
    }

    private async Task SmartSaveAsync(bool shortcut = false)
    {
        if (captureCancellation is not null || engine.Recording.Active) return;
        using var cancellation = new CancellationTokenSource();
        captureCancellation = cancellation;
        UpdateSaveButtons();
        if (quickMode) engine.SendControl(new ControlCommand("browse-pause", Enabled: true));
        var advanced = false;
        try
        {
            saveStatus.Text = "正在秒采当前抖音作品链接…";
            ContentInspection result;
            try { result = await engine.CaptureContentAsync(cancellation.Token); }
            catch (Exception e) when (e is IOException or TimeoutException) { result = new("", Error: e.Message); }
            cancellation.Token.ThrowIfCancellationRequested();

            if (result.Kind == "live")
            {
                if (result.Error != "") throw new IOException(result.Error);
                await engine.StartRecordingAsync(GetSaveTargetDirectory("直播"), settings.RecordSegmentMinutes, "直播");
                savedDirectory = engine.Recording.DirectoryPath;
                advanced = true; // Stay in live room while recording
                return;
            }

            var share = result.ShareText;
            if (string.IsNullOrWhiteSpace(share))
            {
                if (shortcut) throw new IOException(result.Error == "" ? "未取得作品链接，请在抖音作品页面重试。" : result.Error);
                share = AskShareLink(result.Error) ?? "";
                if (string.IsNullOrWhiteSpace(share)) { saveStatus.Text = "已取消智能保存。"; return; }
                var link = DouyinDownload.ShareUri(share);
                if (link.Host == "live.douyin.com" || link.AbsolutePath.Contains("/share/live/"))
                {
                    await engine.StartRecordingAsync(GetSaveTargetDirectory("直播"), settings.RecordSegmentMinutes, "直播");
                    savedDirectory = engine.Recording.DirectoryPath;
                    advanced = true;
                    return;
                }
            }

            // Enqueue for background async resolve + download, then immediately advance the phone!
            var (enqueued, message) = saveQueue.Enqueue(share);
            if (quickMode)
            {
                engine.SendControl(new ControlCommand("next"));
                advanced = true;
            }
            saveStatus.Text = enqueued
                ? (quickMode ? "已秒采入队后台下载，正自动划走下一条…" : "已加入后台下载队列，可继续刷下一条。")
                : message;
            UpdateQueueUi();
        }
        catch (OperationCanceledException)
        {
            saveStatus.Text = "已取消本次采集。";
        }
        catch (Exception e)
        {
            saveStatus.Text = "采集失败：" + e.Message;
            if (!shortcut && !quickMode) MessageBox.Show(e.Message, "智能保存未完成");
        }
        finally
        {
            captureCancellation = null;
            if (quickMode && !advanced && !engine.Recording.Active)
                engine.SendControl(new ControlCommand("browse-pause", Enabled: false));
            UpdateSaveButtons();
        }
    }

    private async Task StopRecordingAsync(Action? onHalted = null)
    {
        saveStatus.Text = "正在结束录屏并在后台去除留白保存…";
        var files = await engine.Recording.StopAsync(onHalted);
        savedDirectory = engine.Recording.DirectoryPath;
        if (files.Length > 0)
        {
            lastSavedFile = files[0];
            saveHistory.Add(new SaveRecord("live-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"), "live", "直播录屏", files, DateTimeOffset.UtcNow));
        }
        saveStatus.Text = files.Length > 0 ? $"录屏已保存，共 {files.Length} 个视频。" : "录制太短，尚未生成视频，请至少录制 2 秒。";
        UpdateQueueUi();
    }

    private async Task QuickActionAsync()
    {
        if (!quickMode || closing || stoppingRecording) return;
        if (engine.Recording.Active) { await StopAndAdvanceAsync(); return; }
        if (captureCancellation is not null) { saveStatus.Text = "正在获取链接，请稍等 1 秒…"; return; }
        if (!engine.CanControl) { SetQuickMode(false); return; }
        captureTask = SmartSaveAsync(true);
        await captureTask;
    }

    private async Task StopAndAdvanceAsync()
    {
        if (!engine.Recording.Active || stoppingRecording) return;
        stoppingRecording = true; UpdateSaveButtons();
        try
        {
            // Advance phone immediately once MediaMTX stops recording; FFmpeg crop completes in background.
            await StopRecordingAsync(() =>
            {
                if (quickMode && !closing && !IsDisposed)
                    BeginInvoke(new Action(() => engine.SendControl(new ControlCommand("next"))));
            });
        }
        catch (Exception e) { saveStatus.Text = "停止失败：" + e.Message; }
        finally { stoppingRecording = false; UpdateSaveButtons(); }
    }

    private void SetQuickMode(bool enabled)
    {
        if (enabled && (!engine.CanControl || !engine.Browser.Supported)) { quickStatus.Text = "请投屏、开启无障碍，并使用配套手机版。"; return; }
        string? error = null;
        try
        {
            if (enabled)
            {
                hotkey.Enable(quickKey);
                var nextK = (Keys)settings.NextHotkey;
                var pauseK = (Keys)settings.PauseHotkey;
                if (nextK != Keys.None && GlobalHotkey.Valid(nextK) && nextK != quickKey)
                    try { nextHotkey.Enable(nextK); } catch (System.ComponentModel.Win32Exception) { }
                if (pauseK != Keys.None && GlobalHotkey.Valid(pauseK) && pauseK != quickKey && pauseK != nextK)
                    try { pauseHotkey.Enable(pauseK); } catch (System.ComponentModel.Win32Exception) { }
            }
            else
            {
                hotkey.Disable();
                nextHotkey.Disable();
                pauseHotkey.Disable();
            }
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or ArgumentException)
        { error = e.Message; enabled = false; hotkey.Disable(); nextHotkey.Disable(); pauseHotkey.Disable(); }
        quickMode = enabled; quickEnabledAt = DateTimeOffset.UtcNow;
        if (enabled) engine.SendControl(new ControlCommand("browse-config", Seconds: settings.BrowseSeconds));
        engine.SendControl(new ControlCommand("browse", Enabled: enabled));
        if (enabled && (captureCancellation is not null || engine.Recording.Active)) engine.SendControl(new ControlCommand("browse-pause", Enabled: true));
        quickToggle.Text = enabled ? "快捷刷存：开" : "快捷刷存：关";
        quickToggle.BackColor = enabled ? Color.FromArgb(219, 234, 254) : Color.White;
        quickToggle.ForeColor = enabled ? Color.FromArgb(29, 78, 216) : Color.FromArgb(38, 50, 65);
        if (!enabled) quickStatus.Text = error ?? $"已关闭快捷刷存（开启后按 {GlobalHotkey.Describe(quickKey)} 秒采入队）。";
    }

    private void ChooseQuickKey()
    {
        var wasEnabled = hotkey.Enabled;
        hotkey.Disable();
        using var dialog = new Form { Text = "设置全局保存快捷键", Width = 520, Height = 215, StartPosition = FormStartPosition.CenterParent, MinimizeBox = false, MaximizeBox = false };
        var field = new TextBox { Left = 20, Top = 60, Width = 465, ReadOnly = true, Text = GlobalHotkey.Describe(quickKey) };
        var hint = new Label { Text = "点输入框后按下单键或 Ctrl/Alt/Shift 组合键。全局 Enter 会占用其他软件的回车。", Left = 20, Top = 15, Width = 465, Height = 42 };
        var selected = quickKey;
        field.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Tab) return;
            if (e.KeyCode == Keys.Escape) { dialog.DialogResult = DialogResult.Cancel; return; }
            e.SuppressKeyPress = true;
            if (GlobalHotkey.Valid(e.KeyData)) { selected = e.KeyData; field.Text = GlobalHotkey.Describe(selected); }
        };
        var save = new Button { Text = "保存", Left = 285, Top = 110, Width = 95, DialogResult = DialogResult.OK };
        var cancel = new Button { Text = "取消", Left = 390, Top = 110, Width = 95, DialogResult = DialogResult.Cancel };
        dialog.Controls.AddRange([hint, field, save, cancel]); dialog.CancelButton = cancel;
        dialog.Shown += (_, _) => field.Focus();
        try
        {
            if (dialog.ShowDialog(this) == DialogResult.OK)
            {
                var directory = Path.GetDirectoryName(saveSettings)!;
                Directory.CreateDirectory(directory);
                File.WriteAllText(Path.Combine(directory, "quick-key.txt"), ((int)selected).ToString());
                quickKey = selected; quickKeyButton.Text = "键：" + GlobalHotkey.Describe(quickKey);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { quickStatus.Text = "快捷键未保存：" + e.Message; }
        finally { if (wasEnabled && quickMode) SetQuickMode(true); }
    }

    private string? AskShareLink(string reason)
    {
        using var dialog = new Form { Text = "粘贴抖音分享链接", Width = 620, Height = 245, StartPosition = FormStartPosition.CenterParent, MinimizeBox = false, MaximizeBox = false };
        var hint = new Label { Text = (reason == "" ? "未自动取得链接。" : reason) + "\n在抖音点击“分享 → 复制链接”，把完整分享文字粘贴到这里。", Left = 16, Top = 15, Width = 570, Height = 60 };
        var input = new TextBox { Left = 16, Top = 80, Width = 570, Height = 65, Multiline = true, ScrollBars = ScrollBars.Vertical };
        var save = new Button { Text = "入队保存", Left = 350, Top = 155, Width = 110, DialogResult = DialogResult.OK };
        var cancel = new Button { Text = "取消", Left = 475, Top = 155, Width = 110, DialogResult = DialogResult.Cancel };
        dialog.Controls.AddRange([hint, input, save, cancel]); dialog.AcceptButton = save; dialog.CancelButton = cancel;
        var wasEnabled = hotkey.Enabled; hotkey.Disable();
        try { return dialog.ShowDialog(this) == DialogResult.OK ? input.Text : null; }
        finally { if (wasEnabled && quickMode) SetQuickMode(true); }
    }

    private async Task StartAsync()
    {
        try
        {
            addresses.Items.AddRange(ReceiverEngine.Addresses());
            if (addresses.Items.Count == 0) throw new IOException("未找到局域网地址，请先连接 Wi-Fi 或有线网络。");
            addresses.SelectedIndex = 0;
            await engine.StartAsync();
            // Render QR code and pairing status immediately without waiting for WebView2 cold start.
            addresses.SelectedIndexChanged += (_, _) => Reset();
            RefreshPair();
            timer.Start();
            if (settings.CheckUpdatesOnStartup) _ = CheckUpdatesBackgroundAsync();
            var options = new CoreWebView2EnvironmentOptions
            {
                AdditionalBrowserArguments =
                    "--autoplay-policy=no-user-gesture-required --disable-backgrounding-occluded-windows --disable-renderer-backgrounding --disable-background-timer-throttling"
            };
            var environment = await CoreWebView2Environment.CreateAsync(null, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LanMirror", "WebView2"), options);
            await player.EnsureCoreWebView2Async(environment);
            player.CoreWebView2.Settings.AreDevToolsEnabled = false;
            player.CoreWebView2.NavigationCompleted += (_, _) =>
            {
                lastSentScreen = default;
                var screen = engine.ScreenSize;
                if (screen.Width > 0 && screen.Height > 0 && player.CoreWebView2 is not null)
                {
                    lastSentScreen = screen;
                    player.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(new { action = "screen", width = screen.Width, height = screen.Height }));
                }
                ApplyVolume();
                ApplyFillMode();
                _ = RunUiAsync(ApplySoundAsync, "初始化声音状态");
            };
            player.CoreWebView2.WebMessageReceived += (_, e) =>
            {
                if (!Uri.TryCreate(e.Source, UriKind.Absolute, out var source) ||
                    source.Host != "127.0.0.1" || source.Port != 8889 ||
                    !string.Equals(source.AbsolutePath.TrimEnd('/'), playerPath, StringComparison.Ordinal)) return;
                try
                {
                    using var message = JsonDocument.Parse(e.WebMessageAsJson);
                    if (message.RootElement.TryGetProperty("action", out var action))
                    {
                        var kind = action.GetString();
                        if (kind == "playback")
                        {
                            var stats = JsonSerializer.Deserialize<PlaybackStats>(e.WebMessageAsJson, WebMessageJson);
                            if (stats is not null) engine.ReportPlayback(stats);
                            return;
                        }
                        if (kind == "screenshot-data" && message.RootElement.TryGetProperty("dataUrl", out var dataUrl))
                        {
                            SaveScreenshotData(dataUrl.GetString() ?? "");
                            return;
                        }
                        if (kind == "keynav" && message.RootElement.TryGetProperty("key", out var navKey))
                        {
                            HandleWebKeyNav(navKey.GetString() ?? "");
                            return;
                        }
                        if (kind == "fsHover" && message.RootElement.TryGetProperty("top", out var topProp))
                        {
                            HandleFullScreenHover(topProp.GetBoolean());
                            return;
                        }
                    }
                    var command = JsonSerializer.Deserialize<ControlCommand>(e.WebMessageAsJson, WebMessageJson);
                    if (command is not null) engine.SendControl(command);
                }
                catch (JsonException) { }
            };
            await player.CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync("""
                window.addEventListener('DOMContentLoaded', () => {
                  const video = document.querySelector('video');
                  if (!video) return;
                  video.style.cursor = 'crosshair';
                  const point = e => {
                    if (!video.videoWidth || !video.videoHeight) return null;
                    const r = video.getBoundingClientRect();
                    const scale = (video.style.objectFit === 'cover' ? Math.max : Math.min)(r.width / video.videoWidth, r.height / video.videoHeight);
                    const x = (e.clientX - r.left - (r.width - video.videoWidth * scale) / 2) / (video.videoWidth * scale);
                    const y = (e.clientY - r.top - (r.height - video.videoHeight * scale) / 2) / (video.videoHeight * scale);
                    return x >= 0 && x <= 1 && y >= 0 && y <= 1 ? {x,y} : null;
                  };
                  video.style.touchAction = 'none';
                  const send = command => window.chrome.webview.postMessage(command);
                  let touch = null, nextTouchId = 0, lastWheel = 0;
                  const cancel = () => {
                    if (!touch) return;
                    const id = touch.id; touch = null;
                    send({action:'cancel',touchId:id});
                  };
                  video.addEventListener('contextmenu', e => e.preventDefault());
                  video.addEventListener('wheel', e => {
                    if (!e.deltaY) return;
                    const p = point(e); if (!p) return;
                    e.preventDefault();
                    const now = performance.now();
                    if (now - lastWheel < 220) return;
                    lastWheel = now;
                    if (e.ctrlKey) send({action:'pinch',x:p.x,y:p.y,dy:e.deltaY < 0 ? 1 : -1});
                    else send({action:'scroll',x:p.x,y:p.y,dy:e.deltaY > 0 ? 1 : -1});
                  }, {passive:false});
                  video.addEventListener('pointerdown', e => {
                    if (e.button === 2) { cancel(); send({action:'back'}); e.preventDefault(); return; }
                    if (e.button === 1) { cancel(); send({action:'home'}); e.preventDefault(); return; }
                    if (e.button !== 0) return;
                    const p = point(e); if (!p) return;
                    cancel();
                    touch = {id:++nextTouchId,pointerId:e.pointerId,time:performance.now()};
                    send({action:'down',touchId:touch.id,...p});
                    video.setPointerCapture(e.pointerId); e.preventDefault();
                  });
                  video.addEventListener('pointermove', e => {
                    if (!touch || e.pointerId !== touch.pointerId) return;
                    const p = point(e); if (!p) { cancel(); return; }
                    if (performance.now() - touch.time >= 32) {
                      touch.time = performance.now();
                      send({action:'move',touchId:touch.id,...p});
                    }
                    e.preventDefault();
                  });
                  video.addEventListener('pointerup', e => {
                    if (!touch || e.pointerId !== touch.pointerId) return;
                    const p = point(e); if (!p) { cancel(); return; }
                    const id = touch.id; touch = null;
                    send({action:'up',touchId:id,...p});
                    e.preventDefault();
                  });
                  video.addEventListener('pointercancel', cancel);
                  video.addEventListener('lostpointercapture', cancel);
                  window.addEventListener('blur', cancel);
                  window.addEventListener('beforeunload', cancel);
                  window.addEventListener('keydown', e => {
                    if (e.repeat) return;
                    if (e.ctrlKey && (e.key === 's' || e.key === 'S')) { e.preventDefault(); send({action:'keynav',key:'Ctrl+S'}); return; }
                    if (e.ctrlKey || e.altKey || e.metaKey) return;
                    if (['ArrowDown','PageDown','ArrowUp','PageUp',' ','Escape','Home','+','=','-'].includes(e.key)) {
                      e.preventDefault();
                      send({action:'keynav',key:e.key});
                    }
                  });
                });
                """);
            using (var script = new StreamReader(typeof(MainForm).Assembly.GetManifestResourceStream("LanMirror.PlaybackProbe.js")!))
                await player.CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync(await script.ReadToEndAsync());
            using (var script = new StreamReader(typeof(MainForm).Assembly.GetManifestResourceStream("LanMirror.DisplayLayout.js")!))
                await player.CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync(await script.ReadToEndAsync());
            player.Source = new Uri(engine.PlayerUri);
        }
        catch (Exception e)
        {
            MessageBox.Show("启动失败：" + e.Message + "\n请确认 media 文件夹完整，并已安装 Microsoft Edge WebView2 Runtime。", "局域网投屏");
            Close();
        }
    }

    private void Reset()
    {
        try
        {
            var wasRecording = engine.Recording.Active;
            engine.Reset(addresses.Text); RefreshPair();
            if (wasRecording) { savedDirectory = engine.Recording.DirectoryPath; saveStatus.Text = engine.Recording.Error == "" ? "投屏已停止，录屏已结束。" : engine.Recording.Error; }
        }
        catch (Exception e) { MessageBox.Show(e.Message, "无法刷新"); }
    }

    private async Task ApplySoundAsync()
    {
        if (player.CoreWebView2 is null) return;
        var muted = sound.SelectedIndex != 1;
        player.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(new { action = "audioRoute", muted }));
        await player.CoreWebView2.ExecuteScriptAsync("(() => { const a = document.getElementById('lanmirror-audio'); const v = document.querySelector('video'); if (a) { a.muted = " + (muted ? "true" : "false") + "; } else if (v) { v.muted = " + (muted ? "true" : "false") + "; } })()");
    }

    private void ApplyVolume()
    {
        if (player.CoreWebView2 is null) return;
        player.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(new { action = "volume", value = settings.Volume }));
    }

    private void RequestScreenshot()
    {
        if (player.CoreWebView2 is null || engine.Status != "正在投屏") return;
        player.CoreWebView2.PostWebMessageAsJson("""{"action":"screenshot"}""");
    }

    private void SaveScreenshotData(string dataUrl)
    {
        const string prefix = "data:image/png;base64,";
        if (!dataUrl.StartsWith(prefix, StringComparison.Ordinal)) return;
        try
        {
            var bytes = Convert.FromBase64String(dataUrl[prefix.Length..]);
            var shotDir = GetSaveTargetDirectory("截屏");
            Directory.CreateDirectory(shotDir);
            var fileName = $"截屏-{DateTime.Now:yyyyMMdd-HHmmss}.png";
            var path = Path.Combine(shotDir, fileName);
            File.WriteAllBytes(path, bytes);
            using (var ms = new MemoryStream(bytes))
            using (var img = Image.FromStream(ms))
                Clipboard.SetImage(img);
            lastSavedFile = path;
            savedDirectory = shotDir;
            saveHistory.Add(new SaveRecord("shot-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"), "screenshot", fileName, [path], DateTimeOffset.UtcNow));
            saveStatus.Text = $"截屏已保存并复制到剪贴板：{fileName}";
            UpdateQueueUi();
        }
        catch (Exception e) { saveStatus.Text = "截屏保存失败：" + e.Message; }
    }

    private string GetSaveTargetDirectory(string category)
    {
        var today = DateTime.Now.ToString("yyyy-MM-dd");
        return settings.ArchiveMode switch
        {
            "date" => Path.Combine(saveRoot, today),
            "type" => Path.Combine(saveRoot, category),
            "date-type" => Path.Combine(saveRoot, today, category),
            _ => saveRoot
        };
    }

    private void ToggleWindowVisibility()
    {
        if (Visible && WindowState != FormWindowState.Minimized)
        {
            tray.Visible = true;
            Hide();
        }
        else ShowWindowFromTray();
    }

    private void ShowWindowFromTray()
    {
        Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
        if (!settings.MinimizeToTray && (Keys)settings.BossHotkey == Keys.None) tray.Visible = false;
    }

    private void ApplyBossHotkey()
    {
        bossHotkey.Disable();
        var key = (Keys)settings.BossHotkey;
        if (key != Keys.None && GlobalHotkey.Valid(key))
        {
            try { bossHotkey.Enable(key); tray.Visible = true; }
            catch (System.ComponentModel.Win32Exception) { }
        }
        else if (!settings.MinimizeToTray && Visible) tray.Visible = false;
    }

    private async Task ToggleFreeRecordingAsync()
    {
        if (engine.Recording.Active) { await StopAndAdvanceAsync(); return; }
        if (captureCancellation is not null || engine.Status != "正在投屏") return;
        await engine.StartRecordingAsync(GetSaveTargetDirectory("直播"), settings.RecordSegmentMinutes, "录屏");
        savedDirectory = engine.Recording.DirectoryPath;
        saveStatus.Text = "已开始自由录屏（停止后自动去除画布黑边保存）。";
        UpdateSaveButtons();
    }

    private async Task ToggleUsbModeAsync()
    {
        usbConnectButton.Enabled = usbMoreButton.Enabled = false;
        try
        {
            if (!usbMode)
            {
                var serial = await UsbTunnel.EnableAsync(ReceiverEngine.PairPort);
                usbMode = true;
                var label = $"USB 极速通道：开（{serial[..Math.Min(8, serial.Length)]}）";
                usbConnectButton.Text = usbMoreButton.Text = label;
                saveStatus.Text = "USB 极速通道已开启，请在手机点击“USB 有线极速直连”。";
            }
            else
            {
                await UsbTunnel.DisableAsync(ReceiverEngine.PairPort);
                usbMode = false;
                usbConnectButton.Text = usbMoreButton.Text = "USB 极速通道：关";
                saveStatus.Text = "已关闭 USB 极速通道。";
            }
        }
        catch (Exception e) { saveStatus.Text = "USB 通道切换失败：" + e.Message; }
        finally { usbConnectButton.Enabled = usbMoreButton.Enabled = true; }
    }

    private void ChooseAndSendFilesToPhone()
    {
        if (engine.Status != "正在投屏") return;
        using var dialog = new OpenFileDialog { Title = "选择要发送到手机的文件", Multiselect = true };
        if (dialog.ShowDialog(this) == DialogResult.OK) SendFilesToPhone(dialog.FileNames);
    }

    private void SendFilesToPhone(string[] paths)
    {
        var sent = 0;
        foreach (var file in paths)
            if (File.Exists(file) && engine.StageFileForPhone(file)) sent++;
        saveStatus.Text = sent > 0 ? $"已推送 {sent} 个文件到手机（保存于 Download/LanMirror）。" : "未能发送文件，请确认正在投屏。";
    }

    private Task BatchSaveFromDialogAsync()
    {
        if (engine.Status != "正在投屏") return Task.CompletedTask;
        var lines = SettingsDialogs.AskBatchLinks(this);
        if (lines is null || lines.Length == 0) return Task.CompletedTask;
        int added = 0, skipped = 0;
        foreach (var line in lines)
        {
            try
            {
                var (enqueued, _) = saveQueue.Enqueue(line);
                if (enqueued) added++; else skipped++;
            }
            catch (IOException) { }
        }
        saveStatus.Text = added > 0
            ? $"已将 {added} 条抖音链接加入后台并发队列{(skipped > 0 ? $"（跳过重复 {skipped} 条）" : "")}。"
            : (skipped > 0 ? $"粘贴的 {skipped} 条链接均已存在或正在排队。" : "未在粘贴内容中找到有效的抖音链接。");
        UpdateQueueUi();
        return Task.CompletedTask;
    }

    private void UpdateTelemetryStatus(bool streaming)
    {
        if (!streaming || engine.Telemetry is not { } t)
        {
            phoneTelemetry.ForeColor = Color.FromArgb(100, 116, 139);
            phoneTelemetry.Text = "手机：等待连接";
            return;
        }
        var charge = t.Charging ? " ⚡" : "";
        var temp = double.IsFinite(t.TempC) ? $" · {t.TempC:F1}°C" : "";
        var warn = (!t.Charging && t.Battery <= 15) || (double.IsFinite(t.TempC) && t.TempC >= 43.0);
        phoneTelemetry.ForeColor = warn ? Color.FromArgb(180, 83, 9) : Color.FromArgb(51, 65, 85);
        phoneTelemetry.Text = $"手机：电量 {t.Battery}%{charge}{temp}";
    }

    private void SendInputText(string text)
    {
        if (!engine.CanControl || string.IsNullOrEmpty(text)) return;
        var trimmed = text.Length > 1000 ? text[..1000] : text;
        if (engine.SendControl(new ControlCommand("text", Text: trimmed)))
        {
            textInput.Clear();
            saveStatus.Text = $"已发送文字到手机（{trimmed.Length} 字，同时写入手机剪贴板）。";
        }
    }

    private void SendClipboardText()
    {
        if (!engine.CanControl) return;
        try
        {
            if (!Clipboard.ContainsText()) { saveStatus.Text = "电脑剪贴板里没有文字。"; return; }
            var text = Clipboard.GetText();
            if (!string.IsNullOrEmpty(text)) SendInputText(text);
        }
        catch (Exception e) { saveStatus.Text = "读取剪贴板失败：" + e.Message; }
    }

    private void OpenMoreSettings()
    {
        var wasQuick = quickMode;
        if (wasQuick) { hotkey.Disable(); nextHotkey.Disable(); pauseHotkey.Disable(); }
        try
        {
            if (SettingsDialogs.ShowSettings(this, settings, trustedDevices, null))
            {
                var lowLatencyChanged = engine.LowLatencyMode != settings.LowLatencyMode;
                var udpChanged = engine.PreferUdpLan != settings.PreferUdpLan;
                engine.LowLatencyMode = settings.LowLatencyMode;
                engine.PreferUdpLan = settings.PreferUdpLan;
                if (!settings.AutoBitrate) abr.SetCeiling(settings.Bitrate);
                settings.Save(appSettingsPath);
                ApplyBossHotkey();
                PopulateBrowseIntervalBox();
                if (!quickMode) quickStatus.Text = $"开启后按 {GlobalHotkey.Describe(quickKey)} 秒采入队，{settings.BrowseSeconds}秒未保存自动划走。";
                if (engine.CanControl) engine.SendControl(new ControlCommand("browse-config", Seconds: settings.BrowseSeconds));
                if (lowLatencyChanged && player.CoreWebView2 is not null && engine.Status == "正在投屏")
                {
                    lastSentScreen = default;
                    player.Source = new Uri(engine.PlayerUri);
                }
                if (udpChanged && engine.Status != "正在投屏") Reset();
                saveStatus.Text = udpChanged
                    ? $"已{(settings.PreferUdpLan ? "开启" : "关闭")}局域网 UDP 传输（重新连接后生效）。"
                    : lowLatencyChanged
                        ? $"已{(settings.LowLatencyMode ? "开启" : "关闭")}极速低延迟模式并生效。"
                        : "设置已保存并生效。";
            }
        }
        finally
        {
            if (wasQuick) SetQuickMode(true);
        }
    }

    private void ReconnectPlayer()
    {
        if (player.CoreWebView2 is null || engine.Status != "正在投屏") return;
        lastSentScreen = default;
        player.CoreWebView2.PostWebMessageAsJson("""{"action":"reconnect"}""");
    }

    private void UpdatePlaybackStatus(bool streaming)
    {
        if (!streaming)
        {
            playbackStatus.ForeColor = Color.FromArgb(100, 116, 139);
            playbackStatus.Text = "画面：等待连接";
            return;
        }
        var (stats, updatedAt) = engine.LatestPlayback;
        if (stats is null || DateTimeOffset.UtcNow - updatedAt > TimeSpan.FromSeconds(5))
        {
            playbackStatus.ForeColor = Color.FromArgb(100, 116, 139);
            playbackStatus.Text = "画面：正在同步…";
            return;
        }
        var delayMs = stats.ReceiveToDisplayMs ?? stats.JitterBufferMs;
        playbackStatus.ForeColor = stats.JitterBufferMs > 250 || delayMs > 300
            ? Color.FromArgb(180, 83, 9)
            : Color.FromArgb(22, 101, 52);
        var modeTag = engine.LowLatencyMode ? "极速" : "同步";
        var abrTag = settings.AutoBitrate && abr.IsSteppedDown ? $" · ABR {abr.CurrentBitrate / 1_000_000.0:F1}M" : "";
        playbackStatus.Text = $"画面：{stats.FramesPerSecond:F0} fps · 缓冲 {stats.JitterBufferMs:F0} ms（{modeTag}）";
        hints.SetToolTip(playbackStatus, $"视频缓冲：{stats.JitterBufferMs:F0} ms · 音频缓冲：{stats.AudioJitterBufferMs:F0} ms · 渲染延迟：{delayMs:F0} ms · 解码：{stats.DecodeMs:F1} ms{abrTag}");
    }

    private void HandleFullScreenHover(bool top)
    {
        if (!fullScreen || closing || IsDisposed) return;
        if (top)
        {
            fullScreenHideTimer.Stop();
            if (!fullScreenBar.Visible) fullScreenBar.Visible = true;
        }
        else if (fullScreenBar.Visible)
        {
            fullScreenHideTimer.Stop();
            fullScreenHideTimer.Interval = 1500;
            fullScreenHideTimer.Start();
        }
    }

    private void HandleWebKeyNav(string key)
    {
        if (key == "Ctrl+S")
        {
            _ = RunUiAsync(async () =>
            {
                if (engine.Recording.Active) await StopAndAdvanceAsync();
                else { captureTask = SmartSaveAsync(true); await captureTask; }
            }, "快捷键保存");
            return;
        }
        if (key == "Escape" && fullScreen) { ToggleFullScreen(); return; }
        if (!engine.CanControl) return;
        switch (key)
        {
            case "ArrowDown": case "PageDown": engine.SendControl(new ControlCommand("scroll", X: 0.5, Y: 0.5, Dy: 1)); break;
            case "ArrowUp": case "PageUp": engine.SendControl(new ControlCommand("scroll", X: 0.5, Y: 0.5, Dy: -1)); break;
            case " ": TapCenter(); break;
            case "Escape": engine.SendControl(new ControlCommand("back")); break;
            case "Home": engine.SendControl(new ControlCommand("home")); break;
            case "+": case "=": engine.SendControl(new ControlCommand("vol-up")); break;
            case "-": engine.SendControl(new ControlCommand("vol-down")); break;
        }
    }

    private async Task CheckUpdatesBackgroundAsync()
    {
        try
        {
            await Task.Delay(2500);
            if (closing || IsDisposed) return;
            var current = typeof(MainForm).Assembly.GetName().Version ?? new Version(1, 0, 1);
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var update = await UpdateChecker.CheckLatestAsync(current, cts.Token);
            if (update is null || closing || IsDisposed || !IsHandleCreated) return;
            BeginInvoke(new Action(() =>
            {
                if (closing || IsDisposed) return;
                updateReleaseUrl = update.HtmlUrl;
                updatePillButton.Text = $"新版 {update.Tag}";
                updatePillButton.Visible = true;
                hints.SetToolTip(updatePillButton, $"发现 GitHub 新版本 {update.Tag}，点击打开下载页。");
            }));
        }
        catch { }
    }

    private async Task RunUiAsync(Func<Task> action, string context)
    {
        try { await action(); }
        catch (Exception error)
        {
            ReceiverEngine.Log($"[UI:{context}] {error.GetType().Name}: {error.Message}");
            if (!closing && !IsDisposed) saveStatus.Text = $"{context}异常：{error.Message}";
        }
    }

    private void RefreshPair()
    {
        if (displayedPair == engine.PairUri) return;
        displayedPair = engine.PairUri;
        playerPath = new Uri(engine.PlayerUri).AbsolutePath.TrimEnd('/');
        lastSentScreen = default;
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(displayedPair, QRCodeGenerator.ECCLevel.M);
        using var code = new PngByteQRCode(data);
        using var stream = new MemoryStream(code.GetGraphic(8));
        using var decoded = new Bitmap(stream);
        var detached = new Bitmap(decoded);
        var old = qr.Image; qr.Image = detached; old?.Dispose();
        qr.Refresh();
        status.Text = engine.Status;
        player.Visible = false; placeholder.Visible = true;
        if (player.CoreWebView2 is not null) player.Source = new Uri(engine.PlayerUri);
    }
}
