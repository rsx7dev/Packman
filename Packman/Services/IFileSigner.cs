namespace Packman.Services;

/// <summary>
/// Signs one file in place. Implementations own certificate/key access and must report
/// failure when the requested signature or timestamp cannot be produced.
/// </summary>
public interface IFileSigner
{
    Task<SigningResult> SignFileAsync(string filePath, CancellationToken cancellationToken = default);

    /// <summary>
    /// Thumbprint of the certificate this signer signs with, when there is one. A file it signed
    /// earlier keeps that signature even where this computer does not trust the certificate's root.
    /// </summary>
    string? CertificateThumbprint => null;
}
