using Microsoft.Identity.Client;
using Microsoft.Identity.Client.Broker;
using Microsoft.Identity.Client.Extensions.Msal;
using Packman.Models;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;

namespace Packman.Services;

public class IntuneAuthService
{
    // "Microsoft Graph Command Line Tools", the client Connect-MgGraph uses. Present in
    // virtually every tenant, so it works when no Client ID is configured.
    private const string DefaultInteractiveClientId = "14d82eec-204b-4c2f-b7e8-296a70dab67e";

    // Sign-in asks for read access only. Write, group and device scopes are requested when first needed,
    // so the shared client never gets consent the user did not need.
    public static readonly string[] InteractiveScopes =
    [
        "User.Read",
        "DeviceManagementApps.Read.All",
    ];

    /// <summary>Publishing and changing Win32 apps, their content and assignments.</summary>
    public static readonly string[] PublishScopes =
    [
        "DeviceManagementApps.ReadWrite.All",
    ];

    /// <summary>
    /// Asked for when the Advanced screen opens. Group.Read.All rather than ReadWrite: membership changes
    /// only need GroupMember, and ReadWrite could rename or delete almost any group.
    /// </summary>
    public static readonly string[] DirectoryScopes =
    [
        "Group.Read.All",
        "GroupMember.ReadWrite.All",
        "Device.Read.All",
        "User.ReadBasic.All",
    ];

    /// <summary>
    /// "Create a group per package": a delegated POST /groups has no narrower scope than
    /// Group.ReadWrite.All. Asked for at publish, and only while one of those options is on.
    /// </summary>
    public static readonly string[] GroupCreateScopes =
    [
        "Group.ReadWrite.All",
    ];

    /// <summary>
    /// The application permissions an app registration needs, all up front since an app has no consent prompt.
    /// Group.Create rather than Group.ReadWrite.All, so the app manages only the groups it created.
    /// </summary>
    public static readonly string[] AppPermissions =
    [
        "DeviceManagementApps.ReadWrite.All",
        "Group.Create",
        "Group.Read.All",
        "GroupMember.ReadWrite.All",
        "User.ReadBasic.All",
        "Device.Read.All",
    ];

    private static readonly string[] AppOnlyScopes = ["https://graph.microsoft.com/.default"];

    private readonly object _stateLock = new();
    private AuthSession? _session;
    private long _sessionGeneration;
    private long _signInAttempt;

    // A retired client may still be signing an in-flight token request. Keep its
    // certificate alive until that request finishes, then release our owned copy.
    private sealed class AuthSession
    {
        public IPublicClientApplication? PublicClient { get; init; }
        public IConfidentialClientApplication? ConfidentialClient { get; init; }
        public IAccount? Account { get; init; }
        public X509Certificate2? Certificate { get; init; }
        public required string User { get; init; }
        public required string TenantId { get; init; }
        /// <summary>The tenant as Settings names it, for an app registration; a domain or a directory ID.</summary>
        public string ConfiguredTenant { get; init; } = "";
        public string? TestToken { get; init; }
        // Replaced, never mutated, under _stateLock as consent widens.
        public string[] Scopes { get; set; } = InteractiveScopes;
        public int ActiveRequests { get; set; }
        public bool Retired { get; set; }
    }

    public string? SignedInUser { get { lock (_stateLock) return _session?.User; } }

    /// <summary>Directory (tenant) id of the current sign-in; null when signed out.</summary>
    public string? TenantId { get { lock (_stateLock) return _session?.TenantId; } }

    /// <summary>
    /// Names the connected tenant: "contoso" for user@contoso.com, else the app registration's tenant domain,
    /// else the directory ID. Empty when signed out.
    /// </summary>
    public string TenantName
    {
        get
        {
            lock (_stateLock)
                return _session == null ? "" : TenantLabel(_session.User, _session.ConfiguredTenant, _session.TenantId);
        }
    }

    internal static string TenantLabel(string user, string configuredTenant, string tenantId)
    {
        var at = user.IndexOf('@');
        var domain = at >= 0 ? user[(at + 1)..]
            : Guid.TryParse(configuredTenant, out _) ? "" : configuredTenant.Trim();
        var label = domain.Split('.')[0];
        return label.Length > 0 ? label : tenantId;
    }

