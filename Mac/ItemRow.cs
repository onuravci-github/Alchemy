using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace Alchemy;

/// <summary>One file in the list. The engines report progress from their own threads, so changes are collected and drawn on the UI thread.</summary>
public sealed class ItemRow : Grid
{
    readonly MainWindow _w;
    Item _it;
    int _pending;

    readonly Border _tint = new() { Width = 46, Height = 46, CornerRadius = new CornerRadius(8), ClipToBounds = true };
    readonly GlyphIcon _kind = Ui.Icon(null, 20);
    readonly Image _thumb = new() { Stretch = Stretch.UniformToFill };
    readonly TextBlock _name = Ui.Text("", 13.5, bold: true), _details = Ui.Text("", 12, "Sub", margin: new Thickness(0, 3, 0, 0));
    readonly TextBlock _badgeText = new() { MaxWidth = 130, TextTrimming = TextTrimming.CharacterEllipsis };
    readonly Button _badge, _edit, _show, _remove;
    readonly GlyphIcon _srcIcon = Ui.Icon(null, 12, Ui.Res("Green")), _dstIcon = Ui.Icon(null, 12);
    readonly TextBlock _src = Ui.Text("", 12, bold: true), _dst = Ui.Text("", 12, bold: true);
    readonly Border _dstPill;
    readonly GlyphIcon _stateIcon = Ui.Icon(null, 13);
    readonly TextBlock _state = Ui.Text("", 12, "Sub"), _result = Ui.Text("", 12, "Sub", margin: new Thickness(8, 0, 0, 0));
    readonly Border _fill = new() { Height = 4, CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left };
    readonly Panel _bar;
    readonly StackPanel _buttons;

    public ItemRow(MainWindow w)
    {
        _w = w;
        Height = 62; Margin = new Thickness(8, 0, 10, 0); Background = Brushes.Transparent;
        ColumnDefinitions = new ColumnDefinitions("48,*,Auto,178,Auto,Auto");

        _tint.Child = new Panel { Children = { _kind, _thumb } };

        _badge = Ui.Button(null, "", () => _w.OpenEditor(_it), "badge");
        _badge.Content = Ui.Row(4, Ui.Icon("\uE70F", 12), _badgeText); _badge.Margin = new Thickness(8, 0, 0, 0); _badge.VerticalAlignment = VerticalAlignment.Center;
        var title = new DockPanel(); DockPanel.SetDock(_badge, Dock.Right); title.Children.Add(_badge); title.Children.Add(_name);
        var texts = Ui.Col(0, title, _details); texts.VerticalAlignment = VerticalAlignment.Center; texts.Margin = new Thickness(12, 0, 10, 0);

        _src.Foreground = Ui.Hex("#8EF0C4");
        Border Pill(GlyphIcon icon, TextBlock text) => new() { CornerRadius = new CornerRadius(7), Padding = new Thickness(9, 4), MinWidth = 64, Child = CenterRow(icon, text), VerticalAlignment = VerticalAlignment.Center };
        var srcPill = Pill(_srcIcon, _src); srcPill.Background = Ui.Hex("#12362A"); srcPill.BorderBrush = Ui.Hex("#1F6B4C"); srcPill.BorderThickness = new Thickness(1);
        _dstPill = Pill(_dstIcon, _dst);
        var arrow = Ui.Icon("\uE72A", 12, Ui.Res("Dim"));
        var pills = Ui.Row(8, srcPill, arrow, _dstPill); pills.Margin = new Thickness(0, 0, 14, 0);

        var line = new DockPanel(); _stateIcon.Margin = new Thickness(0, 0, 6, 0);
        DockPanel.SetDock(_stateIcon, Dock.Left); DockPanel.SetDock(_result, Dock.Right);
        line.Children.Add(_stateIcon); line.Children.Add(_result); line.Children.Add(_state);
        _fill.Background = Ui.Res("GradH");
        _bar = new Panel { Height = 4, Margin = new Thickness(0, 7, 0, 0), Children = { new Border { CornerRadius = new CornerRadius(2), Background = Ui.Res("Line") }, _fill } };
        _bar.SizeChanged += (_, _) => Fill();
        var status = Ui.Col(0, line, _bar); status.VerticalAlignment = VerticalAlignment.Center;

        _edit = Ui.Button("\uE70F", Loc.T("edit.button"), () => _w.OpenEditor(_it), "big", Loc.T("row.edit"));
        _edit.Height = 34; _edit.MinWidth = 112; _edit.Margin = new Thickness(12, 0, 0, 0); _edit.VerticalAlignment = VerticalAlignment.Center;
        _show = Ui.Button("\uE838", null, () => _w.ShowResult(_it), "icon", Loc.T("row.showResult"), 16); _show.Width = 32;
        _remove = Ui.Button("\uE711", null, () => _w.Remove(_it), "icon", Loc.T("row.remove"), 12); _remove.Width = 32;
        _buttons = Ui.Row(0, _show, _remove); _buttons.Classes.Add("rowbtns"); _buttons.Margin = new Thickness(8, 0, 0, 0);

        Control[] all = [_tint, texts, pills, status, _edit, _buttons];
        for (int i = 0; i < all.Length; i++) { SetColumn(all[i], i); Children.Add(all[i]); }

        // in a small window the name comes first: the source format (it is in the line below the name too) and the button's text go
        var full = _edit.Content; var icon = Ui.Icon("\uE70F", 16); bool? narrow = null;
        SizeChanged += (_, _) =>
        {
            bool now = Bounds.Width < 660; if (now == narrow) return;
            narrow = now;
            srcPill.IsVisible = arrow.IsVisible = !now; ColumnDefinitions[3].Width = new GridLength(now ? 124 : 178);
            _edit.Content = now ? icon : full; _edit.MinWidth = now ? 40 : 112; _edit.Padding = now ? new Thickness(0) : new Thickness(12, 6);
        };
    }

