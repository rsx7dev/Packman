using System.IO;
using System.Text.Json;

namespace Packman.Helpers;

/// <summary>
/// The PSADT function catalog the editor ships (MonacoEditor\psadt-functions.json), read once
/// for the script checks: which functions exist and which parameters each one takes.
/// </summary>
public sealed class PsadtCatalog
{
    private readonly Dictionary<string, HashSet<string>> _parameters = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The PSADT release the parameter lists describe, such as 4.1.8.</summary>
    public string Release { get; private init; } = "";

    public bool Contains(string function) => _parameters.ContainsKey(function);

    /// <summary>The function's parameter names; null when the catalog does not know the function.</summary>
    public IReadOnlySet<string>? ParametersOf(string function) => _parameters.GetValueOrDefault(function);

    private static readonly Lazy<PsadtCatalog?> Shipped = new(() =>
        Load(Path.Combine(AppContext.BaseDirectory, "MonacoEditor", "psadt-functions.json")));

    /// <summary>Null when the file is missing or unreadable; the checks that need it are skipped then.</summary>
    public static PsadtCatalog? Default => Shipped.Value;

    public static PsadtCatalog? Load(string path)
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            var catalog = new PsadtCatalog { Release = doc.RootElement.GetProperty("release").GetString() ?? "" };
            foreach (var function in doc.RootElement.GetProperty("functions").EnumerateArray())
            {
                var names = function.GetProperty("parameters").EnumerateArray()
                    .Select(p => p.GetProperty("name").GetString() ?? "");
                catalog._parameters[function.GetProperty("name").GetString() ?? ""] = new HashSet<string>(names, StringComparer.OrdinalIgnoreCase);
            }
            return catalog;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return null;
        }
    }
}
