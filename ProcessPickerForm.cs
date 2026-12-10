using System.Diagnostics;

namespace RestartKeeper;

/// <summary>起動中のアプリから監視するアプリを選ぶ画面</summary>
public class ProcessPickerForm : Form
{
    private readonly ListView _list = new();
    private readonly CheckBox _chkAll = new();

    /// <summary>選んだアプリのフルパス（場所がわからないときは EXE 名）</summary>
    public string? SelectedPath { get; private set; }

    public ProcessPickerForm()
    {
        Text = "起動中のアプリから選ぶ";
        Font = UiFont.Create(9F);
        AutoScaleMode = AutoScaleMode.Font;
        ShowInTaskbar = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(760, 420);
        MinimumSize = new Size(480, 300);

        _list.SetBounds(10, 10, 740, 360);
        _list.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
        _list.View = View.Details;
        _list.FullRowSelect = true;
        _list.GridLines = true;
        _list.MultiSelect = false;
        _list.HideSelection = false;
        _list.Columns.Add("名前", 150);
        _list.Columns.Add("PID", 60, HorizontalAlignment.Right);
        _list.Columns.Add("ウィンドウのタイトル", 220);
        _list.Columns.Add("場所", 290);
        _list.DoubleClick += (_, _) => OnOk();
        _list.ColumnClick += (_, e) => Sort(e.Column);

        _chkAll.Text = "ウィンドウのないアプリも表示する";
        _chkAll.SetBounds(10, 382, 300, 24);
        _chkAll.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
        _chkAll.CheckedChanged += (_, _) => Reload();

        var refresh = new Button { Text = "最新の情報に更新", Size = new Size(130, 30), Location = new Point(338, 380), Anchor = AnchorStyles.Bottom | AnchorStyles.Right };
        refresh.Click += (_, _) => Reload();
        var ok = new Button { Text = "OK", Size = new Size(96, 30), Location = new Point(550, 380), Anchor = AnchorStyles.Bottom | AnchorStyles.Right };
        ok.Click += (_, _) => OnOk();
        var cancel = new Button { Text = "キャンセル", Size = new Size(96, 30), Location = new Point(654, 380), Anchor = AnchorStyles.Bottom | AnchorStyles.Right, DialogResult = DialogResult.Cancel };
        AcceptButton = ok;
        CancelButton = cancel;

        Controls.AddRange(new Control[] { _list, _chkAll, refresh, ok, cancel });
        Load += (_, _) => Reload();
    }

    private int _sortColumn = 0;

    private void Reload()
    {
        Cursor = Cursors.WaitCursor;
        _list.BeginUpdate();
        _list.Items.Clear();
        int mySession, myPid;
        using (var me = Process.GetCurrentProcess()) { mySession = me.SessionId; myPid = me.Id; }

        foreach (var p in Process.GetProcesses())
        {
            using (p)
            {
                try
                {
                    if (p.SessionId != mySession || p.Id == myPid) continue;
                    var title = "";
                    try { if (p.MainWindowHandle != IntPtr.Zero) title = p.MainWindowTitle; } catch { }
                    var hasWindow = title.Length > 0;
                    if (!hasWindow && !_chkAll.Checked) continue;

                    var path = Win32.GetProcessImagePath(p.Id) ?? "";
                    var name = path.Length > 0 ? Path.GetFileName(path) : p.ProcessName + ".exe";
                    var item = new ListViewItem(name) { Tag = path.Length > 0 ? path : name };
                    item.SubItems.Add(p.Id.ToString());
                    item.SubItems.Add(title);
                    item.SubItems.Add(path.Length > 0 ? path : "（場所を取得できません）");
                    _list.Items.Add(item);
                }
                catch { /* 調べている間に終了したプロセスなど */ }
            }
        }
        _list.ListViewItemSorter = new ItemComparer(_sortColumn);
        _list.EndUpdate();
        Cursor = Cursors.Default;
    }

    private void Sort(int column)
    {
        _sortColumn = column;
        _list.ListViewItemSorter = new ItemComparer(column);
    }

    private sealed class ItemComparer : System.Collections.IComparer
    {
        private readonly int _col;
        public ItemComparer(int col) => _col = col;

        public int Compare(object? x, object? y)
        {
            var a = ((ListViewItem)x!).SubItems[_col].Text;
            var b = ((ListViewItem)y!).SubItems[_col].Text;
            if (_col == 1 && int.TryParse(a, out var ia) && int.TryParse(b, out var ib)) return ia.CompareTo(ib);
            return string.Compare(a, b, StringComparison.CurrentCultureIgnoreCase);
        }
    }

    private void OnOk()
    {
        if (_list.SelectedItems.Count == 0)
        {
            MessageBox.Show(this, "アプリを選んでください。", "起動中のアプリから選ぶ");
            return;
        }
        SelectedPath = (string)_list.SelectedItems[0].Tag;
        DialogResult = DialogResult.OK;
        Close();
    }
}
