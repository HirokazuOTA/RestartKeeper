using System.Text.Json;
using Microsoft.Win32;

namespace RestartKeeper;

/// <summary>設定ファイル（%AppData%\RestartKeeper\settings.json）</summary>
public static class SettingsStore
{
    public static string Folder { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "RestartKeeper");

    private static string FilePath => Path.Combine(Folder, "settings.json");

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };
    private static readonly object Lock = new();

    public static AppSettings Load()
    {
        lock (Lock)
        {
            try
            {
                if (File.Exists(FilePath))
                    return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), Options) ?? new AppSettings();
            }
            catch (Exception ex)
            {
                Logger.Write($"設定ファイルの読み込みに失敗しました: {ex.Message}");
                // 壊れた設定ファイルを上書きして監視対象を失わないよう、退避しておく
                try { File.Copy(FilePath, FilePath + $".broken_{DateTime.Now:yyyyMMddHHmmss}", true); } catch { }
            }
            return new AppSettings();
        }
    }

    public static void Save(AppSettings settings)
    {
        lock (Lock)
        {
            Directory.CreateDirectory(Folder);
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(settings, Options));
            if (File.Exists(FilePath)) File.Replace(tmp, FilePath, null);
            else File.Move(tmp, FilePath);
        }
    }
}

/// <summary>日別ログ（%AppData%\RestartKeeper\logs\yyyyMMdd.log）</summary>
public static class Logger
{
    public static string Folder { get; } = Path.Combine(SettingsStore.Folder, "logs");
    private static readonly object Lock = new();

    /// <summary>ログが書かれたとき（別スレッドから呼ばれることがある）</summary>
    public static event Action<string>? Written;

    public static string TodayPath => Path.Combine(Folder, $"{DateTime.Now:yyyyMMdd}.log");

    public static void Write(string message)
    {
        var line = $"{DateTime.Now:yyyy/MM/dd HH:mm:ss}  {message}";
        lock (Lock)
        {
            try
            {
                Directory.CreateDirectory(Folder);
                File.AppendAllText(TodayPath, line + Environment.NewLine);
            }
            catch { /* ログ書き込みの失敗で監視を止めない */ }
        }
        try { Written?.Invoke(line); } catch { }
    }

    /// <summary>今日のログの末尾（ログ画面の初期表示用）</summary>
    public static string ReadToday(int maxLines = 2000)
    {
        lock (Lock)
        {
            try
            {
                if (!File.Exists(TodayPath)) return "";
                var lines = File.ReadAllLines(TodayPath);
                return string.Join(Environment.NewLine, lines.Skip(Math.Max(0, lines.Length - maxLines)));
            }
            catch { return ""; }
        }
    }

    /// <summary>ログフォルダの合計サイズの上限（これを超えたら古いファイルから削除）</summary>
    public const long MaxTotalBytes = 50L * 1024 * 1024;   // 50MB

    /// <summary>古いログを削除する（保存期間を過ぎたもの、合計サイズの上限を超えた分）。今日のログは対象外</summary>
    public static void Cleanup(int keepDays = 30)
    {
        try
        {
            if (!Directory.Exists(Folder)) return;
            var today = TodayPath;
            var files = new DirectoryInfo(Folder).GetFiles("*.log")
                .Where(f => !f.FullName.Equals(today, StringComparison.OrdinalIgnoreCase))
                .OrderBy(f => f.LastWriteTime)
                .ToList();

            var deleted = 0;
            foreach (var f in files.Where(f => f.LastWriteTime < DateTime.Now.AddDays(-keepDays)).ToList())
            {
                if (TryDelete(f)) { files.Remove(f); deleted++; }
            }

            var total = files.Sum(f => f.Length);
            foreach (var f in files)
            {
                if (total <= MaxTotalBytes) break;
                var size = f.Length;
                if (TryDelete(f)) { total -= size; deleted++; }
            }

            if (deleted > 0) Write($"古いログを {deleted} 件削除しました（保存期間 {keepDays} 日、上限 {MaxTotalBytes / 1024 / 1024}MB）");
        }
        catch { /* 削除に失敗しても監視は止めない */ }
    }

    private static bool TryDelete(FileInfo f)
    {
        try { f.Delete(); return true; } catch { return false; }
    }
}

/// <summary>スタートアップ登録（HKCU\...\Run）</summary>
public static class Startup
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    // インストーラーのアンインストール処理が同じ名前を消す（installer\RestartKeeper.iss）
    private const string ValueName = "RestartKeeper";

    public static void Apply(bool enable)
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
        if (key == null) return;
        if (enable)
            key.SetValue(ValueName, $"\"{Application.ExecutablePath}\" /tray");
        else if (key.GetValue(ValueName) != null)
            key.DeleteValue(ValueName);
    }
}
