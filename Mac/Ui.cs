using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.VisualTree;

namespace Alchemy;

/// <summary>Small building blocks for the Mac screens.</summary>
public static class Ui
{
    public static IBrush Res(string key) => Application.Current.TryGetResource(key, null, out var v) && v is IBrush b ? b : Brushes.White;
    public static IBrush Hex(string color) => new SolidColorBrush(Color.Parse(color));

    public static TextBlock Text(string text, double size = 13, string color = "Text", bool bold = false, Thickness margin = default, bool wrap = false) => new()
    {
        Text = text, FontSize = size, Foreground = Res(color), FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal, Margin = margin,
        TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap, TextTrimming = wrap ? TextTrimming.None : TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center,
    };

    public static GlyphIcon Icon(string glyph, double size = 15, IBrush brush = null) => new()
    { Glyph = glyph, Size = size, Brush = brush, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };

    public static StackPanel Row(double spacing, params Control[] children)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal, Spacing = spacing, VerticalAlignment = VerticalAlignment.Center };
        p.Children.AddRange(children.Where(c => c != null)); return p;
    }

    public static StackPanel Col(double spacing, params Control[] children)
    {
        var p = new StackPanel { Spacing = spacing };
        p.Children.AddRange(children.Where(c => c != null)); return p;
    }

    /// <summary>A label that takes its colour from the button around it.</summary>
    static TextBlock Plain(string text) => new() { Text = text, VerticalAlignment = VerticalAlignment.Center };

    /// <summary>kind: "", "icon", "big", "primary", "link", "badge".</summary>
    public static Button Button(string glyph, string text, Action click, string kind = "", string tip = null, double glyphSize = 14)
    {
        var b = new Button();
        if (kind.Length > 0) b.Classes.Add(kind);
        b.Content = text == null ? Icon(glyph, glyphSize) : glyph == null ? Plain(text) : Row(8, Icon(glyph, glyphSize), Plain(text));
        if (tip != null) ToolTip.SetTip(b, tip);
        if (click != null) b.Click += (_, _) => click();
        return b;
    }

    public static Grid Grid(string cols, string rows, params (Control c, int col, int row)[] items)
    {
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions(cols), RowDefinitions = new RowDefinitions(rows) };
        foreach (var (c, col, row) in items) { Avalonia.Controls.Grid.SetColumn(c, col); Avalonia.Controls.Grid.SetRow(c, row); g.Children.Add(c); }
        return g;
    }

    /// <summary>"~/Movies" instead of "/Users/name/Movies" (the whole path belongs in the tooltip).</summary>
    public static string Short(string path)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return home.Length > 1 && path.StartsWith(home + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ? "~" + path[home.Length..].Replace('\\', '/') : path;
    }

    /// <summary>An open drop-down list gets Esc, Return and the arrow keys before the window does.</summary>
    public static bool ListOpen(Visual w) => w.GetVisualDescendants().OfType<ComboBox>().Any(c => c.IsDropDownOpen);

    public static T Tip<T>(T c, string tip) where T : Control { if (tip != null) ToolTip.SetTip(c, tip); return c; }

    /// <summary>⌘ on a Mac; Ctrl in the development preview on other systems.</summary>
    public static bool Cmd(KeyModifiers m) => (m & CmdKey) != 0;
    public static KeyModifiers CmdKey => OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;

    public static MenuItem Menu(string text, string glyph, Action act, bool enabled = true)
    {
        var m = new MenuItem { Header = text, Icon = Icon(glyph, 14, Res("Sub")), IsEnabled = enabled };
        m.Click += (_, _) => act();
        return m;
    }

    // ---------- option rows (panel, settings, edit) ----------

    public static CheckBox Switch(string label, bool value, Action<bool> set, string tip = null)
    {
        var c = new CheckBox { Content = new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap }, IsChecked = value, Margin = new Thickness(0, 3, 0, 8) };
        c.Classes.Add("switch");
        c.IsCheckedChanged += (_, _) => set(c.IsChecked == true);
        return Tip(c, tip);
    }

    public static ComboBox Combo<T>((string name, T val)[] items, T value, Action<T> set)
    {
        var cb = new ComboBox();
        int sel = 0;
        for (int i = 0; i < items.Length; i++) { cb.Items.Add(items[i].name); if (Equals(items[i].val, value)) sel = i; }
        // a value that is not in the list (from older settings) is shown as it is
        if (!items.Any(x => Equals(x.val, value)) && value is double and > 0) { cb.Items.Add(Ff.F(System.Convert.ToDouble(value))); sel = items.Length; }
        cb.SelectedIndex = sel;
        cb.SelectionChanged += (_, _) => { if (cb.SelectedIndex >= 0 && cb.SelectedIndex < items.Length) set(items[cb.SelectedIndex].val); };
        return cb;
    }

    public static Grid Labeled(string label, Control control, double labelWidth, string tip = null)
    {
        var g = Grid($"{labelWidth},*", "Auto", (Text(label, 13, "Sub"), 0, 0), (control, 1, 0));
        g.Margin = new Thickness(0, 0, 0, 9); g.Background = Brushes.Transparent;
        return Tip(g, tip);
    }

    public static Border Segment(string[] names, int value, Action<int> set)
    {
        var g = new UniformGrid { Rows = 1 };
        for (int i = 0; i < names.Length; i++)
        {
            int v = i;
            var b = new ToggleButton { Content = names[i], IsChecked = i == value };
            b.Classes.Add("seg");
            b.Click += (_, _) =>
            {
                bool same = v == value; value = v;
                foreach (var o in g.Children.OfType<ToggleButton>()) o.IsChecked = o == b;
                if (!same) set(v);   // the same choice again must not reset finished files
            };
            g.Children.Add(b);
        }
        return new Border { Background = Res("Card"), CornerRadius = new CornerRadius(9), BorderBrush = Res("Line"), BorderThickness = new Thickness(1), Child = g };
    }

    // ---------- formats ----------

    /// <summary>Format tile content: small coloured icon box + name.</summary>
    public static Control TileContent(Target t)
    {
        var (g, c) = Look.Of(t);
        return Row(8, new Border { Width = 20, Height = 20, CornerRadius = new CornerRadius(6), Background = c, Child = Icon(g, 12, Brushes.White) }, Plain(t.Title));
    }

    public static ToggleButton Tile(Target t, Action click, string tip)
    {
        var b = new ToggleButton { Content = TileContent(t) };
        b.Classes.Add("tile");
        b.Click += (_, _) => click();
        return Tip(b, tip);
    }

    /// <summary>A small capital-letter heading.</summary>
    public static TextBlock Heading(string text, Thickness margin)
    {
        var t = Text(Loc.Upper(text), 12, "Dim", true, margin); t.HorizontalAlignment = HorizontalAlignment.Left; return t;
    }

    // ---------- logo ----------
    static Bitmap _logo;
    public static Bitmap Logo
    {
        get
        {
            if (_logo != null) return _logo;
            using var s = AssetLoader.Open(new Uri("avares://Alchemy/Assets/Alchemy-512.png"));
            return _logo = Bitmap.DecodeToWidth(s, 256);
        }
    }
    public static Image LogoImage(double size)
    {
        var i = new Image { Source = Logo, Width = size, Height = size };
        RenderOptions.SetBitmapInterpolationMode(i, BitmapInterpolationMode.HighQuality);
        return i;
    }
}

