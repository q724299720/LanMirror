using System.Diagnostics;

namespace LanMirror;

internal static class SettingsDialogs
{
    public static bool ShowSettings(IWin32Window owner, AppSettings settings, TrustedDevices trusted, Action? onClearTrusted)
    {
        using var dialog = new Form
        {
            Text = "更多设置 · 延迟 / 保存 / 快捷 / 录屏 / 托盘 / 设备",
            Width = 560,
            Height = 655,
            StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MinimizeBox = false,
            MaximizeBox = false,
            Font = new Font("Microsoft YaHei UI", 9.5f)
        };

        var y = 14;
        CheckBox AddCheck(string text, bool value)
        {
            var box = new CheckBox { Text = text, Checked = value, Left = 20, Top = y, Width = 505, Height = 25 };
            dialog.Controls.Add(box);
            y += 28;
            return box;
        }

        var lowLatency = AddCheck("无线极速低延迟模式（音画解耦播放，避免音频抖动拖慢画面）", settings.LowLatencyMode);
        var skipDup = AddCheck("抖音保存自动去重（已保存且文件仍在时自动跳过）", settings.SkipDuplicates);
        var includeTitle = AddCheck("文件名包含作品标题/文案摘要（自动清洗非法字符）", settings.IncludeTitleInFilename);
        var saveCaption = AddCheck("同时保存配套文案与分享链接 .txt 文件", settings.SaveCaptionTxt);
        var autoDim = AddCheck("手机投屏连接后自动启用“模拟息屏”", settings.AutoDimOnConnect);
        var minTray = AddCheck("最小化窗口时隐藏到系统托盘（全局快捷键与录屏持续运行）", settings.MinimizeToTray);

        y += 6;
        dialog.Controls.Add(new Label { Text = "自动归档子目录：", Left = 20, Top = y + 4, Width = 145, Height = 24 });
        var archiveKeys = new[] { "none", "date", "type", "date-type" };
        var archiveBox = new ComboBox { Left = 170, Top = y, Width = 335, DropDownStyle = ComboBoxStyle.DropDownList };
        archiveBox.Items.AddRange(new object[] { "不自动建子目录（直接存于保存目录）", "按日期分目录（yyyy-MM-dd）", "按类型分目录（视频 / 图集 / 直播 / 截屏）", "按日期 + 类型分目录（yyyy-MM-dd/类型）" });
        archiveBox.SelectedIndex = Math.Max(0, Array.IndexOf(archiveKeys, settings.ArchiveMode));
        dialog.Controls.Add(archiveBox);
        y += 36;

        NumericUpDown AddNumeric(string label, int min, int max, int value, string suffix)
        {
            dialog.Controls.Add(new Label { Text = label, Left = 20, Top = y + 3, Width = 225, Height = 24 });
            var num = new NumericUpDown { Left = 250, Top = y, Width = 90, Minimum = min, Maximum = max, Value = Math.Clamp(value, min, max) };
            dialog.Controls.Add(num);
            dialog.Controls.Add(new Label { Text = suffix, Left = 348, Top = y + 3, Width = 175, Height = 24, ForeColor = Color.DimGray });
            y += 32;
            return num;
        }

        var browseSec = AddNumeric("自动划动倒计时：", 3, 120, settings.BrowseSeconds, "秒（默认 15 秒）");
        var maxRec = AddNumeric("录屏定时自动停止：", 0, 360, settings.MaxRecordingMinutes, "分钟（0 = 不限制）");
        var segRec = AddNumeric("录屏安全分段时长：", 5, 180, settings.RecordSegmentMinutes, "分钟/段（默认 30）");

        y += 6;
        Keys nextKey = (Keys)settings.NextHotkey;
        Keys pauseKey = (Keys)settings.PauseHotkey;
        Keys bossKey = (Keys)settings.BossHotkey;

        void AddHotkeyRow(string label, Func<Keys> getKey, Action<Keys> setKey)
        {
            dialog.Controls.Add(new Label { Text = label, Left = 20, Top = y + 4, Width = 190, Height = 24 });
            var field = new TextBox
            {
                Left = 215, Top = y, Width = 205, ReadOnly = true,
                Text = getKey() == Keys.None ? "未设置（点击后按键）" : GlobalHotkey.Describe(getKey())
            };
            field.KeyDown += (_, e) =>
            {
                if (e.KeyCode == Keys.Tab) return;
                e.SuppressKeyPress = true;
                if (e.KeyCode is Keys.Back or Keys.Delete)
                {
                    setKey(Keys.None);
                    field.Text = "未设置（点击后按键）";
                    return;
                }
                if (GlobalHotkey.Valid(e.KeyData))
                {
                    setKey(e.KeyData);
                    field.Text = GlobalHotkey.Describe(e.KeyData);
                }
            };
            var clear = new Button { Text = "清除", Left = 430, Top = y - 1, Width = 75, Height = 28 };
            clear.Click += (_, _) => { setKey(Keys.None); field.Text = "未设置（点击后按键）"; };
            dialog.Controls.AddRange([field, clear]);
            y += 34;
        }

        AddHotkeyRow("全局“下一条”快捷键：", () => nextKey, k => nextKey = k);
        AddHotkeyRow("全局“暂停划动”快捷键：", () => pauseKey, k => pauseKey = k);
        AddHotkeyRow("全局“老板键”(隐藏/恢复)：", () => bossKey, k => bossKey = k);

        y += 8;
        var trustLabel = new Label { Text = $"已记住的免扫码信任手机：{trusted.Count} 台", Left = 20, Top = y + 5, Width = 310, Height = 24 };
        var clearTrusted = new Button { Text = "清除信任设备", Left = 370, Top = y, Width = 135, Height = 30, Enabled = trusted.Count > 0 };
        clearTrusted.Click += (_, _) =>
        {
            trusted.Clear();
            onClearTrusted?.Invoke();
            trustLabel.Text = "已记住的免扫码信任手机：0 台";
            clearTrusted.Enabled = false;
        };
        dialog.Controls.AddRange([trustLabel, clearTrusted]);
        y += 44;

        var save = new Button { Text = "保存设置", Left = 305, Top = y, Width = 96, Height = 34, DialogResult = DialogResult.OK };
        var cancel = new Button { Text = "取消", Left = 410, Top = y, Width = 96, Height = 34, DialogResult = DialogResult.Cancel };
        dialog.Controls.AddRange([save, cancel]);
        dialog.AcceptButton = save;
        dialog.CancelButton = cancel;

        if (dialog.ShowDialog(owner) != DialogResult.OK) return false;
        settings.LowLatencyMode = lowLatency.Checked;
        settings.SkipDuplicates = skipDup.Checked;
        settings.IncludeTitleInFilename = includeTitle.Checked;
        settings.SaveCaptionTxt = saveCaption.Checked;
        settings.AutoDimOnConnect = autoDim.Checked;
        settings.MinimizeToTray = minTray.Checked;
        settings.ArchiveMode = archiveKeys[Math.Clamp(archiveBox.SelectedIndex, 0, archiveKeys.Length - 1)];
        settings.BrowseSeconds = (int)browseSec.Value;
        settings.MaxRecordingMinutes = (int)maxRec.Value;
        settings.RecordSegmentMinutes = (int)segRec.Value;
        settings.NextHotkey = (int)nextKey;
        settings.PauseHotkey = (int)pauseKey;
        settings.BossHotkey = (int)bossKey;
        return true;
    }

