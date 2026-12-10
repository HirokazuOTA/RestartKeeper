namespace RestartKeeper;

/// <summary>監視するアプリの追加・編集</summary>
public class TargetEditForm : Form
{
    private readonly TextBox _txtPath = new();
    private readonly CheckBox _chkHung = new();
    private readonly CheckBox _chkNotRunning = new();
    private readonly CheckBox _chkWait = new();
    private readonly NumericUpDown _numWait = new();
    private readonly CheckBox _chkKill = new();
    private readonly CheckBox _chkCommand = new();
    private readonly TextBox _txtCommand = new();
    private readonly WatchTarget _target;

    /// <summary>OK で閉じたときの結果（元のオブジェクトとは別のもの）</summary>
    public WatchTarget Result => _target;

    public TargetEditForm(WatchTarget? source)
    {
        _target = source?.Clone() ?? new WatchTarget();

        Text = source == null ? "監視するアプリの追加" : "監視するアプリの編集";
        Font = UiFont.Create(9F);
        AutoScaleMode = AutoScaleMode.Font;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(540, 446);

        // ---- 監視するアプリ ----
        var gApp = new GroupBox { Text = "監視するアプリ", Location = new Point(10, 10), Size = new Size(520, 112) };
        _txtPath.SetBounds(14, 26, 492, 23);
        gApp.Controls.Add(_txtPath);
        var btnRunning = new Button { Text = "起動中のアプリから選ぶ...", Location = new Point(190, 56), Size = new Size(170, 28) };
        btnRunning.Click += (_, _) => PickRunning();
        var btnFile = new Button { Text = "ファイルを選ぶ...", Location = new Point(366, 56), Size = new Size(140, 28) };
        btnFile.Click += (_, _) => PickFile();
        gApp.Controls.Add(btnRunning);
        gApp.Controls.Add(btnFile);
        gApp.Controls.Add(new Label
        {
            Text = "フルパス、または EXE 名だけ（例：notepad.exe）。EXE 名だけのときは、同じ名前のアプリをすべて監視します",
            Location = new Point(14, 88), Size = new Size(500, 18), ForeColor = Color.DimGray,
        });

        // ---- 異常と判断する条件 ----
        var gCond = new GroupBox { Text = "次のときに異常と判断する", Location = new Point(10, 130), Size = new Size(520, 122) };
        _chkHung.Text = "応答していない（「応答なし」になっている）";
        _chkHung.SetBounds(14, 24, 490, 24);
        _chkNotRunning.Text = "起動していない（終了した・クラッシュした）";
        _chkNotRunning.SetBounds(14, 52, 490, 24);
        _chkWait.Text = "異常が";
        _chkWait.SetBounds(14, 84, 70, 24);
        _chkWait.CheckedChanged += (_, _) => _numWait.Enabled = _chkWait.Checked;
        _numWait.SetBounds(86, 84, 72, 23);
        _numWait.Minimum = 1;
        _numWait.Maximum = 3600;
        _numWait.TextAlign = HorizontalAlignment.Right;
        var lblWait = new Label { Text = "秒続いたら処理する（それまでに戻れば何もしない）", Location = new Point(164, 88), AutoSize = true };
        gCond.Controls.AddRange(new Control[] { _chkHung, _chkNotRunning, _chkWait, _numWait, lblWait });

        // ---- 異常のときの処理 ----
        var gAct = new GroupBox { Text = "異常のときの処理", Location = new Point(10, 260), Size = new Size(520, 136) };
        _chkKill.Text = "プロセスを強制終了する（応答なしのまま残っている場合）";
        _chkKill.SetBounds(14, 24, 490, 24);
        _chkCommand.Text = "コマンドを実行する：";
        _chkCommand.SetBounds(14, 52, 490, 24);
        _chkCommand.CheckedChanged += (_, _) => _txtCommand.Enabled = _chkCommand.Checked;
        _txtCommand.SetBounds(34, 80, 472, 23);
        gAct.Controls.AddRange(new Control[] { _chkKill, _chkCommand, _txtCommand });
        gAct.Controls.Add(new Label
        {
            Text = "空欄のときは、監視しているアプリをそのまま起動します。引数を付けるとき：\"C:\\...\\app.exe\" /option",
            Location = new Point(34, 108), Size = new Size(480, 18), ForeColor = Color.DimGray,
        });

        var ok = new Button { Text = "OK", Size = new Size(96, 30), Location = new Point(330, 406) };
        var cancel = new Button { Text = "キャンセル", Size = new Size(96, 30), Location = new Point(434, 406), DialogResult = DialogResult.Cancel };
        ok.Click += (_, _) => OnOk();
        AcceptButton = ok;
        CancelButton = cancel;

        Controls.AddRange(new Control[] { gApp, gCond, gAct, ok, cancel });

        // ---- 値の反映 ----
        _txtPath.Text = _target.Path;
        _chkHung.Checked = _target.DetectHung;
        _chkNotRunning.Checked = _target.DetectNotRunning;
        _chkWait.Checked = _target.WaitSeconds > 0;
        _numWait.Value = Math.Min(Math.Max(_target.WaitSeconds > 0 ? _target.WaitSeconds : 30, 1), 3600);
        _numWait.Enabled = _chkWait.Checked;
        _chkKill.Checked = _target.KillProcess;
        _chkCommand.Checked = _target.RunCommand;
        _txtCommand.Text = _target.Command;
        _txtCommand.Enabled = _chkCommand.Checked;
    }

