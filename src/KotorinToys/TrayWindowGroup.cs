using System.Runtime.InteropServices;

namespace KotorinToys;

internal sealed class TrayWindowGroup(Form dashboard)
{
    internal bool HasModalWindow => dashboard.IsHandleCreated && !IsWindowEnabled(dashboard.Handle);

    internal void Hide()
    {
        if (!dashboard.IsHandleCreated) return;
        // ShowDialog は Visible が false になると終了するため、所有ダイアログは DWM で隠す。
        DwmSetWindowAttribute(dashboard.Handle, 13 /* DWMWA_CLOAK */, 1, sizeof(int));
        dashboard.Hide();
    }

    internal void Show()
    {
        AllowTrayDialog();
        HostApplicationContext.PresentWindow(dashboard);
        var popup = dashboard.Handle;
        while (GetLastActivePopup(popup) is var next && next != 0 && next != popup && IsWindowVisible(next))
            popup = next;
        if (popup != dashboard.Handle) SetForegroundWindow(popup);
    }

    // トレイで明示的に新しい操作を選んだ場合は、その確認画面だけ表示できるようにする。
    internal void AllowTrayDialog()
    {
        if (dashboard.IsHandleCreated)
            DwmSetWindowAttribute(dashboard.Handle, 13 /* DWMWA_CLOAK */, 0, sizeof(int));
    }

    internal static TrayWindowGroup? FromWindow(nint window)
    {
        for (var current = window; current != 0; current = GetWindow(current, 4 /* GW_OWNER */))
            if (Control.FromHandle(current) is BrandedForm { TrayWindows: { } group }) return group;
        return null;
    }

    [DllImport("dwmapi.dll", ExactSpelling = true)]
    static extern int DwmSetWindowAttribute(nint window, int attribute, in int value, int size);
    [DllImport("user32.dll", ExactSpelling = true)]
    static extern nint GetWindow(nint window, uint command);
    [DllImport("user32.dll", ExactSpelling = true)]
    static extern nint GetLastActivePopup(nint window);
    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool IsWindowEnabled(nint window);
    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool SetForegroundWindow(nint window);
}
