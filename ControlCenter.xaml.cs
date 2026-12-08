using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace LyricBar;

/// <summary>主界面：模式切换 + 每个模式各自独立的设置页。</summary>
public partial class ControlCenter : Window
{
    private readonly Settings _s;
    private readonly LyricEngine _engine;
    private bool _ready;

    private bool _dragging;
    private Native.POINT _dragOrigin;
    private Point _dragFrom;

    public ControlCenter(Settings settings, LyricEngine engine)
    {
        _s = settings;
        _engine = engine;

        InitializeComponent();

        LrcPathText.Text = Path.Combine(AppPaths.LyricsDir, "歌手 - 歌名.lrc");

        Loaded += (_, _) =>
        {
            SyncFromSettings();
            _ready = true;
            UpdateNowPlaying();
        };

        _engine.TrackChanged += () => Dispatcher.BeginInvoke(new Action(UpdateNowPlaying));
        _engine.PlaybackChanged += () => Dispatcher.BeginInvoke(new Action(UpdateNowPlaying));
        _engine.LineChanged += () => Dispatcher.BeginInvoke(new Action(UpdateNowPlaying));

        SourceInitialized += (_, _) =>
        {
            var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            Native.TryRoundCorners(hwnd);
        };
    }

    // ---------------------------------------------------------------- 同步

