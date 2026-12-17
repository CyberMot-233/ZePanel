using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace ZePanel;

internal sealed class AdminPage : Page, IRefreshable
{
    readonly MainWindow host;
    readonly DataGrid table = new();
    readonly TextBox search = new() { Width = 220, ToolTip = "搜索名称、SteamID64 或等级" };
    readonly TextBlock note = Ui.Hint("");
    readonly Button edit, remove, reload, add;
    Admins? snapshot;
    Profile? profile;

    public AdminPage(MainWindow h)
    {
        host = h;
        Background = Brushes.Transparent;
        var root = Ui.Grid(1, 3);
        root.RowDefinitions[0].Height = new GridLength(62);
        root.RowDefinitions[2].Height = new GridLength(58);
        var bar = new DockPanel();
        search.TextChanged += (_, _) => Filter();
        bar.Children.Add(search);
        reload = Ui.Action("refresh-cw", "重新加载", async (_, _) => await Reload());
        remove = Ui.Action("trash-2", "删除", async (_, _) => await Delete());
        edit = Ui.Action("pencil", "编辑", (_, _) => { if (table.SelectedItem is AdminRow row) Edit(row); });
        add = Ui.Action("user-plus", "添加管理员", (_, _) => Edit(null), true);
        var actions = Ui.Actions(reload, remove, edit, add);
        actions.HorizontalAlignment = HorizontalAlignment.Right;
        bar.Children.Add(actions);
        Ui.Row(root, bar, 0);
        void Column(string title, string binding, int width) => table.Columns.Add(new DataGridTextColumn
        {
            Header = title,
            Binding = new Binding(binding),
            Width = width,
            ElementStyle = (Style)Application.Current.FindResource("CellText")
        });
        Column("名称", nameof(AdminRow.Name), 155);
        Column("SteamID64", nameof(AdminRow.Id), 184);
        Column("等级", nameof(AdminRow.Level), 108);
        Column("ZePractice 角色", nameof(AdminRow.Roles), 145);
        Column("原生标记", nameof(AdminRow.Native), 105);
        Column("豁免", nameof(AdminRow.Immunity), 75);
        table.SelectionChanged += (_, _) => UpdateActions();
        table.MouseDoubleClick += (_, e) =>
        {
            if (edit.IsEnabled && e.OriginalSource is DependencyObject x && ItemsControl.ContainerFromElement(table, x) is DataGridRow { Item: AdminRow row }) Edit(row);
        };
        Ui.Row(root, Ui.Card(table, new Thickness(0)), 1);
        Ui.Row(root, note, 2);
        Content = root;
    }
    void UpdateActions()
    {
        edit.IsEnabled = remove.IsEnabled = table.SelectedItem is AdminRow { Owner: false, Level: not "自定义" };
        add.IsEnabled = snapshot != null;
        reload.IsEnabled = host.Server != null;
    }
    void Filter()
    {
        string q = search.Text.Trim();
        table.ItemsSource = snapshot?.Rows.Where(r => r.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || r.Id.Contains(q) || r.Level.Contains(q)).ToList();
        UpdateActions();
    }
    public void Refresh()
    {
        profile = host.Server;
        snapshot = null;
        try
        {
            if (profile == null) { note.Text = "请先选择服务器项目。"; return; }
            snapshot = new Admins(profile);
            note.Text = $"{snapshot.Rows.Count} 个账号  ·  CSS / CS2Fixes / ZePractice  ·  服主与自定义权限只读";
        }
        catch (Exception e) { note.Text = "读取失败：" + e.Message; host.Toast(note.Text, true); }
        finally { Filter(); }
    }
    async Task Reload(bool changed = false)
    {
        IsEnabled = false;
        try
        {
            Refresh();
            if (snapshot == null) throw new IOException("无法读取配置，请检查文件。");
            if (host.Current is Session session)
            {
                // Read after writing: verification needs the new set of admins, not the old one.
                await snapshot.Reload(session);
                note.Text = "已核对 CSS、CS2Fixes 与 ZePractice 的重载结果。";
            }
            else note.Text = changed ? "已保存，下一次开服时生效。" : "已从磁盘刷新管理员列表。";
            host.Toast(note.Text);
        }
        catch (Exception e)
        {
            note.Text = (changed ? "已写入磁盘，但在线重载未确认：" : "重载未确认：") + e.Message;
            host.Toast(note.Text, true);
        }
        finally { IsEnabled = true; }
    }
    void Change(string id, string name, AdminLevel? level, int immunity, bool editing)
    {
        if (snapshot == null || profile != host.Server) throw new IOException("请刷新管理员列表。");
        snapshot.Change(id, name, level, immunity, editing);
    }
    void Edit(AdminRow? row)
    {
        if (row is { Owner: true } or { Level: "自定义" }) return;
        new AdminDialog(host, row, async (id, name, level, immunity) =>
        {
            Change(id, name, level, immunity, row != null);
            await Reload(true);
        }).ShowDialog();
    }
    async Task Delete()
    {
        if (table.SelectedItem is not AdminRow r || !remove.IsEnabled) return;
        if (MessageBox.Show(host, $"删除管理员 {r.Name}（{r.Id}）？", "确认删除", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        try { Change(r.Id, r.Name, null, 0, true); await Reload(true); }
        catch (Exception e) { host.Toast("删除失败：" + e.Message, true); }
    }
}

internal sealed class AdminDialog : Window
{
    public AdminDialog(MainWindow host, AdminRow? row, Func<string, string, AdminLevel, int, Task> save)
    {
        Title = row == null ? "添加管理员" : "编辑管理员";
        Owner = host;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.NoResize;
        Width = 450;
        SizeToContent = SizeToContent.Height;
        Style = (Style)Application.Current.FindResource("Shell");
        var id = Ui.Input(row?.Id ?? "");
        id.IsReadOnly = row != null;
        var name = Ui.Input(row?.Name ?? "");
        var level = Ui.Combo(Admins.Levels.Select(x => x.Label), row?.Level ?? Admins.Levels[0].Label);
        var immunity = Ui.Input((row?.Immunity ?? Admins.Levels[0].Immunity).ToString());
        AdminLevel? Selected() => Admins.Levels.FirstOrDefault(x => x.Label == level.SelectedItem as string);
        level.SelectionChanged += (_, _) => { if (Selected() is { } choice) immunity.Text = choice.Immunity.ToString(); };
        var body = Ui.Stack();
        void Field(string title, Control field)
        {
            var line = Ui.Stack(Ui.Label(title), field);
            line.Margin = new Thickness(0, 0, 0, 14);
            body.Children.Add(line);
        }
        Field("SteamID64", id); Field("显示名称", name); Field("权限等级", level); Field("豁免值", immunity);
        var error = Ui.Hint("");
        error.Foreground = (Brush)Application.Current.FindResource("Danger");
        body.Children.Add(error);
        var cancel = Ui.Button("取消", (_, _) => DialogResult = false);
        cancel.IsCancel = true;
        var ok = Ui.Button("保存", async (_, _) =>
        {
            try
            {
                body.IsEnabled = false;
                var choice = Selected() ?? throw new ArgumentException("请选择权限等级。");
                if (!int.TryParse(immunity.Text, out int value)) throw new ArgumentException("豁免值需要整数。");
                await save(id.Text.Trim(), name.Text.Trim(), choice, value);
                if (IsVisible) DialogResult = true;
            }
            catch (Exception e) { error.Text = e.Message; }
            finally { body.IsEnabled = true; }
        }, true);
        ok.IsDefault = true;
        var buttons = Ui.Actions(cancel, ok);
        buttons.HorizontalAlignment = HorizontalAlignment.Right;
        buttons.Margin = new Thickness(0, 10, 0, 0);
        body.Children.Add(buttons);
        Content = new Border { Padding = new Thickness(24), Child = body };
    }
}