    /// <summary>Raised on sign-in state changes so screens can refresh.</summary>
    public event Action? StateChanged;

    /// <summary>
    /// Always raised on the UI thread: subscribers touch bound collections, and a sign-in can expire
    /// on a pool thread in the middle of an upload.
    /// </summary>
    private void RaiseStateChanged()
    {
        var handlers = StateChanged;
        if (handlers == null) return;

        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher == null || dispatcher.CheckAccess())
            handlers();
        else
            dispatcher.InvokeAsync(handlers);
    }

    /// <param name="silentOnly">Interactive mode: use the cached sign-in only and throw
    /// MsalUiRequiredException instead of opening a sign-in window. Used at startup.</param>
    public async Task SignInAsync(AuthMode mode, AppSettings.AuthConfig cfg, nint hwnd, bool silentOnly = false)
    {
        long attempt;
        lock (_stateLock) attempt = ++_signInAttempt;

        var candidate = mode == AuthMode.AppRegistration
            ? await SignInWithCertificateAsync(cfg)
            : await SignInInteractiveAsync(cfg, hwnd, silentOnly);

        lock (_stateLock)
        {
            // Signing out or starting another sign-in supersedes this attempt.
            if (attempt != _signInAttempt)
            {
                candidate.Certificate?.Dispose();
                throw new InvalidOperationException("This sign-in was superseded by a newer sign-in or sign-out.");
            }
            ReplaceSession(candidate);
        }

        RaiseStateChanged();
    }

    private static async Task<AuthSession> SignInInteractiveAsync(AppSettings.AuthConfig cfg, nint hwnd, bool silentOnly)
    {
        var clientId = string.IsNullOrWhiteSpace(cfg.ClientId)
            ? DefaultInteractiveClientId
            : cfg.ClientId.Trim();

        var authority = string.IsNullOrWhiteSpace(cfg.TenantId)
            ? "https://login.microsoftonline.com/organizations"
            : $"https://login.microsoftonline.com/{cfg.TenantId.Trim()}";

        var client = PublicClientApplicationBuilder
            .Create(clientId)
            .WithAuthority(authority)
            .WithBroker(new BrokerOptions(BrokerOptions.OperatingSystems.Windows))
            .Build();

        // MSAL keeps tokens in memory only. The cache file (DPAPI-encrypted, for this
        // Windows user) lets a restarted Packman sign back in without a browser.
        var cacheProperties = new StorageCreationPropertiesBuilder("msal.cache",
            System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packman")).Build();
        (await MsalCacheHelper.CreateAsync(cacheProperties)).RegisterCache(client.UserTokenCache);

        AuthenticationResult result;
        try
        {
            var accounts = await client.GetAccountsAsync();
            result = await client.AcquireTokenSilent(InteractiveScopes, accounts.FirstOrDefault()).ExecuteAsync();
        }
        catch (MsalUiRequiredException) when (!silentOnly)
        {
            result = await client.AcquireTokenInteractive(InteractiveScopes)
                .WithParentActivityOrWindow(hwnd)
                .ExecuteAsync();
        }

        var account = result.Account
            ?? throw new InvalidOperationException("Interactive sign-in returned no account.");
        return new AuthSession { PublicClient = client, Account = account, User = account.Username, TenantId = TenantIdOf(result.AccessToken) };
    }

    private static async Task<AuthSession> SignInWithCertificateAsync(AppSettings.AuthConfig cfg)
    {
        if (string.IsNullOrWhiteSpace(cfg.ClientId))
            throw new InvalidOperationException("App registration mode requires a Client ID.");
        if (string.IsNullOrWhiteSpace(cfg.TenantId))
            throw new InvalidOperationException("App registration mode requires a Tenant ID.");
        if (string.IsNullOrWhiteSpace(cfg.CertificateThumbprint))
            throw new InvalidOperationException("App registration mode requires a certificate thumbprint.");

        var certificate = FindCertificate(cfg.CertificateThumbprint);
        try
        {
            if (!certificate.HasPrivateKey)
                throw new InvalidOperationException("The selected certificate has no private key. Import it with its private key first.");
            var authority = $"https://login.microsoftonline.com/{cfg.TenantId.Trim()}";
            var client = ConfidentialClientApplicationBuilder
                .Create(cfg.ClientId.Trim())
                .WithAuthority(authority)
                .WithCertificate(certificate)
                .Build();

            // A bad certificate or missing consent must leave the previous session intact.
            var result = await client.AcquireTokenForClient(AppOnlyScopes).ExecuteAsync();
            return new AuthSession
            {
                ConfidentialClient = client,
                Certificate = certificate,
                User = $"App registration {cfg.ClientId.Trim()}",
                TenantId = TenantIdOf(result.AccessToken),
                ConfiguredTenant = cfg.TenantId,
            };
        }
        catch
        {
            certificate.Dispose();
            throw;
        }
    }

    /// <summary>
    /// The token's tid claim: the tenant GUID for both sign-in modes, even when Settings
    /// names the tenant by domain.
    /// </summary>
    private static string TenantIdOf(string accessToken)
    {
        var payload = accessToken.Split('.')[1].Replace('-', '+').Replace('_', '/');
        payload = payload.PadRight(payload.Length + (4 - payload.Length % 4) % 4, '=');
        using var claims = JsonDocument.Parse(Convert.FromBase64String(payload));
        return claims.RootElement.GetProperty("tid").GetString() ?? "";
    }

    private static X509Certificate2 FindCertificate(string thumbprint)
    {
        var clean = thumbprint.Replace(" ", "").Trim();
        foreach (var location in new[] { StoreLocation.CurrentUser, StoreLocation.LocalMachine })
        {
            using var store = new X509Store(StoreName.My, location);
            store.Open(OpenFlags.ReadOnly);
            var certificates = store.Certificates;
            try
            {
                foreach (var certificate in certificates)
                    if (string.Equals(certificate.Thumbprint, clean, StringComparison.OrdinalIgnoreCase))
                        return new X509Certificate2(certificate);
            }
            finally
            {
                foreach (var certificate in certificates) certificate.Dispose();
            }
        }

        throw new InvalidOperationException(
            $"Certificate with thumbprint '{thumbprint}' was not found in the CurrentUser or LocalMachine store.");
    }

    public async Task SignOutAsync()
    {
        AuthSession? previous;
        lock (_stateLock)
        {
            ++_signInAttempt;
            previous = _session;
            ReplaceSession(null);
        }
        RaiseStateChanged();

        if (previous is { PublicClient: { } client, Account: { } account })
            await client.RemoveAsync(account);
    }

    public bool IsSignedIn { get { lock (_stateLock) return _session != null; } }

    /// <summary>
    /// Asks the signed-in user to consent to extra scopes, silently when the tenant already granted them.
    /// False when consent is declined (or, with silentOnly, still needed); true when no interactive session exists.
    /// </summary>
    public async Task<bool> EnsureScopesAsync(IReadOnlyList<string> extra, nint hwnd, bool silentOnly = false)
    {
        AuthSession? session;
        IPublicClientApplication? client;
        string[] wanted;
        lock (_stateLock)
        {
            session = _session;
            client = session?.PublicClient;
            if (session == null || client == null) return true;
            wanted = session.Scopes.Union(extra, StringComparer.OrdinalIgnoreCase).ToArray();
            if (wanted.Length == session.Scopes.Length) return true;
        }

        try
        {
            try
            {
                await client.AcquireTokenSilent(wanted, session.Account).ExecuteAsync();
            }
            catch (MsalUiRequiredException) when (silentOnly)
            {
                return false;
            }
            catch (MsalUiRequiredException)
            {
                await client.AcquireTokenInteractive(wanted)
                    .WithAccount(session.Account)
                    .WithParentActivityOrWindow(hwnd)
                    .ExecuteAsync();
            }
        }
        catch (MsalException ex) when (ex.ErrorCode is MsalError.AuthenticationCanceledError or "access_denied")
        {
            return false;
        }

        lock (_stateLock)
        {
            // A sign-out or another sign-in meanwhile owns the state now.
            if (_session == session)
                session.Scopes = session.Scopes.Union(extra, StringComparer.OrdinalIgnoreCase).ToArray();
        }
        return true;
    }

    /// <summary>
    /// True when the session already holds the scopes, or there is no interactive session to widen.
    /// Features outside Advanced check this instead of prompting.
    /// </summary>
    public bool HasScopes(IReadOnlyList<string> scopes)
    {
        lock (_stateLock)
            return _session?.PublicClient == null
                || !scopes.Except(_session.Scopes, StringComparer.OrdinalIgnoreCase).Any();
    }

    /// <summary>Shown where a group or device feature needs <see cref="DirectoryScopes"/> not yet granted.</summary>
    public const string DirectoryAccessHint =
        "Group and device access is not allowed yet. Search for a group, or open Advanced, and allow it when asked.";

    /// <summary>The message shown when <see cref="EnsureScopesAsync"/> returns false.</summary>
    public static string ConsentDeclinedMessage(IReadOnlyList<string> scopes) =>
        $"Permission not granted: {string.Join(", ", scopes)}. Nothing was sent to Intune.";

    /// <summary>The main window, the parent of a consent prompt; zero when there is none (tests).</summary>
    public static nint MainWindowHandle() =>
        System.Windows.Application.Current?.MainWindow is { } window
            ? new System.Windows.Interop.WindowInteropHelper(window).Handle
            : 0;

    /// <summary>Tests only: a signed-in session with a fixed token and tenant, without MSAL.</summary>
    internal void UseTestSession(string tenantId, string accessToken)
    {
        lock (_stateLock) ReplaceSession(new AuthSession { User = "test", TenantId = tenantId, TestToken = accessToken });
        RaiseStateChanged();
    }

    /// <summary>Graph access token for the current sign-in. Throws when not signed in.</summary>
    public Task<string> GetAccessTokenAsync() => CreateSessionTokenProvider()();

    /// <summary>
    /// Captures this sign-in for a multi-request operation. Its requests fail if the
    /// user signs out or switches accounts, even when a token request is already running.
    /// </summary>
    public Func<Task<string>> CreateSessionTokenProvider()
    {
        long generation;
        lock (_stateLock)
        {
            if (_session == null)
                throw new InvalidOperationException("Not signed in. Sign in on the Settings page before uploading.");
            generation = _sessionGeneration;
        }
        return () => GetAccessTokenAsync(generation);
    }

    private async Task<string> GetAccessTokenAsync(long generation)
    {
        AuthSession session;
        string[] scopes;
        lock (_stateLock)
        {
            EnsureSession(generation);
            session = _session!;
            scopes = session.Scopes;
            session.ActiveRequests++;
        }

        try
        {
            var token = session.TestToken ?? (session.ConfidentialClient is { } confidential
                ? await confidential.AcquireTokenForClient(AppOnlyScopes).ExecuteAsync()
                : await session.PublicClient!.AcquireTokenSilent(scopes, session.Account).ExecuteAsync()).AccessToken;
            lock (_stateLock) EnsureSession(generation);
            return token;
        }
        catch (MsalUiRequiredException ex) when (session.PublicClient != null)
        {
            lock (_stateLock)
            {
                // An old request must never clear a newer successful sign-in.
                EnsureSession(generation);
                ReplaceSession(null);
            }
            RaiseStateChanged();
            throw new InvalidOperationException(
                "The Intune sign-in has expired. Sign in again on the Settings page.", ex);
        }
        finally
        {
            lock (_stateLock)
            {
                session.ActiveRequests--;
                if (session.Retired && session.ActiveRequests == 0) session.Certificate?.Dispose();
            }
        }
    }

    // Called only while holding _stateLock.
    private void EnsureSession(long generation)
    {
        if (_session == null || generation != _sessionGeneration)
            throw new InvalidOperationException(
                "The Intune sign-in changed during this operation. Start the operation again after signing in.");
    }

    private void ReplaceSession(AuthSession? next)
    {
        var previous = _session;
        _session = next;
        _sessionGeneration++;
        if (previous == null) return;
        previous.Retired = true;
        if (previous.ActiveRequests == 0) previous.Certificate?.Dispose();
    }
}
