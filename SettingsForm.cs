namespace RestartKeeper;

/// <summary>環境設定</summary>
public class SettingsForm : Form
{
    private static readonly int[] KeepDays = { 7, 14, 30, 60, 90 };

    private readonly AppSettings _settings;
    private readonly CheckBox _chkStartup = new();
    private readonly CheckBox _chkMinimized = new();
    private readonly NumericUpDown _numGrace = new();
    private readonly CheckBox _chkNotify = new();
    private readonly ComboBox _cmbLogDays = new();
    private readonly CheckBox _chkCheckUpdates = new();
    private readonly CheckBox _chkAutoInstall = new();

    public SettingsForm(AppSettings settings)
    {
        _settings = settings;

        Text = "環境設定";
        Font = UiFont.Create(9F);
        AutoScaleMode = AutoScaleMode.Font;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(440, 440);

        // ---- 起動 ----
        var gStart = new GroupBox { Text = "起動", Location = new Point(10, 10), Size = new Size(420, 84) };
        _chkStartup.Text = "Windows にログインしたときに起動する";
        _chkStartup.SetBounds(14, 24, 390, 24);
        _chkMinimized.Text = "起動したときに画面を出さず、タスクトレイに入れる";
        _chkMinimized.SetBounds(14, 52, 390, 24);
        gStart.Controls.AddRange(new Control[] { _chkStartup, _chkMinimized });

        // ---- 監視 ----
        var gWatch = new GroupBox { Text = "監視", Location = new Point(10, 102), Size = new Size(420, 152) };
        gWatch.Controls.Add(new Label { Text = "猶予時間:", Location = new Point(14, 28), AutoSize = true });
        _numGrace.SetBounds(110, 24, 80, 23);
        _numGrace.Minimum = 5;
        _numGrace.Maximum = 3600;
        _numGrace.TextAlign = HorizontalAlignment.Right;
        gWatch.Controls.Add(_numGrace);
        gWatch.Controls.Add(new Label { Text = "秒", Location = new Point(196, 28), AutoSize = true });
        gWatch.Controls.Add(new Label
        {
            Text = "このツールの起動直後と、アプリを再起動した直後は、この時間だけ監視を休みます。\n起動に時間がかかるアプリは長めにしてください。",
            Location = new Point(14, 52), Size = new Size(396, 34), ForeColor = Color.DimGray,
        });
        _chkNotify.Text = "強制終了・再起動したときにタスクトレイから知らせる";
        _chkNotify.SetBounds(14, 90, 390, 24);
        gWatch.Controls.Add(_chkNotify);
        gWatch.Controls.Add(new Label { Text = "ログの保存期間:", Location = new Point(14, 122), AutoSize = true });
        _cmbLogDays.DropDownStyle = ComboBoxStyle.DropDownList;
        _cmbLogDays.SetBounds(110, 118, 80, 23);
        foreach (var d in KeepDays) _cmbLogDays.Items.Add($"{d}日");
        gWatch.Controls.Add(_cmbLogDays);

        // ---- 自動アップデート ----
        var gUpd = new GroupBox { Text = "自動アップデート", Location = new Point(10, 262), Size = new Size(420, 120) };
        _chkCheckUpdates.Text = "新しいバージョンを自動で確認する（1日1回）";
        _chkCheckUpdates.SetBounds(14, 24, 390, 24);
        _chkCheckUpdates.CheckedChanged += (_, _) => _chkAutoInstall.Enabled = _chkCheckUpdates.Checked;
        _chkAutoInstall.Text = "確認せずに自動で更新する（無人運用のPC向け）";
        _chkAutoInstall.SetBounds(34, 50, 370, 24);
        gUpd.Controls.AddRange(new Control[] { _chkCheckUpdates, _chkAutoInstall });
        gUpd.Controls.Add(new Label
        {
            Text = $"現在のバージョン : {Updater.CurrentVersionText}\n更新しても、監視しているアプリは止まりません。",
            Location = new Point(14, 80), Size = new Size(396, 34), ForeColor = Color.DimGray,
        });

        var ok = new Button { Text = "OK", Size = new Size(96, 30), Location = new Point(230, 398) };
        var cancel = new Button { Text = "キャンセル", Size = new Size(96, 30), Location = new Point(334, 398), DialogResult = DialogResult.Cancel };
        ok.Click += (_, _) => OnOk();
        AcceptButton = ok;
        CancelButton = cancel;

        Controls.AddRange(new Control[] { gStart, gWatch, gUpd, ok, cancel });

        // ---- 値の反映 ----
        _chkStartup.Checked = settings.RegisterStartup;
        _chkMinimized.Checked = settings.StartMinimized;
        _numGrace.Value = Math.Min(Math.Max(settings.GracePeriodSeconds, 5), 3600);
        _chkNotify.Checked = settings.NotifyOnRestart;
        var li = Array.IndexOf(KeepDays, settings.LogKeepDays);
        _cmbLogDays.SelectedIndex = li >= 0 ? li : 2;
        _chkCheckUpdates.Checked = settings.CheckUpdates;
        _chkAutoInstall.Checked = settings.AutoInstallUpdates;
        _chkAutoInstall.Enabled = settings.CheckUpdates;
    }

    private void OnOk()
    {
        _settings.RegisterStartup = _chkStartup.Checked;
        _settings.StartMinimized = _chkMinimized.Checked;
        _settings.GracePeriodSeconds = (int)_numGrace.Value;
        _settings.NotifyOnRestart = _chkNotify.Checked;
        _settings.LogKeepDays = KeepDays[_cmbLogDays.SelectedIndex];
        _settings.CheckUpdates = _chkCheckUpdates.Checked;
        _settings.AutoInstallUpdates = _chkCheckUpdates.Checked && _chkAutoInstall.Checked;

        DialogResult = DialogResult.OK;
        Close();
    }
}
