using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Release.Infrastructure.FileSystem;

internal abstract class ChangeReservation
{
    private ChangeReservation() { }

    internal sealed class Busy : ChangeReservation;
    internal sealed class Failed : ChangeReservation;

    internal sealed class Acquired(Mutex presence, SafeFileHandle fileLease) : ChangeReservation, IDisposable
    {
        public void Dispose()
        {
            try
            {
                fileLease.Dispose();
            }
            finally
            {
                presence.Dispose();
            }
        }
    }

    public static ChangeReservation TryAcquire(string versionTree, int year)
    {
        string path = Path.Combine(Path.GetFullPath(versionTree), string.Create(CultureInfo.InvariantCulture, $".allocate-{year:D4}.lock"));
        string key = OperatingSystem.IsWindows() ? path.ToUpperInvariant() : path;
        string name = "islamu-change-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
        Mutex? presence = null;
        SafeFileHandle? lease = null;
        try
        {
            // Only marker lifetime matters. Never hold thread-affine mutex ownership across an await.
            presence = new Mutex(initiallyOwned: false, name: name, createdNew: out bool created);
            if (!created)
            {
                return new Busy();
            }

            // Also exclude writers outside this named-object namespace. An existing file
            // alone cannot establish that its owner is alive; preserve it and fail closed.
            Directory.CreateDirectory(versionTree);
            lease = File.OpenHandle(path, mode: FileMode.CreateNew, access: FileAccess.Write,
                share: FileShare.None, options: FileOptions.DeleteOnClose);
            Acquired result = new(presence, lease);
            lease = null;
            presence = null;
            return result;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or WaitHandleCannotBeOpenedException)
        {
            return new Failed();
        }
        finally
        {
            lease?.Dispose();
            presence?.Dispose();
        }
    }
}
