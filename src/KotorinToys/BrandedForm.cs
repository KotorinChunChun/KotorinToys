namespace KotorinToys;

// 本体の独自画面はすべて継承し、アイコンの割当と所有権を揃える。
internal abstract class BrandedForm : Form
{
    readonly Icon appIcon = AppIcon.Create();
    bool iconDisposed;
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal TrayWindowGroup? TrayWindows { get; set; }

    protected BrandedForm() => Icon = appIcon;

    protected bool HideToTray()
    {
        if (!IsHandleCreated || TrayWindowGroup.FromWindow(Handle) is not { } group) return false;
        group.Hide();
        return true;
    }

    protected override void WndProc(ref Message message)
    {
        if (message.Msg == 0x0112 /* WM_SYSCOMMAND */ &&
            (message.WParam.ToInt64() & 0xfff0) == 0xf020 /* SC_MINIMIZE */ && HideToTray()) return;
        base.WndProc(ref message);
    }

    protected override void Dispose(bool disposing)
    {
        try { base.Dispose(disposing); }
        finally
        {
            if (disposing && !iconDisposed)
            {
                iconDisposed = true;
                appIcon.Dispose();
            }
        }
    }
}