    private void SyncFromSettings()
    {
        // 概览
        Theme0.IsChecked = _s.ThemeMode == 0;
        Theme1.IsChecked = _s.ThemeMode == 1;
        Theme2.IsChecked = _s.ThemeMode == 2;

        SldOffset.Value = Math.Clamp(_s.OffsetMs, -3000, 3000);
        TxtOffset.Text = $"{_s.OffsetMs} ms";

        HighlightModeCards();

        // 内嵌
        ( _s.EmbAlign switch { 0 => EmbAlign0, 2 => EmbAlign2, _ => EmbAlign1 }).IsChecked = true;
        ChkEmbAuto.IsChecked = _s.EmbAuto;
        SldEmbWidth.Value = Math.Clamp(_s.EmbWidth <= 0 ? 320 : _s.EmbWidth, 140, 1200);
        SldEmbWidth.IsEnabled = !_s.EmbAuto;
        TxtEmbWidth.Text = _s.EmbAuto
            ? $"{Math.Round(AvailableWidth())} px 可用（随歌词收放）"
            : $"{_s.EmbWidth} px";

        SldEmbLyricWidth.Value = Math.Clamp(_s.EmbLyricWidth, 0, 800);
        TxtEmbLyricWidth.Text = _s.EmbLyricWidth <= 0 ? "自动" : $"{_s.EmbLyricWidth} px";

        (_s.EmbScrollMode == 1 ? EmbScroll1 : EmbScroll0).IsChecked = true;
        ChkEmbScrollAuto.IsChecked = _s.EmbScrollAuto;
        SldEmbScrollSpeed.Value = Math.Clamp(_s.EmbScrollSpeed, 10, 200);
        TxtEmbScrollSpeed.Text = _s.EmbScrollAuto ? $"{_s.EmbScrollSpeed} px/s（下限）" : $"{_s.EmbScrollSpeed} px/s";

        SldEmbFade.Value = Math.Clamp(_s.EmbFade, 0, 60);
        TxtEmbFade.Text = _s.EmbFade <= 0 ? "关闭" : $"{_s.EmbFade} px";

        SldTrackWidth.Value = Math.Clamp(_s.TrackWidthPercent, 10, 70);
        TxtTrackWidth.Text = $"整体宽度的 {_s.TrackWidthPercent}%";
        SldTrackHold.Value = Math.Clamp(_s.TrackHoldMs / 100.0, 2, 50);
        TxtTrackHold.Text = $"{_s.TrackHoldMs / 1000.0:0.0} s";

        (_s.EmbStyle == 1 ? EmbStyle1 : EmbStyle0).IsChecked = true;
        SldEmbBlend.Value = Math.Clamp(_s.EmbBlend, 0, 1);
        TxtEmbBlend.Text = $"{_s.EmbBlend * 100:0}%";

        SldEmbFont.Value = Math.Clamp(_s.EmbFontSize, 9, 20);
        TxtEmbFont.Text = $"{_s.EmbFontSize:0.#} px";
        SldEmbBgOpacity.Value = Math.Clamp(_s.EmbBgOpacity, 0, 100);
        TxtEmbBgOpacity.Text = $"{_s.EmbBgOpacity}%";

        ChkEmbCover.IsChecked = _s.EmbShowCover;
        ChkEmbTrack.IsChecked = _s.EmbShowTrack;
        ChkEmbControls.IsChecked = _s.EmbShowControls;

        // 封面尺寸 / 圆角
        SldCoverSize.Value = Math.Clamp(_s.CoverSize, 12, 40);
        TxtCoverSize.Text = $"{_s.CoverSize} px";
        SldCoverRadius.Value = Math.Clamp(_s.CoverRadius, 0, 50);
        TxtCoverRadius.Text = $"{_s.CoverRadius}%";

        // 音频律动条
        ChkViz.IsChecked = _s.VizEnabled;
        VizRows.IsEnabled = _s.VizEnabled;
        VizRows.Opacity = _s.VizEnabled ? 1.0 : 0.45;

        (_s.VizBase == 1 ? VizBase1 : VizBase0).IsChecked = true;
        SldVizBars.Value = Math.Clamp(_s.VizBars, 4, 64);
        TxtVizBars.Text = $"{_s.VizBars} 根";
        SldVizBarWidth.Value = Math.Clamp(_s.VizBarWidth, 1, 8);
        TxtVizBarWidth.Text = $"{_s.VizBarWidth} px";
        SldVizWidth.Value = Math.Clamp(_s.VizWidthPercent, 10, 70);
        TxtVizWidth.Text = $"{_s.VizWidthPercent}%";
        SldVizSens.Value = Math.Clamp(_s.VizSensitivity, 0.2, 3);
        TxtVizSens.Text = $"{_s.VizSensitivity:0.0}×";
        SldVizLow.Value = Math.Clamp(_s.VizLowHz, 40, 2000);
        TxtVizLow.Text = $"{_s.VizLowHz} Hz";
        SldVizHigh.Value = Math.Clamp(_s.VizHighHz, 1000, 16000);
        TxtVizHigh.Text = $"{_s.VizHighHz / 1000.0:0.0} kHz";

        (_s.VizColorMode == 1 ? VizColorCustom : VizColorFollow).IsChecked = true;
        TxtVizColor.Text = string.IsNullOrWhiteSpace(_s.VizColor) ? "#4CC2FF" : _s.VizColor;
        VizColorRow.IsEnabled = _s.VizColorMode == 1;
        VizColorRow.Opacity = _s.VizColorMode == 1 ? 1.0 : 0.45;
        UpdateVizSwatch();
        UpdateVizFitHint();

        // 背景色
        ( _s.BgMode == 1 ? BgCustom : BgFollow).IsChecked = true;
        TxtBgColor.Text = string.IsNullOrWhiteSpace(_s.BgColor) ? "#101820" : _s.BgColor;
        BgCustomRow.IsEnabled = _s.BgMode == 1;
        BgCustomRow.Opacity = _s.BgMode == 1 ? 1.0 : 0.45;
        UpdateBgSwatch();

        // 显示层级 / 启动
        ( _s.ZMode == 1 ? ZMode1 : ZMode0).IsChecked = true;
        ChkAutoStart.IsChecked = _s.AutoStart;

        // 浮窗
        (_s.FloatSide == 1 ? FloatSide1 : FloatSide0).IsChecked = true;
        SldFloatWidth.Value = Math.Clamp(_s.FloatWidth, 160, 460);
        TxtFloatWidth.Text = $"{_s.FloatWidth} px";

        SldFloatFont.Value = Math.Clamp(_s.FloatFontSize, 9, 22);
        TxtFloatFont.Text = $"{_s.FloatFontSize:0.#} px";

        SldFloatOpacity.Value = Math.Clamp(_s.FloatOpacity, 0.3, 1);
        TxtFloatOpacity.Text = $"{_s.FloatOpacity * 100:0}%";

        ChkFloatCover.IsChecked = _s.FloatShowCover;
        ChkFloatProgress.IsChecked = _s.FloatShowProgress;
        ChkFloatControls.IsChecked = _s.FloatShowControls;
    }

    private double AvailableWidth()
    {
        var lay = Taskbar.Probe();
        return lay is null ? 720 : Math.Max(120, lay.TrayLeft - lay.IconsRight - 20) / lay.Scale;
    }

