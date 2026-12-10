using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography.Pkcs;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace Packman.Helpers;

/// <summary>
/// Checks an Authenticode signature the way Windows does before it runs a file: WinVerifyTrust,
/// so a signature block whose content was changed afterwards, or that only looks like one, is
/// told apart from an intact one. Revocation is not checked: it needs the network and a device
/// does not check it for scripts either.
/// </summary>
public static class Authenticode
{
    /// <summary>CERT_E_UNTRUSTEDROOT: the signature is intact, but its root is not trusted here.</summary>
    public const int UntrustedRoot = unchecked((int)0x800B0109);

    /// <summary>CERT_E_CHAINING: the signature is intact, but no chain to a root could be built.</summary>
    public const int Chaining = unchecked((int)0x800B010A);

    /// <summary>TRUST_E_NOSIGNATURE: the file carries no signature Windows recognises.</summary>
    public const int NoSignature = unchecked((int)0x800B0100);

    /// <summary>
    /// WinVerifyTrust's answer for <paramref name="path"/>: 0 when the signature is intact and
    /// chains to a trusted root, otherwise the HRESULT saying why not.
    /// </summary>
    public static int Verify(string path)
    {
        var fileInfo = new WINTRUST_FILE_INFO
        {
            cbStruct = (uint)Marshal.SizeOf<WINTRUST_FILE_INFO>(),
            pcwszFilePath = path,
        };
        var pFile = Marshal.AllocHGlobal((int)fileInfo.cbStruct);
        try
        {
            Marshal.StructureToPtr(fileInfo, pFile, fDeleteOld: false);
            var data = new WINTRUST_DATA
            {
                cbStruct = (uint)Marshal.SizeOf<WINTRUST_DATA>(),
                dwUIChoice = WTD_UI_NONE,
                fdwRevocationChecks = WTD_REVOKE_NONE,
                dwUnionChoice = WTD_CHOICE_FILE,
                pFile = pFile,
                dwStateAction = WTD_STATEACTION_VERIFY,
                dwProvFlags = WTD_REVOCATION_CHECK_NONE,
            };
            var result = WinVerifyTrust(NoWindow, GenericVerifyV2, ref data);

            // The verify call holds state until it is closed, whatever it returned.
            data.dwStateAction = WTD_STATEACTION_CLOSE;
            WinVerifyTrust(NoWindow, GenericVerifyV2, ref data);
            return result;
        }
        finally
        {
            Marshal.DestroyStructure<WINTRUST_FILE_INFO>(pFile);
            Marshal.FreeHGlobal(pFile);
        }
    }

    /// <summary>
    /// The certificate inside a PowerShell file's signature block, or null when it has no block
    /// or the block cannot be read. Only meaningful together with <see cref="Verify"/>.
    /// </summary>
    public static X509Certificate2? PowerShellSigner(string path)
    {
        try
        {
            var text = File.ReadAllText(path);
            var begin = text.IndexOf(PsadtScript.SignatureBegin, StringComparison.Ordinal);
            var end = text.IndexOf(PsadtScript.SignatureEnd, StringComparison.Ordinal);
            if (begin < 0 || end <= begin) return null;

            var base64 = new StringBuilder();
            foreach (var line in text[(begin + PsadtScript.SignatureBegin.Length)..end].Split('\n'))
                base64.Append(line.Trim().TrimStart('#').Trim());

            var cms = new SignedCms();
            cms.Decode(Convert.FromBase64String(base64.ToString()));
            return cms.SignerInfos.Count > 0 ? cms.SignerInfos[0].Certificate : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException
                                       or System.Security.Cryptography.CryptographicException)
        {
            return null;
        }
    }

    /// <summary>The Windows message for a WinVerifyTrust result, with its code.</summary>
    public static string Describe(int hresult)
    {
        var message = Marshal.GetExceptionForHR(hresult)?.Message?.Trim();
        return string.IsNullOrEmpty(message) ? $"0x{hresult:X8}" : $"{message} (0x{hresult:X8})";
    }

    private static readonly IntPtr NoWindow = new(-1);   // INVALID_HANDLE_VALUE: never show UI
    private static readonly Guid GenericVerifyV2 = new("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");

    private const uint WTD_UI_NONE = 2;
    private const uint WTD_REVOKE_NONE = 0;
    private const uint WTD_CHOICE_FILE = 1;
    private const uint WTD_STATEACTION_VERIFY = 1;
    private const uint WTD_STATEACTION_CLOSE = 2;
    private const uint WTD_REVOCATION_CHECK_NONE = 0x10;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WINTRUST_FILE_INFO
    {
        public uint cbStruct;
        [MarshalAs(UnmanagedType.LPWStr)] public string pcwszFilePath;
        public IntPtr hFile;
        public IntPtr pgKnownSubject;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WINTRUST_DATA
    {
        public uint cbStruct;
        public IntPtr pPolicyCallbackData;
        public IntPtr pSIPClientData;
        public uint dwUIChoice;
        public uint fdwRevocationChecks;
        public uint dwUnionChoice;
        public IntPtr pFile;
        public uint dwStateAction;
        public IntPtr hWVTStateData;
        public IntPtr pwszURLReference;
        public uint dwProvFlags;
        public uint dwUIContext;
        public IntPtr pSignatureSettings;
    }

    [DllImport("wintrust.dll", ExactSpelling = true, SetLastError = false)]
    private static extern int WinVerifyTrust(IntPtr hwnd, [MarshalAs(UnmanagedType.LPStruct)] Guid pgActionID, ref WINTRUST_DATA pWVTData);
}
