using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace RestartKeeper;

/// <summary>一覧の表示とトレイアイコンの色に使う状態の種類</summary>
public enum StatusKind { Idle, Ok, Warning, Error }

/// <summary>1件の監視結果</summary>
public record CheckResult(Guid Id, string Status, StatusKind Kind, int RestartCount, DateTime? LastAction, string? Notice);

/// <summary>
/// 監視の本体。数秒ごとに <see cref="Check"/> が呼ばれ、異常があれば強制終了・コマンドの実行を行う。
/// Check はバックグラウンドのスレッドから1つずつ呼ばれる（同時には呼ばれない）。
/// </summary>
public sealed class WatchEngine
{
    private sealed class State
    {
        public DateTime? DetectedAt;     // 異常を最初に検知した時刻（回復したら null）
        public DateTime GraceUntil;      // この時刻までは監視を休む（再起動の直後）
        public int ActionCount;          // 処理（強制終了・再起動）した回数
        public DateTime? LastAction;
    }

    private readonly Dictionary<Guid, State> _states = new();
    private readonly HashSet<Guid> _pendingReset = new();
    private readonly object _resetLock = new();
    private readonly int _sessionId;
    private DateTime _startGraceUntil;

    public WatchEngine(int graceSeconds)
    {
        using (var me = Process.GetCurrentProcess()) _sessionId = me.SessionId;
        _startGraceUntil = DateTime.Now.AddSeconds(graceSeconds);
    }

    /// <summary>設定を変えた監視対象の、検知中の状態を消す（UI スレッドから呼ぶ）</summary>
    public void Reset(Guid id)
    {
        lock (_resetLock) _pendingReset.Add(id);
    }

    /// <summary>一時停止から再開したときなど。全件の検知中の状態を消す</summary>
    public void ResetAll(IEnumerable<Guid> ids)
    {
        lock (_resetLock) foreach (var id in ids) _pendingReset.Add(id);
    }

    public List<CheckResult> Check(IReadOnlyList<WatchTarget> targets, int graceSeconds)
    {
        lock (_resetLock)
        {
            foreach (var id in _pendingReset)
                if (_states.TryGetValue(id, out var s)) s.DetectedAt = null;
            _pendingReset.Clear();
        }

        // 削除された監視対象の状態を捨てる
        foreach (var id in _states.Keys.Where(k => targets.All(t => t.Id != k)).ToList())
            _states.Remove(id);

        // 応答なしのウィンドウを持つプロセス（全体で1回だけ調べる）
        var hungPids = targets.Any(t => t.Enabled && t.DetectHung) ? Win32.GetHungProcessIds() : new HashSet<int>();

        var results = new List<CheckResult>();
        foreach (var t in targets)
        {
            if (!_states.TryGetValue(t.Id, out var st))
                _states[t.Id] = st = new State();
            try
            {
                results.Add(CheckOne(t, st, hungPids, graceSeconds));
            }
            catch (Exception ex)
            {
                // 1件の失敗で、ほかの監視を止めない
                Logger.Write($"{t.DisplayName}: 監視中にエラーが発生しました: {ex.Message}");
                results.Add(Result(t, st, "監視できません: " + ex.Message, StatusKind.Error));
            }
        }
        return results;
    }

    private CheckResult CheckOne(WatchTarget t, State st, HashSet<int> hungPids, int graceSeconds)
    {
        if (!t.Enabled)
        {
            st.DetectedAt = null;
            return Result(t, st, "無効", StatusKind.Idle);
        }

        var now = DateTime.Now;
        var graceEnd = st.GraceUntil > _startGraceUntil ? st.GraceUntil : _startGraceUntil;
        if (now < graceEnd)
        {
            st.DetectedAt = null;
            var sec = (int)Math.Ceiling((graceEnd - now).TotalSeconds);
            return Result(t, st, $"猶予時間中（あと {sec} 秒）", StatusKind.Idle);
        }

        var procs = FindProcesses(t.Path);
        try
        {
            var hung = t.DetectHung ? procs.Where(p => hungPids.Contains(p.Id)).ToList() : new List<Process>();

            string? problem = null;
            if (t.DetectNotRunning && procs.Count == 0) problem = "起動していません";
            else if (hung.Count > 0) problem = "応答していません";

            if (problem == null)
            {
                if (st.DetectedAt != null)
                    Logger.Write($"{t.DisplayName}: 異常がなくなったため、処理を取りやめました");
                st.DetectedAt = null;

                if (procs.Count == 0)
                    return Result(t, st, "停止中（起動していなくても処理しない設定）", StatusKind.Idle);
                var pids = string.Join(", ", procs.Select(p => p.Id));
                return Result(t, st, $"監視中（PID {pids}）", StatusKind.Ok);
            }

            if (st.DetectedAt == null)
            {
                st.DetectedAt = now;
                if (t.WaitSeconds > 0)
                    Logger.Write($"{t.DisplayName}: {problem}。{t.WaitSeconds} 秒続いたら処理します");
            }

            var remain = t.WaitSeconds - (now - st.DetectedAt.Value).TotalSeconds;
            if (remain > 0)
                return Result(t, st, $"{problem}（あと {(int)Math.Ceiling(remain)} 秒で処理）", StatusKind.Warning);

            return Act(t, st, problem, hung, graceSeconds);
        }
        finally
        {
            foreach (var p in procs) p.Dispose();
        }
    }

