using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace NnycHost;

internal sealed class PrivacyCursor(Process recovery, PrivacyPointerOverlay overlay) : IDisposable
{
    internal const string RecoveryArgument = "--restore-privacy-cursor";
    private const int Restored = 1;
    private bool disposed;

    internal static PrivacyCursor? TryHide(IReadOnlyList<nint> curtains)
    {
        string? executable = Environment.ProcessPath;
        if (executable == null || !MagInitialize()) return null;

        Process? recovery = null;
        PrivacyPointerOverlay? overlay = null;
        bool hidden = false;
        bool acquired = false;
        try
        {
            var start = new ProcessStartInfo(executable)
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardInput = true
            };
            start.ArgumentList.Add(RecoveryArgument);
            recovery = Process.Start(start);
            if (recovery != null)
            {
                overlay = new PrivacyPointerOverlay(curtains);
                hidden = MagShowSystemCursor(false);
                if (hidden)
                {
                    overlay.Start();
                    var lease = new PrivacyCursor(recovery, overlay);
                    acquired = true;
                    return lease;
                }
            }
        }
        catch (Win32Exception ex) { Trace.WriteLine(ex.Message); }
        finally
        {
            if (!acquired)
            {
                overlay?.Dispose();
                bool restored = !hidden || MagShowSystemCursor(true);
                if (recovery != null) FinishRecovery(recovery, restored);
                MagUninitialize();
            }
        }
        return null;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        overlay.Dispose();
        bool restored = MagShowSystemCursor(true);
        MagUninitialize();
        FinishRecovery(recovery, restored);
    }

    private static void FinishRecovery(Process process, bool restored)
    {
        try
        {
            using var pipe = process.StandardInput.BaseStream;
            if (restored) pipe.WriteByte(Restored);
        }
        catch (IOException) { }
        finally { process.Dispose(); }
    }

    internal static int RecoverOnParentExit()
    {
        // A normal stop acknowledges restoration. A closed pipe without that byte
        // covers a crash or forced exit of the main host.
        using var pipe = Console.OpenStandardInput();
        try { if (pipe.ReadByte() == Restored) return 0; }
        catch (IOException) { }
        if (!MagInitialize()) return 1;
        try { return MagShowSystemCursor(true) ? 0 : 1; }
        finally { MagUninitialize(); }
    }

    [DllImport("Magnification.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool MagInitialize();

    [DllImport("Magnification.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool MagUninitialize();

    [DllImport("Magnification.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool MagShowSystemCursor([MarshalAs(UnmanagedType.Bool)] bool show);
}