    private void PickFile()
    {
        using var dlg = new OpenFileDialog
        {
            Title = "監視するアプリを選んでください",
            Filter = "アプリケーション (*.exe)|*.exe|すべてのファイル (*.*)|*.*",
        };
        var current = WatchEngine.NormalizePath(_txtPath.Text);
        try
        {
            if (Path.IsPathRooted(current) && Directory.Exists(Path.GetDirectoryName(current)))
                dlg.InitialDirectory = Path.GetDirectoryName(current);
        }
        catch { }
        if (dlg.ShowDialog(this) == DialogResult.OK) SetPath(dlg.FileName);
    }

    private void PickRunning()
    {
        using var f = new ProcessPickerForm();
        if (f.ShowDialog(this) == DialogResult.OK && !string.IsNullOrEmpty(f.SelectedPath)) SetPath(f.SelectedPath!);
    }

    private void SetPath(string path)
    {
        _txtPath.Text = path;
    }

    private void OnOk()
    {
        var path = _txtPath.Text.Trim().Trim('"');
        if (path.Length == 0)
        {
            MessageBox.Show(this, "監視するアプリを指定してください。", "入力エラー", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            _txtPath.Focus();
            return;
        }
        if (path.IndexOfAny(Path.GetInvalidPathChars()) >= 0)
        {
            MessageBox.Show(this, "監視するアプリの指定に、使えない文字が含まれています。", "入力エラー", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        if (!_chkHung.Checked && !_chkNotRunning.Checked)
        {
            MessageBox.Show(this, "「次のときに異常と判断する」を1つ以上選んでください。", "入力エラー", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        var normalized = WatchEngine.NormalizePath(path);
        if (Path.IsPathRooted(normalized) && !File.Exists(normalized) &&
            MessageBox.Show(this, $"ファイルが見つかりません。\n{normalized}\n\nこのまま登録しますか？", "確認",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            return;

        if (_chkNotRunning.Checked && !_chkCommand.Checked &&
            MessageBox.Show(this, "「起動していない」を選んでいますが、「コマンドを実行する」がオフのため、終了しても起動し直しません。\n\nこのまま登録しますか？",
                "確認", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            return;

        _target.Path = path;
        _target.DetectHung = _chkHung.Checked;
        _target.DetectNotRunning = _chkNotRunning.Checked;
        _target.WaitSeconds = _chkWait.Checked ? (int)_numWait.Value : 0;
        _target.KillProcess = _chkKill.Checked;
        _target.RunCommand = _chkCommand.Checked;
        _target.Command = _txtCommand.Text.Trim();

        DialogResult = DialogResult.OK;
        Close();
    }
}