/// <summary>Line height for a font size (texts that set their own keep it).</summary>
public sealed class LineRoom : Avalonia.Data.Converters.IValueConverter
{
    public static readonly LineRoom I = new();
    public object Convert(object v, Type t, object p, System.Globalization.CultureInfo c) => v is double size ? Math.Round(size * 1.38) : double.NaN;
    public object ConvertBack(object v, Type t, object p, System.Globalization.CultureInfo c) => throw new NotSupportedException();
}

/// <summary>
/// Gives its content all the height it asks for and reports that height. A borderless window can't size itself reliably, so it uses this to set its own.
/// </summary>
public sealed class TallHost : Decorator
{
    public Action<double> HeightChanged;
    double _last = -1;

    protected override Size MeasureOverride(Size available)
    {
        if (Child == null) return default;
        Child.Measure(new Size(available.Width, double.PositiveInfinity));
        double h = Math.Ceiling(Child.DesiredSize.Height);
        if (Math.Abs(h - _last) > 0.5) { _last = h; Avalonia.Threading.Dispatcher.UIThread.Post(() => HeightChanged?.Invoke(h)); }
        return new Size(Child.DesiredSize.Width, Math.Min(h, available.Height));
    }

    protected override Size ArrangeOverride(Size final)
    {
        Child?.Arrange(new Rect(0, 0, final.Width, Math.Max(Child.DesiredSize.Height, 1)));
        return final;
    }
}