    /// <summary>異常のときの処理（強制終了 → コマンドの実行）</summary>
    private CheckResult Act(WatchTarget t, State st, string problem, List<Process> hung, int graceSeconds)
    {
        var done = new List<string>();
        var ok = true;

        if (t.KillProcess && hung.Count > 0)
        {
            foreach (var p in hung)
            {
                try
                {
                    p.Kill();
                    if (p.WaitForExit(10000)) done.Add($"強制終了しました（PID {p.Id}）");
                    else { ok = false; done.Add($"強制終了しようとしましたが、10 秒たっても終了しません（PID {p.Id}）"); }
                }
                catch (InvalidOperationException)
                {
                    done.Add($"すでに終了していました（PID {p.Id}）");
                }
                catch (Win32Exception ex)
                {
                    ok = false;
                    done.Add($"強制終了できません（PID {p.Id}）: {ex.Message}。管理者として実行されているアプリは、このツールからは終了できません");
                }
            }
        }

        if (t.RunCommand)
        {
            var command = EffectiveCommand(t);
            if (!ok)
            {
                // 古いプロセスが残ったまま二重に起動しないよう、安全側に倒して実行しない
                done.Add("強制終了できなかったため、コマンドは実行しませんでした");
            }
            else
            {
                try
                {
                    StartCommand(command);
                    done.Add($"コマンドを実行しました: {command}");
                }
                catch (Exception ex)
                {
                    ok = false;
                    done.Add($"コマンドを実行できません: {command}（{ex.Message}）");
                }
            }
        }

        if (done.Count == 0) done.Add("（処理は設定されていません）");

        st.DetectedAt = null;
        st.ActionCount++;
        st.LastAction = DateTime.Now;
        // 処理の直後は猶予時間をおく（起動に時間がかかるアプリを何度も起動しないため）
        st.GraceUntil = DateTime.Now.AddSeconds(Math.Max(graceSeconds, 5));

        var message = $"{t.DisplayName}: {problem}。" + string.Join("。", done);
        Logger.Write(message);
        return Result(t, st, (ok ? "処理しました: " : "処理に失敗しました: ") + problem,
            ok ? StatusKind.Warning : StatusKind.Error, message);
    }

    private static CheckResult Result(WatchTarget t, State st, string status, StatusKind kind, string? notice = null) =>
        new(t.Id, status, kind, st.ActionCount, st.LastAction, notice);

    // ===================== プロセスの検索 =====================

    /// <summary>
    /// 監視対象に一致する、このユーザーのセッションのプロセス。
    /// フルパスで指定したときは実行ファイルの場所も比べる。EXE 名だけのときは名前だけで比べる。
    /// </summary>
    private List<Process> FindProcesses(string path)
    {
        var target = NormalizePath(path);
        var list = new List<Process>();
        if (target.Length == 0) return list;

        var name = Path.GetFileNameWithoutExtension(target);
        var full = Path.IsPathRooted(target);
        foreach (var p in Process.GetProcessesByName(name))
        {
            var keep = false;
            try
            {
                // 別のユーザー（リモートデスクトップなど）のプロセスは対象外
                if (p.SessionId == _sessionId)
                {
                    if (!full) keep = true;
                    else
                    {
                        // 場所が取れないプロセスは一致とみなす（二重起動を避けるため）
                        var image = Win32.GetProcessImagePath(p.Id);
                        keep = image == null || image.Equals(target, StringComparison.OrdinalIgnoreCase);
                    }
                }
            }
            catch { /* 調べている間に終了したプロセスなど */ }

            if (keep) list.Add(p);
            else p.Dispose();
        }
        return list;
    }

    public static string NormalizePath(string path)
    {
        var p = Environment.ExpandEnvironmentVariables((path ?? "").Trim().Trim('"'));
        if (p.Length == 0) return "";
        if (Path.IsPathRooted(p))
        {
            try { p = Path.GetFullPath(p); } catch { }
        }
        return p;
    }

