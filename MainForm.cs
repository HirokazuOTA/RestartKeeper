using System.Diagnostics;
using System.Drawing.Drawing2D;

namespace RestartKeeper;

/// <summary>メイン画面（監視するアプリの一覧）＋タスクトレイ常駐</summary>
public class MainForm : Form
{
    private const string AppTitle = "RestartKeeper";
    /// <summary>監視の間隔（秒）</summary>
    private const int CheckIntervalSeconds = 3;

    private readonly AppSettings _settings;
    private readonly WatchEngine _engine;
    private readonly Dictionary<Guid, CheckResult> _results = new();

    private bool _allowShow;
    private bool _exiting;
    private bool _checking;
    private bool _paused;
    private bool _refreshing;
    private bool _updating;
    private DateTime _lastCheck = DateTime.MinValue;
    private DateTime _lastCleanupDate;
    private Updater.Manifest? _pendingUpdate;
    private LogForm? _logForm;

    private readonly ListView _list = new();
    private readonly ToolStripButton _btnPause = new();
    private readonly ToolStripStatusLabel _lblStatus = new();
    private readonly NotifyIcon _tray = new();
    private readonly ToolStripMenuItem _trayPause = new();
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 1000 };

    private readonly Icon _iconOk = MakeIcon(Color.FromArgb(46, 160, 67));
    private readonly Icon _iconWarn = MakeIcon(Color.FromArgb(214, 140, 0));
    private readonly Icon _iconNg = MakeIcon(Color.FromArgb(207, 34, 46));
    private readonly Icon _iconIdle = MakeIcon(Color.Gray);

    public MainForm(bool tray)
    {
        _settings = SettingsStore.Load();
        _allowShow = !tray && !_settings.StartMinimized;
        _engine = new WatchEngine(_settings.GracePeriodSeconds);

        Text = $"{AppTitle}（自動再起動ツール）  Ver.{Updater.CurrentVersionText}";
        Font = UiFont.Create(9F);
        AutoScaleMode = AutoScaleMode.Font;
        ClientSize = new Size(820, 380);
        MinimumSize = new Size(560, 260);
        StartPosition = FormStartPosition.CenterScreen;
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { Icon = _iconIdle; }

        BuildList();
        BuildToolBar();
        BuildStatusBar();
        BuildTray();

        Logger.Cleanup(_settings.LogKeepDays);
        _lastCleanupDate = DateTime.Today;
        Logger.Write($"起動しました（バージョン {Updater.CurrentVersionText}、監視対象 {_settings.Targets.Count(t => t.Enabled)} 件、猶予時間 {_settings.GracePeriodSeconds} 秒）");
        try { Startup.Apply(_settings.RegisterStartup); }
        catch (Exception ex) { Logger.Write("スタートアップの登録に失敗しました: " + ex.Message); }

        // 更新後の初回起動ならお知らせ
        var ver = Updater.CurrentVersionText;
        if (_settings.LastRunVersion != ver)
        {
            if (!string.IsNullOrEmpty(_settings.LastRunVersion))
            {
                Logger.Write($"バージョン {_settings.LastRunVersion} → {ver} に更新されました");
                Balloon($"バージョン {ver} に更新しました", ToolTipIcon.Info);
            }
            _settings.LastRunVersion = ver;
            Save();
        }

        RefreshList();
        _timer.Tick += async (_, _) => await OnTickAsync();
        _timer.Start();
    }

    // ===================== 画面構築 =====================

    private void BuildToolBar()
    {
        var bar = new ToolStrip { GripStyle = ToolStripGripStyle.Hidden, Padding = new Padding(6, 2, 6, 2), ImageScalingSize = new Size(20, 20) };

        ToolStripButton Btn(string text, string tip, EventHandler onClick)
        {
            var b = new ToolStripButton(text) { ToolTipText = tip, DisplayStyle = ToolStripItemDisplayStyle.Text, Padding = new Padding(6, 2, 6, 2) };
            b.Click += onClick;
            return b;
        }

        bar.Items.Add(Btn("＋ 追加", "監視するアプリを追加します", (_, _) => AddTarget()));
        bar.Items.Add(Btn("編集", "選んだアプリの設定を変更します", (_, _) => EditSelected()));
        bar.Items.Add(Btn("× 削除", "選んだアプリを監視の対象から外します", (_, _) => DeleteSelected()));
        bar.Items.Add(new ToolStripSeparator());
        bar.Items.Add(Btn("環境設定", "起動・猶予時間・自動アップデートの設定", (_, _) => OpenSettings()));
        bar.Items.Add(Btn("ログを表示", "監視の記録を表示します", (_, _) => ShowLog()));
        bar.Items.Add(new ToolStripSeparator());

        _btnPause.Text = "一時停止";
        _btnPause.ToolTipText = "すべての監視を一時的に止めます";
        _btnPause.DisplayStyle = ToolStripItemDisplayStyle.Text;
        _btnPause.Padding = new Padding(6, 2, 6, 2);
        _btnPause.Click += (_, _) => TogglePause();
        bar.Items.Add(_btnPause);

        var help = new ToolStripDropDownButton("ヘルプ") { Alignment = ToolStripItemAlignment.Right, DisplayStyle = ToolStripItemDisplayStyle.Text };
        help.DropDownItems.Add("ログフォルダを開く(&F)", null, (_, _) => OpenFolder(Logger.Folder));
        help.DropDownItems.Add(new ToolStripSeparator());
        help.DropDownItems.Add("更新の確認(&U)...", null, async (_, _) => await CheckUpdatesAsync(manual: true));
        help.DropDownItems.Add("バージョン情報(&A)", null, (_, _) =>
            MessageBox.Show(this, $"{AppTitle}（自動再起動ツール）\nバージョン {Updater.CurrentVersionText}",
                "バージョン情報", MessageBoxButtons.OK, MessageBoxIcon.Information));
        help.DropDownItems.Add(new ToolStripSeparator());
        help.DropDownItems.Add("終了(&X)", null, (_, _) => ExitApp());
        bar.Items.Add(help);

        Controls.Add(bar);
    }

    private void BuildList()
    {
        _list.Dock = DockStyle.Fill;
        _list.View = View.Details;
        _list.CheckBoxes = true;
        _list.FullRowSelect = true;
        _list.GridLines = true;
        _list.MultiSelect = false;
        _list.HideSelection = false;
        _list.Columns.Add("アプリケーション", 330);
        _list.Columns.Add("状態", 250);
        _list.Columns.Add("処理した回数", 90, HorizontalAlignment.Right);
        _list.Columns.Add("最後に処理した日時", 130);
        _list.DoubleClick += (_, _) => EditSelected();
        _list.KeyDown += (_, e) => { if (e.KeyCode == Keys.Delete) DeleteSelected(); };
        _list.ItemChecked += OnItemChecked;

        var menu = new ContextMenuStrip();
        menu.Items.Add("編集(&E)...", null, (_, _) => EditSelected());
        menu.Items.Add("削除(&D)", null, (_, _) => DeleteSelected());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("コマンドを今すぐ実行(&R)", null, (_, _) => RunCommandNow());
        menu.Items.Add("ファイルの場所を開く(&O)", null, (_, _) => OpenTargetFolder());
        menu.Opening += (_, e) => e.Cancel = SelectedTarget() == null;
        _list.ContextMenuStrip = menu;

        Controls.Add(_list);
    }

    private void BuildStatusBar()
    {
        var status = new StatusStrip();
        _lblStatus.Spring = true;
        _lblStatus.TextAlign = ContentAlignment.MiddleLeft;
        status.Items.Add(_lblStatus);
        Controls.Add(status);
    }

    private void BuildTray()
    {
        _tray.Icon = _iconIdle;
        _tray.Text = AppTitle;
        _tray.Visible = true;
        _tray.DoubleClick += (_, _) => ShowMain();
        _tray.BalloonTipClicked += async (_, _) =>
        {
            if (_pendingUpdate != null) await PromptUpdateAsync(_pendingUpdate);
            else ShowMain();
        };

        var menu = new ContextMenuStrip();
        menu.Items.Add("画面を表示", null, (_, _) => ShowMain());
        menu.Items.Add("ログを表示", null, (_, _) => ShowLog());
        _trayPause.Text = "監視を一時停止";
        _trayPause.Click += (_, _) => TogglePause();
        menu.Items.Add(_trayPause);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("終了", null, (_, _) => ExitApp());
        _tray.ContextMenuStrip = menu;
    }

    // ===================== 表示制御（トレイ常駐） =====================

    protected override void SetVisibleCore(bool value)
    {
        if (!_allowShow)
        {
            value = false;
            if (!IsHandleCreated) CreateHandle();
        }
        base.SetVisibleCore(value);
    }

    private void ShowMain()
    {
        _allowShow = true;
        Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (WindowState == FormWindowState.Minimized) Hide();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        // ×ボタンでは終了せずトレイへ
        if (!_exiting && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            Hide();
            return;
        }
        _timer.Stop();
        _tray.Visible = false;
        Logger.Write("終了しました");
        base.OnFormClosing(e);
    }

    private void ExitApp()
    {
        if (MessageBox.Show(this, "終了すると、アプリの監視と自動再起動が止まります。\n終了してよろしいですか？",
                "終了の確認", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        _exiting = true;
        Close();
    }

    // ===================== 一覧 =====================

    private void RefreshList()
    {
        _refreshing = true;
        var selected = SelectedTarget()?.Id;
        _list.BeginUpdate();
        _list.Items.Clear();
        foreach (var t in _settings.Targets)
        {
            var item = new ListViewItem(t.Path) { Tag = t.Id, Checked = t.Enabled };
            item.SubItems.Add("");
            item.SubItems.Add("");
            item.SubItems.Add("");
            ApplyResultToItem(item, t);
            _list.Items.Add(item);
            if (t.Id == selected) item.Selected = true;
        }
        _list.EndUpdate();
        _refreshing = false;
        UpdateSummary();
    }

    private void ApplyResultToItem(ListViewItem item, WatchTarget t)
    {
        string status;
        StatusKind kind;
        string count = "", last = "";
        if (_results.TryGetValue(t.Id, out var r))
        {
            status = r.Status;
            kind = r.Kind;
            count = r.RestartCount > 0 ? r.RestartCount.ToString() : "";
            last = r.LastAction?.ToString("yyyy/MM/dd HH:mm:ss") ?? "";
        }
        else
        {
            status = t.Enabled ? "確認待ち" : "無効";
            kind = StatusKind.Idle;
        }
        if (_paused && t.Enabled) { status = "一時停止中"; kind = StatusKind.Idle; }

        SetSub(item, 1, status);
        SetSub(item, 2, count);
        SetSub(item, 3, last);
        var color = kind switch
        {
            StatusKind.Warning => Color.FromArgb(176, 106, 0),
            StatusKind.Error => Color.FromArgb(200, 30, 40),
            StatusKind.Idle => Color.DimGray,
            _ => SystemColors.WindowText,
        };
        if (item.ForeColor != color) item.ForeColor = color;
    }

    private static void SetSub(ListViewItem item, int index, string text)
    {
        if (item.SubItems[index].Text != text) item.SubItems[index].Text = text;
    }

    private void UpdateSummary()
    {
        var enabled = _settings.Targets.Where(t => t.Enabled).ToList();
        var kinds = enabled.Select(t => _results.TryGetValue(t.Id, out var r) ? r.Kind : StatusKind.Idle).ToList();

        Icon icon;
        string text;
        if (_paused) { icon = _iconIdle; text = "監視を一時停止しています"; }
        else if (enabled.Count == 0) { icon = _iconIdle; text = "監視しているアプリはありません"; }
        else if (kinds.Contains(StatusKind.Error)) { icon = _iconNg; text = $"{enabled.Count} 件を監視中（処理に失敗したアプリがあります）"; }
        else if (kinds.Contains(StatusKind.Warning)) { icon = _iconWarn; text = $"{enabled.Count} 件を監視中（異常を検知しました）"; }
        else { icon = _iconOk; text = $"{enabled.Count} 件を監視中"; }

        if (_tray.Icon != icon) _tray.Icon = icon;
        var tip = $"{AppTitle} - {text}";
        _tray.Text = tip.Length > 63 ? tip.Substring(0, 63) : tip;   // NotifyIcon.Text は63文字まで
        _lblStatus.Text = text;
    }

    private WatchTarget? SelectedTarget()
    {
        if (_list.SelectedItems.Count == 0) return null;
        var id = (Guid)_list.SelectedItems[0].Tag;
        return _settings.Targets.FirstOrDefault(t => t.Id == id);
    }

    private void OnItemChecked(object? sender, ItemCheckedEventArgs e)
    {
        if (_refreshing) return;
        var id = (Guid)e.Item.Tag;
        var t = _settings.Targets.FirstOrDefault(x => x.Id == id);
        if (t == null || t.Enabled == e.Item.Checked) return;
        t.Enabled = e.Item.Checked;
        _engine.Reset(id);
        _results.Remove(id);
        Save();
        Logger.Write($"{t.DisplayName}: 監視を{(t.Enabled ? "有効" : "無効")}にしました");
        ApplyResultToItem(e.Item, t);
        UpdateSummary();
    }

    private void AddTarget()
    {
        using var f = new TargetEditForm(null);
        if (f.ShowDialog(this) != DialogResult.OK) return;
        _settings.Targets.Add(f.Result);
        Save();
        Logger.Write($"{f.Result.DisplayName}: 監視の対象に追加しました（{f.Result.Path}）");
        RefreshList();
    }

    private void EditSelected()
    {
        var t = SelectedTarget();
        if (t == null) return;
        using var f = new TargetEditForm(t);
        if (f.ShowDialog(this) != DialogResult.OK) return;
        var idx = _settings.Targets.IndexOf(t);
        _settings.Targets[idx] = f.Result;
        _engine.Reset(t.Id);
        _results.Remove(t.Id);
        Save();
        Logger.Write($"{f.Result.DisplayName}: 設定を変更しました");
        RefreshList();
    }

    private void DeleteSelected()
    {
        var t = SelectedTarget();
        if (t == null) return;
        if (MessageBox.Show(this, $"{t.Path}\n\nを監視の対象から外しますか？", "削除の確認",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        _settings.Targets.Remove(t);
        _results.Remove(t.Id);
        Save();
        Logger.Write($"{t.DisplayName}: 監視の対象から外しました");
        RefreshList();
    }

    private void RunCommandNow()
    {
        var t = SelectedTarget();
        if (t == null) return;
        var cmd = WatchEngine.EffectiveCommand(t);
        if (MessageBox.Show(this, $"次のコマンドを今すぐ実行しますか？\n\n{cmd}", "コマンドの実行",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        try
        {
            WatchEngine.StartCommand(cmd);
            Logger.Write($"{t.DisplayName}: 手動でコマンドを実行しました: {cmd}");
        }
        catch (Exception ex)
        {
            Logger.Write($"{t.DisplayName}: 手動でのコマンドの実行に失敗しました: {cmd}（{ex.Message}）");
            MessageBox.Show(this, "コマンドを実行できません。\n\n" + ex.Message, "コマンドの実行", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void OpenTargetFolder()
    {
        var t = SelectedTarget();
        if (t == null) return;
        var path = WatchEngine.NormalizePath(t.Path);
        if (!Path.IsPathRooted(path) || !File.Exists(path))
        {
            MessageBox.Show(this, "ファイルが見つかりません（EXE 名だけで指定している場合は、場所がわかりません）。", "ファイルの場所");
            return;
        }
        Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\""));
    }

    private void TogglePause()
    {
        _paused = !_paused;
        _btnPause.Text = _paused ? "監視を再開" : "一時停止";
        _btnPause.Checked = _paused;
        _trayPause.Text = _paused ? "監視を再開" : "監視を一時停止";
        if (!_paused) _engine.ResetAll(_settings.Targets.Select(t => t.Id));
        Logger.Write(_paused ? "監視を一時停止しました" : "監視を再開しました");
        RefreshList();
    }

    // ===================== 監視 =====================

    private async Task OnTickAsync()
    {
        if (_lastCleanupDate != DateTime.Today)
        {
            _lastCleanupDate = DateTime.Today;
            Logger.Cleanup(_settings.LogKeepDays);
        }

        if (!_paused && !_checking && !_updating && DateTime.Now - _lastCheck >= TimeSpan.FromSeconds(CheckIntervalSeconds))
            await CheckAsync();

        // 更新確認は1日1回
        if (_settings.CheckUpdates && !_checking && !_updating &&
            (_settings.LastUpdateCheck == null || DateTime.Now - _settings.LastUpdateCheck.Value > TimeSpan.FromHours(24)))
            await CheckUpdatesAsync(manual: false);
    }

    private async Task CheckAsync()
    {
        _checking = true;
        try
        {
            // 監視中に設定画面で変更されても影響しないよう、複製を渡す
            var snapshot = _settings.Targets.Select(t => t.Clone()).ToList();
            var grace = _settings.GracePeriodSeconds;
            var results = await Task.Run(() => _engine.Check(snapshot, grace));
            if (_paused) return;

            foreach (var r in results)
            {
                _results[r.Id] = r;
                if (r.Notice != null && _settings.NotifyOnRestart)
                    Balloon(r.Notice, r.Kind == StatusKind.Error ? ToolTipIcon.Error : ToolTipIcon.Warning);
            }
            foreach (ListViewItem item in _list.Items)
            {
                var t = _settings.Targets.FirstOrDefault(x => x.Id == (Guid)item.Tag);
                if (t != null) ApplyResultToItem(item, t);
            }
            UpdateSummary();
        }
        catch (Exception ex)
        {
            Logger.Write("監視中にエラーが発生しました: " + ex.Message);
        }
        finally
        {
            _lastCheck = DateTime.Now;
            _checking = false;
        }
    }

    // ===================== 設定・ログ =====================

    private void OpenSettings()
    {
        using var f = new SettingsForm(_settings);
        if (f.ShowDialog(this) != DialogResult.OK) return;
        Save();
        try { Startup.Apply(_settings.RegisterStartup); }
        catch (Exception ex) { Logger.Write("スタートアップの登録に失敗しました: " + ex.Message); }
        Logger.Write($"環境設定を変更しました（猶予時間 {_settings.GracePeriodSeconds} 秒、スタートアップ {(_settings.RegisterStartup ? "登録" : "解除")}）");
    }

    private void ShowLog()
    {
        if (_logForm == null || _logForm.IsDisposed)
        {
            _logForm = new LogForm();
            _logForm.Show();
        }
        else
        {
            if (_logForm.WindowState == FormWindowState.Minimized) _logForm.WindowState = FormWindowState.Normal;
            _logForm.Activate();
        }
    }

    private void Save()
    {
        try { SettingsStore.Save(_settings); }
        catch (Exception ex) { Logger.Write("設定の保存に失敗しました: " + ex.Message); }
    }

    private void Balloon(string message, ToolTipIcon icon)
    {
        _tray.BalloonTipTitle = AppTitle;
        _tray.BalloonTipText = message.Length > 250 ? message.Substring(0, 250) + "…" : message;
        _tray.BalloonTipIcon = icon;
        _tray.ShowBalloonTip(5000);
    }

    private static void OpenFolder(string folder)
    {
        Directory.CreateDirectory(folder);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folder}\""));
    }

    // ===================== 自動アップデート =====================

    private async Task CheckUpdatesAsync(bool manual)
    {
        if (_updating) return;
        _updating = true;
        try
        {
            var m = await Updater.CheckAsync();
            _settings.LastUpdateCheck = DateTime.Now;
            Save();

            if (m == null)
            {
                if (manual)
                    MessageBox.Show(this, $"最新のバージョン（{Updater.CurrentVersionText}）を使用しています。",
                        "更新の確認", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            Logger.Write($"新しいバージョン {m.Version} があります");
            _pendingUpdate = m;

            if (manual)
            {
                _updating = false;
                await PromptUpdateAsync(m);
            }
            else if (_settings.AutoInstallUpdates)
            {
                _updating = false;
                await ApplyUpdateAsync(m);
            }
            else
            {
                Balloon($"新しいバージョン {m.Version} があります。\nここをクリックすると更新できます。", ToolTipIcon.Info);
            }
        }
        catch (Exception ex)
        {
            // 次回は1時間後に再試行
            _settings.LastUpdateCheck = DateTime.Now.AddHours(-23);
            Save();
            Logger.Write("更新の確認に失敗しました: " + ex.Message);
            if (manual)
                MessageBox.Show(this, "更新の確認に失敗しました。\n\n" + ex.Message, "更新の確認",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally
        {
            _updating = false;
        }
    }

    private async Task PromptUpdateAsync(Updater.Manifest m)
    {
        ShowMain();
        var notes = string.IsNullOrWhiteSpace(m.Notes) ? "" : $"\n\n【変更内容】\n{m.Notes}";
        if (MessageBox.Show(this,
                $"新しいバージョン {m.Version} があります（現在 {Updater.CurrentVersionText}）。{notes}\n\n今すぐ更新しますか？\n※更新後、自動で起動し直します。",
                "更新の確認", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
            await ApplyUpdateAsync(m);
    }

    private async Task ApplyUpdateAsync(Updater.Manifest m)
    {
        if (_updating) return;
        _updating = true;
        try
        {
            // 監視の処理（強制終了・再起動）の途中なら終わるまで待つ
            while (_checking) await Task.Delay(500);

            _lblStatus.Text = $"バージョン {m.Version} をダウンロードしています...";
            var setup = await Updater.DownloadAndVerifyAsync(m);

            Logger.Write($"バージョン {m.Version} への更新を開始します");
            Updater.LaunchInstaller(setup);

            _exiting = true;
            Close();
        }
        catch (Exception ex)
        {
            Logger.Write("更新に失敗しました: " + ex.Message);
            Balloon("更新に失敗しました。\n" + ex.Message, ToolTipIcon.Error);
            _updating = false;
            UpdateSummary();
        }
    }

    /// <summary>トレイ用の丸いアイコンを生成（外部の画像ファイル不要）</summary>
    private static Icon MakeIcon(Color color)
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            using var fill = new SolidBrush(color);
            g.FillEllipse(fill, 2, 2, 28, 28);
            using var pen = new Pen(Color.White, 2.5f);
            g.DrawEllipse(pen, 3, 3, 26, 26);
            // 再起動を表す矢印
            using var arrow = new Pen(Color.White, 3f) { StartCap = LineCap.Round };
            g.DrawArc(arrow, 9, 9, 14, 14, -60, 290);
            using var head = new SolidBrush(Color.White);
            g.FillPolygon(head, new[] { new PointF(19.5f, 6.5f), new PointF(25.5f, 10.5f), new PointF(19f, 14f) });
        }
        return Icon.FromHandle(bmp.GetHicon());
    }
}
