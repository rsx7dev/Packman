using System.Text.RegularExpressions;

namespace Packman.Helpers;

/// <summary>Expands %vendor%, %appName% and %appVersion% in a name template.</summary>
public static class GroupAssignmentNamer
{
    public static string Build(string template, string vendor, string appName, string version)
    {
        if (string.IsNullOrWhiteSpace(template)) return "";
        return template
            .Replace("%vendor%", vendor, System.StringComparison.OrdinalIgnoreCase)
            .Replace("%appName%", appName, System.StringComparison.OrdinalIgnoreCase)
            .Replace("%appVersion%", version, System.StringComparison.OrdinalIgnoreCase)
            .Trim();
    }

    /// <summary>The suggested name in Intune: "Contoso" and "Contoso Reader" give "Contoso Reader", not the vendor twice.</summary>
    // Group and folder names keep the plain expansion, because existing ones are found by name.
    public static string BuildDisplayName(string template, string vendor, string appName, string version)
    {
        if (!string.IsNullOrWhiteSpace(template) && StartsWithVendor(appName, vendor))
            template = Regex.Replace(template, @"%vendor%[\s_\-]*(?=%appName%)", "", RegexOptions.IgnoreCase);
        return Build(template, vendor, appName, version);
    }

    /// <summary>"Vendor Name" for labels, with the vendor said once.</summary>
    public static string VendorAndName(string vendor, string appName) =>
        BuildDisplayName("%vendor% %appName%", vendor ?? "", appName ?? "", "");

    private static bool StartsWithVendor(string appName, string vendor)
    {
        vendor = vendor.Trim();
        appName = appName.TrimStart();
        return vendor.Length > 0
            && appName.StartsWith(vendor, System.StringComparison.OrdinalIgnoreCase)
            && (appName.Length == vendor.Length || !char.IsLetterOrDigit(appName[vendor.Length]));
    }
}
