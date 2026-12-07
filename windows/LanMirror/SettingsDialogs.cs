using System.Diagnostics;

namespace LanMirror;

internal static class SettingsDialogs
{
    public static bool ShowSettings(IWin32Window owner, AppSettings settings, TrustedDevices trusted, Action? onClearTrusted)
    {
        using var dialog = new Form
        {
            Text = "更多设置 · 传输 / 延迟 / 剪贴板 / 保存 / 快捷 / 录屏",
            Width = 590,
            Height = 680,
            StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MinimizeBox = false,
            MaximizeBox = false,
            Font = new Font("Microsoft YaHei UI", 9.5f)
        };

        var body = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
        var footer = new Panel { Dock = DockStyle.Bottom, Height = 52, BackColor = Color.FromArgb(248, 250, 252) };
        var save = new Button { Text = "保存设置", Left = 355, Top = 9, Width = 96, Height = 34, DialogResult = DialogResult.OK };
        var cancel = new Button { Text = "取消", Left = 460, Top = 9, Width = 96, Height = 34, DialogResult = DialogResult.Cancel };
        footer.Controls.AddRange([save, cancel]);

        var y = 14;
        CheckBox AddCheck(string text, bool value)
        {
            var box = new CheckBox { Text = text, Checked = value, Left = 20, Top = y, Width = 525, Height = 25 };
            body.Controls.Add(box);
            y += 28;
            return box;
        }

        var lowLatency = AddCheck("无线极速低延迟模式（音画解耦播放，避免音频抖动拖慢画面）", settings.LowLatencyMode);
        var preferUdp = AddCheck("局域网优先 RTSP/UDP 传输（需防火墙放行 8554/8000，受限时自动回退 TCP）", settings.PreferUdpLan);
        var autoAbr = AddCheck("智能动态码率 ABR（网络抖动自动降档保流畅，稳定后自动回升）", settings.AutoBitrate);
        var watchClip = AddCheck("剪贴板自动监听抖音链接（复制分享链接自动入队后台下载）", settings.WatchClipboardLinks);
        var syncPhoneClip = AddCheck("双向剪贴板同步（手机复制文字自动同步到电脑剪贴板）", settings.SyncPhoneClipboard);
        var checkUpdates = AddCheck("启动时自动检查 GitHub Releases 新版本", settings.CheckUpdatesOnStartup);
        var skipDup = AddCheck("抖音保存自动去重（已保存且文件仍在时自动跳过）", settings.SkipDuplicates);
        var includeTitle = AddCheck("文件名包含作品标题/文案摘要（自动清洗非法字符）", settings.IncludeTitleInFilename);
        var saveCaption = AddCheck("同时保存配套文案与分享链接 .txt 文件", settings.SaveCaptionTxt);
        var autoDim = AddCheck("手机投屏连接后自动启用“模拟息屏”", settings.AutoDimOnConnect);
        var minTray = AddCheck("最小化窗口时隐藏到系统托盘（全局快捷键与录屏持续运行）", settings.MinimizeToTray);

        y += 6;
        body.Controls.Add(new Label { Text = "自动归档子目录：", Left = 20, Top = y + 4, Width = 145, Height = 24 });
        var archiveKeys = new[] { "none", "date", "type", "date-type" };
        var archiveBox = new ComboBox { Left = 170, Top = y, Width = 355, DropDownStyle = ComboBoxStyle.DropDownList };
        archiveBox.Items.AddRange(new object[] { "不自动建子目录（直接存于保存目录）", "按日期分目录（yyyy-MM-dd）", "按类型分目录（视频 / 图集 / 直播 / 截屏）", "按日期 + 类型分目录（yyyy-MM-dd/类型）" });
        archiveBox.SelectedIndex = Math.Max(0, Array.IndexOf(archiveKeys, settings.ArchiveMode));
        body.Controls.Add(archiveBox);
        y += 36;

        NumericUpDown AddNumeric(string label, int min, int max, int value, string suffix)
        {
            body.Controls.Add(new Label { Text = label, Left = 20, Top = y + 3, Width = 225, Height = 24 });
            var num = new NumericUpDown { Left = 250, Top = y, Width = 90, Minimum = min, Maximum = max, Value = Math.Clamp(value, min, max) };
            body.Controls.Add(num);
            body.Controls.Add(new Label { Text = suffix, Left = 348, Top = y + 3, Width = 195, Height = 24, ForeColor = Color.DimGray });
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
            body.Controls.Add(new Label { Text = label, Left = 20, Top = y + 4, Width = 190, Height = 24 });
            var field = new TextBox
            {
                Left = 215, Top = y, Width = 225, ReadOnly = true,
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
            var clear = new Button { Text = "清除", Left = 450, Top = y - 1, Width = 75, Height = 28 };
            clear.Click += (_, _) => { setKey(Keys.None); field.Text = "未设置（点击后按键）"; };
            body.Controls.AddRange([field, clear]);
            y += 34;
        }

        AddHotkeyRow("全局“下一条”快捷键：", () => nextKey, k => nextKey = k);
        AddHotkeyRow("全局“暂停划动”快捷键：", () => pauseKey, k => pauseKey = k);
        AddHotkeyRow("全局“老板键”(隐藏/恢复)：", () => bossKey, k => bossKey = k);

        y += 8;
        var trustLabel = new Label { Text = $"已记住的免扫码信任手机：{trusted.Count} 台", Left = 20, Top = y + 5, Width = 330, Height = 24 };
        var clearTrusted = new Button { Text = "清除信任设备", Left = 390, Top = y, Width = 135, Height = 30, Enabled = trusted.Count > 0 };
        clearTrusted.Click += (_, _) =>
        {
            trusted.Clear();
            onClearTrusted?.Invoke();
            trustLabel.Text = "已记住的免扫码信任手机：0 台";
            clearTrusted.Enabled = false;
        };
        body.Controls.AddRange([trustLabel, clearTrusted]);
        y += 44;
        body.Controls.Add(new Label { Left = 20, Top = y, Height = 8, Width = 10 });

        dialog.Controls.Add(body);
        dialog.Controls.Add(footer);
        dialog.AcceptButton = save;
        dialog.CancelButton = cancel;

        if (dialog.ShowDialog(owner) != DialogResult.OK) return false;
        settings.LowLatencyMode = lowLatency.Checked;
        settings.PreferUdpLan = preferUdp.Checked;
        settings.AutoBitrate = autoAbr.Checked;
        settings.WatchClipboardLinks = watchClip.Checked;
        settings.SyncPhoneClipboard = syncPhoneClip.Checked;
        settings.CheckUpdatesOnStartup = checkUpdates.Checked;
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
            Text = "保存素材库（缩略图预览 · 搜索筛选 · 双击打开）",
            Width = 900,
            Height = 560,
            StartPosition = FormStartPosition.CenterParent,
            MinimizeBox = false,
            Font = new Font("Microsoft YaHei UI", 9.5f)
        };

        var topBar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 42, Padding = new Padding(10, 6, 10, 4), WrapContents = false };
        var searchBox = new TextBox { Width = 320, PlaceholderText = "搜索标题 / 作品ID / 文件名…" };
        var kindFilter = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 120 };
        kindFilter.Items.AddRange(new object[] { "全部类型", "视频", "图集", "录屏", "截屏", "文件" });
        kindFilter.SelectedIndex = 0;
        var countLabel = new Label { AutoSize = true, Padding = new Padding(8, 5, 0, 0), ForeColor = Color.FromArgb(71, 85, 105) };
        topBar.Controls.AddRange([searchBox, kindFilter, countLabel]);

        using var thumbs = new ImageList { ImageSize = new Size(48, 48), ColorDepth = ColorDepth.Depth32Bit };
        thumbs.Images.Add("default", CreateBadgeThumb("媒体", Color.FromArgb(226, 232, 240), Color.FromArgb(51, 65, 85)));
        thumbs.Images.Add("video", CreateBadgeThumb("视频", Color.FromArgb(219, 234, 254), Color.FromArgb(29, 78, 216)));
        thumbs.Images.Add("images", CreateBadgeThumb("图集", Color.FromArgb(220, 252, 231), Color.FromArgb(22, 101, 52)));
        thumbs.Images.Add("live", CreateBadgeThumb("录屏", Color.FromArgb(254, 226, 226), Color.FromArgb(185, 28, 28)));
        thumbs.Images.Add("screenshot", CreateBadgeThumb("截屏", Color.FromArgb(243, 232, 255), Color.FromArgb(107, 33, 168)));
        thumbs.Images.Add("file", CreateBadgeThumb("文件", Color.FromArgb(254, 243, 199), Color.FromArgb(146, 64, 14)));

        var list = new ListView
        {
            Dock = DockStyle.Fill,
            View = View.Details,
            FullRowSelect = true,
            GridLines = true,
            MultiSelect = false,
            SmallImageList = thumbs
        };
        list.Columns.Add("预览 / 保存时间", 205);
        list.Columns.Add("类型", 60);
        list.Columns.Add("大小", 92);
        list.Columns.Add("作品ID / 名称", 170);
        list.Columns.Add("标题 / 路径", 330);

        using var cts = new CancellationTokenSource();
        var thumbDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LanMirror", "thumbs");
        Directory.CreateDirectory(thumbDir);

        void Populate()
        {
            var kw = searchBox.Text.Trim();
            var filterKind = kindFilter.SelectedIndex switch { 1 => "video", 2 => "images", 3 => "live", 4 => "screenshot", 5 => "file", _ => "" };
            var all = history.Snapshot();
            var matched = all.Where(rec =>
            {
                if (!string.IsNullOrEmpty(filterKind) && !string.Equals(rec.Kind, filterKind, StringComparison.OrdinalIgnoreCase)) return false;
                if (string.IsNullOrEmpty(kw)) return true;
                return (rec.Title?.Contains(kw, StringComparison.OrdinalIgnoreCase) ?? false) ||
                       rec.Id.Contains(kw, StringComparison.OrdinalIgnoreCase) ||
                       rec.Files.Any(f => Path.GetFileName(f).Contains(kw, StringComparison.OrdinalIgnoreCase));
            }).ToArray();

            list.BeginUpdate();
            list.Items.Clear();
            var pendingThumbs = new List<(ListViewItem Item, string Key, string FilePath)>();
            foreach (var rec in matched)
            {
                var firstFile = rec.Files.FirstOrDefault(File.Exists) ?? rec.Files.FirstOrDefault() ?? "";
                var kindText = rec.Kind switch { "images" => "图集", "live" => "录屏", "screenshot" => "截屏", "file" => "文件", _ => "视频" };
                var fallbackKey = thumbs.Images.ContainsKey(rec.Kind) ? rec.Kind : "default";
                var thumbKey = "t_" + rec.Id;
                var imgKey = thumbs.Images.ContainsKey(thumbKey) ? thumbKey : fallbackKey;
                var sizeText = FormatFilesSize(rec.Files);

                var item = new ListViewItem(rec.SavedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss"), imgKey);
                item.SubItems.Add(kindText);
                item.SubItems.Add(sizeText);
                item.SubItems.Add(rec.Id);
                item.SubItems.Add(string.IsNullOrWhiteSpace(rec.Title) ? Path.GetFileName(firstFile) : $"{rec.Title} ({Path.GetFileName(firstFile)})");
                item.Tag = rec;
                list.Items.Add(item);
                if (imgKey == fallbackKey && !string.IsNullOrEmpty(firstFile) && File.Exists(firstFile))
                    pendingThumbs.Add((item, thumbKey, firstFile));
            }
            list.EndUpdate();
            countLabel.Text = $"共 {matched.Length} / {all.Length} 条";

            if (pendingThumbs.Count > 0)
            {
                var token = cts.Token;
                _ = Task.Run(() =>
                {
                    foreach (var (item, key, file) in pendingThumbs.Take(40))
                    {
                        if (token.IsCancellationRequested || dialog.IsDisposed) break;
                        var bmp = TryLoadThumbnail(file, thumbDir, key);
                        if (bmp is null) continue;
                        if (dialog.IsDisposed || !dialog.IsHandleCreated) { bmp.Dispose(); break; }
                        try
                        {
                            dialog.BeginInvoke(new Action(() =>
                            {
                                if (dialog.IsDisposed) { bmp.Dispose(); return; }
                                if (!thumbs.Images.ContainsKey(key)) thumbs.Images.Add(key, bmp);
                                else bmp.Dispose();
                                if (item.ListView == list) item.ImageKey = key;
                            }));
                        }
                        catch { bmp.Dispose(); break; }
                    }
                }, token);
            }
        }

        searchBox.TextChanged += (_, _) => Populate();
        kindFilter.SelectedIndexChanged += (_, _) => Populate();
        dialog.FormClosed += (_, _) => cts.Cancel();
        dialog.Shown += (_, _) => Populate();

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
        var deleteFiles = new Button { Text = "删除源文件", Width = 98, Height = 32, ForeColor = Color.FromArgb(185, 28, 28) };
        var removeOne = new Button { Text = "仅移记录", Width = 88, Height = 32 };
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
        deleteFiles.Click += (_, _) =>
        {
            if (list.SelectedItems.Count == 0 || list.SelectedItems[0].Tag is not SaveRecord rec) return;
            var existing = rec.Files.Where(File.Exists).ToArray();
            if (MessageBox.Show(dialog, $"确定永久删除磁盘上的 {existing.Length} 个源文件并移除该条记录？", "删除源文件", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
                return;
            foreach (var f in existing)
            {
                try { File.Delete(f); } catch { }
                var txt = Path.ChangeExtension(f, ".txt");
                if (File.Exists(txt)) try { File.Delete(txt); } catch { }
            }
            if (rec.Kind == "images" && existing.Length > 0)
            {
                var dir = Path.GetDirectoryName(existing[0]);
                if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                {
                    var cap = Path.Combine(dir, "文案.txt");
                    if (File.Exists(cap)) try { File.Delete(cap); } catch { }
                    if (Directory.GetFileSystemEntries(dir).Length == 0) try { Directory.Delete(dir); } catch { }
                }
            }
            history.Remove(rec.Id);
            Populate();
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

        bottom.Controls.AddRange([close, openFile, openFolder, extractMp3, deleteFiles, removeOne, clearAll]);
        dialog.Controls.Add(list);
        dialog.Controls.Add(topBar);
        dialog.Controls.Add(bottom);
        dialog.ShowDialog(owner);
    }

    private static Bitmap CreateBadgeThumb(string text, Color bg, Color fg)
    {
        var bmp = new Bitmap(48, 48);
        using var g = Graphics.FromImage(bmp);
        g.Clear(bg);
        using var pen = new Pen(Color.FromArgb(203, 213, 225));
        g.DrawRectangle(pen, 0, 0, 47, 47);
        using var font = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold);
        using var brush = new SolidBrush(fg);
        var sz = g.MeasureString(text, font);
        g.DrawString(text, font, brush, (48 - sz.Width) / 2f, (48 - sz.Height) / 2f);
        return bmp;
    }

    private static Bitmap? TryLoadThumbnail(string filePath, string cacheDir, string key)
    {
        try
        {
            var ext = Path.GetExtension(filePath).ToLowerInvariant();
            string? sourceImage = null;
            if (ext is ".png" or ".jpg" or ".jpeg" or ".bmp")
            {
                sourceImage = filePath;
            }
            else if (ext == ".mp4")
            {
                var safeKey = string.Concat(key.Select(c => char.IsLetterOrDigit(c) ? c : '_'));
                var cached = Path.Combine(cacheDir, safeKey + ".jpg");
                if (!File.Exists(cached))
                {
                    var ffmpeg = Path.GetFullPath(Path.Combine("media", "ffmpeg.exe"));
                    if (File.Exists(ffmpeg))
                    {
                        var psi = new ProcessStartInfo(ffmpeg) { UseShellExecute = false, CreateNoWindow = true };
                        psi.ArgumentList.Add("-y");
                        psi.ArgumentList.Add("-v"); psi.ArgumentList.Add("error");
                        psi.ArgumentList.Add("-ss"); psi.ArgumentList.Add("00:00:00.2");
                        psi.ArgumentList.Add("-i"); psi.ArgumentList.Add(filePath);
                        psi.ArgumentList.Add("-frames:v"); psi.ArgumentList.Add("1");
                        psi.ArgumentList.Add("-vf"); psi.ArgumentList.Add("scale=96:96:force_original_aspect_ratio=increase,crop=96:96");
                        psi.ArgumentList.Add(cached);
                        using var proc = Process.Start(psi);
                        proc?.WaitForExit(4000);
                    }
                }
                if (File.Exists(cached)) sourceImage = cached;
            }
            if (sourceImage is null) return null;
            using var fs = File.OpenRead(sourceImage);
            using var raw = Image.FromStream(fs);
            var thumb = new Bitmap(48, 48);
            using var g = Graphics.FromImage(thumb);
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            g.Clear(Color.FromArgb(15, 23, 42));
            var scale = Math.Max(48f / raw.Width, 48f / raw.Height);
            var w = raw.Width * scale;
            var h = raw.Height * scale;
            g.DrawImage(raw, (48f - w) / 2f, (48f - h) / 2f, w, h);
            return thumb;
        }
        catch { return null; }
    }

    private static string FormatFilesSize(string[] files)
    {
        long total = 0;
        var count = 0;
        foreach (var f in files)
        {
            if (!File.Exists(f)) continue;
            try { total += new FileInfo(f).Length; count++; } catch { }
        }
        if (count == 0) return "已移除";
        var sizeStr = total >= 1048576 ? $"{total / 1048576.0:F1} MB" : $"{Math.Max(1, total / 1024)} KB";
        return count > 1 ? $"{count}项·{sizeStr}" : sizeStr;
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

    public static void ShowSaveQueue(IWin32Window owner, DouyinSaveQueue queue)
    {
        using var dialog = new Form
        {
            Text = "抖音后台下载队列（实时进度 · 失败可一键重试）",
            Width = 780,
            Height = 460,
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
        list.Columns.Add("时间", 84);
        list.Columns.Add("状态", 86);
        list.Columns.Add("进度", 58);
        list.Columns.Add("作品 / 链接摘要", 230);
        list.Columns.Add("详情", 290);

        void Populate()
        {
            if (dialog.IsDisposed) return;
            var selectedId = list.SelectedItems.Count > 0 ? (list.SelectedItems[0].Tag as SaveQueueItemSnapshot)?.Id : null;
            list.BeginUpdate();
            list.Items.Clear();
            foreach (var item in queue.Snapshot())
            {
                var statusLabel = item.Status switch
                {
                    SaveQueueStatus.Queued => "排队中",
                    SaveQueueStatus.Resolving => "解析中",
                    SaveQueueStatus.Downloading => "下载中",
                    SaveQueueStatus.Done => "已完成",
                    SaveQueueStatus.Skipped => "已跳过",
                    SaveQueueStatus.Failed => "失败",
                    SaveQueueStatus.Canceled => "已取消",
                    _ => ""
                };
                var row = new ListViewItem(item.EnqueuedAt.ToLocalTime().ToString("HH:mm:ss"));
                row.SubItems.Add(statusLabel);
                row.SubItems.Add($"{item.ProgressPercent}%");
                row.SubItems.Add(string.IsNullOrWhiteSpace(item.Title) ? item.NormalizedUrl : item.Title);
                row.SubItems.Add(item.StatusText);
                row.Tag = item;
                if (item.Status == SaveQueueStatus.Failed) row.ForeColor = Color.FromArgb(185, 28, 28);
                else if (item.Status == SaveQueueStatus.Done) row.ForeColor = Color.FromArgb(22, 101, 52);
                else if (item.Status is SaveQueueStatus.Downloading or SaveQueueStatus.Resolving) row.ForeColor = Color.FromArgb(29, 78, 216);
                if (selectedId is not null && item.Id == selectedId) row.Selected = true;
                list.Items.Add(row);
            }
            list.EndUpdate();
        }

        void OnChanged()
        {
            if (!dialog.IsDisposed && dialog.IsHandleCreated)
                dialog.BeginInvoke(new Action(Populate));
        }

        queue.Changed += OnChanged;
        dialog.FormClosed += (_, _) => queue.Changed -= OnChanged;
        dialog.Shown += (_, _) => Populate();

        void OpenSelected()
        {
            if (list.SelectedItems.Count == 0 || list.SelectedItems[0].Tag is not SaveQueueItemSnapshot snap) return;
            var file = snap.Files.FirstOrDefault(File.Exists);
            if (file is not null) Process.Start(new ProcessStartInfo(file) { UseShellExecute = true });
        }

        list.DoubleClick += (_, _) => OpenSelected();

        var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 46, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(8, 6, 8, 6) };
        var close = new Button { Text = "关闭", Width = 78, Height = 32, DialogResult = DialogResult.OK };
        var retryAll = new Button { Text = "重试全部失败", Width = 112, Height = 32 };
        var retryOne = new Button { Text = "重试选中", Width = 88, Height = 32 };
        var cancelOne = new Button { Text = "取消选中", Width = 88, Height = 32 };
        var openFile = new Button { Text = "打开文件", Width = 88, Height = 32 };
        var clearDone = new Button { Text = "清理已完成", Width = 96, Height = 32 };

        retryAll.Click += (_, _) => queue.RetryFailed();
        retryOne.Click += (_, _) =>
        {
            if (list.SelectedItems.Count > 0 && list.SelectedItems[0].Tag is SaveQueueItemSnapshot snap)
                queue.RetryItem(snap.Id);
        };
        cancelOne.Click += (_, _) =>
        {
            if (list.SelectedItems.Count > 0 && list.SelectedItems[0].Tag is SaveQueueItemSnapshot snap)
                queue.CancelItem(snap.Id);
        };
        openFile.Click += (_, _) => OpenSelected();
        clearDone.Click += (_, _) => queue.ClearFinished();

        bottom.Controls.AddRange([close, retryAll, retryOne, cancelOne, openFile, clearDone]);
        dialog.Controls.Add(list);
        dialog.Controls.Add(bottom);
        dialog.ShowDialog(owner);
    }
}