    public static void ShowHistory(IWin32Window owner, SaveHistory history)
    {
        using var dialog = new Form
        {
            Text = "保存历史记录（双击打开文件）",
            Width = 760,
            Height = 480,
            StartPosition = FormStartPosition.CenterParent,
            MinimizeBox = false,
            Font = new Font("Microsoft YaHei UI", 9.5f)
        };

        var list = new ListView
        {
            Dock = DockStyle.Fill,
            View = View.Details,
            FullRowSelect = true,
            GridLines = true,
            MultiSelect = false
        };
        list.Columns.Add("保存时间", 145);
        list.Columns.Add("类型", 65);
        list.Columns.Add("作品ID / 名称", 180);
        list.Columns.Add("标题/路径", 340);

        void Populate()
        {
            list.Items.Clear();
            foreach (var rec in history.Snapshot())
            {
                var firstFile = rec.Files.FirstOrDefault() ?? "";
                var kindText = rec.Kind switch { "images" => "图集", "live" => "录屏", "screenshot" => "截屏", "file" => "文件", _ => "视频" };
                var item = new ListViewItem(rec.SavedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss"));
                item.SubItems.Add(kindText);
                item.SubItems.Add(rec.Id);
                item.SubItems.Add(string.IsNullOrWhiteSpace(rec.Title) ? firstFile : $"{rec.Title} ({Path.GetFileName(firstFile)})");
                item.Tag = rec;
                list.Items.Add(item);
            }
        }
        Populate();

        void OpenSelectedFile()
        {
            if (list.SelectedItems.Count == 0 || list.SelectedItems[0].Tag is not SaveRecord rec) return;
            var file = rec.Files.FirstOrDefault(File.Exists);
            if (file is null) { MessageBox.Show(dialog, "文件已移动或删除。", "无法打开"); return; }
            Process.Start(new ProcessStartInfo(file) { UseShellExecute = true });
        }

        list.DoubleClick += (_, _) => OpenSelectedFile();

        var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 46, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(8, 6, 8, 6) };
        var close = new Button { Text = "关闭", Width = 78, Height = 32, DialogResult = DialogResult.OK };
        var openFile = new Button { Text = "打开文件", Width = 88, Height = 32 };
        var openFolder = new Button { Text = "定位文件夹", Width = 98, Height = 32 };
        var extractMp3 = new Button { Text = "提取 MP3", Width = 92, Height = 32 };
        var removeOne = new Button { Text = "移除记录", Width = 88, Height = 32 };
        var clearAll = new Button { Text = "清空记录", Width = 88, Height = 32 };

        openFile.Click += (_, _) => OpenSelectedFile();
        openFolder.Click += (_, _) =>
        {
            if (list.SelectedItems.Count == 0 || list.SelectedItems[0].Tag is not SaveRecord rec) return;
            var file = rec.Files.FirstOrDefault(File.Exists);
            if (file is not null) Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{file}\"") { UseShellExecute = true });
            else MessageBox.Show(dialog, "文件已移动或删除。", "无法定位");
        };
        extractMp3.Click += async (_, _) =>
        {
            if (list.SelectedItems.Count == 0 || list.SelectedItems[0].Tag is not SaveRecord rec) return;
            var file = rec.Files.FirstOrDefault(f => File.Exists(f) && f.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase));
            if (file is null) { MessageBox.Show(dialog, "请选择一条已存在的 MP4 视频或录屏记录。", "提取 MP3"); return; }
            extractMp3.Enabled = false; extractMp3.Text = "提取中…";
            try
            {
                var mp3 = await RecordingCrop.ExtractMp3Async(file);
                MessageBox.Show(dialog, "已提取 MP3 音频：\n" + mp3, "提取完成");
            }
            catch (Exception e) { MessageBox.Show(dialog, "提取 MP3 失败：" + e.Message, "提取失败"); }
            finally { extractMp3.Enabled = true; extractMp3.Text = "提取 MP3"; }
        };
        removeOne.Click += (_, _) =>
        {
            if (list.SelectedItems.Count == 0 || list.SelectedItems[0].Tag is not SaveRecord rec) return;
            history.Remove(rec.Id);
            Populate();
        };
        clearAll.Click += (_, _) =>
        {
            if (MessageBox.Show(dialog, "清空后不会删除硬盘文件，仅清除去重索引和历史列表。确定清空？", "清空保存记录", MessageBoxButtons.YesNo) == DialogResult.Yes)
            {
                history.Clear();
                Populate();
            }
        };

        bottom.Controls.AddRange([close, openFile, openFolder, extractMp3, removeOne, clearAll]);
        dialog.Controls.Add(list);
        dialog.Controls.Add(bottom);
        dialog.ShowDialog(owner);
    }

    public static string[]? AskBatchLinks(IWin32Window owner)
    {
        using var dialog = new Form
        {
            Text = "批量下载抖音分享链接",
            Width = 620,
            Height = 360,
            StartPosition = FormStartPosition.CenterParent,
            MinimizeBox = false,
            MaximizeBox = false,
            Font = new Font("Microsoft YaHei UI", 9.5f)
        };
        var hint = new Label
        {
            Text = "每行粘贴一条抖音分享文字或链接（支持自动去重与排队解析下载，需要手机正在投屏）：",
            Left = 16, Top = 14, Width = 575, Height = 36
        };
        var input = new TextBox
        {
            Left = 16, Top = 56, Width = 572, Height = 205,
            Multiline = true, ScrollBars = ScrollBars.Vertical, AcceptsReturn = true
        };
        var start = new Button { Text = "开始批量下载", Left = 355, Top = 272, Width = 120, Height = 34, DialogResult = DialogResult.OK };
        var cancel = new Button { Text = "取消", Left = 486, Top = 272, Width = 100, Height = 34, DialogResult = DialogResult.Cancel };
        dialog.Controls.AddRange([hint, input, start, cancel]);
        dialog.CancelButton = cancel;
        if (dialog.ShowDialog(owner) != DialogResult.OK) return null;
        return input.Text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    public static (bool Allowed, bool Trust) ConfirmDirectConnect(IWin32Window owner, string deviceName)
    {
        using var dialog = new Form
        {
            Text = "局域网一键连接请求",
            Width = 440,
            Height = 205,
            StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MinimizeBox = false,
            MaximizeBox = false,
            TopMost = true,
            Font = new Font("Microsoft YaHei UI", 10f)
        };
        var msg = new Label
        {
            Text = $"局域网内的手机「{deviceName}」请求直接投屏到此电脑。\n是否允许连接？",
            Left = 20, Top = 18, Width = 390, Height = 54
        };
        var trust = new CheckBox
        {
            Text = "记住此手机（下次自动放行，无需再确认或扫码）",
            Checked = true,
            Left = 20, Top = 78, Width = 390, Height = 26
        };
        var allow = new Button { Text = "允许连接", Left = 200, Top = 120, Width = 100, Height = 34, DialogResult = DialogResult.OK };
        var deny = new Button { Text = "拒绝", Left = 310, Top = 120, Width = 95, Height = 34, DialogResult = DialogResult.Cancel };
        dialog.Controls.AddRange([msg, trust, allow, deny]);
        dialog.AcceptButton = allow;
        dialog.CancelButton = deny;
        return dialog.ShowDialog(owner) == DialogResult.OK ? (true, trust.Checked) : (false, false);
    }
}
