using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;

namespace NnycHost;

internal sealed record ToolBindings(int Port, Func<X509Certificate2> Certificate, Func<X509Certificate, bool> Paired)
{
    internal static ToolBindings Local()
    {
        string statePath = DeviceToolsIdentity.SunshineStatePath();
        return new(DeviceToolsServer.DefaultPort, DeviceToolsIdentity.LoadHostCertificate,
            peer => DeviceToolsIdentity.IsPairedClient(statePath, peer));
    }
}

// Lives for the host process, independently of the selected page and its visibility.
// The host dispatches curtain operations and desktop lock notifications on its STA.
internal sealed class HostServices : IDisposable
{
    private IPAddress address;
    private readonly ToolBindings? bindings;
    internal int? Port => server?.Port;
    internal int? TunnelPort => tunnel?.Port;
    private readonly PrivacyCurtain curtain;
    private readonly PrivacyScreensavers screensavers = new(Path.Combine(AppContext.BaseDirectory, "screensavers"));
    private readonly Control dispatcher;
    internal bool Running => server != null;
    internal bool PrivacyActive => curtain.InUse;
    internal bool CanObserveLock { set => curtain.CanObserveLock = value; }
    internal void SessionLocked() => curtain.Dispose();
    internal string Message { get; private set; } = HostText.Get("ToolsPaused");
    internal void PauseTools() => StopTools(HostText.Get("ToolsPaused"));
    private readonly System.Windows.Forms.Timer tick = new() { Interval = 500 };
    private DeviceToolsServer? server;
    private DeviceToolsServer? tunnel;
    internal bool TunnelAvailable => tunnel != null;
    private readonly ShareFolderSettings settings;
    private string folder = ShareFolderRules.DefaultFolder;
    private string folderReason = "";
    private bool folderUsable = true;
    private bool folderRestored;
    internal IPAddress Address => address;
    internal string Folder => folder;
    internal bool FolderUsable => folderUsable;
    internal string FolderPrompt => folderUsable ? "" : HostText.Format("ToolsFolderReselect", folderReason);
    internal HostServices(Control dispatcher, IPAddress address, ShareFolderSettings? settings = null, ToolBindings? bindings = null)
    {
        this.dispatcher = dispatcher;
        this.bindings = bindings;
        this.address = address;
        this.settings = settings ?? new ShareFolderSettings();
        curtain = new PrivacyCurtain(screensavers);
        tick.Tick += (_, _) => curtain.CheckLease();
    }

    /// <summary>
    /// Loads the saved folder once. A chosen folder that has since disappeared or turned into a link
    /// is kept exactly as saved: it is never created and never replaced by another folder, so nothing
    /// else is exposed. File exchange then stays off until the user picks a folder again.
    /// </summary>
    internal void RestoreFolder()
    {
        if (folderRestored) return;
        folderRestored = true;
        string? saved = settings.Load(out bool invalid);
        if (invalid)
        {
            folderUsable = false;
            folderReason = HostText.Get("ToolsFolderUnsafePath");
            folder = "—";
            return;
        }
        if (saved == null) return;
        folder = saved;
        folderUsable = ShareFolderRules.TryValidate(saved, out folderReason);
    }

    /// <summary>
    /// Adopts a folder picked by the user. The choice is persisted first, so a rejection, a cancel or
    /// a failed write leaves the previous folder in place. Running servers are retargeted in place:
    /// no listener restart and no privacy-screen reset.
    /// </summary>
    internal bool SelectFolder(string path)
    {
        if (!ShareFolderRules.TryValidate(path, out string reason))
        {
            Message = reason;
            return false;
        }
        string full = Path.GetFullPath(path);
        if (!settings.Save(full))
        {
            Message = HostText.Format("ToolsFolderSaveFailed", folder);
            return false;
        }
        folder = full;
        folderRestored = true;
        folderUsable = true;
        folderReason = "";
        bool createAllowed = ShareFolderRules.IsDefault(full);
        server?.UpdateFolder(full, createAllowed);
        tunnel?.UpdateFolder(full, createAllowed);
        Message = server != null
            ? HostText.Format("ToolsRunningWithAddress", new IPEndPoint(address, server.Port), full)
            : HostText.Format("ToolsPausedWithFolder", full);
        return true;
    }

    internal void EnableTools() => StartServer();

    /// <summary>Moves the listener to another address without losing the folder or pause state.</summary>
    internal bool TryRebind(IPAddress next, out string? reason)
    {
        reason = null;
        if (next.Equals(address)) return true;
        if (curtain.InUse)
        {
            reason = HostText.Get("ToolsAddressPrivacyActive");
            return false;
        }
        bool wasRunning = server != null;
        if (wasRunning) StopServer();
        address = next;
        if (wasRunning) StartServer();
        else Message = HostText.Format("ToolsPausedWithFolder", folder)
                + (folderUsable ? "" : Environment.NewLine + FolderPrompt);
        return true;
    }

    private void StartServer()
    {
        if (server != null) return;
        RestoreFolder();
        try
        {
            var identity = bindings ?? ToolBindings.Local();
            _ = dispatcher.Handle;
            DeviceToolsServer Listen(IPAddress endpoint)
            {
                var cert = identity.Certificate();
                try
                {
                    return new DeviceToolsServer(endpoint, folderUsable ? folder : null, DispatchPrivacyAsync,
                        cert, identity.Paired, port: identity.Port, screensavers: screensavers,
                        createFolder: folderUsable && ShareFolderRules.IsDefault(folder), changeFolder: DispatchFolderAsync);
                }
                catch { cert.Dispose(); throw; }
            }
            server = Listen(address);
            // Never bind a wildcard. The embedded proxy is restricted to loopback.
            try { tunnel = Listen(IPAddress.Loopback); }
            catch (SocketException) { tunnel = null; }
            Message = HostText.Format("ToolsRunningWithAddress", new IPEndPoint(address, server.Port), folder)
                + (folderUsable ? "" : Environment.NewLine + FolderPrompt);
            ManagedNetwork.Current.DirectAddress = address;
            tick.Start();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or SocketException
            or System.Security.Cryptography.CryptographicException or InvalidOperationException)
        {
            StopTools(HostText.Format("ToolsEnableFailed", e.Message));
        }
    }

    private Task<string> DispatchFolderAsync(string path, CancellationToken token) =>
        OnWindowAsync(() =>
        {
            if (!SelectFolder(path)) throw new InvalidDataException(Message);
            return Task.FromResult(folder);
        }, token);

    private Task<string> DispatchPrivacyAsync(string operation, string? session, CancellationToken token) =>
        OnWindowAsync(() => curtain.DispatchAsync(operation, session, token), token);

    private Task<string> OnWindowAsync(Func<Task<string>> action, CancellationToken token)
    {
        var completion = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        dispatcher.BeginInvoke(async () =>
        {
            if (token.IsCancellationRequested || server == null) { completion.TrySetCanceled(); return; }
            try { completion.TrySetResult(await action()); }
            catch (OperationCanceledException) { completion.TrySetCanceled(token); }
            catch (Exception e) { completion.TrySetException(e); }
        });
        return completion.Task.WaitAsync(token);
    }

    private void StopServer()
    {
        ManagedNetwork.Current.DirectAddress = null;
        tunnel?.Dispose();
        tunnel = null;
        tick.Stop();
        var oldServer = server;
        server = null;
        oldServer?.Dispose();
    }

    private void StopTools(string message)
    {
        StopServer();
        curtain.Dispose();
        Message = message;
    }

    public void Dispose()
    {
        StopTools("");
        tick.Dispose();
    }
}
