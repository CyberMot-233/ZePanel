using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace ZePanel;

internal sealed class FolderDialog : Window
{
    readonly TextBox path = new();
    readonly ListBox folders = new() { BorderThickness = new Thickness(0) };
    readonly TextBlock note = Ui.Hint("");
    public string PathText => path.Text.Trim().Trim('"');
    public FolderDialog(string? initial)
    {
        Title = "选择文件夹";
        Width = 700; Height = 510;
        MinWidth = 560; MinHeight = 350;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Style = (Style)Application.Current.FindResource("Shell");
        Icon = (ImageSource)Application.Current.FindResource("Logo");
        var root = Ui.Grid(1, 5);
        root.Margin = new Thickness(22);
        root.RowDefinitions[0].Height = new GridLength(46);
        root.RowDefinitions[1].Height = new GridLength(54);
        root.RowDefinitions[3].Height = new GridLength(34);
        root.RowDefinitions[4].Height = new GridLength(48);
        var line = new DockPanel();
        var go = Ui.Button("转到", (_, _) => Browse(PathText));
        DockPanel.SetDock(go, Dock.Right);
        line.Children.Add(go);
        path.Margin = new Thickness(0, 0, 10, 0);
        path.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Browse(PathText); } };
        line.Children.Add(path);
        Ui.Row(root, line, 0);
        var nav = Ui.Actions(Ui.Action("hard-drive", "此电脑", (_, _) => Browse("")), Ui.Action("folder-up", "上一级", (_, _) =>
        {
            try { Browse(Directory.GetParent(Files.CleanPath(PathText))?.FullName ?? ""); }
            catch (Exception ex) { note.Text = ex.Message; }
        }));
        Ui.Row(root, nav, 1);
        folders.MouseDoubleClick += (_, _) => OpenSelection();
        folders.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; OpenSelection(); } };
        Ui.Row(root, Ui.Card(folders, new Thickness(6)), 2);
        Ui.Row(root, note, 3);
        var cancel = Ui.Button("取消", (_, _) => DialogResult = false);
        cancel.IsCancel = true;
        var buttons = Ui.Actions(cancel, Ui.Button("选择此文件夹", (_, _) =>
        {
            try { path.Text = Files.CleanPath(PathText); DialogResult = true; }
            catch (Exception e) { note.Text = e.Message; }
        }, true));
        buttons.HorizontalAlignment = HorizontalAlignment.Right;
        Ui.Row(root, buttons, 4);
        Content = root;
        Browse(Directory.Exists(initial) ? initial! : "");
        Loaded += (_, _) => { path.Focus(); path.SelectAll(); };
    }
    void OpenSelection()
    {
        if (folders.SelectedItem is ListBoxItem { Tag: string dir }) Browse(dir);
    }
    void Browse(string input)
    {
        try
        {
            string current = input.Length == 0 ? "" : Files.CleanPath(input);
            var dirs = current.Length == 0 ? Directory.GetLogicalDrives() : Directory.GetDirectories(current);
            path.Text = current;
            folders.Items.Clear();
            foreach (string dir in dirs.Order(StringComparer.CurrentCultureIgnoreCase))
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(6, 4, 0, 4) };
                row.Children.Add(Ui.Icon(current.Length == 0 ? "hard-drive" : "folder"));
                row.Children.Add(new TextBlock { Text = current.Length == 0 ? dir : Path.GetFileName(dir), Margin = new Thickness(10, 0, 0, 0) });
                folders.Items.Add(new ListBoxItem { Content = row, Tag = dir });
            }
            note.Text = "双击进入子文件夹，或粘贴完整路径后按 Enter。确认时使用地址栏中的目录。";
        }
        catch (Exception e) { note.Text = e.Message; }
    }
}
