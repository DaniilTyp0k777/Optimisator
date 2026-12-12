using Microsoft.Win32.SafeHandles;
using System.Runtime.InteropServices;
using System.Text;

namespace NexusOptimizer;

internal static class AuditFile
{
    [StructLayout(LayoutKind.Sequential)]
    struct StandardInfo
    {
        public long AllocationSize;
        public long EndOfFile;
        public uint NumberOfLinks;
        public byte DeletePending;
        public byte Directory;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern uint GetFinalPathNameByHandle(SafeFileHandle file, StringBuilder path, uint size, uint flags);

    [DllImport("kernel32.dll")]
    static extern bool GetFileInformationByHandleEx(SafeFileHandle file, int infoClass, out StandardInfo info, uint size);

    public static void Append(string path, string line)
    {
        var expected = Path.GetFullPath(path);
        for (var dir = Directory.GetParent(expected); dir != null; dir = dir.Parent)
            if (dir.Exists && dir.Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new IOException("Путь журнала перенаправлен.");
        Directory.CreateDirectory(Path.GetDirectoryName(expected)!);
        using var stream = new FileStream(expected, FileMode.OpenOrCreate, FileAccess.Write, FileShare.None);
        // Validate the actual, exclusively opened file before the first write.
        var actual = new StringBuilder(32768);
        var length = GetFinalPathNameByHandle(stream.SafeFileHandle, actual, (uint)actual.Capacity, 0);
        const int fileStandardInfo = 1;
        if (length == 0 || length >= actual.Capacity ||
            !actual.ToString().Equals(@"\\?\" + expected, StringComparison.OrdinalIgnoreCase) ||
            !GetFileInformationByHandleEx(stream.SafeFileHandle, fileStandardInfo, out var info, (uint)Marshal.SizeOf<StandardInfo>()) ||
            info.NumberOfLinks != 1 || info.DeletePending != 0 || info.Directory != 0)
            throw new IOException("Не удалось подтвердить расположение журнала.");
        stream.Seek(0, SeekOrigin.End);
        stream.Write(Encoding.UTF8.GetBytes(line + Environment.NewLine));
        stream.Flush(true);
    }
}
