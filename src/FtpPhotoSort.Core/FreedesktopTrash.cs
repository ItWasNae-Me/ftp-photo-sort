using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;

namespace FtpPhotoSort.Core;

/// <summary>
/// Moves files to the Linux desktop's Trash, following the freedesktop.org Trash specification, so they show up in the
/// file manager's Trash and can be restored from there. Photos on another drive go to that drive's own Trash.
/// Nothing is ever deleted: if there is no Trash to use, the file stays where it is and an IOException is thrown.
/// </summary>
[SupportedOSPlatform("linux")]
public sealed class FreedesktopTrash
{
    private const UnixFileMode OwnerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    private readonly string _homeTrash;
    private readonly Func<IEnumerable<string>> _mountPoints;
    private readonly uint _user;

    public FreedesktopTrash() : this(
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create), "Trash"),
        ReadMountPoints, getuid())
    {
    }

    internal FreedesktopTrash(string homeTrash, Func<IEnumerable<string>> mountPoints, uint user)
    {
        _homeTrash = homeTrash;
        _mountPoints = mountPoints;
        _user = user;
    }

    public void Move(string path)
    {
        // The folder's real location decides which drive it is on; the file itself may be a link, which is moved as a link.
        path = Path.GetFullPath(path);
        var file = Path.Combine(RealPath(Path.GetDirectoryName(path)!), Path.GetFileName(path));
        var mounts = _mountPoints().ToList();
        var drive = MountOf(file, mounts);

        Directory.CreateDirectory(_homeTrash, OwnerOnly);
        bool home = drive == MountOf(RealPath(_homeTrash), mounts);
        var trash = home ? _homeTrash : DriveTrash(drive);

        var files = Path.Combine(trash, "files");
        var info = Path.Combine(trash, "info");
        Directory.CreateDirectory(files, OwnerOnly);
        Directory.CreateDirectory(info, OwnerOnly);

        // On another drive the path is stored relative to the drive, so it still makes sense if mounted elsewhere.
        var original = home ? file : Path.GetRelativePath(drive, file);
        var record = "[Trash Info]\n"
                     + $"Path={string.Join('/', original.Split('/').Select(Uri.EscapeDataString))}\n"
                     + $"DeletionDate={DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture)}\n";

        var (name, infoFile) = Reserve(files, info, Path.GetFileName(file), record);
        try
        {
            // rename() never copies, so a photo can't be left half-moved or deleted after a failed copy.
            if (rename(file, Path.Combine(files, name)) != 0)
                throw new IOException($"Couldn't move {file} to the Trash: {Marshal.GetPInvokeErrorMessage(Marshal.GetLastPInvokeError())}");
        }
        catch
        {
            File.Delete(infoFile);
            throw;
        }
    }

    /// <summary>Creating the .trashinfo file claims the name, as the specification asks, so two programs can't pick the same one.</summary>
    private static (string name, string infoFile) Reserve(string files, string info, string fileName, string record)
    {
        var stem = Path.GetFileNameWithoutExtension(fileName);
        var ext = Path.GetExtension(fileName);
        for (int i = 1; ; i++)
        {
            var name = i == 1 ? fileName : $"{stem}.{i}{ext}";
            var infoFile = Path.Combine(info, name + ".trashinfo");
            if (File.Exists(infoFile) || Path.Exists(Path.Combine(files, name))) continue;
            try
            {
                using var stream = new FileStream(infoFile, FileMode.CreateNew, FileAccess.Write);
                stream.Write(Encoding.UTF8.GetBytes(record));
                return (name, infoFile);
            }
            catch (IOException) when (File.Exists(infoFile))
            {
                // Another program got there first.
            }
        }
    }

    /// <summary>A shared .Trash folder set up by the administrator if there is a safe one, otherwise the user's own .Trash-1000.</summary>
    private string DriveTrash(string drive)
    {
        var shared = new DirectoryInfo(Path.Combine(drive, ".Trash"));
        if (shared.Exists && shared.LinkTarget is null && shared.UnixFileMode.HasFlag(UnixFileMode.StickyBit))
        {
            try
            {
                return Directory.CreateDirectory(Path.Combine(shared.FullName, _user.ToString(CultureInfo.InvariantCulture)), OwnerOnly).FullName;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
        var own = new DirectoryInfo(Path.Combine(drive, $".Trash-{_user}"));
        if (own.LinkTarget is not null) throw new IOException($"The Trash on {drive} is a link, so it isn't safe to use.");
        return Directory.CreateDirectory(own.FullName, OwnerOnly).FullName;
    }

    private static string MountOf(string path, IEnumerable<string> mounts) =>
        mounts.Where(m => m == "/" || path == m || path.StartsWith(m + "/", StringComparison.Ordinal)).MaxBy(m => m.Length) ?? "/";

    private static IEnumerable<string> ReadMountPoints() =>
        File.ReadLines("/proc/self/mounts").Select(line => line.Split(' ')).Where(f => f.Length > 1).Select(f => Unescape(f[1]));

    /// <summary>Spaces and the like are written as octal, for example "\040".</summary>
    internal static string Unescape(string field)
    {
        var bytes = new List<byte>();
        var raw = Encoding.UTF8.GetBytes(field);
        for (int i = 0; i < raw.Length; i++)
        {
            if (raw[i] == '\\' && i + 3 < raw.Length)
            {
                bytes.Add((byte)((raw[i + 1] - '0') * 64 + (raw[i + 2] - '0') * 8 + (raw[i + 3] - '0')));
                i += 3;
            }
            else bytes.Add(raw[i]);
        }
        return Encoding.UTF8.GetString(bytes.ToArray());
    }

    private static string RealPath(string path)
    {
        var pointer = realpath(path, IntPtr.Zero);
        if (pointer == IntPtr.Zero) throw new IOException($"Couldn't find {path}");
        try
        {
            return Marshal.PtrToStringUTF8(pointer)!;
        }
        finally
        {
            free(pointer);
        }
    }

    [DllImport("libc", SetLastError = true)]
    private static extern int rename([MarshalAs(UnmanagedType.LPUTF8Str)] string from, [MarshalAs(UnmanagedType.LPUTF8Str)] string to);

    [DllImport("libc", SetLastError = true)]
    private static extern IntPtr realpath([MarshalAs(UnmanagedType.LPUTF8Str)] string path, IntPtr buffer);

    [DllImport("libc")]
    private static extern void free(IntPtr pointer);

    [DllImport("libc")]
    private static extern uint getuid();
}
