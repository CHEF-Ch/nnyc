using System.Globalization;
using System.Net;
using System.Security.Cryptography;

namespace NnycHost;

internal sealed class EasyTierPairingInvitation : IAsyncDisposable
{
    private readonly EasyTierCredentialClient issuer;
    private readonly string credentialId;
    private int state;

    internal string Code { get; }
    internal string Pin { get; }
    internal string Request { get; }
    internal DateTimeOffset Expires { get; }

    private EasyTierPairingInvitation(EasyTierCredentialClient issuer, string credentialId, string code,
        string pin, string request, DateTimeOffset expires)
    {
        this.issuer = issuer;
        this.credentialId = credentialId;
        Code = code;
        Pin = pin;
        Request = request;
        Expires = expires;
    }

    internal static async Task<EasyTierPairingInvitation> CreateAsync(EasyTierCredentialClient issuer,
        IPAddress host, IPAddress controller, string network, string peer, string fingerprint,
        CancellationToken cancellationToken, IPAddress? direct = null)
    {
        string pin = RandomNumberGenerator.GetInt32(10000).ToString("D4", CultureInfo.InvariantCulture);
        string request = Convert.ToHexString(RandomNumberGenerator.GetBytes(12)).ToLowerInvariant();
        DateTimeOffset expires = DateTimeOffset.UtcNow.AddMinutes(2);
        // Give an approved handshake a short grace period after the code stops accepting new requests.
        var credential = await issuer.IssueAsync(150, cancellationToken);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            string code = HostCode.PairingWithEasyTier(host, pin, request, fingerprint,
                expires.ToUnixTimeSeconds(), network, controller, credential.Secret, peer, direct: direct);
            return new(issuer, credential.Id, code, pin, request, expires);
        }
        catch
        {
            await TryRevokeAsync(issuer, credential.Id);
            throw;
        }
    }

    internal void MarkApproved() => Interlocked.CompareExchange(ref state, 1, 0);

    internal bool Approved => Volatile.Read(ref state)==1;
    internal bool CanEnroll => Volatile.Read(ref state)!=2 &&
        DateTimeOffset.UtcNow < (Approved ? Expires.AddSeconds(25) : Expires);

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.CompareExchange(ref state, 2, 0) != 0) return;
        await TryRevokeAsync(issuer, credentialId);
    }

    private static async Task TryRevokeAsync(EasyTierCredentialClient issuer, string credentialId)
    {
        try { await issuer.RevokeAsync(credentialId, CancellationToken.None); }
        catch (Exception error) when (error is IOException or TimeoutException or InvalidOperationException)
        {
            // If the local core stopped, its already limited device grant expires on its own.
        }
    }
}