    private void HighlightModeCards()
    {
        var embedded = _s.Mode == DisplayMode.Embedded;

        CardEmbedded.Background = new SolidColorBrush(embedded
            ? Color.FromArgb(0x2E, 0x4C, 0xC2, 0xFF)
            : Color.FromArgb(0x12, 0xFF, 0xFF, 0xFF));
        CardEmbedded.BorderBrush = new SolidColorBrush(embedded
            ? Color.FromArgb(0x99, 0x4C, 0xC2, 0xFF)
            : Color.FromArgb(0x1C, 0xFF, 0xFF, 0xFF));

        CardFloating.Background = new SolidColorBrush(!embedded
            ? Color.FromArgb(0x2E, 0x4C, 0xC2, 0xFF)
            : Color.FromArgb(0x12, 0xFF, 0xFF, 0xFF));
        CardFloating.BorderBrush = new SolidColorBrush(!embedded
            ? Color.FromArgb(0x99, 0x4C, 0xC2, 0xFF)
            : Color.FromArgb(0x1C, 0xFF, 0xFF, 0xFF));

        CheckEmbedded.Visibility = embedded ? Visibility.Visible : Visibility.Collapsed;
        CheckFloating.Visibility = embedded ? Visibility.Collapsed : Visibility.Visible;

        StatusChip.Text = embedded ? "当前 · 任务栏内嵌" : "当前 · 贴边浮窗";
    }

    private void UpdateNowPlaying()
    {
        if (_engine.HasTrack)
        {
            NowTitle.Text = _engine.Title;
            var who = string.IsNullOrWhiteSpace(_engine.Artist) ? _engine.Album : _engine.Artist;
            NowSub.Text = string.IsNullOrWhiteSpace(who)
                ? (_engine.IsPlaying ? "正在播放" : "已暂停")
                : $"{who} · {(_engine.IsPlaying ? "正在播放" : "已暂停")}";

            NavNowPlaying.Text = _engine.CurrentText;
        }
        else
        {
            NowTitle.Text = "未在播放";
            NowSub.Text = "打开任意播放器（Media Player、浏览器、网易云等）后自动识别";
            NavNowPlaying.Text = "未在播放";
        }
    }

    private void Commit()
    {
        if (!_ready) return;
        _s.Save();
        App.Current?.RefreshBars();
    }

    // ---------------------------------------------------------------- 导航

    private void OnNav(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton rb || rb.Tag is not string tag) return;
        if (!int.TryParse(tag, out var idx)) return;