    static StackPanel CenterRow(params Control[] c) { var r = Ui.Row(6, c); r.HorizontalAlignment = HorizontalAlignment.Center; return r; }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_it != null) _it.PropertyChanged -= Changed;
        _it = DataContext as Item;
        if (_it == null) return;
        if (TopLevel.GetTopLevel(this) != null) _it.PropertyChanged += Changed;
        Draw();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (_it == null) return;
        _it.PropertyChanged -= Changed; _it.PropertyChanged += Changed;
        Draw();
    }
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        if (_it != null) _it.PropertyChanged -= Changed;
    }

    void Changed(object s, PropertyChangedEventArgs e)
    {
        if (Interlocked.Exchange(ref _pending, 1) == 1) return;
        Dispatcher.UIThread.Post(() => { _pending = 0; Draw(); }, DispatcherPriority.Background);
    }

    void Draw()
    {
        var it = _it; if (it == null) return;
        Thumbs.Request(it);
        _tint.Background = it.KindTint; _kind.Glyph = it.KindGlyph; _kind.Brush = it.KindBrush;
        _thumb.Source = it.Thumb; _thumb.IsVisible = it.Thumb != null;
        _name.Text = it.Name; ToolTip.SetTip(_name, it.Path); _details.Text = it.Details;
        _badge.IsVisible = it.IsEdited; _badgeText.Text = it.EditShort; ToolTip.SetTip(_badge, it.EditSummary);
        _srcIcon.Glyph = it.KindGlyph; _src.Text = it.SourceTitle;
        _dstIcon.Glyph = it.TargetGlyph; _dstIcon.Brush = it.TargetBrush; _dst.Text = it.TargetTitle; _dstPill.Background = it.TargetTint;
        bool running = it.IsRunning, done = it.IsDone, error = it.IsError;
        _stateIcon.IsVisible = done || error; _stateIcon.Glyph = done ? "\uE73E" : "\uE783"; _stateIcon.Brush = Ui.Res(done ? "Green" : "Red");
        _state.Text = it.StateText; ToolTip.SetTip(_state, it.StateText);
        _state.Foreground = done ? Ui.Res("Green") : error ? Ui.Hex("#FF7A93") : Ui.Res(running ? "Text" : "Sub");
        _result.Text = it.Result; _result.Foreground = Ui.Res(done ? "Text" : "Sub");
        _bar.IsVisible = running; Fill();
        _edit.IsVisible = it.CanEdit; _edit.IsEnabled = !running;
        _show.IsVisible = done; _remove.IsVisible = !running;
        _buttons.Classes.Set("done", done);
    }

    void Fill() { if (_it != null) _fill.Width = Math.Max(0, _bar.Bounds.Width * Math.Clamp(_it.Progress, 0, 1)); }
}
