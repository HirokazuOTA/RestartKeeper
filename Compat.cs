using System.Runtime.InteropServices;

namespace System.Runtime.CompilerServices
{
    /// <summary>record（init）を .NET Framework で使うための定義</summary>
    internal static class IsExternalInit { }
}

namespace RestartKeeper
{
    /// <summary>画面のフォント。Windows 8.1 には「Yu Gothic UI」がないため、ない場合は「Meiryo UI」を使う</summary>
    internal static class UiFont
    {
        private static readonly string Family = Pick();

        private static string Pick()
        {
            foreach (var name in new[] { "Yu Gothic UI", "Meiryo UI" })
            {
                try
                {
                    // 存在しないフォント名を指定すると別のフォントに置き換わるので、名前で確認する
                    using var f = new Font(name, 9F);
                    if (f.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) return name;
                }
                catch { }
            }
            return SystemFonts.MessageBoxFont.Name;
        }

        public static Font Create(float size, FontStyle style = FontStyle.Regular) => new(Family, size, style);
    }

    internal static class NativeMethods
    {
        /// <summary>高DPI対応</summary>
        [DllImport("user32.dll")]
        public static extern bool SetProcessDPIAware();
    }
}
