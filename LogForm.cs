using System.Diagnostics;

namespace RestartKeeper;

/// <summary>今日のログを表示する画面（新しいログは自動で追加される）</summary>
public class LogForm : Form
{
    private readonly TextBox _text = new();

    public LogForm()
    {
        Text = "ログ（今日）";
        Font = UiFont.Create(9F);
        AutoScaleMode = AutoScaleMode.Font;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(780, 420);
        MinimumSize = new Size(400, 240);
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

        _text.Multiline = true;
        _text.ReadOnly = true;
        _text.ScrollBars = ScrollBars.Both;
        _text.WordWrap = false;
        _text.BackColor = SystemColors.Window;
        _text.SetBounds(10, 10, 760, 360);
        _text.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;

        var folder = new Button { Text = "ログフォルダを開く", Size = new Size(140, 30), Location = new Point(10, 380), Anchor = AnchorStyles.Bottom | AnchorStyles.Left };
        folder.Click += (_, _) =>
        {
            Directory.CreateDirectory(Logger.Folder);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{Logger.Folder}\""));
        };
        var close = new Button { Text = "閉じる", Size = new Size(96, 30), Location = new Point(674, 380), Anchor = AnchorStyles.Bottom | AnchorStyles.Right, DialogResult = DialogResult.Cancel };
        close.Click += (_, _) => Close();
        CancelButton = close;

        Controls.AddRange(new Control[] { _text, folder, close });

        Load += (_, _) =>
        {
            _text.Text = Logger.ReadToday();
            ScrollToEnd();
            Logger.Written += OnWritten;
        };
        FormClosed += (_, _) => Logger.Written -= OnWritten;
    }

    private void OnWritten(string line)
    {
        // 別スレッド（監視の処理）から呼ばれることがある
        try
        {
            if (IsDisposed || !IsHandleCreated) return;
            BeginInvoke(new Action(() =>
            {
                if (IsDisposed) return;
                _text.AppendText((_text.TextLength > 0 ? Environment.NewLine : "") + line);
            }));
        }
        catch { /* 画面を閉じている途中など */ }
    }

    private void ScrollToEnd()
    {
        _text.SelectionStart = _text.TextLength;
        _text.ScrollToCaret();
    }
}
