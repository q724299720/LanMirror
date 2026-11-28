using System.Reflection;
using LanMirror;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        using var form = (Form)Activator.CreateInstance(typeof(ReceiverEngine).Assembly.GetType("LanMirror.MainForm")!)!;
        var player = (Control)form.GetType().GetField("player", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(form)!;
        var viewer = player.Parent!;
        Control Field(string name) => (Control)form.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(form)!;
        void Click(string name) => typeof(Control).GetMethod("OnClick", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(Field(name), [EventArgs.Empty]);
        var toolbar = Field("saveBar");
        var fullscreenBar = Field("fullScreenBar");
        var screenshotRoot = args.Length > 0 ? Path.GetFullPath(args[0]) : null;
        if (screenshotRoot is not null) Directory.CreateDirectory(screenshotRoot);
        _ = form.Handle;
        var failed = false;
        foreach (var size in new[] { new Size(1100, 800), new Size(850, 650), new Size(1500, 850) })
        {
            form.Size = size; form.PerformLayout(); viewer.PerformLayout();
            var visible = player.Top >= toolbar.Bottom && player.Bottom <= viewer.ClientSize.Height && player.Height > 0;
            Console.WriteLine($"{(visible ? "PASS" : "FAIL")}: {size.Width}x{size.Height} player={player.Bounds} toolbar={toolbar.Bounds}; phone top is unobstructed");
            failed |= !visible;
            foreach (var row in toolbar.Controls.OfType<TableLayoutPanel>())
            {
                row.PerformLayout();
                var buttons = row.Controls.OfType<Button>().ToArray();
                var aligned = buttons.Select(button => button.Top).Distinct().Count() <= 1 && buttons.All(button => button.Height == 34 && button.Left >= 0 && button.Right <= row.ClientSize.Width);
                Console.WriteLine($"{(aligned ? "PASS" : "FAIL")}: {size.Width}x{size.Height} buttons aligned and contained"); failed |= !aligned;
            }
            if (screenshotRoot is not null)
            {
                Field("smartSave").Enabled = true;
                var index = viewer.Controls.GetChildIndex(toolbar);
                using var preview = new PreviewHost { FormBorderStyle = FormBorderStyle.None, ShowInTaskbar = false, StartPosition = FormStartPosition.Manual, Location = new Point(-20000, -20000), ClientSize = toolbar.Size, Font = form.Font, AutoScaleMode = AutoScaleMode.None };
                preview.Controls.Add(toolbar); preview.Show(); preview.PerformLayout(); Application.DoEvents();
                using var bitmap = new Bitmap(toolbar.Width, toolbar.Height); toolbar.DrawToBitmap(bitmap, toolbar.ClientRectangle);
                bitmap.Save(Path.Combine(screenshotRoot, $"toolbar-{size.Width}.png"));
                viewer.Controls.Add(toolbar); viewer.Controls.SetChildIndex(toolbar, index); viewer.PerformLayout();
            }
            var original = form.Bounds;
            Click("fullScreenButton"); form.PerformLayout(); viewer.PerformLayout();
            var full = form.FormBorderStyle == FormBorderStyle.None && form.Bounds == Screen.FromControl(form).Bounds && viewer.Left == 0 && player.Top >= fullscreenBar.Bottom && player.Height > 0;
            Console.WriteLine($"{(full ? "PASS" : "FAIL")}: fullscreen uses monitor bounds and keeps the phone below its exit bar"); failed |= !full;
            Click("exitFullScreen"); form.PerformLayout(); viewer.PerformLayout();
            var restored = form.FormBorderStyle == FormBorderStyle.Sizable && form.Bounds == original && player.Top >= toolbar.Bottom;
            Console.WriteLine($"{(restored ? "PASS" : "FAIL")}: exit button restores window bounds {original} -> {form.Bounds}"); failed |= !restored;
            Click("fullScreenButton");
            var key = new KeyEventArgs(Keys.Escape);
            typeof(Control).GetMethod("OnKeyDown", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(player, [key]);
            Application.DoEvents();
            var escaped = key.SuppressKeyPress && form.FormBorderStyle == FormBorderStyle.Sizable && form.Bounds == original;
            Console.WriteLine($"{(escaped ? "PASS" : "FAIL")}: player Escape handler exits fullscreen"); failed |= !escaped;
        }
        form.WindowState = FormWindowState.Maximized;
        var restore = form.RestoreBounds;
        Click("fullScreenButton"); Click("exitFullScreen");
        var maximized = form.WindowState == FormWindowState.Maximized && form.RestoreBounds == restore;
        Console.WriteLine($"{(maximized ? "PASS" : "FAIL")}: a maximized window returns to its original maximized state"); failed |= !maximized;
        if (failed) Environment.ExitCode = 1;
    }
    private sealed class PreviewHost : Form { protected override bool ShowWithoutActivation => true; }
}
