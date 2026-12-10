using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace Packman.Helpers;

/// <summary>
/// Reads the product icon out of an MSI's Icon table: the one ARPPRODUCTICON names, else the
/// first. The stream is an .ico or an .exe holding icons, written as-is to a temp file so the
/// shell can extract it like any other file.
/// </summary>
public static class MsiIconReader
{
    private const uint ErrorSuccess = 0;
    private const uint ErrorNoMoreItems = 259;
    private const uint ErrorMoreData = 234;
    private static readonly IntPtr ReadOnly = IntPtr.Zero; // MSIDBOPEN_READONLY

    [DllImport("msi.dll", CharSet = CharSet.Unicode)]
    private static extern uint MsiOpenDatabase(string path, IntPtr persist, out IntPtr handle);

    [DllImport("msi.dll", CharSet = CharSet.Unicode)]
    private static extern uint MsiDatabaseOpenView(IntPtr database, string query, out IntPtr view);

    [DllImport("msi.dll")]
    private static extern uint MsiViewExecute(IntPtr view, IntPtr record);

    [DllImport("msi.dll")]
    private static extern uint MsiViewFetch(IntPtr view, out IntPtr record);

    [DllImport("msi.dll", CharSet = CharSet.Unicode)]
    private static extern uint MsiRecordGetString(IntPtr record, uint field, StringBuilder? value, ref uint length);

    [DllImport("msi.dll")]
    private static extern uint MsiRecordDataSize(IntPtr record, uint field);

    [DllImport("msi.dll")]
    private static extern uint MsiRecordReadStream(IntPtr record, uint field, byte[] buffer, ref uint length);

    [DllImport("msi.dll")]
    private static extern uint MsiCloseHandle(IntPtr handle);

    /// <summary>The icon stream as a temp file (.ico or .exe), or null when the MSI has none.</summary>
    public static string? ExtractToTempFile(string msiPath, string tempFolder)
    {
        if (!File.Exists(msiPath)) return null;
        IntPtr db = IntPtr.Zero;
        try
        {
            if (MsiOpenDatabase(msiPath, ReadOnly, out db) != ErrorSuccess) return null;

            var preferred = ReadProperty(db, "ARPPRODUCTICON");
            var icons = ReadIcons(db);
            if (icons.Count == 0) return null;
            var (name, data) = icons.FirstOrDefault(i => i.Name.Equals(preferred, StringComparison.OrdinalIgnoreCase));
            if (data == null) (name, data) = icons[0];

            // Icon names keep their extension (e.g. "Product.exe", "app.ico"); the shell needs one.
            var extension = Path.GetExtension(name).ToLowerInvariant() is ".ico" or ".exe" or ".dll"
                ? Path.GetExtension(name)
                : (data.Length > 1 && data[0] == 'M' && data[1] == 'Z' ? ".exe" : ".ico");
            Directory.CreateDirectory(tempFolder);
            var path = Path.Combine(tempFolder, $"{Path.GetFileNameWithoutExtension(msiPath)}_msiicon{extension}");
            File.WriteAllBytes(path, data);
            return path;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DllNotFoundException or EntryPointNotFoundException)
        {
            Debug.WriteLine($"MSI icon read failed: {ex.Message}");
            return null;
        }
        finally
        {
            if (db != IntPtr.Zero) MsiCloseHandle(db);
        }
    }

    private static string ReadProperty(IntPtr db, string name)
    {
        // Property names are identifiers; no quoting problem for the fixed name used here.
        foreach (var record in Rows(db, $"SELECT `Value` FROM `Property` WHERE `Property` = '{name}'"))
            try { return GetString(record, 1); } finally { MsiCloseHandle(record); }
        return "";
    }

    private static List<(string Name, byte[] Data)> ReadIcons(IntPtr db)
    {
        var icons = new List<(string, byte[])>();
        foreach (var record in Rows(db, "SELECT `Name`, `Data` FROM `Icon`"))
        {
            try
            {
                var size = MsiRecordDataSize(record, 2);
                if (size == 0 || size > 16 * 1024 * 1024) continue;
                var buffer = new byte[size];
                var length = size;
                if (MsiRecordReadStream(record, 2, buffer, ref length) != ErrorSuccess) continue;
                icons.Add((GetString(record, 1), length == size ? buffer : buffer[..(int)length]));
            }
            finally
            {
                MsiCloseHandle(record);
            }
        }
        return icons;
    }

    /// <summary>Each fetched record; the caller closes it. No rows when the table is missing.</summary>
    private static IEnumerable<IntPtr> Rows(IntPtr db, string query)
    {
        if (MsiDatabaseOpenView(db, query, out var view) != ErrorSuccess) yield break;
        try
        {
            if (MsiViewExecute(view, IntPtr.Zero) != ErrorSuccess) yield break;
            while (true)
            {
                var result = MsiViewFetch(view, out var record);
                if (result == ErrorNoMoreItems || result != ErrorSuccess) yield break;
                yield return record;
            }
        }
        finally
        {
            MsiCloseHandle(view);
        }
    }

    private static string GetString(IntPtr record, uint field)
    {
        uint length = 0;
        var probe = new StringBuilder(1);
        var result = MsiRecordGetString(record, field, probe, ref length);
        if (result == ErrorSuccess && length == 0) return "";
        if (result != ErrorMoreData && result != ErrorSuccess) return "";
        length++;
        var value = new StringBuilder((int)length);
        return MsiRecordGetString(record, field, value, ref length) == ErrorSuccess ? value.ToString() : "";
    }
}
