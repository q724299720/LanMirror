using Microsoft.Web.WebView2.WinForms;
using Microsoft.Web.WebView2.Core;
using QRCoder;
using System.Text.Json;

namespace LanMirror;

internal sealed class MainForm : Form
{
    private static readonly JsonSerializerOptions WebMessageJson = new() { PropertyNameCaseInsensitive = true };
    private readonly ReceiverEngine engine = new();
    private readonly Button dimPhone = new() { Text = "模拟息屏", Width = 264, Height = 36, Enabled = false };
    private readonly PictureBox qr = new() { SizeMode = PictureBoxSizeMode.Zoom, Width = 270, Height = 270 };
    private readonly ComboBox addresses = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 270 };
    private readonly Label status = new() { AutoSize = false, Width = 275, Height = 60 };
    private readonly WebView2 player = new() { Dock = DockStyle.Fill, DefaultBackgroundColor = Color.FromArgb(20, 24, 32) };
    private readonly Label placeholder = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, Text = "等待手机画面\n\n请在手机 App 内扫码，并允许屏幕共享。", ForeColor = Color.White, BackColor = Color.FromArgb(20, 24, 32) };
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 1000 };
    private string displayedPair = "";
    private string playerPath = "";
    private (int Width, int Height) lastSentScreen;
    private bool wasMinimized;
    private bool polling;
    private readonly Button back = new() { Text = "返回", Width = 62, Height = 34, Enabled = false };
    private readonly Button home = new() { Text = "主页", Width = 62, Height = 34, Enabled = false };
    private readonly Button recents = new() { Text = "多任务", Width = 68, Height = 34, Enabled = false };
    private readonly Button notifications = new() { Text = "通知", Width = 62, Height = 34, Enabled = false };
    private readonly Button volDown = new() { Text = "音量-", Width = 62, Height = 32, Enabled = false };
    private readonly Button volUp = new() { Text = "音量+", Width = 62, Height = 32, Enabled = false };
    private readonly Button freeRecordButton = new() { Text = "自由录屏", Width = 132, Height = 32, Enabled = false };
    private readonly Button screenshotButton = new() { Text = "截屏", Width = 84, Height = 34, Enabled = false };
    private readonly Button topMostButton = new() { Text = "置顶：关", Width = 86, Height = 34 };
    private readonly Button miniModeButton = new() { Text = "精简小窗", Width = 86, Height = 34 };
    private readonly Label controlStatus = new() { Width = 275, Height = 26, Text = "反向控制：等待手机连接" };
    private readonly Label phoneTelemetry = new() { Width = 275, Height = 22, ForeColor = Color.FromArgb(82, 96, 109), Text = "手机状态：等待连接" };
    private readonly Label playbackStatus = new() { Width = 275, Height = 22, ForeColor = Color.FromArgb(82, 96, 109), Text = "画面状态：等待连接" };
    private readonly Button reconnectPlayer = new() { Text = "重连画面（清除缓冲延迟）", Width = 264, Height = 32, Enabled = false };
    private readonly TextBox textInput = new() { Width = 264, PlaceholderText = "输入文字发到手机（回车发送）", Enabled = false };
    private readonly Button sendTextButton = new() { Text = "发送文字", Width = 84, Height = 32, Enabled = false };
    private readonly Button pasteClipboardButton = new() { Text = "发剪贴板", Width = 84, Height = 32, Enabled = false };
    private readonly Button sendFileButton = new() { Text = "传文件", Width = 84, Height = 32, Enabled = false };
    private readonly ComboBox sound = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 270, Enabled = false };
    private readonly Label volumeLabel = new() { Text = "电脑音量：100%", AutoSize = true };
    private readonly TrackBar volumeBar = new() { Minimum = 0, Maximum = 100, Value = 100, TickStyle = TickStyle.None, Width = 270, Height = 28 };
    private readonly ComboBox qualityBox = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 270, Enabled = false };
    private readonly Button usbModeButton = new() { Text = "USB 极速通道：关", Width = 264, Height = 34 };
    private readonly Button historyButton = new() { Text = "保存记录", Width = 84, Height = 34 };
    private readonly Button batchSaveButton = new() { Text = "批量链接", Width = 86, Height = 34, Enabled = false };
    private readonly Button settingsButton = new() { Text = "更多设置", Width = 86, Height = 34 };
    private readonly Button smartSave = new() { Text = "智能保存", Width = 100, Height = 36, Enabled = false };
    private readonly Button stopSave = new() { Text = "停止保存", Width = 100, Enabled = false };
    private readonly Button quickToggle = new() { Text = "快捷保存：关", Width = 116 };
    private readonly Button quickKeyButton = new() { Width = 130 };
    private readonly Label quickStatus = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Text = "开启后，全局按键保存，15秒未保存自动划走。" };
    private readonly GlobalHotkey hotkey = new();
    private readonly GlobalHotkey nextHotkey = new();
    private readonly GlobalHotkey pauseHotkey = new();
    private readonly GlobalHotkey bossHotkey = new();
    private readonly NotifyIcon tray = new() { Icon = SystemIcons.Application, Text = "局域网投屏 · LanMirror 1.0.1", Visible = false };
    private Keys quickKey = Keys.Enter;
    private bool quickMode, stoppingRecording, autoDimApplied, usbMode;
    private DateTimeOffset quickEnabledAt;
    private readonly Button chooseSave = new() { Text = "更改目录", Width = 104 };
    private readonly TextBox savePath = new() { ReadOnly = true, Dock = DockStyle.Fill, AutoSize = false, BorderStyle = BorderStyle.FixedSingle, BackColor = Color.White, Margin = new Padding(0, 7, 8, 7), AccessibleName = "保存文件夹" };
    private readonly Label saveStatus = new() { Dock = DockStyle.Fill, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft, ForeColor = Color.FromArgb(82, 96, 109), Text = "视频/图集下载原文件，直播录制当前投屏。" };
    private readonly FlowLayoutPanel left = new() { Dock = DockStyle.Left, Width = 315, Padding = new Padding(20), FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true };
    private readonly TableLayoutPanel saveBar = new() { Dock = DockStyle.Top, Height = 168, Padding = new Padding(12, 10, 12, 8), ColumnCount = 1, RowCount = 4, BackColor = Color.FromArgb(248, 250, 252) };
    private readonly Panel fullScreenBar = new() { Dock = DockStyle.Top, Height = 44, Padding = new Padding(12, 5, 12, 5), BackColor = Color.FromArgb(20, 24, 32), Visible = false };
    private readonly Panel miniBar = new() { Dock = DockStyle.Top, Height = 38, Padding = new Padding(8, 4, 8, 4), BackColor = Color.FromArgb(20, 24, 32), Visible = false };
    private readonly Button miniScreenshot = new() { Text = "截屏", Width = 64, Height = 28, Dock = DockStyle.Right };
    private readonly Button miniTopMost = new() { Text = "置顶：开", Width = 80, Height = 28, Dock = DockStyle.Right };
    private readonly Button exitMiniButton = new() { Text = "还原窗口", Width = 86, Height = 28, Dock = DockStyle.Right };
    private readonly Button fullScreenButton = new() { Text = "全屏", Width = 96 };
    private readonly Button exitFullScreen = new() { Text = "退出全屏（Esc）", Width = 160 };
    private readonly ToolTip hints = new() { ShowAlways = true, AutoPopDelay = 15000 };
    private bool fullScreen, miniMode;
    private Rectangle windowBounds;
    private FormWindowState windowState;
    private Size windowMinimumSize;
    private readonly DouyinDownload downloader = new();
    private readonly string settingsDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LanMirror");
    private readonly string saveSettings;
    private readonly string appSettingsPath;
    private readonly AppSettings settings;
    private readonly SaveHistory saveHistory;
    private readonly TrustedDevices trustedDevices;
    private string saveRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "LanMirror");
    private string savedDirectory = "";
    private CancellationTokenSource? saveCancellation;
    private Task? saveTask;
    private bool closing;

    public MainForm()
    {
        saveSettings = Path.Combine(settingsDir, "save-directory.txt");
        appSettingsPath = Path.Combine(settingsDir, "settings.json");
        settings = AppSettings.Load(appSettingsPath);
        engine.LowLatencyMode = settings.LowLatencyMode;
        saveHistory = new SaveHistory(Path.Combine(settingsDir, "save-history.json"));
        trustedDevices = new TrustedDevices(Path.Combine(settingsDir, "trusted-devices.json"));
        engine.IsDeviceTrusted = trustedDevices.IsTrusted;
        engine.TrustDevice = trustedDevices.Trust;
        engine.UploadDirectoryProvider = () => GetSaveTargetDirectory("接收文件");
        engine.FileReceived += path => BeginInvoke(new Action(() =>
        {
            if (closing || IsDisposed) return;
            var name = Path.GetFileName(path);
            savedDirectory = Path.GetDirectoryName(path) ?? saveRoot;
            saveHistory.Add(new SaveRecord("file-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"), "file", name, [path], DateTimeOffset.UtcNow));
            saveStatus.Text = $"已收到手机文件：{name}";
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

        Text = "局域网投屏 · LanMirror 1.0.1";
        AllowDrop = true;
        DragEnter += (_, e) => { if (e.Data?.GetDataPresent(DataFormats.FileDrop) == true && engine.Status == "正在投屏") e.Effect = DragDropEffects.Copy; };
        DragDrop += (_, e) =>
        {
            if (e.Data?.GetData(DataFormats.FileDrop) is string[] files) SendFilesToPhone(files);
        };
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
        Width = 1100; Height = 800; MinimumSize = new Size(850, 650);
        Font = new Font("Microsoft YaHei UI", 10);
        try { if (File.Exists(saveSettings)) saveRoot = Path.GetFullPath(File.ReadAllText(saveSettings).Trim()); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        { MessageBox.Show("无法读取保存位置，将使用默认视频文件夹：" + e.Message, "保存位置"); }
        savePath.Text = saveRoot;
        var keyFile = Path.Combine(settingsDir, "quick-key.txt");
        try { if (File.Exists(keyFile) && int.TryParse(File.ReadAllText(keyFile), out var stored) && GlobalHotkey.Valid((Keys)stored)) quickKey = (Keys)stored; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { quickStatus.Text = "快捷键设置未能读取，请重新设置。"; }
        quickKeyButton.Text = "快捷键：" + GlobalHotkey.Describe(quickKey);
        quickStatus.Text = $"开启后，全局按键保存，{settings.BrowseSeconds}秒未保存自动划走。";
        quickToggle.Click += (_, _) => SetQuickMode(!quickMode);
        quickKeyButton.Click += (_, _) => ChooseQuickKey();
        hotkey.Pressed += () => BeginInvoke(new Action(() => _ = RunUiAsync(QuickActionAsync, "快捷保存")));
        nextHotkey.Pressed += () => BeginInvoke(new Action(() => { if (quickMode && engine.CanControl) engine.SendControl(new ControlCommand("next")); }));
        pauseHotkey.Pressed += () => BeginInvoke(new Action(() => { if (quickMode && engine.CanControl) engine.SendControl(new ControlCommand("browse-toggle-pause")); }));
        left.Controls.Add(new Label { Text = "手机屏幕，显示在电脑", Font = new Font(Font.FontFamily, 14, FontStyle.Bold), AutoSize = true, Margin = new Padding(0, 0, 0, 12) });
        left.Controls.Add(new Label { Text = "1. 手机扫码、一键直连或走 USB 极速通道\n2. 滚轮翻页，Ctrl+滚轮缩放，右键返回\n3. 拖拽文件进窗口可直接传到手机", Width = 275, Height = 68 });
        left.Controls.Add(qr);
        left.Controls.Add(status);
        var navigation = new FlowLayoutPanel { Width = 275, Height = 40 };
        navigation.Controls.AddRange([back, home, recents, notifications]);
        back.Click += (_, _) => engine.SendControl(new ControlCommand("back"));
        home.Click += (_, _) => engine.SendControl(new ControlCommand("home"));
        recents.Click += (_, _) => engine.SendControl(new ControlCommand("recents"));
        notifications.Click += (_, _) => engine.SendControl(new ControlCommand("notifications"));
        left.Controls.Add(navigation);
        var mediaRow = new FlowLayoutPanel { Width = 275, Height = 38 };
        mediaRow.Controls.AddRange([volDown, volUp, freeRecordButton]);
        volDown.Click += (_, _) => engine.SendControl(new ControlCommand("vol-down"));
        volUp.Click += (_, _) => engine.SendControl(new ControlCommand("vol-up"));
        freeRecordButton.Click += (_, _) => _ = RunUiAsync(ToggleFreeRecordingAsync, "自由录屏");
        hints.SetToolTip(freeRecordButton, "录制当前任意手机画面（不限于抖音直播），停止后自动去黑边保存。");
        left.Controls.Add(mediaRow);
        var quickTools = new FlowLayoutPanel { Width = 275, Height = 40 };
        quickTools.Controls.AddRange([screenshotButton, topMostButton, miniModeButton]);
        screenshotButton.Click += (_, _) => RequestScreenshot();
        topMostButton.Click += (_, _) => SetTopMost(!TopMost);
        miniModeButton.Click += (_, _) => ToggleMiniMode();
        hints.SetToolTip(screenshotButton, "自动去黑边截取当前手机画面，保存 PNG 并复制到剪贴板。");
        left.Controls.Add(quickTools);
        left.Controls.Add(dimPhone); left.Controls.Add(controlStatus);
        left.Controls.Add(phoneTelemetry); left.Controls.Add(playbackStatus); left.Controls.Add(reconnectPlayer);
        hints.SetToolTip(reconnectPlayer, "仅重连本地画面播放器以清除累积缓冲延迟，不需要重新扫码。");
        reconnectPlayer.Click += (_, _) => ReconnectPlayer();
        hints.SetToolTip(dimPhone, "调至手机最低亮度，再点一次或停止投屏即可恢复。");
        dimPhone.Click += (_, _) =>
        {
            if (engine.PhoneDimmed is bool current)
                engine.SendControl(new ControlCommand("dim", Enabled: !current));
        };
        left.Controls.Add(new Label { Text = "电脑输入文字 / 传文件到手机", AutoSize = true, Margin = new Padding(0, 6, 0, 2) });
        left.Controls.Add(textInput);
        var textActions = new FlowLayoutPanel { Width = 275, Height = 38 };
        textActions.Controls.AddRange([sendTextButton, pasteClipboardButton, sendFileButton]);
        textInput.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; SendInputText(textInput.Text); } };
        sendTextButton.Click += (_, _) => SendInputText(textInput.Text);
        pasteClipboardButton.Click += (_, _) => SendClipboardText();
        sendFileButton.Click += (_, _) => ChooseAndSendFilesToPhone();
        left.Controls.Add(textActions);
        sound.Items.AddRange(new object[] { "手机播放", "电脑播放" });
        sound.SelectedIndex = 1;
        sound.SelectedIndexChanged += (_, _) =>
        {
            engine.SetAudioRoute(sound.SelectedIndex == 0 ? "phone" : "computer");
            _ = RunUiAsync(ApplySoundAsync, "切换声音路由");
        };
        left.Controls.Add(new Label { Text = "声音播放位置", AutoSize = true, Margin = new Padding(0, 6, 0, 2) });
        left.Controls.Add(sound);
        volumeBar.Value = Math.Clamp((int)Math.Round(settings.Volume * 100), 0, 100);
        volumeLabel.Text = $"电脑音量：{volumeBar.Value}%";
        volumeBar.ValueChanged += (_, _) =>
        {
            settings.Volume = volumeBar.Value / 100.0;
            volumeLabel.Text = $"电脑音量：{volumeBar.Value}%";
            settings.Save(appSettingsPath);
            ApplyVolume();
        };
        left.Controls.Add(volumeLabel);
        left.Controls.Add(volumeBar);
        qualityBox.Items.AddRange(new object[] { "流畅省电 (2 Mbps)", "均衡高清 (4 Mbps)", "超清高码 (6.5 Mbps)" });
        qualityBox.SelectedIndex = settings.Bitrate <= 2_500_000 ? 0 : settings.Bitrate >= 5_500_000 ? 2 : 1;
        qualityBox.SelectedIndexChanged += (_, _) =>
        {
            settings.Bitrate = qualityBox.SelectedIndex switch { 0 => 2_000_000, 2 => 6_500_000, _ => 4_000_000 };
            settings.Save(appSettingsPath);
            engine.SendControl(new ControlCommand("bitrate", Bitrate: settings.Bitrate));
        };
        left.Controls.Add(new Label { Text = "实时画质码率", AutoSize = true, Margin = new Padding(0, 4, 0, 2) });
        left.Controls.Add(qualityBox);
        usbModeButton.Click += (_, _) => _ = RunUiAsync(ToggleUsbModeAsync, "USB 极速通道");
        hints.SetToolTip(usbModeButton, "插上 USB 数据线并开启 USB 调试后，通过 adb reverse 走有线直连，绕开 Wi-Fi 干扰。");
        left.Controls.Add(usbModeButton);
        var extraRow = new FlowLayoutPanel { Width = 275, Height = 42, Margin = new Padding(0, 4, 0, 4) };
        extraRow.Controls.AddRange([historyButton, batchSaveButton, settingsButton]);
        historyButton.Click += (_, _) => SettingsDialogs.ShowHistory(this, saveHistory);
        batchSaveButton.Click += (_, _) => _ = RunUiAsync(BatchSaveFromDialogAsync, "批量下载");
        settingsButton.Click += (_, _) => OpenMoreSettings();
        left.Controls.Add(extraRow);
        left.Controls.Add(new Label { Text = "电脑的局域网地址", AutoSize = true });
        left.Controls.Add(addresses);
        var refresh = new Button { Text = "刷新二维码 / 停止投屏", Width = 270, Height = 42, Margin = new Padding(0, 15, 0, 10) };
        refresh.Click += (_, _) => Reset();
        left.Controls.Add(refresh);
        var apk = new Button { Text = "打开安卓安装包所在文件夹", Width = 270, Height = 38 };
        apk.Click += (_, _) => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", AppContext.BaseDirectory) { UseShellExecute = true });
        left.Controls.Add(apk);
        left.Controls.Add(new Label { Text = "单击画面可点击手机，按住拖动可滑动。\n需要在手机 App 开启无障碍控制。", Width = 275, Height = 65, ForeColor = Color.DimGray });
        var viewer = new Panel { Dock = DockStyle.Fill };
        viewer.Controls.Add(player); viewer.Controls.Add(placeholder);
        placeholder.BringToFront();
        var openSaved = new Button { Text = "打开保存文件夹", Width = 144 };
        openSaved.Click += (_, _) =>
        {
            var directory = savedDirectory == "" ? saveRoot : savedDirectory;
            Directory.CreateDirectory(directory);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", directory) { UseShellExecute = true });
        };
        smartSave.Click += (_, _) => _ = RunUiAsync(async () => { saveTask = SmartSaveAsync(); await saveTask; }, "智能保存");
        chooseSave.Click += (_, _) => ChooseSaveDirectory();
        stopSave.Click += (_, _) => _ = RunUiAsync(async () => { saveCancellation?.Cancel(); await StopAndAdvanceAsync(); }, "停止保存");
        foreach (var button in new[] { smartSave, stopSave, openSaved, quickToggle, quickKeyButton, chooseSave, fullScreenButton, exitFullScreen })
        {
            button.Dock = DockStyle.Fill; button.Height = 34; button.Margin = new Padding(0, 4, 8, 4);
            button.FlatStyle = FlatStyle.Flat; button.FlatAppearance.BorderColor = Color.FromArgb(207, 216, 227);
            button.BackColor = Color.White; button.ForeColor = Color.FromArgb(38, 50, 65); button.UseVisualStyleBackColor = false;
            button.FlatAppearance.MouseOverBackColor = Color.FromArgb(239, 246, 255);
        }
        smartSave.BackColor = Color.FromArgb(37, 99, 235); smartSave.ForeColor = Color.White;
        smartSave.FlatAppearance.BorderColor = smartSave.BackColor;
        smartSave.FlatAppearance.MouseOverBackColor = Color.FromArgb(29, 78, 216);
        smartSave.EnabledChanged += (_, _) => smartSave.BackColor = smartSave.Enabled ? Color.FromArgb(37, 99, 235) : Color.FromArgb(226, 232, 240);
        if (!smartSave.Enabled) smartSave.BackColor = Color.FromArgb(226, 232, 240);
        fullScreenButton.Margin = exitFullScreen.Margin = new Padding(0, 4, 0, 4);
        var actions = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 5, RowCount = 1, Margin = Padding.Empty };
        foreach (var width in new[] { 108, 108, 152 }) actions.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, width));
        actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); actions.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 96));
        actions.Controls.Add(smartSave, 0, 0); actions.Controls.Add(stopSave, 1, 0); actions.Controls.Add(openSaved, 2, 0); actions.Controls.Add(fullScreenButton, 4, 0);
        var shortcuts = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, Margin = Padding.Empty };
        shortcuts.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 124)); shortcuts.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 138)); shortcuts.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        shortcuts.Controls.Add(quickToggle, 0, 0); shortcuts.Controls.Add(quickKeyButton, 1, 0); shortcuts.Controls.Add(quickStatus, 2, 0);
        var destination = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, Margin = Padding.Empty };
        destination.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 56)); destination.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); destination.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 104));
        destination.Controls.Add(new Label { Text = "保存至", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Margin = Padding.Empty }, 0, 0);
        destination.Controls.Add(savePath, 1, 0); destination.Controls.Add(chooseSave, 2, 0); chooseSave.Margin = new Padding(0, 4, 0, 4);
        for (var row = 0; row < 3; row++) saveBar.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
        saveBar.RowStyles.Add(new RowStyle(SizeType.Absolute, 24)); saveBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        saveBar.Controls.Add(actions, 0, 0); saveBar.Controls.Add(shortcuts, 0, 1); saveBar.Controls.Add(destination, 0, 2); saveBar.Controls.Add(saveStatus, 0, 3);
        foreach (var control in new Control[] { savePath, saveStatus, quickStatus })
        {
            hints.SetToolTip(control, control.Text);
            control.TextChanged += (_, _) => hints.SetToolTip(control, control.Text);
        }
        fullScreenButton.Click += (_, _) => ToggleFullScreen(); exitFullScreen.Click += (_, _) => ToggleFullScreen();
        player.KeyDown += (_, e) =>
        {
            if (fullScreen && e.KeyCode == Keys.Escape)
            {
                e.SuppressKeyPress = true;
                BeginInvoke(new Action(() => { if (fullScreen) ToggleFullScreen(); }));
            }
        };
        exitFullScreen.Dock = DockStyle.Right;
        fullScreenBar.Controls.Add(new Label { Text = "全屏显示 · 按 Esc 返回操作栏", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, ForeColor = Color.White });
        fullScreenBar.Controls.Add(exitFullScreen);
        foreach (var b in new[] { miniScreenshot, miniTopMost, exitMiniButton })
        {
            b.FlatStyle = FlatStyle.Flat;
            b.BackColor = Color.FromArgb(38, 46, 61);
            b.ForeColor = Color.White;
            b.FlatAppearance.BorderColor = Color.FromArgb(71, 85, 105);
        }
        miniScreenshot.Click += (_, _) => RequestScreenshot();
        miniTopMost.Click += (_, _) => SetTopMost(!TopMost);
        exitMiniButton.Click += (_, _) => ToggleMiniMode();
        miniBar.Controls.Add(new Label { Text = "精简小窗", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, ForeColor = Color.White });
        miniBar.Controls.Add(miniScreenshot);
        miniBar.Controls.Add(miniTopMost);
        miniBar.Controls.Add(exitMiniButton);
        viewer.Controls.Add(saveBar); saveBar.SendToBack();
        viewer.Controls.Add(fullScreenBar); fullScreenBar.SendToBack();
        viewer.Controls.Add(miniBar); miniBar.SendToBack();
        Controls.Add(viewer); Controls.Add(left);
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
                await engine.PollAsync(); status.Text = engine.Status; RefreshPair();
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
                player.Visible = streaming; placeholder.Visible = !streaming;
                reconnectPlayer.Enabled = !closing && streaming && player.CoreWebView2 is not null;
                screenshotButton.Enabled = miniScreenshot.Enabled = !closing && streaming && player.CoreWebView2 is not null;
                qualityBox.Enabled = volDown.Enabled = volUp.Enabled = sendFileButton.Enabled = !closing && streaming;
                batchSaveButton.Enabled = !closing && streaming && saveCancellation is null && !engine.Recording.Active;
                freeRecordButton.Enabled = !closing && streaming && saveCancellation is null && !stoppingRecording;
                freeRecordButton.Text = engine.Recording.Active ? "停止录屏" : "自由录屏";
                UpdateTelemetryStatus(streaming);
                UpdatePlaybackStatus(streaming);
                back.Enabled = home.Enabled = recents.Enabled = notifications.Enabled = textInput.Enabled = sendTextButton.Enabled = pasteClipboardButton.Enabled = engine.CanControl;
                dimPhone.Enabled = engine.CanControl && engine.PhoneDimmed.HasValue;
                dimPhone.Text = engine.PhoneDimmed == true ? "恢复手机亮度" : "模拟息屏";
                if (!streaming) autoDimApplied = false;
                else if (settings.AutoDimOnConnect && !autoDimApplied && engine.CanControl && engine.PhoneDimmed == false)
                {
                    autoDimApplied = true;
                    engine.SendControl(new ControlCommand("dim", Enabled: true));
                }
                if (quickMode && (!engine.CanControl || DateTimeOffset.UtcNow - quickEnabledAt > TimeSpan.FromSeconds(4) && engine.Browser.State == "off")) SetQuickMode(false);
                quickToggle.Enabled = !closing && engine.CanControl && engine.Browser.Supported;
                if (quickMode) quickStatus.Text = engine.Recording.Active ? "录屏中，再按快捷键停止并划走。" : engine.Browser.State switch
                {
                    "running" => $"{(engine.Browser.Kind == "live" ? "直播" : engine.Browser.Kind == "images" ? "图集" : "视频")} · {engine.Browser.Remaining}秒后自动划走",
                    "paused" => "自动划动已暂停：保存中或等待重试。",
                    "next" => "正在进入下一条…",
                    "blocked" => "划动未完成，已暂停；请回推荐页后重开模式。",
                    _ => "等待抖音推荐内容；其他页面暂停划动。"
                };
                sound.Enabled = engine.HasAudio;
                controlStatus.Text = engine.CanControl ? "反向控制已就绪" : "反向控制：请在手机开启电脑控制";
                UpdateSaveButtons();
                if (engine.Recording.Active)
                {
                    var elapsed = DateTimeOffset.UtcNow - engine.Recording.StartedAt;
                    var limitHint = settings.MaxRecordingMinutes > 0 ? $" / 上限 {settings.MaxRecordingMinutes}分" : "";
                    saveStatus.Text = $"直播录屏中 {elapsed:mm\\:ss}{limitHint} · {(engine.HasAudio ? "画面+应用声音" : "仅画面，手机未传声音")}，结束时点“停止保存”。";
                    if (settings.MaxRecordingMinutes > 0 && elapsed >= TimeSpan.FromMinutes(settings.MaxRecordingMinutes) && !stoppingRecording)
                    {
                        _ = RunUiAsync(async () =>
                        {
                            await StopAndAdvanceAsync();
                            saveStatus.Text = $"已达 {settings.MaxRecordingMinutes} 分钟定时上限，直播录屏已自动停止并保存。";
                        }, "定时停止录屏");
                    }
                }
                else if (wasRecording) { savedDirectory = engine.Recording.DirectoryPath; saveStatus.Text = engine.Recording.Error == "" ? "投屏已断开，直播录屏已结束并保存在原目录。" : engine.Recording.Error; }
            }
            catch (Exception error) { ReceiverEngine.Log($"[UI:Poll] {error.GetType().Name}: {error.Message}"); }
            finally { polling = false; }
        };
        FormClosing += async (_, e) =>
        {
            if (closing) return;
            e.Cancel = true; closing = true; timer.Stop(); saveCancellation?.Cancel();
            SetQuickMode(false);
            if (saveTask is not null)
            {
                try { await saveTask; }
                catch (Exception error) { ReceiverEngine.Log($"[UI:CloseSave] {error.GetType().Name}: {error.Message}"); }
            }
            try { if (engine.Recording.Active) await StopRecordingAsync(); }
            catch (Exception error) { MessageBox.Show("录屏将保留在原目录：" + error.Message, "结束录屏"); }
            BeginInvoke(new Action(Close));
        };
        FormClosed += (_, _) =>
        {
            if (usbMode) _ = UsbTunnel.DisableAsync();
            tray.Visible = false; tray.Dispose();
            hints.Dispose(); hotkey.Dispose(); nextHotkey.Dispose(); pauseHotkey.Dispose(); bossHotkey.Dispose();
            player.Dispose(); engine.Dispose(); downloader.Dispose();
        };
    }

    private void SetTopMost(bool value)
    {
        TopMost = value;
        topMostButton.Text = value ? "置顶：开" : "置顶：关";
        miniTopMost.Text = value ? "置顶：开" : "置顶：关";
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
            MinimumSize = new Size(260, 420);
            miniMode = true;
            left.Visible = saveBar.Visible = fullScreenBar.Visible = false;
            miniBar.Visible = true;
            WindowState = FormWindowState.Normal;
            var screen = Screen.FromControl(this).WorkingArea;
            Bounds = new Rectangle(screen.Right - 380, screen.Bottom - 740, 360, 720);
            SetTopMost(true);
        }
        else
        {
            miniMode = false;
            miniBar.Visible = false;
            left.Visible = saveBar.Visible = true;
            MinimumSize = windowMinimumSize;
            Bounds = windowBounds;
            WindowState = windowState;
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
            fullScreen = true; left.Visible = saveBar.Visible = false; fullScreenBar.Visible = true;
            WindowState = FormWindowState.Normal; FormBorderStyle = FormBorderStyle.None; Bounds = screen;
        }
        else
        {
            fullScreen = false; fullScreenBar.Visible = false; left.Visible = saveBar.Visible = true;
            FormBorderStyle = FormBorderStyle.Sizable; MinimumSize = windowMinimumSize;
            Bounds = windowBounds; WindowState = windowState;
        }
        ResumeLayout(true); player.Parent!.PerformLayout();
    }

    protected override bool ProcessCmdKey(ref Message message, Keys keyData)
    {
        if (fullScreen && keyData == Keys.Escape) { ToggleFullScreen(); return true; }
        if (keyData == (Keys.Control | Keys.V) && !textInput.Focused && engine.CanControl)
        {
            SendClipboardText();
            return true;
        }
        return base.ProcessCmdKey(ref message, keyData);
    }

    private void UpdateSaveButtons()
    {
        smartSave.Enabled = !closing && saveCancellation is null && !engine.Recording.Active && engine.Status == "正在投屏";
        stopSave.Enabled = !closing && !stoppingRecording && (saveCancellation is not null || engine.Recording.Active);
        chooseSave.Enabled = !closing && saveCancellation is null && !engine.Recording.Active;
        quickKeyButton.Enabled = !closing && saveCancellation is null && !engine.Recording.Active && !stoppingRecording;
        engine.ReportSaveStatus(saveStatus.Text, saveCancellation is not null || stoppingRecording);
    }

    private void ChooseSaveDirectory()
    {
        if (saveCancellation is not null || engine.Recording.Active) return;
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
            saveRoot = directory; savedDirectory = ""; savePath.Text = directory;
            saveStatus.Text = "保存位置已更新，后续下载和录屏将使用此文件夹。";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        { MessageBox.Show("无法使用此保存文件夹：" + e.Message, "保存位置未修改"); }
    }

    private async Task SmartSaveAsync(bool shortcut = false)
    {
        if (saveCancellation is not null || engine.Recording.Active) return;
        using var cancellation = new CancellationTokenSource();
        saveCancellation = cancellation; UpdateSaveButtons();
        if (quickMode) engine.SendControl(new ControlCommand("browse-pause", Enabled: true));
        try
        {
            saveStatus.Text = "正在识别并在手机本地解析抖音内容，请稍候…";
            ContentInspection result;
            try { result = await engine.InspectContentAsync(cancellation.Token); }
            catch (Exception e) when (e is IOException or TimeoutException) { result = new("", Error: e.Message); }
            cancellation.Token.ThrowIfCancellationRequested();
            if (result.Kind == "live")
            {
                if (result.Error != "") throw new IOException(result.Error);
                await engine.StartRecordingAsync(GetSaveTargetDirectory("直播"), settings.RecordSegmentMinutes, "直播"); savedDirectory = engine.Recording.DirectoryPath;
            }
            else
            {
                var share = result.ShareText;
                var media = result.Media;
                if (media is null && share == "")
                {
                    if (shortcut) throw new IOException(result.Error == "" ? "未取得作品链接，请在抖音作品页面重试。" : result.Error);
                    share = AskShareLink(result.Error) ?? "";
                    if (share == "") { saveStatus.Text = "已取消智能保存。"; return; }
                    var link = DouyinDownload.ShareUri(share);
                    if (link.Host == "live.douyin.com" || link.AbsolutePath.Contains("/share/live/"))
                    {
                        await engine.StartRecordingAsync(GetSaveTargetDirectory("直播"), settings.RecordSegmentMinutes, "直播"); savedDirectory = engine.Recording.DirectoryPath; return;
                    }
                    saveStatus.Text = "正在使用手机本地解析器处理分享链接…";
                    result = await engine.ResolveContentAsync(share, cancellation.Token);
                    media = result.Media;
                }
                if (media is null)
                {
                    throw new IOException(result.ParseError == "" ? "手机未返回当前作品的媒体地址，请重新取得分享链接。" : "手机本地解析失败：" + result.ParseError);
                }
                if (media.Kind == "live")
                {
                    await engine.StartRecordingAsync(GetSaveTargetDirectory("直播"), settings.RecordSegmentMinutes, "直播"); savedDirectory = engine.Recording.DirectoryPath;
                }
                else
                {
                    if (settings.SkipDuplicates && saveHistory.FindExisting(media.Id) is { } existing)
                    {
                        savedDirectory = Path.GetDirectoryName(existing.Files[0]) ?? saveRoot;
                        saveStatus.Text = $"已保存过该作品（自动跳过）：{media.Id}";
                        if (quickMode) engine.SendControl(new ControlCommand("next"));
                    }
                    else
                    {
                        var targetRoot = GetSaveTargetDirectory(media.Kind == "images" ? "图集" : "视频");
                        var files = await downloader.SaveAsync(media, targetRoot, new Progress<string>(text => saveStatus.Text = text), cancellation.Token,
                            settings.IncludeTitleInFilename, settings.SaveCaptionTxt, share);
                        savedDirectory = Path.GetDirectoryName(files[0])!;
                        saveHistory.Add(new SaveRecord(media.Id, media.Kind, media.Title, files, DateTimeOffset.UtcNow, share));
                        saveStatus.Text = media.Kind == "images" ? $"已保存图集，共 {files.Length} 张图片。" : "抖音视频已下载完成。";
                        if (quickMode) engine.SendControl(new ControlCommand("next"));
                    }
                }
            }
        }
        catch (OperationCanceledException) { saveStatus.Text = "已取消保存，未完成文件保留在保存文件夹。"; }
        catch (Exception e) { saveStatus.Text = "保存失败：" + e.Message; if (!shortcut && !quickMode) MessageBox.Show(e.Message, "智能保存未完成"); }
        finally { saveCancellation = null; UpdateSaveButtons(); }
    }

    private async Task StopRecordingAsync()
    {
        saveStatus.Text = "正在结束录屏、去除画布留白并保存…";
        var files = await engine.Recording.StopAsync();
        savedDirectory = engine.Recording.DirectoryPath;
        if (files.Length > 0)
            saveHistory.Add(new SaveRecord("live-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"), "live", "直播录屏", files, DateTimeOffset.UtcNow));
        saveStatus.Text = files.Length > 0 ? $"直播录屏已保存，共 {files.Length} 个视频。" : "录制太短，尚未生成视频，请至少录制 2 秒。";
    }

    private async Task QuickActionAsync()
    {
        if (!quickMode || closing || stoppingRecording) return;
        if (engine.Recording.Active) { await StopAndAdvanceAsync(); return; }
        if (saveCancellation is not null) { saveStatus.Text = "正在处理上一条，请稍候。"; return; }
        if (!engine.CanControl) { SetQuickMode(false); return; }
        saveTask = SmartSaveAsync(true); await saveTask;
    }

    private async Task StopAndAdvanceAsync()
    {
        if (!engine.Recording.Active || stoppingRecording) return;
        stoppingRecording = true; UpdateSaveButtons();
        try { await StopRecordingAsync(); if (quickMode) engine.SendControl(new ControlCommand("next")); }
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
        if (enabled && (saveCancellation is not null || engine.Recording.Active)) engine.SendControl(new ControlCommand("browse-pause", Enabled: true));
        quickToggle.Text = enabled ? "快捷保存：开" : "快捷保存：关";
        quickToggle.BackColor = enabled ? Color.FromArgb(219, 234, 254) : Color.White;
        if (!enabled) quickStatus.Text = error ?? "已关闭全局快捷键和自动划动。";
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
                quickKey = selected; quickKeyButton.Text = "快捷键：" + GlobalHotkey.Describe(quickKey);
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
        var save = new Button { Text = "识别并保存", Left = 350, Top = 155, Width = 110, DialogResult = DialogResult.OK };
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
            var options = new CoreWebView2EnvironmentOptions { AdditionalBrowserArguments =
                "--autoplay-policy=no-user-gesture-required --disable-backgrounding-occluded-windows --disable-renderer-backgrounding --disable-background-timer-throttling" };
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
                });
                """);
            using (var script = new StreamReader(typeof(MainForm).Assembly.GetManifestResourceStream("LanMirror.PlaybackProbe.js")!))
                await player.CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync(await script.ReadToEndAsync());
            using (var script = new StreamReader(typeof(MainForm).Assembly.GetManifestResourceStream("LanMirror.DisplayLayout.js")!))
                await player.CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync(await script.ReadToEndAsync());
            addresses.SelectedIndexChanged += (_, _) => Reset();
            RefreshPair(); timer.Start();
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
            if (wasRecording) { savedDirectory = engine.Recording.DirectoryPath; saveStatus.Text = engine.Recording.Error == "" ? "投屏已停止，直播录屏已结束。" : engine.Recording.Error; }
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
            savedDirectory = shotDir;
            saveHistory.Add(new SaveRecord("shot-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"), "screenshot", fileName, [path], DateTimeOffset.UtcNow));
            saveStatus.Text = $"截屏已保存并复制到剪贴板：{fileName}";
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
        if (saveCancellation is not null || engine.Status != "正在投屏") return;
        await engine.StartRecordingAsync(GetSaveTargetDirectory("直播"), settings.RecordSegmentMinutes, "录屏");
        savedDirectory = engine.Recording.DirectoryPath;
        saveStatus.Text = "已开始自由录屏（停止后自动去除画布黑边保存）。";
        UpdateSaveButtons();
    }

    private async Task ToggleUsbModeAsync()
    {
        usbModeButton.Enabled = false;
        try
        {
            if (!usbMode)
            {
                var serial = await UsbTunnel.EnableAsync(ReceiverEngine.PairPort);
                usbMode = true;
                usbModeButton.Text = $"USB 极速通道：开（{serial[..Math.Min(8, serial.Length)]}）";
                saveStatus.Text = "USB 极速通道已开启，请在手机点击“USB 有线极速直连”。";
            }
            else
            {
                await UsbTunnel.DisableAsync(ReceiverEngine.PairPort);
                usbMode = false;
                usbModeButton.Text = "USB 极速通道：关";
                saveStatus.Text = "已关闭 USB 极速通道。";
            }
        }
        catch (Exception e) { saveStatus.Text = "USB 通道切换失败：" + e.Message; }
        finally { usbModeButton.Enabled = true; }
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

    private async Task BatchSaveFromDialogAsync()
    {
        if (saveCancellation is not null || engine.Recording.Active || engine.Status != "正在投屏") return;
        var lines = SettingsDialogs.AskBatchLinks(this);
        if (lines is null || lines.Length == 0) return;
        var validLines = new List<string>();
        foreach (var line in lines)
        {
            try { DouyinDownload.ShareUri(line); validLines.Add(line); }
            catch (IOException) { }
        }
        if (validLines.Count == 0) { saveStatus.Text = "未在粘贴内容中找到有效的抖音链接。"; return; }
        using var cancellation = new CancellationTokenSource();
        saveCancellation = cancellation; UpdateSaveButtons();
        int done = 0, skipped = 0, failed = 0;
        try
        {
            for (var i = 0; i < validLines.Count; i++)
            {
                cancellation.Token.ThrowIfCancellationRequested();
                saveStatus.Text = $"批量下载 ({i + 1}/{validLines.Count})：正在解析…";
                try
                {
                    var result = await engine.ResolveContentAsync(validLines[i], cancellation.Token);
                    var media = result.Media;
                    if (media is null || media.Kind == "live") { failed++; continue; }
                    if (settings.SkipDuplicates && saveHistory.FindExisting(media.Id) is not null) { skipped++; continue; }
                    var targetRoot = GetSaveTargetDirectory(media.Kind == "images" ? "图集" : "视频");
                    var files = await downloader.SaveAsync(media, targetRoot,
                        new Progress<string>(t => saveStatus.Text = $"批量下载 ({i + 1}/{validLines.Count})：{t}"),
                        cancellation.Token, settings.IncludeTitleInFilename, settings.SaveCaptionTxt, validLines[i]);
                    savedDirectory = Path.GetDirectoryName(files[0])!;
                    saveHistory.Add(new SaveRecord(media.Id, media.Kind, media.Title, files, DateTimeOffset.UtcNow, validLines[i]));
                    done++;
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception) { failed++; }
            }
            saveStatus.Text = $"批量下载完成：成功 {done}，跳过重复 {skipped}，失败 {failed}。";
        }
        catch (OperationCanceledException) { saveStatus.Text = $"已取消批量下载（已完成 {done} 条）。"; }
        finally { saveCancellation = null; UpdateSaveButtons(); }
    }

    private void UpdateTelemetryStatus(bool streaming)
    {
        if (!streaming || engine.Telemetry is not { } t)
        {
            phoneTelemetry.ForeColor = Color.FromArgb(82, 96, 109);
            phoneTelemetry.Text = "手机状态：等待连接";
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
                engine.LowLatencyMode = settings.LowLatencyMode;
                settings.Save(appSettingsPath);
                ApplyBossHotkey();
                if (!quickMode) quickStatus.Text = $"开启后，全局按键保存，{settings.BrowseSeconds}秒未保存自动划走。";
                if (engine.CanControl) engine.SendControl(new ControlCommand("browse-config", Seconds: settings.BrowseSeconds));
                if (lowLatencyChanged && player.CoreWebView2 is not null && engine.Status == "正在投屏")
                {
                    lastSentScreen = default;
                    player.Source = new Uri(engine.PlayerUri);
                }
                saveStatus.Text = lowLatencyChanged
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
            playbackStatus.ForeColor = Color.FromArgb(82, 96, 109);
            playbackStatus.Text = "画面状态：等待连接";
            return;
        }
        var (stats, updatedAt) = engine.LatestPlayback;
        if (stats is null || DateTimeOffset.UtcNow - updatedAt > TimeSpan.FromSeconds(5))
        {
            playbackStatus.ForeColor = Color.FromArgb(82, 96, 109);
            playbackStatus.Text = "画面状态：正在同步…";
            return;
        }
        var delayMs = stats.ReceiveToDisplayMs ?? stats.JitterBufferMs;
        playbackStatus.ForeColor = stats.JitterBufferMs > 250 || delayMs > 300
            ? Color.FromArgb(180, 83, 9)
            : Color.FromArgb(22, 101, 52);
        var modeTag = engine.LowLatencyMode ? "极速" : "同步";
        playbackStatus.Text = $"画面：{stats.FramesPerSecond:F0} fps · 缓冲 {stats.JitterBufferMs:F0} ms（{modeTag}）";
        hints.SetToolTip(playbackStatus, $"视频缓冲：{stats.JitterBufferMs:F0} ms · 音频缓冲：{stats.AudioJitterBufferMs:F0} ms · 渲染延迟：{delayMs:F0} ms · 解码：{stats.DecodeMs:F1} ms");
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
        var old = qr.Image; qr.Image = new Bitmap(stream); old?.Dispose();
        status.Text = engine.Status;
        player.Visible = false; placeholder.Visible = true;
        if (player.CoreWebView2 is not null) player.Source = new Uri(engine.PlayerUri);
    }
}
