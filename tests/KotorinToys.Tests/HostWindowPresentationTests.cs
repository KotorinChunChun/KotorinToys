using KotorinToys;
using KotorinToys.Integration;
using System.Runtime.InteropServices;

internal static class HostWindowPresentationTests
{
    public static void Run(Action<bool, string> check)
    {
        var previous = SynchronizationContext.Current;
        try
        {
            using var window = new Form { Text = WindowTitle.Create("再表示試験"), ShowInTaskbar = false,
                StartPosition = FormStartPosition.Manual, Bounds = new(100, 100, 600, 400) };
            using var other = new Form { Text = WindowTitle.Create("前面確認用"), ShowInTaskbar = false };
            HostApplicationContext.PresentWindow(window);
            Application.DoEvents();
            var normalBounds = window.Bounds;
            check(window.Visible && window.WindowState == FormWindowState.Normal, "通常表示を再表示できる");
            window.WindowState = FormWindowState.Maximized;
            Application.DoEvents();
            var maximizedBounds = window.Bounds;
            other.Show();
            HostApplicationContext.PresentWindow(window);
            Application.DoEvents();
            check(window.WindowState == FormWindowState.Maximized && window.Bounds == maximizedBounds, "再表示で最大化と画面サイズを維持する");
            check(window.Visible && !window.TopMost, "再表示で常時最前面の設定には変えない");
            Console.WriteLine("前面表示の観測：" + (Form.ActiveForm == window ? "同一fixtureのアクティブ画面を確認" :
                "この実行環境ではアクティブ画面を確認できません。実デスクトップの前面表示は未検証です。"));
            window.Hide();
            HostApplicationContext.PresentWindow(window);
            Application.DoEvents();
            check(window.Visible && window.WindowState == FormWindowState.Maximized, "トレイへ隠した最大化画面をそのまま表示する");
            window.Resize += (_, _) => HostApplicationContext.HideMinimized(window);
            window.WindowState = FormWindowState.Minimized;
            Application.DoEvents();
            check(!window.Visible, "最小化で画面がトレイに格納される");
            HostApplicationContext.PresentWindow(window);
            Application.DoEvents();
            check(window.Visible && window.WindowState == FormWindowState.Maximized, "最大化から最小化した画面は最大化で復元する");
            window.WindowState = FormWindowState.Normal;
            window.WindowState = FormWindowState.Minimized;
            Application.DoEvents();
            HostApplicationContext.PresentWindow(window);
            Application.DoEvents();
            check(window.WindowState == FormWindowState.Normal && window.Bounds == normalBounds, "通常から最小化した画面は元のサイズで復元する");

            using var dispatcher = new Control();
            string id = "window-presentation-test-" + Guid.NewGuid().ToString("N");
            int shown = 0;
            using var endpoint = new ManagementEndpoint(id, dispatcher, () => { shown++; HostApplicationContext.PresentWindow(window); }, () => { });
            window.WindowState = FormWindowState.Maximized;
            other.Activate();
            var request = Task.Run(() => ManagementEndpoint.ShowExisting(id));
            var until = DateTime.UtcNow.AddSeconds(8);
            while (!request.IsCompleted && DateTime.UtcNow < until) { Application.DoEvents(); Thread.Sleep(1); }
            if (!request.IsCompleted) throw new TimeoutException("再表示IPC試験が完了しません。");
            request.GetAwaiter().GetResult();
            Application.DoEvents();
            check(shown == 1 && window.Visible && window.WindowState == FormWindowState.Maximized,
                "二重起動と同じShowExisting管理IPCで既存画面を最大化のまま再表示する");
            ModalWindows(check);
            NativeConfirmation(check);
        }
        finally { SynchronizationContext.SetSynchronizationContext(previous); }
    }

