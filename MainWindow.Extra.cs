using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Alchemy;

/// <summary>Settings and help popups.</summary>
public partial class MainWindow
{
    Popup _pop;

    Popup MakePopup(UIElement anchor, double width, out StackPanel body)
    {
        _pop?.SetCurrentValue(Popup.IsOpenProperty, false);
        body = new StackPanel();
        var border = new Border
        {
            Background = Br("CardHi"), BorderBrush = (Brush)new BrushConverter().ConvertFromString("#3A4260"), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14), Padding = new Thickness(20, 16, 20, 16), Width = width, Margin = new Thickness(12),
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 28, ShadowDepth = 6, Opacity = 0.55 },
            Child = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = ActualHeight - 120 }
        };
        // keep the popup from inheriting the font of its icon button (it showed as boxes)
        border.SetValue(TextElement.FontFamilyProperty, FontFamily);
        border.SetValue(TextElement.FontSizeProperty, 13.0);
        border.SetValue(TextElement.ForegroundProperty, Br("Text"));
        _pop = new Popup
        {
            Child = border, PlacementTarget = anchor, Placement = PlacementMode.Bottom, HorizontalOffset = -width + 40,
            StaysOpen = false, AllowsTransparency = true, PopupAnimation = PopupAnimation.Fade, IsOpen = true
        };
        return _pop;
    }

    void ShowSettings()
    {
        MakePopup(BtnSettings, 380, out var b);
        b.Children.Add(new TextBlock { Text = Loc.T("settings.title"), FontSize = 16, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 12) });

        CheckBox Sw(string text, bool v, Action<bool> set, string tip = null)
        {
            var c = new CheckBox { Style = (Style)FindResource("Switch"), Content = text, IsChecked = v, ToolTip = tip, Margin = new Thickness(0, 4, 0, 8) };
            c.Checked += (_, _) => { set(true); S.Save(); };
            c.Unchecked += (_, _) => { set(false); S.Save(); };
            b.Children.Add(c);
            return c;
        }

        // language
        var langRow = new Grid { Margin = new Thickness(0, 0, 0, 12) };
        langRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        langRow.ColumnDefinitions.Add(new ColumnDefinition());
        langRow.Children.Add(new TextBlock { Text = "Language / Dil", VerticalAlignment = VerticalAlignment.Center, Foreground = Br("Sub"), Margin = new Thickness(0, 0, 12, 0) });
        var lang = new ComboBox();
        lang.Items.Add("Windows (" + (Loc.SystemLang() == "tr" ? "Türkçe" : "English") + ")");
        lang.Items.Add("English");
        lang.Items.Add("Türkçe");
        lang.SelectedIndex = S.Language switch { "en" => 1, "tr" => 2, _ => 0 };
        lang.SelectionChanged += (_, _) =>
        {
            var v = lang.SelectedIndex switch { 1 => "en", 2 => "tr", _ => "" };
            if (v == S.Language) return;
            S.Language = v; S.Save();
            var newLang = string.IsNullOrEmpty(v) ? Loc.SystemLang() : v;
            if (newLang == Loc.Lang) return;
            _pop.IsOpen = false;
            // ask using the new language's text (by reading the language file temporarily)
            var d = Loc.Read(newLang);
            string q = d.TryGetValue("settings.restartAsk", out var t1) ? t1 : Loc.T("settings.restartAsk");
            if (_running) { ShowToast(Loc.T("settings.restartLater")); return; }
            if (MessageBox.Show(this, q, AppPaths.Name, MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
            {
                Loc.Init(newLang);
                Shell.RefreshText();   // right-click text in the new language
                App.Restart();
            }
        };
        Grid.SetColumn(lang, 1);
        langRow.Children.Add(lang);
        b.Children.Add(langRow);

        Sw(Loc.T("settings.gpu"), S.UseGpu, v => S.UseGpu = v,
            Ff.Nvenc ? Loc.T("settings.gpu.tipOn") : Loc.T("settings.gpu.tipOff")).IsEnabled = Ff.Nvenc;
        Sw(Loc.T("settings.keepDates"), S.KeepDates, v => S.KeepDates = v, Loc.T("settings.keepDates.tip"));
        Sw(Loc.T("settings.overwrite"), S.Overwrite, v => S.Overwrite = v, Loc.T("settings.overwrite.tip"));
        Sw(Loc.T("settings.openWhenDone"), S.OpenWhenDone, v => S.OpenWhenDone = v);
        Sw(Loc.T("settings.sound"), S.Sound, v => S.Sound = v);
        Sw(Loc.T("settings.notifications"), S.Notifications, v => S.Notifications = v, Loc.T("settings.notifications.tip"));

        var par = new ComboBox { Margin = new Thickness(0, 0, 0, 10), ToolTip = Loc.T("settings.parallel.tip") };
        par.Items.Add(Loc.T("settings.parallelAuto"));
        foreach (var n in new[] { 1, 2, 4, 8 }) par.Items.Add(Loc.F("settings.parallelN", n));
        par.SelectedIndex = S.Parallel switch { 1 => 1, 2 => 2, 4 => 3, 8 => 4, _ => 0 };
        par.SelectionChanged += (_, _) => { S.Parallel = par.SelectedIndex switch { 1 => 1, 2 => 2, 3 => 4, 4 => 8, _ => 0 }; S.Save(); };
        b.Children.Add(par);

        b.Children.Add(new Border { Height = 1, Background = Br("Line"), Margin = new Thickness(0, 6, 0, 12) });
        b.Children.Add(new TextBlock { Text = Loc.T("settings.windows"), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 8) });
        Sw(Loc.F("settings.contextMenu", Loc.T("shell.convertWith")), Shell.ContextMenuOn, v => { Shell.SetContextMenu(v); S.ContextMenu = v; }, Loc.T("settings.contextMenu.tip"));
        Sw(Loc.T("settings.sendTo"), Shell.SendToOn, v => Shell.SetSendTo(v), Loc.T("settings.sendTo.tip"));

        b.Children.Add(new Border { Height = 1, Background = Br("Line"), Margin = new Thickness(0, 6, 0, 12) });
        if (AppUpdates.Enabled)   // installed copies only; a dev build cannot update itself
            Sw(Loc.T("update.auto"), S.AutoUpdateCheck, v => S.AutoUpdateCheck = v, Loc.T("update.auto.tip"));
        var row = new WrapPanel();
        if (AppUpdates.Enabled)
        {
            var upd = new Button { Style = (Style)FindResource("Btn"), Content = Loc.T("update.check"), Padding = new Thickness(10, 5, 10, 5), Margin = new Thickness(0, 0, 8, 0) };
            upd.Click += (_, _) =>
            {
                upd.IsEnabled = false; upd.Content = Loc.T("update.checking");
                AppUpdates.CheckNow((text, good) => ShowToast(text, kind: good ? ToastKind.Success : ToastKind.Warning));
                _pop.IsOpen = false;
            };
            row.Children.Add(upd);
        }
        var log = new Button { Style = (Style)FindResource("Btn"), Content = Loc.T("settings.openLog"), Padding = new Thickness(10, 5, 10, 5), Margin = new Thickness(0, 0, 8, 0) };
        log.Click += (_, _) => Runner.Open(Ff.LogPath);
        row.Children.Add(log);
        b.Children.Add(row);
        AddCreapsRow(b);
        b.Children.Add(new TextBlock
        {
            Text = $"ffmpeg: {FfmpegWhere()}\nOffice: {(OfficeEngine.HasWord ? "Word " : "")}{(OfficeEngine.HasExcel ? "Excel " : "")}{(OfficeEngine.HasPowerPoint ? "PowerPoint" : "")}{(OfficeEngine.Any ? "" : Loc.T("settings.noOffice"))}\n{AppPaths.Name} {AppUpdates.Version} · © 2026 Onur AVCI · Creaps",
            Foreground = Br("Dim"), FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 0),
            ToolTip = Ff.Available ? Ff.FFmpeg : null   // the full path only on hover
        });
    }

    /// <summary>Settings → "Creaps": Creaps Hub (open / install), send feedback, buy me a coffee (hidden for now).</summary>
    void AddCreapsRow(StackPanel b)
    {
        b.Children.Add(new Border { Height = 1, Background = Br("Line"), Margin = new Thickness(0, 14, 0, 12) });
        b.Children.Add(new TextBlock { Text = "Creaps", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 10) });

        // Creaps Hub: four app tiles, a line about it, Open / Install
        var hub = new Grid();
        hub.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        hub.ColumnDefinitions.Add(new ColumnDefinition());
        hub.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var tiles = new GeometryGroup();
        foreach (var (x, y) in new[] { (0.0, 0.0), (7.5, 0.0), (0.0, 7.5) }) tiles.Children.Add(new RectangleGeometry(new Rect(x, y, 5.5, 5.5), 1.6, 1.6));
        tiles.Children.Add(new RectangleGeometry(new Rect(7.5, 7.5, 5.5, 5.5), 2.75, 2.75));
        hub.Children.Add(new Border
        {
            Width = 32, Height = 32, CornerRadius = new CornerRadius(9), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0),
            Background = (Brush)new BrushConverter().ConvertFromString("#2A2340"),
            Child = new System.Windows.Shapes.Path { Data = tiles, Fill = Br("Grad"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
        });
        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
        texts.Children.Add(new TextBlock { Text = "Creaps Hub" });
        var status = new TextBlock { FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) };
        texts.Children.Add(status);
        Grid.SetColumn(texts, 1);
        hub.Children.Add(texts);
        var hubBtn = new Button { Style = (Style)FindResource("Btn"), Padding = new Thickness(10, 5, 10, 5), MinWidth = 90, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(hubBtn, 2);
        hub.Children.Add(hubBtn);
        b.Children.Add(hub);
        void Refresh()
        {
            bool busy = HubLink.Installing, failed = !busy && HubLink.Failed;
            hubBtn.IsEnabled = !busy;
            hubBtn.Content = busy
                ? (HubLink.Progress >= 0 ? Loc.F("creaps.hubInstallingPct", HubLink.Progress * 100) : Loc.T("creaps.hubInstalling"))
                : Loc.T(HubLink.Installed ? "creaps.hubOpen" : "creaps.hubInstall");
            status.Text = Loc.T(failed ? "creaps.hubFailed" : "creaps.hubAbout");
            status.Foreground = Br(failed ? "Amber" : "Dim");
        }
        Refresh();
        hubBtn.Click += (_, _) => { HubLink.OpenOrInstall(); Refresh(); };
        HubLink.Changed += Refresh;
        var pop = _pop;
        pop.Closed += (_, _) => HubLink.Changed -= Refresh;

        // feedback (left), coffee (right)
        var row = new Grid { Margin = new Thickness(-6, 10, 0, 0) };
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var fbContent = new StackPanel { Orientation = Orientation.Horizontal };
        fbContent.Children.Add(new TextBlock { Text = "\uE715", FontFamily = (FontFamily)FindResource("Icons"), FontSize = 13, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 1, 8, 0) });
        fbContent.Children.Add(new TextBlock { Text = Loc.T("creaps.feedback"), VerticalAlignment = VerticalAlignment.Center });
        var fb = new Button { Style = (Style)FindResource("LinkBtn"), Content = fbContent, ToolTip = Loc.T("creaps.feedbackTip"), HorizontalAlignment = HorizontalAlignment.Left };
        fb.Click += (_, _) => { HubLink.SendFeedback(); pop.IsOpen = false; };
        row.Children.Add(fb);
        if (HubLink.CoffeeVisible)
        {
            var coffee = new Button { Style = (Style)FindResource("CoffeeBtn"), Content = Loc.T("creaps.coffee"), VerticalAlignment = VerticalAlignment.Center };
            coffee.Click += (_, _) => { HubLink.BuyCoffee(); pop.IsOpen = false; };
            Grid.SetColumn(coffee, 1);
            row.Children.Add(coffee);
        }
        b.Children.Add(row);
    }

    /// <summary>Where ffmpeg comes from, in words (no local path on screen).</summary>
    static string FfmpegWhere()
    {
        if (!Ff.Available) return FfmpegSetup.Busy ? FfmpegSetup.StatusText : Loc.T("settings.none");
        var dir = Path.GetDirectoryName(Ff.FFmpeg) ?? "";
        if (dir.StartsWith(AppContext.BaseDirectory.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) return Loc.T("settings.ffBundled");
        if (dir.Equals(AppPaths.SharedFfmpeg.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) return Loc.T("settings.ffShared");
        return Loc.T("settings.ffPath");
    }

    void ShowHelp()
    {
        MakePopup(BtnHelp, 470, out var b);
        b.Children.Add(new TextBlock { Text = Loc.T("help.title"), FontSize = 16, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 10) });
        var lines = new[] { "video", "audio", "image", "pdf", "office", "batch", "keys" }
            .Select(k => (Loc.T("help." + k), Loc.T("help." + k + ".text"))).ToArray();
        foreach (var (h, t) in lines)
        {
            var g = new Grid { Margin = new Thickness(0, 0, 0, 10) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(92) });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.Children.Add(new TextBlock { Text = h, FontWeight = FontWeights.SemiBold, Foreground = Br("Text") });
            var tb = new TextBlock { Text = t, TextWrapping = TextWrapping.Wrap, Foreground = Br("Sub"), FontSize = 12.5 };
            Grid.SetColumn(tb, 1);
            g.Children.Add(tb);
            b.Children.Add(g);
        }
    }
}
