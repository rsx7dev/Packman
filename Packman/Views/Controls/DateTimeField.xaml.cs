using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace Packman.Views.Controls;

/// <summary>
/// A date-and-time field that reads and writes "yyyy-MM-dd HH:mm". Type it, or pick from the calendar popup;
/// the line under the box says the value back in words.
/// </summary>
public partial class DateTimeField : UserControl
{
    public const string Format = "yyyy-MM-dd HH:mm";

    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(string), typeof(DateTimeField),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, _) => ((DateTimeField)d).Refresh()));
    public static readonly DependencyProperty IsUtcProperty = DependencyProperty.Register(
        nameof(IsUtc), typeof(bool), typeof(DateTimeField), new PropertyMetadata(true, (d, _) => ((DateTimeField)d).Refresh()));
    public static readonly DependencyProperty TimeZoneProperty = DependencyProperty.Register(
        nameof(TimeZone), typeof(Packman.Models.DetectionTimeZone), typeof(DateTimeField), new PropertyMetadata(null, (d, _) => ((DateTimeField)d).Refresh()));
    public static readonly DependencyProperty PlaceholderProperty = DependencyProperty.Register(
        nameof(Placeholder), typeof(string), typeof(DateTimeField), new PropertyMetadata(""));
    public static readonly DependencyProperty AutomationNameProperty = DependencyProperty.Register(
        nameof(AutomationName), typeof(string), typeof(DateTimeField), new PropertyMetadata("Date and time"));
    public static readonly DependencyProperty EmptyHintProperty = DependencyProperty.Register(
        nameof(EmptyHint), typeof(string), typeof(DateTimeField), new PropertyMetadata("", (d, _) => ((DateTimeField)d).Refresh()));

    public string Value { get => (string)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    /// <summary>True: the value is UTC. False: the device's local time (shown as "device time").</summary>
    public bool IsUtc { get => (bool)GetValue(IsUtcProperty); set => SetValue(IsUtcProperty, value); }
    /// <summary>A zone the value is typed in; when set it wins over <see cref="IsUtc"/> and the hint adds the UTC time.</summary>
    public Packman.Models.DetectionTimeZone? TimeZone { get => (Packman.Models.DetectionTimeZone?)GetValue(TimeZoneProperty); set => SetValue(TimeZoneProperty, value); }
    public string Placeholder { get => (string)GetValue(PlaceholderProperty); set => SetValue(PlaceholderProperty, value); }
    public string AutomationName { get => (string)GetValue(AutomationNameProperty); set => SetValue(AutomationNameProperty, value); }
    /// <summary>Shown under an empty box, e.g. "As soon as possible."</summary>
    public string EmptyHint { get => (string)GetValue(EmptyHintProperty); set => SetValue(EmptyHintProperty, value); }

    public sealed record Preset(string Label, string Detail, Func<DateTime, DateTime> Pick);

    private static readonly (int H, int M)[] QuickTimes = [(8, 0), (9, 0), (12, 0), (17, 0), (18, 0), (22, 0)];
    private bool _syncing;

    public DateTimeField()
    {
        InitializeComponent();
        Hour.ItemsSource = Enumerable.Range(0, 24).Select(h => h.ToString("00")).ToList();
        Minute.ItemsSource = Enumerable.Range(0, 12).Select(m => (m * 5).ToString("00")).ToList();
        foreach (var (h, m) in QuickTimes)
        {
            var chip = new Button
            {
                Content = $"{h:00}:{m:00}", Style = (Style)FindResource("GhostButton"),
                Padding = new Thickness(9, 3, 9, 3), Margin = new Thickness(0, 0, 6, 6), FontSize = 12, Tag = (h, m),
            };
            System.Windows.Automation.AutomationProperties.SetName(chip, $"Time {h:00}:{m:00}");
            chip.Click += QuickTime_Click;
            Times.Children.Add(chip);
        }
        Presets.ItemsSource = new[]
        {
            new Preset("Now", "rounded up to 5 minutes", now => RoundUp(now)),
            new Preset("Today, end of day", "17:00", now => now.Date.AddHours(17)),
            new Preset("Tomorrow morning", "08:00", now => now.Date.AddDays(1).AddHours(8)),
            new Preset("Next Monday", "08:00", now => NextWeekday(now, DayOfWeek.Monday).AddHours(8)),
            new Preset("In a week", "same time", now => RoundUp(now).AddDays(7)),
        };
        Refresh();
    }

    /// <summary>"Now" in the zone the value is written in.</summary>
    private DateTime Now => TimeZone?.Now ?? (IsUtc ? DateTime.UtcNow : DateTime.Now);

    private static DateTime RoundUp(DateTime t)
    {
        var m = (t.Minute + 4) / 5 * 5;
        return t.Date.AddHours(t.Hour).AddMinutes(m);
    }

    private static DateTime NextWeekday(DateTime now, DayOfWeek day)
    {
        var add = ((int)day - (int)now.DayOfWeek + 7) % 7;
        return now.Date.AddDays(add == 0 ? 7 : add);
    }

    public static bool TryParse(string? text, out DateTime value) =>
        DateTime.TryParseExact((text ?? "").Trim(), Format, CultureInfo.InvariantCulture, DateTimeStyles.None, out value);

    /// <summary>"Fri 12 Dec 2026, 17:00 UTC · in 2 days" for the line under the box.</summary>
    public static string Describe(DateTime value, DateTime now, bool utc, Packman.Models.DetectionTimeZone? timeZone = null)
    {
        var zone = timeZone?.Name ?? (utc ? "UTC" : "device time");
        var when = value.ToString("ddd d MMM yyyy, HH:mm", CultureInfo.InvariantCulture);
        // A day name with the UTC time, since the conversion can cross midnight.
        var asUtc = timeZone is { IsUtc: false } && timeZone.TryToUtc(value, out var u)
            ? $" · {u.ToString("ddd HH:mm", CultureInfo.InvariantCulture)} UTC" : "";
        return $"{when} {zone}{asUtc} · {Relative(value - now)}";
    }

    public static string Relative(TimeSpan d)
    {
        var past = d < TimeSpan.Zero;
        var a = past ? d.Negate() : d;
        string span =
            a.TotalMinutes < 1 ? "now" :
            a.TotalMinutes < 60 ? Plural((int)a.TotalMinutes, "minute") :
            a.TotalHours < 24 ? Plural((int)Math.Round(a.TotalHours), "hour") :
            a.TotalDays < 14 ? Plural((int)Math.Round(a.TotalDays), "day") :
            a.TotalDays < 60 ? Plural((int)Math.Round(a.TotalDays / 7), "week") :
            Plural((int)Math.Round(a.TotalDays / 30.4), "month");
        if (span == "now") return "now";
        return past ? $"{span} ago" : $"in {span}";
    }

    private static string Plural(int n, string unit) => n == 1 ? $"1 {unit}" : $"{n} {unit}s";

    private void Refresh()
    {
        if (Hint == null) return;
        Zone.Text = TimeZone != null ? $"Times are {TimeZone.Name}." : IsUtc ? "Times are UTC." : "Times are each device's local time.";
        var text = (Value ?? "").Trim();
        if (text.Length == 0)
        {
            Hint.Text = EmptyHint;
            Hint.Foreground = (System.Windows.Media.Brush)FindResource("MutedBrush");
            Hint.Visibility = EmptyHint.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            return;
        }
        Hint.Visibility = Visibility.Visible;
        if (TryParse(text, out var v))
        {
            Hint.Text = Describe(v, Now, IsUtc, TimeZone);
            Hint.Foreground = (System.Windows.Media.Brush)FindResource(v < Now ? "WarnBrush" : "MutedBrush");
        }
        else
        {
            Hint.Text = "Not a date yet. Use yyyy-MM-dd HH:mm, or pick one.";
            Hint.Foreground = (System.Windows.Media.Brush)FindResource("WarnBrush");
        }
    }

    // ── Picker ──
    private DateTime Current => TryParse(Value, out var v) ? v : RoundUp(Now).Date.AddHours(Math.Max(8, Now.Hour + 1) % 24);

    private void Opener_Checked(object sender, RoutedEventArgs e)
    {
        _syncing = true;
        var c = Current;
        Cal.SelectedDate = c.Date;
        Cal.DisplayDate = c.Date;
        Hour.SelectedIndex = c.Hour;
        Minute.SelectedItem = (c.Minute / 5 * 5).ToString("00");
        _syncing = false;
    }

    private void Write(DateTime t)
    {
        Value = t.ToString(Format, CultureInfo.InvariantCulture);
        _syncing = true;
        Cal.SelectedDate = t.Date;
        Cal.DisplayDate = t.Date;
        Hour.SelectedIndex = t.Hour;
        Minute.SelectedItem = (t.Minute / 5 * 5).ToString("00");
        _syncing = false;
    }

    private DateTime FromPicker()
    {
        var day = Cal.SelectedDate ?? Current.Date;
        var h = Hour.SelectedIndex < 0 ? 0 : Hour.SelectedIndex;
        var m = int.TryParse(Minute.SelectedItem as string, out var mm) ? mm : 0;
        return day.Date.AddHours(h).AddMinutes(m);
    }

    private void Cal_SelectedDatesChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_syncing) return;
        // Keep the time already set; a fresh value starts at 08:00 rather than midnight.
        if (!TryParse(Value, out _)) { _syncing = true; Hour.SelectedIndex = 8; Minute.SelectedIndex = 0; _syncing = false; }
        Write(FromPicker());
        Mouse_ReleaseCalendarCapture();
    }

    // The calendar keeps mouse capture after a click, which swallows the next click elsewhere.
    private void Mouse_ReleaseCalendarCapture()
    {
        if (System.Windows.Input.Mouse.Captured is CalendarItem || System.Windows.Input.Mouse.Captured is System.Windows.Controls.Calendar)
            System.Windows.Input.Mouse.Capture(null);
    }

    private void Time_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_syncing || Hour.SelectedIndex < 0 || Minute.SelectedIndex < 0) return;
        Write(FromPicker());
    }

    private void QuickTime_Click(object sender, RoutedEventArgs e)
    {
        var (h, m) = ((int, int))((Button)sender).Tag;
        var day = Cal.SelectedDate ?? Current.Date;
        Write(day.Date.AddHours(h).AddMinutes(m));
    }

    private void Preset_Click(object sender, RoutedEventArgs e)
    {
        if (((Button)sender).Tag is Preset p) Write(p.Pick(Now));
    }

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        Value = "";
        Picker.IsOpen = false;
        Box.Focus();
    }

    private void Done_Click(object sender, RoutedEventArgs e)
    {
        Picker.IsOpen = false;
        Box.Focus();
    }
}