    static void ModalWindows(Action<bool, string> check)
    {
        using var main = new TestForm();
        var group = new TrayWindowGroup(main);
        main.TrayWindows = group;
        main.Show();
        using var progress = new TestForm();
        using var confirm = new TestForm();
        Exception? failure = null;
        bool continued = false;
        progress.Shown += (_, _) => progress.BeginInvoke(new Action(() =>
        {
            try
            {
                confirm.Shown += (_, _) => confirm.BeginInvoke(new Action(() =>
                {
                    try
                    {
                        confirm.Minimize();
                        check(!main.Visible && IsCloaked(progress.Handle) && IsCloaked(confirm.Handle),
                            "最小化で本体と入れ子の確認画面をまとめて隠せる");
                        check(group.HasModalWindow && progress.Modal && confirm.Modal && progress.Visible &&
                            confirm.Visible && confirm.DialogResult == DialogResult.None,
                            "トレイ格納中も入れ子のモーダル操作を終了させない");
                        var timer = new System.Windows.Forms.Timer { Interval = 150 };
                        timer.Tick += (_, _) =>
                        {
                            timer.Dispose();
                            try
                            {
                                continued = true;
                                using var late = new TestForm();
                                late.Shown += (_, _) => late.BeginInvoke(new Action(() =>
                                {
                                    late.DialogResult = IsCloaked(late.Handle) ? DialogResult.OK : DialogResult.Cancel;
                                }));
                                check(late.ShowDialog(confirm) == DialogResult.OK,
                                    "格納中に遅れて開く画面も非表示を維持する");
                                group.Show();
                                check(main.Visible && !IsCloaked(progress.Handle) && !IsCloaked(confirm.Handle),
                                    "処理を継続したまま、再表示で確認画面まで戻せる");
                            }
                            catch (Exception ex) { failure = ex; }
                            finally { confirm.DialogResult = DialogResult.OK; }
                        };
                        timer.Start();
                    }
                    catch (Exception ex) { failure = ex; confirm.DialogResult = DialogResult.Cancel; }
                }));
                var result = confirm.ShowDialog(progress);
                if (failure == null) check(result == DialogResult.OK && continued, "非表示から再開した確認を最後まで操作できる");
            }
            catch (Exception ex) { failure = ex; }
            finally { progress.DialogResult = DialogResult.OK; }
        }));
        progress.ShowDialog(main);
        if (failure != null) throw new InvalidOperationException("トレイ格納の検証に失敗しました。", failure);
    }

    sealed class TestForm : BrandedForm
    {
        internal void Minimize()
        {
            var message = Message.Create(Handle, 0x0112, 0xf020, 0);
            WndProc(ref message);
        }
    }

    static void NativeConfirmation(Action<bool, string> check)
    {
        using var main = new TestForm();
        var group = new TrayWindowGroup(main);
        main.TrayWindows = group;
        main.Show();
        string title = "トレイ格納試験 " + Guid.NewGuid().ToString("N");
        Exception? failure = null;
        nint popup = 0;
        using var timer = new System.Windows.Forms.Timer { Interval = 100 };
        timer.Tick += (_, _) =>
        {
            var current = FindWindow(null, title);
            if (current == 0) return;
            try
            {
                if (popup == 0)
                {
                    popup = current;
                    group.Hide();
                    check(IsCloaked(popup) && group.HasModalWindow, "トレイからWindowsの確認ダイアログも隠せる");
                    return;
                }
                group.Show();
                check(current == popup && !IsCloaked(current), "同じWindows確認ダイアログを再表示できる");
            }
            catch (Exception ex) { failure = ex; }
            timer.Stop();
            PostMessage(current, 0x0010 /* WM_CLOSE */, 0, 0);
        };
        timer.Start();
        var result = MessageBox.Show(main, "トレイ格納の検証用", title, MessageBoxButtons.OKCancel);
        if (failure != null) throw new InvalidOperationException("Windows確認画面の格納試験が失敗しました。", failure);
        check(popup != 0 && result == DialogResult.Cancel, "格納だけではWindows確認ダイアログの選択を確定しない");
    }

    static bool IsCloaked(nint window) =>
        DwmGetWindowAttribute(window, 14 /* DWMWA_CLOAKED */, out int value, sizeof(int)) == 0 && value != 0;

    [DllImport("dwmapi.dll", ExactSpelling = true)]
    static extern int DwmGetWindowAttribute(nint window, int attribute, out int value, int size);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, EntryPoint = "FindWindowW")]
    static extern nint FindWindow(string? className, string title);
    [DllImport("user32.dll", ExactSpelling = true, EntryPoint = "PostMessageW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool PostMessage(nint window, uint message, nint wparam, nint lparam);
}
