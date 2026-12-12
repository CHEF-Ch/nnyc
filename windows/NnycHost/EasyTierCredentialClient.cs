using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace NnycHost;

internal sealed class EasyTierCredential(string id, string secret)
{
    internal string Id { get; } = id;
    internal string Secret { get; } = secret;
}

// Talks to the stock easytier-cli 2.6.4 credential RPC. Secrets stay in memory and
// never appear in exception messages, process arguments or diagnostics.
internal sealed class EasyTierCredentialClient
{
    private const int MaxOutput = 16 * 1024;
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(8);
    private static readonly Regex SafeId = new(@"\A[A-Za-z0-9][A-Za-z0-9._:-]{0,127}\z", RegexOptions.CultureInvariant);
    private static readonly Regex PaddedKey = new(@"\A[A-Za-z0-9+/]{43}=\z", RegexOptions.CultureInvariant);

    private readonly string cli;
    private readonly IPEndPoint portal;

    internal EasyTierCredentialClient(string cliPath, IPEndPoint rpcPortal)
    {
        if (!Path.IsPathFullyQualified(cliPath) || !File.Exists(cliPath) ||
            !string.Equals(Path.GetExtension(cliPath), ".exe", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("The EasyTier CLI must be an existing absolute .exe path.", nameof(cliPath));
        if (rpcPortal == null || !IPAddress.IsLoopback(rpcPortal.Address) || rpcPortal.Port is < 1 or > 65535)
            throw new ArgumentException("The EasyTier RPC portal must be a loopback address and a valid port.", nameof(rpcPortal));
        cli = cliPath;
        portal = new IPEndPoint(rpcPortal.Address, rpcPortal.Port);
    }

    internal async Task<EasyTierCredential> IssueAsync(int ttlSeconds, CancellationToken cancellationToken)
    {
        if (ttlSeconds < 1) throw new ArgumentOutOfRangeException(nameof(ttlSeconds));
        string output = await RunAsync(cancellationToken,
            "credential", "generate", "--ttl", ttlSeconds.ToString(CultureInfo.InvariantCulture), "--reusable", "false");
        return ParseGenerated(output);
    }

    internal async Task<Dictionary<string,string>> RoutesAsync(CancellationToken token)
    {
        var result = new Dictionary<string,string>();
        using var json = JsonDocument.Parse(await RunAsync(token,"peer","list"));
        foreach (var row in json.RootElement.EnumerateArray()) {
            if (!row.TryGetProperty("ipv4", out var ip) || !row.TryGetProperty("cost",out var cost)) continue;
            var route=cost.ToString();
            if (route=="p2p" || route.StartsWith("relay(",StringComparison.Ordinal))
                result[ip.ToString()]=route+" "+(row.TryGetProperty("tunnel_proto",out var proto)?proto.ToString():"");
        }
        return result;
    }

    internal Task RevokeAsync(string credentialId, CancellationToken cancellationToken)
    {
        if (!SafeId.IsMatch(credentialId))
            throw new ArgumentException("The EasyTier credential ID is not a bounded ASCII CLI value.", nameof(credentialId));
        return RevokeCoreAsync(credentialId, cancellationToken);
    }

    private async Task RevokeCoreAsync(string credentialId, CancellationToken cancellationToken)
    {
        string output = await RunAsync(cancellationToken, "credential", "revoke", credentialId);
        // The CLI omits the default false field when this credential no longer exists.
        try
        {
            using var document = JsonDocument.Parse(output);
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                root.TryGetProperty("success", out JsonElement status) &&
                status.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                throw InvalidOutput();
        }
        catch (JsonException)
        {
            throw InvalidOutput();
        }
    }

    internal static EasyTierCredential ParseGenerated(string output)
    {
        if (string.IsNullOrWhiteSpace(output) || output.Length > MaxOutput) throw InvalidOutput();
        try
        {
            using var document = JsonDocument.Parse(output);
            if (document.RootElement.ValueKind != JsonValueKind.Object) throw InvalidOutput();
            string? id = null, secret = null;
            foreach (JsonProperty property in document.RootElement.EnumerateObject())
            {
                switch (property.Name)
                {
                    case "credential_id":
                        if (id != null || property.Value.ValueKind != JsonValueKind.String) throw InvalidOutput();
                        id = property.Value.GetString();
                        break;
                    case "credential_secret":
                        if (secret != null || property.Value.ValueKind != JsonValueKind.String) throw InvalidOutput();
                        secret = property.Value.GetString();
                        break;
                }
            }
            if (id == null || !SafeId.IsMatch(id) || secret == null || !PaddedKey.IsMatch(secret))
                throw InvalidOutput();
            byte[] bytes = Convert.FromBase64String(secret);
            if (bytes.Length != 32 || !string.Equals(Convert.ToBase64String(bytes), secret, StringComparison.Ordinal))
                throw InvalidOutput();
            string urlSafe = Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
            return new(id, urlSafe);
        }
        catch (Exception error) when (error is JsonException or FormatException or InvalidOperationException)
        {
            throw InvalidOutput();
        }
    }

    private async Task<string> RunAsync(CancellationToken cancellationToken, params string[] arguments)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var start = new ProcessStartInfo(cli)
        {
            WorkingDirectory = Path.GetDirectoryName(cli)!,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        start.ArgumentList.Add("--rpc-portal");
        start.ArgumentList.Add(portal.ToString());
        start.ArgumentList.Add("--output");
        start.ArgumentList.Add("json");
        foreach (string argument in arguments) start.ArgumentList.Add(argument);

        using var process = new Process { StartInfo = start };
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(Timeout);
        try
        {
            if (!process.Start()) throw new IOException("The EasyTier CLI did not start.");
        }
        catch (Win32Exception error)
        {
            throw new IOException("The EasyTier CLI could not be started.", error);
        }

        Task<string> stdout = ReadAsync(process.StandardOutput, timeout.Token);
        Task<string> stderr = ReadAsync(process.StandardError, timeout.Token);
        try
        {
            await process.WaitForExitAsync(timeout.Token);
            string output = await stdout;
            await stderr;
            if (process.ExitCode != 0)
                throw new InvalidOperationException($"The EasyTier CLI exited with code {process.ExitCode}.");
            return output;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            await StopAsync(process, stdout, stderr);
            throw new TimeoutException("The EasyTier CLI did not finish within 8 seconds.");
        }
        catch
        {
            await StopAsync(process, stdout, stderr);
            throw;
        }
    }

    private static async Task<string> ReadAsync(StreamReader reader, CancellationToken cancellationToken)
    {
        var text = new StringBuilder();
        char[] buffer = new char[4096];
        int read;
        while ((read = await reader.ReadAsync(buffer.AsMemory(), cancellationToken)) != 0)
        {
            if (text.Length + read > MaxOutput) throw InvalidOutput();
            text.Append(buffer, 0, read);
        }
        return text.ToString();
    }

    private static async Task StopAsync(Process process, params Task[] reads)
    {
        try { if (!process.HasExited) process.Kill(entireProcessTree: true); } catch { }
        try { await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(1)); } catch { }
        try { await Task.WhenAll(reads); } catch { }
    }

    private static InvalidDataException InvalidOutput() =>
        new("The EasyTier CLI did not return a valid device credential.");
}
