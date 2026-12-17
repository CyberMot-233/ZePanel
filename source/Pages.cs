using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace ZePanel;

static class Ui
{
    public static Grid Grid(int columns = 1, int rows = 1)
    {
        var g = new Grid { Margin = new Thickness(0) };
        for (int i = 0; i < columns; i++) g.ColumnDefinitions.Add(new ColumnDefinition());
        for (int i = 0; i < rows; i++) g.RowDefinitions.Add(new RowDefinition());
        return g;
    }
    public static Border Card(UIElement child, Thickness? padding = null)
        => new() { Child = child, Padding = padding ?? new Thickness(20), BorderBrush = new SolidColorBrush(Color.FromRgb(226, 231, 231)), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Background = Brushes.White };
    public static StackPanel Stack(params UIElement[] items)
    {
        var s = new StackPanel();
        foreach (var x in items) s.Children.Add(x);
        return s;
    }
    public static TextBlock Label(string text) => new() { Text = text, Style = (Style)Application.Current.FindResource("Caption") };
    public static TextBlock Value(string text = "") => new() { Text = text, Style = (Style)Application.Current.FindResource("Value") };
    public static Button Button(string text, RoutedEventHandler click, bool primary = false)
    {
        var b = new Button { Content = text, Style = (Style)Application.Current.FindResource(primary ? "Primary" : typeof(Button)) };
        b.Click += click; return b;
    }
    static readonly JsonObject Glyphs = Files.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Assets", "glyphs.json")));
    static readonly FontFamily IconFont = (FontFamily)Application.Current.FindResource("Lucide");
    public static TextBlock Icon(string name, int size = 17)
    {
        string encoded = Glyphs[name]?["encodedCode"]?.ToString() ?? "\\e9ff";
        string hex = encoded.TrimStart('\\');
        return new TextBlock { Text = char.ConvertFromUtf32(Convert.ToInt32(hex, 16)), FontFamily = IconFont, FontSize = size, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
    }
    public static void Row(Grid g, UIElement c, int row, int col = 0, int span = 1) { System.Windows.Controls.Grid.SetRow(c, row); System.Windows.Controls.Grid.SetColumn(c, col); if (span > 1) System.Windows.Controls.Grid.SetColumnSpan(c, span); g.Children.Add(c); }
    public static TextBox Input(string value = "") => new() { Text = value };
    public static TextBlock Hint(string text) => new() { Text = text, Style = (Style)Application.Current.FindResource("Small"), Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap };
    public static ComboBox Combo(IEnumerable<string> items, string selected)
    {
        var c = new ComboBox { ItemsSource = items.ToList(), SelectedItem = selected, Height = 37, Padding = new Thickness(8, 0, 8, 0), VerticalContentAlignment = VerticalAlignment.Center };
        return c;
    }
    public static TextBlock Title(string text) => new() { Text = text, Style = (Style)Application.Current.FindResource("Head") };
    public static Button Action(string icon, string text, RoutedEventHandler click, bool primary = false)
    {
        var b = Button(text, click, primary);
        var content = new StackPanel { Orientation = Orientation.Horizontal };
        content.Children.Add(Icon(icon, 16));
        content.Children.Add(new TextBlock { Text = text, Margin = new Thickness(7, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
        b.Content = content;
        return b;
    }
    public static StackPanel Actions(params Button[] buttons)
    {
        var bar = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        foreach (var button in buttons)
        {
            if (bar.Children.Count > 0) button.Margin = new Thickness(8, 0, 0, 0);
            bar.Children.Add(button);
        }
        return bar;
    }
    public static void FolderBox(Grid g, int row, string title, TextBox box, RoutedEventHandler browse)
    {
        Row(g, Label(title), row);
        var line = new Grid(); line.ColumnDefinitions.Add(new ColumnDefinition()); line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(124) });
        line.Children.Add(box); var b = Button("选择文件夹", browse); b.Margin = new Thickness(10, 0, 0, 0); System.Windows.Controls.Grid.SetColumn(b, 1); line.Children.Add(b); Row(g, line, row, 1);
    }
}
