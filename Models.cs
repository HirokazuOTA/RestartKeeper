using System.Text.Json.Serialization;

namespace RestartKeeper;

/// <summary>
/// 監視するアプリ1件（settings.json にそのまま保存される）。
/// 互換性のため、プロパティの名前は変えない・消さない。追加するときは既定値を持たせる。
/// </summary>
public class WatchTarget
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public bool Enabled { get; set; } = true;

    /// <summary>監視するアプリ。フルパス（C:\...\app.exe）か、EXE 名だけ（app.exe）</summary>
    public string Path { get; set; } = "";

    // ---- 異常と判断する条件 ----

    /// <summary>応答なし（Windows のメッセージに応答しない）</summary>
    public bool DetectHung { get; set; } = true;

    /// <summary>起動していない（終了・クラッシュした）</summary>
    public bool DetectNotRunning { get; set; } = true;

    /// <summary>異常が続いたら処理するまでの秒数。0 なら検知してすぐ処理する</summary>
    public int WaitSeconds { get; set; } = 0;

    // ---- 異常のときの処理 ----

    /// <summary>（動いていれば）プロセスを強制終了する</summary>
    public bool KillProcess { get; set; } = true;

    /// <summary>コマンドを実行する（通常はアプリ自体を起動し直す）</summary>
    public bool RunCommand { get; set; } = true;

    /// <summary>実行するコマンド。例："C:\Program Files\App\app.exe" /option</summary>
    public string Command { get; set; } = "";

    /// <summary>一覧に表示する名前（ファイル名）</summary>
    [JsonIgnore]
    public string DisplayName
    {
        get
        {
            try { return System.IO.Path.GetFileName(Path); }
            catch { return Path; }
        }
    }

    public WatchTarget Clone() => (WatchTarget)MemberwiseClone();
}

/// <summary>環境設定（%AppData%\RestartKeeper\settings.json）</summary>
public class AppSettings
{
    public List<WatchTarget> Targets { get; set; } = new();

    /// <summary>Windows にログインしたときに起動する（HKCU\...\Run）</summary>
    public bool RegisterStartup { get; set; } = true;

    /// <summary>手動で起動したときも、画面を出さずにトレイに入れる</summary>
    public bool StartMinimized { get; set; } = false;

    /// <summary>
    /// 猶予時間（秒）。このアプリの起動直後と、アプリを再起動した直後は、この時間だけ監視を休む
    /// （ログイン直後でまだ起動していないアプリや、起動に時間のかかるアプリを再起動し続けないため）
    /// </summary>
    public int GracePeriodSeconds { get; set; } = 60;

    /// <summary>再起動したときにトレイから通知する</summary>
    public bool NotifyOnRestart { get; set; } = true;

    /// <summary>ログの保存期間（日）</summary>
    public int LogKeepDays { get; set; } = 30;

    // ---- 自動アップデート ----

    /// <summary>新しいバージョンを自動で確認する（1日1回）</summary>
    public bool CheckUpdates { get; set; } = true;

    /// <summary>確認せずに自動で更新する（無人運用のPC向け）</summary>
    public bool AutoInstallUpdates { get; set; } = true;

    public DateTime? LastUpdateCheck { get; set; }

    /// <summary>前回起動時のバージョン（更新後の初回起動を検知するため）</summary>
    public string LastRunVersion { get; set; } = "";
}
