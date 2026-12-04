using System.Security.Cryptography;

namespace NnycHost;

// Persists an already-authorized transfer into a folder chosen on this computer.
internal static class TransferInbox
{
    internal const long MaxFileBytes = 256L * 1024 * 1024;
    private const int BufferBytes = 64 * 1024;

    internal static async Task<string> ReceiveAsync(string localFolder, string fileName, long expectedBytes,
        ReadOnlyMemory<byte> expectedSha256, Stream payload, CancellationToken token, bool requireEndOfStream = true)
    {
        ValidateName(fileName);
        if (expectedBytes is < 0 or > MaxFileBytes || expectedSha256.Length != 32)
            throw new InvalidDataException(HostText.Get("InvalidSizeOrHash"));
        var folder = new DirectoryInfo(Path.GetFullPath(localFolder));
        if (!folder.Exists || (folder.Attributes & FileAttributes.ReparsePoint) != 0)
            throw new IOException(HostText.Get("ReceiveDirectoryRequired"));

        string destination = Path.Combine(folder.FullName, fileName);
        string temporary = Path.Combine(folder.FullName, ".nnyc-transfer-" + Guid.NewGuid().ToString("N") + ".partial");
        bool ownsTemporaryFile = false;
        try
        {
            token.ThrowIfCancellationRequested();
            using var sha256 = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            byte[] buffer = new byte[BufferBytes];
            await using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                BufferBytes, FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                ownsTemporaryFile = true;
                long remaining = expectedBytes;
                while (remaining > 0)
                {
                    int read = await payload.ReadAsync(buffer.AsMemory(0, (int)Math.Min(remaining, buffer.Length)), token);
                    if (read == 0) throw new EndOfStreamException(HostText.Get("IncompleteTransfer"));
                    sha256.AppendData(buffer, 0, read);
                    await output.WriteAsync(buffer.AsMemory(0, read), token);
                    remaining -= read;
                }
                if (requireEndOfStream && await payload.ReadAsync(buffer.AsMemory(0, 1), token) != 0)
                    throw new InvalidDataException(HostText.Get("TransferLengthMismatch"));
                if (!CryptographicOperations.FixedTimeEquals(sha256.GetHashAndReset(), expectedSha256.Span))
                    throw new InvalidDataException(HostText.Get("TransferHashMismatch"));
            }
            token.ThrowIfCancellationRequested();
            File.Move(temporary, destination, overwrite: false);
            ownsTemporaryFile = false;
            return destination;
        }
        finally
        {
            if (ownsTemporaryFile) File.Delete(temporary);
        }
    }

    internal static void ValidateName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 160 || name.EndsWith(' ') || name.EndsWith('.') ||
            name.StartsWith(".nnyc-transfer-", StringComparison.OrdinalIgnoreCase) ||
            name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name.Any(char.IsControl))
            throw new InvalidDataException(HostText.Get("InvalidReceiveFilename"));

        string stem = name.Split('.', 2)[0].TrimEnd(' ').ToUpperInvariant();
        if (stem is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$" ||
            stem.Length == 4 && (stem.StartsWith("COM", StringComparison.Ordinal) || stem.StartsWith("LPT", StringComparison.Ordinal))
                && "0123456789¹²³".Contains(stem[3]))
            throw new InvalidDataException(HostText.Get("ReservedDeviceName"));
    }
}
