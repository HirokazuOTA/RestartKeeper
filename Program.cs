namespace RestartKeeper;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        // 多重起動防止（2つ起動すると、同じアプリを二重に再起動してしまう）
        using var mutex = new Mutex(true, @"Local\RestartKeeper_SingleInstance", out bool createdNew);
        if (!createdNew)
        {
            MessageBox.Show("RestartKeeper は既に起動しています。\nタスクトレイのアイコンを確認してください。",
                "多重起動", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        try { NativeMethods.SetProcessDPIAware(); } catch { }
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        // /tray 引数付き（スタートアップ起動・自動アップデート後）はウィンドウを出さずにトレイ常駐
        bool tray = args.Any(a => a.Equals("/tray", StringComparison.OrdinalIgnoreCase));
        Application.Run(new MainForm(tray));
    }
}
