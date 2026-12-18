using System.Globalization;

namespace Packman.Models;

/// <summary>
/// A time zone a file date rule can be typed in. Intune stores the date as UTC, so Packman converts.
/// </summary>
public sealed record DetectionTimeZone(string Label, string Name, TimeZoneInfo Zone)
{
    private const string Format = "yyyy-MM-dd HH:mm";

    public static DetectionTimeZone Local { get; } = new($"My local time, {TimeZoneInfo.Local.DisplayName}", "local time", TimeZoneInfo.Local);
    public static DetectionTimeZone Utc { get; } = new("UTC", "UTC", TimeZoneInfo.Utc);

    /// <summary>Local time first, then UTC, then every zone Windows knows.</summary>
    public static IReadOnlyList<DetectionTimeZone> All { get; } =
        [Local, Utc, .. TimeZoneInfo.GetSystemTimeZones().Select(z => new DetectionTimeZone(z.DisplayName, z.DisplayName, z))];

    public bool IsUtc => Zone.Id == TimeZoneInfo.Utc.Id;

    public DateTime Now => TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, Zone);

    /// <summary>False for a time the zone skips when its clocks go forward.</summary>
    public bool TryToUtc(DateTime typed, out DateTime utc)
    {
        typed = DateTime.SpecifyKind(typed, DateTimeKind.Unspecified);
        utc = default;
        if (Zone.IsInvalidTime(typed)) return false;
        utc = TimeZoneInfo.ConvertTimeToUtc(typed, Zone);
        return true;
    }

    public DateTime FromUtc(DateTime utc) =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), Zone);

    /// <summary>"2026-12-31 19:00 local time (2026-12-31 18:00 UTC)", or just the UTC time for UTC.</summary>
    public string Describe(DateTime typed)
    {
        var text = $"{typed.ToString(Format, CultureInfo.InvariantCulture)} {Name}";
        return IsUtc || !TryToUtc(typed, out var utc) ? text : $"{text} ({utc.ToString(Format, CultureInfo.InvariantCulture)} UTC)";
    }
}