    // ===================== コマンドの実行 =====================

    /// <summary>実行するコマンド。空のときは監視しているアプリ自体を起動する</summary>
    public static string EffectiveCommand(WatchTarget t)
    {
        var c = (t.Command ?? "").Trim();
        if (c.Length > 0) return c;
        var p = (t.Path ?? "").Trim().Trim('"');
        return p.Contains(" ") ? $"\"{p}\"" : p;
    }

    public static void StartCommand(string command)
    {
        var (file, args) = SplitCommand(Environment.ExpandEnvironmentVariables(command.Trim()));
        if (file.Length == 0) throw new InvalidOperationException("コマンドが空です");

        var psi = new ProcessStartInfo(file, args) { UseShellExecute = true };
        if (Path.IsPathRooted(file))
        {
            var dir = Path.GetDirectoryName(file);
            if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir)) psi.WorkingDirectory = dir;
        }
        using var _ = Process.Start(psi);
    }

    /// <summary>コマンドラインを、実行するファイルと引数に分ける</summary>
    public static (string File, string Args) SplitCommand(string cmd)
    {
        cmd = cmd.Trim();
        if (cmd.StartsWith("\""))
        {
            var end = cmd.IndexOf('"', 1);
            if (end < 0) return (cmd.Trim('"'), "");
            return (cmd.Substring(1, end - 1), cmd.Substring(end + 1).Trim());
        }

        // 引用符なしで空白を含むパス（C:\Program Files\...）に対応するため、存在するファイルで区切る
        if (File.Exists(cmd)) return (cmd, "");
        for (var i = cmd.IndexOf(' '); i > 0; i = cmd.IndexOf(' ', i + 1))
        {
            var head = cmd.Substring(0, i);
            if (File.Exists(head)) return (head, cmd.Substring(i + 1).Trim());
        }

        var sp = cmd.IndexOf(' ');
        return sp < 0 ? (cmd, "") : (cmd.Substring(0, sp), cmd.Substring(sp + 1).Trim());
    }
}

/// <summary>Windows API（ウィンドウとプロセスの情報）</summary>
internal static class Win32
{
    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out int processId);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    /// <summary>ウィンドウが約5秒以上メッセージを処理していなければ true（Windows の「応答なし」と同じ判定）</summary>
    [DllImport("user32.dll")]
    private static extern bool IsHungAppWindow(IntPtr hWnd);

    /// <summary>応答なしのときに Windows が代わりに表示する「ゴースト」ウィンドウから、元のウィンドウを得る</summary>
    [DllImport("user32.dll")]
    private static extern IntPtr HungWindowFromGhostWindow(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, bool inherit, int processId);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool QueryFullProcessImageName(IntPtr hProcess, int flags, StringBuilder exeName, ref int size);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);

    private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

    private static bool _ghostApiMissing;

    /// <summary>
    /// 応答なしのトップレベルウィンドウを持つプロセスの ID。
    /// 表示中のウィンドウと、ゴーストウィンドウ（応答なしのとき Windows が差し替えて表示するもの）を調べる。
    /// 表示していないウィンドウは、作業用のスレッドのものが多く誤検知の原因になるため見ない。
    /// </summary>
    public static HashSet<int> GetHungProcessIds()
    {
        var result = new HashSet<int>();
        var cls = new StringBuilder(64);
        EnumWindows((hWnd, _) =>
        {
            try
            {
                if (!IsWindowVisible(hWnd)) return true;

                cls.Clear();
                GetClassName(hWnd, cls, cls.Capacity);
                if (cls.ToString() == "Ghost" && !_ghostApiMissing)
                {
                    try
                    {
                        var original = HungWindowFromGhostWindow(hWnd);
                        if (original != IntPtr.Zero && GetWindowThreadProcessId(original, out var gpid) != 0)
                            result.Add(gpid);
                    }
                    catch (EntryPointNotFoundException) { _ghostApiMissing = true; }
                    return true;
                }

                if (IsHungAppWindow(hWnd) && GetWindowThreadProcessId(hWnd, out var pid) != 0)
                    result.Add(pid);
            }
            catch { }
            return true;
        }, IntPtr.Zero);
        return result;
    }

    /// <summary>プロセスの実行ファイルのフルパス。取得できなければ null（32/64ビットの違いや権限に左右されない方法で取る）</summary>
    public static string? GetProcessImagePath(int pid)
    {
        var h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (h == IntPtr.Zero) return null;
        try
        {
            var sb = new StringBuilder(1024);
            var size = sb.Capacity;
            return QueryFullProcessImageName(h, 0, sb, ref size) ? sb.ToString(0, size) : null;
        }
        finally
        {
            CloseHandle(h);
        }
    }
}