        Page0.Visibility = idx == 0 ? Visibility.Visible : Visibility.Collapsed;
        Page1.Visibility = idx == 1 ? Visibility.Visible : Visibility.Collapsed;
        Page2.Visibility = idx == 2 ? Visibility.Visible : Visibility.Collapsed;
        Page3.Visibility = idx == 3 ? Visibility.Visible : Visibility.Collapsed;
    }

    public void ShowPage(int idx)
    {
        var nav = idx switch
        {
            1 => Nav1,
            2 => Nav2,
            3 => Nav3,
            _ => Nav0,
        };
        nav.IsChecked = true;
    }

    // ---------------------------------------------------------------- 色盘

    private double _hueDeg;
    private double _sat = 1;
    private double _val = 0.1;
    private bool _svDrag;
    private bool _hueDrag;
    private bool _suppressHex;

    /// <summary>0 = 背景色，1 = 律动条颜色。</summary>
    private int _paletteTarget;

    private void OnOpenPalette(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        OpenPaletteFor(0);
    }

    private void OnOpenVizPalette(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        OpenPaletteFor(1);
    }

    private void OpenPaletteFor(int target)
    {
        _paletteTarget = target;

        var seed = target == 1
            ? ParseHexOr(_s.VizColor, Color.FromRgb(0x4C, 0xC2, 0xFF))
            : ParseHexOrDefault(_s.BgColor);

        RgbToHsv(seed, out _hueDeg, out _sat, out _val);
        RefreshPalette();

        PalettePopup.PlacementTarget = target == 1 ? VizColorRow : BgCustomRow;
        PalettePopup.IsOpen = true;
    }

    private static Color ParseHexOr(string? text, Color fallback)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(text))
                return (Color)ColorConverter.ConvertFromString(text);
        }
        catch
        {
        }

        return fallback;
    }

    private void OnSvDown(object sender, MouseButtonEventArgs e)
    {
        _svDrag = true;
        SvSquare.CaptureMouse();
        ApplySvPoint(e.GetPosition(SvSquare));
    }

    private void OnSvMove(object sender, MouseEventArgs e)
    {
        if (!_svDrag) return;
        ApplySvPoint(e.GetPosition(SvSquare));
    }

    private void OnSvUp(object sender, MouseButtonEventArgs e)
    {
        _svDrag = false;
        SvSquare.ReleaseMouseCapture();
    }

    private void ApplySvPoint(Point p)
    {
        var w = Math.Max(1, SvSquare.ActualWidth);
        var h = Math.Max(1, SvSquare.ActualHeight);
        _sat = Math.Clamp(p.X / w, 0, 1);
        _val = 1 - Math.Clamp(p.Y / h, 0, 1);
        RefreshPalette();
        ApplyPickedColor();
    }

    private void OnHueDown(object sender, MouseButtonEventArgs e)
    {
        _hueDrag = true;
        HueBar.CaptureMouse();
        ApplyHuePoint(e.GetPosition(HueBar));
    }

    private void OnHueMove(object sender, MouseEventArgs e)
    {
        if (!_hueDrag) return;
        ApplyHuePoint(e.GetPosition(HueBar));
    }

    private void OnHueUp(object sender, MouseButtonEventArgs e)
    {
        _hueDrag = false;
        HueBar.ReleaseMouseCapture();
    }

    private void ApplyHuePoint(Point p)
    {
        var w = Math.Max(1, HueBar.ActualWidth);
        _hueDeg = Math.Clamp(p.X / w, 0, 1) * 360;
        RefreshPalette();
        ApplyPickedColor();
    }

    /// <summary>刷新色盘底板色、光标位置与预览。</summary>
    private void RefreshPalette()
    {
        var hueColor = HsvToRgb(_hueDeg, 1, 1);
        SvSquare.Background = new SolidColorBrush(hueColor);

        var w = SvSquare.ActualWidth > 0 ? SvSquare.ActualWidth : 232;
        var h = SvSquare.ActualHeight > 0 ? SvSquare.ActualHeight : 140;
        SvCursor.Margin = new Thickness(_sat * w - 6.5, (1 - _val) * h - 6.5, 0, 0);

        var picked = HsvToRgb(_hueDeg, _sat, _val);
        PickPreview.Background = new SolidColorBrush(picked);
        PickHex.Text = ToHex(picked);
    }

    private void ApplyPickedColor()
    {
        var picked = HsvToRgb(_hueDeg, _sat, _val);
        var hex = ToHex(picked);

        if (_paletteTarget == 1)
        {
            _s.VizColor = hex;
            _s.VizColorMode = 1;

            VizColorCustom.IsChecked = true;

            _suppressHex = true;
            TxtVizColor.Text = hex;
            _suppressHex = false;

            UpdateVizSwatch();
            Commit();
            return;
        }

        _s.BgColor = hex;
        _s.BgMode = 1;

        BgCustom.IsChecked = true;
        BgCustomRow.IsEnabled = true;
        BgCustomRow.Opacity = 1.0;

        _suppressHex = true;
        TxtBgColor.Text = _s.BgColor;
        _suppressHex = false;

        UpdateBgSwatch();
        Commit();
    }

    private static Color ParseHexOrDefault(string? text)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(text))
                return (Color)ColorConverter.ConvertFromString(text);
        }
        catch
        {
        }

        return Color.FromRgb(0x10, 0x18, 0x20);
    }

    private static string ToHex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    private static void RgbToHsv(Color c, out double h, out double s, out double v)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        var d = max - min;

        v = max;
        s = max <= 0 ? 0 : d / max;

        if (d <= 0)
        {
            h = 0;
            return;
        }

        if (max == r) h = 60 * (((g - b) / d) % 6);
        else if (max == g) h = 60 * (((b - r) / d) + 2);
        else h = 60 * (((r - g) / d) + 4);

        if (h < 0) h += 360;
    }

    private static Color HsvToRgb(double h, double s, double v)
    {
        h = ((h % 360) + 360) % 360;
        var c = v * s;
        var x = c * (1 - Math.Abs((h / 60) % 2 - 1));
        var m = v - c;

        double r = 0, g = 0, b = 0;
        if (h < 60) { r = c; g = x; }
        else if (h < 120) { r = x; g = c; }
        else if (h < 180) { g = c; b = x; }
        else if (h < 240) { g = x; b = c; }
        else if (h < 300) { r = x; b = c; }
        else { r = c; b = x; }

        return Color.FromRgb(
            (byte)Math.Round(Math.Clamp(r + m, 0, 1) * 255),
            (byte)Math.Round(Math.Clamp(g + m, 0, 1) * 255),
            (byte)Math.Round(Math.Clamp(b + m, 0, 1) * 255));
    }

    // ---------------------------------------------------------------- 概览

    private void OnAutoStart(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        _s.AutoStart = ChkAutoStart.IsChecked == true;
        Commit();
        App.Current?.ApplyAutoStart();
    }

    private void OnZMode(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton rb || rb.Tag is not string tag) return;
        if (!int.TryParse(tag, out var mode)) return;
        if (!_ready) return;

        _s.ZMode = mode;
        Commit();
    }

    private void OnBgMode(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton rb || rb.Tag is not string tag) return;
        if (!int.TryParse(tag, out var mode)) return;
        if (!_ready) return;

        _s.BgMode = mode;
        BgCustomRow.IsEnabled = mode == 1;
        BgCustomRow.Opacity = mode == 1 ? 1.0 : 0.45;
        Commit();
    }

    private void OnBgColorText(object sender, TextChangedEventArgs e)
    {
        if (!_ready || _suppressHex) return;
        if (!TryNormalizeHex(TxtBgColor.Text, out var hex)) return;

        _s.BgColor = hex;
        UpdateBgSwatch();
        Commit();
    }

    private void OnPickBgColor(object sender, MouseButtonEventArgs e)
    {
        if (sender is not Border b || b.Tag is not string hex) return;
        if (!_ready) return;

        _s.BgColor = hex;
        _s.BgMode = 1;
        BgCustom.IsChecked = true;
        TxtBgColor.Text = hex;
        BgCustomRow.IsEnabled = true;
        BgCustomRow.Opacity = 1.0;
        UpdateBgSwatch();
        Commit();
    }

    private void UpdateBgSwatch()
    {
        try
        {
            var c = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(_s.BgColor);
            BgSwatch.Background = new SolidColorBrush(c);
        }
        catch
        {
        }
    }

    /// <summary>把用户输入整理成 #RRGGBB；不合法就返回 false（让他继续打字）。</summary>
    private static bool TryNormalizeHex(string? text, out string hex)
    {
        hex = "#101820";
        if (string.IsNullOrWhiteSpace(text)) return false;

        var s = text.Trim();
        if (s.StartsWith("#")) s = s[1..];
        if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) s = s[2..];
        if (s.Length != 6) return false;

        foreach (var ch in s)
        {
            if (!Uri.IsHexDigit(ch)) return false;
        }

        hex = "#" + s.ToUpperInvariant();
        return true;
    }

    private void OnPickEmbedded(object sender, MouseButtonEventArgs e) => App.Current?.SetMode(DisplayMode.Embedded);

    private void OnPickFloating(object sender, MouseButtonEventArgs e) => App.Current?.SetMode(DisplayMode.Floating);

    // ------------------------------------------------------------- 音频律动条

    private void OnVizToggle(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        _s.VizEnabled = ChkViz.IsChecked == true;
        VizRows.IsEnabled = _s.VizEnabled;
        VizRows.Opacity = _s.VizEnabled ? 1.0 : 0.45;
        Commit();
    }

    private void OnVizBase(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton rb || rb.Tag is not string tag) return;
        if (!int.TryParse(tag, out var mode)) return;

        if (!_ready) return;
        _s.VizBase = mode;
        Commit();
    }

    private void OnVizBarsChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (TxtVizBars is null) return;
        if (!_ready) return;

        _s.VizBars = (int)Math.Round(SldVizBars.Value);
        TxtVizBars.Text = $"{_s.VizBars} 根";
        UpdateVizFitHint();
        Commit();
    }

    private void OnVizBarWidthChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (TxtVizBarWidth is null) return;
        if (!_ready) return;

        _s.VizBarWidth = (int)Math.Round(SldVizBarWidth.Value);
        TxtVizBarWidth.Text = $"{_s.VizBarWidth} px";
        UpdateVizFitHint();
        Commit();
    }

    private void OnVizWidthChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (TxtVizWidth is null) return;
        if (!_ready) return;

        _s.VizWidthPercent = (int)Math.Round(SldVizWidth.Value);
        TxtVizWidth.Text = $"{_s.VizWidthPercent}%";
        UpdateVizFitHint();
        Commit();
    }

    private void OnVizSensChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (TxtVizSens is null) return;
        if (!_ready) return;

        _s.VizSensitivity = Math.Round(SldVizSens.Value, 2);
        TxtVizSens.Text = $"{_s.VizSensitivity:0.0}×";
        Commit();
    }

    private void OnVizLowChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (TxtVizLow is null) return;
        if (!_ready) return;

        _s.VizLowHz = (int)Math.Round(SldVizLow.Value);
        TxtVizLow.Text = $"{_s.VizLowHz} Hz";
        Commit();
    }

    private void OnVizHighChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (TxtVizHigh is null) return;
        if (!_ready) return;

        _s.VizHighHz = (int)Math.Round(SldVizHigh.Value);
        TxtVizHigh.Text = $"{_s.VizHighHz / 1000.0:0.0} kHz";
        Commit();
    }

    private void OnVizColorMode(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton rb || rb.Tag is not string tag) return;
        if (!int.TryParse(tag, out var mode)) return;

        if (!_ready) return;
        _s.VizColorMode = mode;
        VizColorRow.IsEnabled = mode == 1;
        VizColorRow.Opacity = mode == 1 ? 1.0 : 0.45;
        Commit();
    }

    private void OnVizColorText(object sender, TextChangedEventArgs e)
    {
        if (!_ready || _suppressHex) return;
        if (!TryNormalizeHex(TxtVizColor.Text, out var hex)) return;

        _s.VizColor = hex;
        UpdateVizSwatch();
        Commit();
    }

    private void OnPickVizColor(object sender, MouseButtonEventArgs e)
    {
        if (sender is not Border b || b.Tag is not string hex) return;
        if (!_ready) return;

        _s.VizColor = hex;
        _s.VizColorMode = 1;
        VizColorCustom.IsChecked = true;
        TxtVizColor.Text = hex;
        VizColorRow.IsEnabled = true;
        VizColorRow.Opacity = 1.0;
        UpdateVizSwatch();
        Commit();
    }

    private void UpdateVizSwatch()
    {
        try
        {
            var c = ParseHexOr(_s.VizColor, Color.FromRgb(0x4C, 0xC2, 0xFF));
            VizSwatch.Background = new SolidColorBrush(c);
        }
        catch
        {
        }
    }

    /// <summary>按当前宽度/根数推算「单根最粗几 px 不重叠」，写在滑块下方当提示。</summary>
    private void UpdateVizFitHint()
    {
        if (TxtVizFit is null) return;

        var room = Math.Max(120, _s.EmbWidth > 0 ? _s.EmbWidth : 320) * _s.VizWidthPercent / 100.0;
        var n = Math.Max(1, _s.VizBars);
        var max = Math.Floor((room - (n - 1) * 0.5) / n * 2) / 2;

        TxtVizFit.Text = max < 1
            ? $"不重叠上限：{max:0.#} px（根数太多，实际会贴在一起）"
            : $"不重叠上限：{max:0.#} px";
    }

    // ------------------------------------------------------------- 封面

    private void OnCoverSizeChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (TxtCoverSize is null) return;
        if (!_ready) return;

        _s.CoverSize = (int)Math.Round(SldCoverSize.Value);
        TxtCoverSize.Text = $"{_s.CoverSize} px";
        Commit();
    }

    private void OnCoverRadiusChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (TxtCoverRadius is null) return;
        if (!_ready) return;

        _s.CoverRadius = (int)Math.Round(SldCoverRadius.Value);
        TxtCoverRadius.Text = $"{_s.CoverRadius}%";
        Commit();
    }

    private void OnTheme(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton rb || rb.Tag is not string tag) return;
        if (!int.TryParse(tag, out var mode)) return;

        if (!_ready) return;
        _s.ThemeMode = mode;
        Commit();
    }

    private void OnOffsetChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (TxtOffset is null) return;
        if (!_ready) return;
        _s.OffsetMs = (int)Math.Round(SldOffset.Value);
        TxtOffset.Text = $"{_s.OffsetMs} ms";
        Commit();
    }

    // ---------------------------------------------------------------- 内嵌

    private void OnEmbAlign(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton rb || rb.Tag is not string tag) return;
        if (!int.TryParse(tag, out var align)) return;

        if (!_ready) return;
        _s.EmbAlign = align;
        Commit();
    }

    private void OnEmbAuto(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        var auto = ChkEmbAuto.IsChecked == true;
        _s.EmbAuto = auto;
        SldEmbWidth.IsEnabled = !auto;
        if (!auto) _s.EmbWidth = (int)Math.Round(SldEmbWidth.Value);
        TxtEmbWidth.Text = auto
            ? $"{Math.Round(AvailableWidth())} px 可用（随歌词收放）"
            : $"{_s.EmbWidth} px";
        Commit();
    }

    private void OnEmbWidthChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (TxtEmbWidth is null || ChkEmbAuto is null) return;
        if (!_ready) return;
        if (ChkEmbAuto.IsChecked == true) return;

        _s.EmbWidth = (int)Math.Round(SldEmbWidth.Value);
        TxtEmbWidth.Text = $"{_s.EmbWidth} px";
        Commit();
    }

    private void OnEmbLyricWidthChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (TxtEmbLyricWidth is null) return;
        if (!_ready) return;

        _s.EmbLyricWidth = (int)Math.Round(SldEmbLyricWidth.Value);
        TxtEmbLyricWidth.Text = _s.EmbLyricWidth <= 0 ? "自动" : $"{_s.EmbLyricWidth} px";
        Commit();
    }

    private void OnEmbScroll(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton rb || rb.Tag is not string tag) return;
        if (!int.TryParse(tag, out var mode)) return;

        if (!_ready) return;
        _s.EmbScrollMode = mode;
        Commit();
    }

    private void OnEmbScrollSpeedChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (TxtEmbScrollSpeed is null) return;
        if (!_ready) return;

        _s.EmbScrollSpeed = (int)Math.Round(SldEmbScrollSpeed.Value);
        TxtEmbScrollSpeed.Text = _s.EmbScrollAuto ? $"{_s.EmbScrollSpeed} px/s（下限）" : $"{_s.EmbScrollSpeed} px/s";
        Commit();
    }

    private void OnEmbScrollAuto(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;

        _s.EmbScrollAuto = ChkEmbScrollAuto.IsChecked == true;
        TxtEmbScrollSpeed.Text = _s.EmbScrollAuto ? $"{_s.EmbScrollSpeed} px/s（下限）" : $"{_s.EmbScrollSpeed} px/s";
        Commit();
    }

    private void OnEmbFadeChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (TxtEmbFade is null) return;
        if (!_ready) return;

        _s.EmbFade = (int)Math.Round(SldEmbFade.Value);
        TxtEmbFade.Text = _s.EmbFade <= 0 ? "关闭" : $"{_s.EmbFade} px";
        Commit();
    }

    private void OnTrackWidthChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (TxtTrackWidth is null) return;
        if (!_ready) return;

        _s.TrackWidthPercent = (int)Math.Round(SldTrackWidth.Value);
        TxtTrackWidth.Text = $"整体宽度的 {_s.TrackWidthPercent}%";
        Commit();
    }

    private void OnTrackHoldChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (TxtTrackHold is null) return;
        if (!_ready) return;

        // 滑块是 0.1 秒为单位的整数（2..50 → 0.2..5.0 s）
        _s.TrackHoldMs = (int)Math.Round(SldTrackHold.Value) * 100;
        TxtTrackHold.Text = $"{_s.TrackHoldMs / 1000.0:0.0} s";
        Commit();
    }

    private void OnEmbStyle(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton rb || rb.Tag is not string tag) return;
        if (!int.TryParse(tag, out var style)) return;

        if (!_ready) return;
        _s.EmbStyle = style;
        Commit();
    }

    private void OnEmbBlendChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (TxtEmbBlend is null) return;
        if (!_ready) return;
        _s.EmbBlend = Math.Round(SldEmbBlend.Value, 2);
        TxtEmbBlend.Text = $"{_s.EmbBlend * 100:0}%";
        Commit();
    }

    private void OnEmbFontChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (TxtEmbFont is null) return;
        if (!_ready) return;
        _s.EmbFontSize = Math.Round(SldEmbFont.Value, 1);
        TxtEmbFont.Text = $"{_s.EmbFontSize:0.#} px";
        Commit();
    }

    private void OnEmbBgOpacityChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (TxtEmbBgOpacity is null) return;
        if (!_ready) return;
        _s.EmbBgOpacity = (int)Math.Round(SldEmbBgOpacity.Value);
        TxtEmbBgOpacity.Text = $"{_s.EmbBgOpacity}%";
        Commit();
    }

    private void OnEmbToggle(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        _s.EmbShowCover = ChkEmbCover.IsChecked == true;
        _s.EmbShowTrack = ChkEmbTrack.IsChecked == true;
        _s.EmbShowControls = ChkEmbControls.IsChecked == true;
        Commit();
    }

    // ---------------------------------------------------------------- 浮窗

    private void OnFloatSide(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton rb || rb.Tag is not string tag) return;
        if (!int.TryParse(tag, out var side)) return;

        if (!_ready) return;
        _s.FloatSide = side;
        Commit();
    }

    private void OnFloatWidthChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (TxtFloatWidth is null) return;
        if (!_ready) return;
        _s.FloatWidth = (int)Math.Round(SldFloatWidth.Value);
        TxtFloatWidth.Text = $"{_s.FloatWidth} px";
        Commit();
    }

    private void OnFloatFontChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (TxtFloatFont is null) return;
        if (!_ready) return;
        _s.FloatFontSize = Math.Round(SldFloatFont.Value, 1);
        TxtFloatFont.Text = $"{_s.FloatFontSize:0.#} px";
        Commit();
    }

    private void OnFloatOpacityChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (TxtFloatOpacity is null) return;
        if (!_ready) return;
        _s.FloatOpacity = Math.Round(SldFloatOpacity.Value, 2);
        TxtFloatOpacity.Text = $"{_s.FloatOpacity * 100:0}%";
        Commit();
    }

    private void OnFloatToggle(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        _s.FloatShowCover = ChkFloatCover.IsChecked == true;
        _s.FloatShowProgress = ChkFloatProgress.IsChecked == true;
        _s.FloatShowControls = ChkFloatControls.IsChecked == true;
        Commit();
    }

    // ---------------------------------------------------------------- 杂项

    private void OnTitleDrag(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed) return;

        // 自己的拖动实现：DragMove() 在无边框 + 自绘窗口里容易抛异常被吞掉，拖不动还没反馈。
        // 用鼠标捕获 + 屏幕坐标算位移，逻辑一目了然。
        _dragOrigin = Native.CursorPos();
        _dragFrom = new Point(Left, Top);
        _dragging = true;

        CaptureMouse();
        MouseMove += OnDragMove;
        MouseLeftButtonUp += OnDragEnd;

        e.Handled = true;
    }

    private void OnDragMove(object sender, MouseEventArgs e)
    {
        if (!_dragging) return;
        if (e.LeftButton != MouseButtonState.Pressed)
        {
            OnDragEnd(sender, e);
            return;
        }

        var now = Native.CursorPos();
        var dpi = VisualTreeHelper.GetDpi(this);
        var pos = new Point(
            _dragFrom.X + (now.X - _dragOrigin.X) / dpi.DpiScaleX,
            _dragFrom.Y + (now.Y - _dragOrigin.Y) / dpi.DpiScaleY);

        // 别让窗口被拖到屏幕外面找不回来
        var screen = SystemParameters.WorkArea;
        Left = Math.Clamp(pos.X, screen.Left - ActualWidth + 120, screen.Right - 120);
        Top = Math.Clamp(pos.Y, screen.Top, screen.Bottom - 60);
    }

    private void OnDragEnd(object sender, MouseEventArgs e)
    {
        if (!_dragging) return;

        _dragging = false;
        ReleaseMouseCapture();
        MouseMove -= OnDragMove;
        MouseLeftButtonUp -= OnDragEnd;
    }

    private void OnMinimize(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void OnClose(object sender, RoutedEventArgs e) => Hide();

    private void OnReloadLyrics(object sender, RoutedEventArgs e) => _ = _engine.ReloadLyricsAsync();

    private void OnOpenLyricsFolder(object sender, RoutedEventArgs e)
    {
        var dir = AppPaths.LyricsDir;

        Directory.CreateDirectory(dir);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{dir}\"") { UseShellExecute = true });
    }

    private void OnOpenSettingsFile(object sender, RoutedEventArgs e)
    {
        var path = AppPaths.SettingsFile;

        if (!File.Exists(path)) _s.Save();
        Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
    }

    private void OnQuit(object sender, RoutedEventArgs e) => App.Current?.Shutdown();

    /// <summary>模式切换后由 App 回调，刷新高亮。</summary>
    public void OnModeChanged()
    {
        HighlightModeCards();
    }
}
