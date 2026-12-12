using Microsoft.VisualBasic.FileIO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace NexusOptimizer;

public record Candidate(string Path, long Bytes, DateTime Modified);

public static class Cleanup
{
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    struct BinInfo { public uint Size; public long Bytes; public long Items; }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern int SHQueryRecycleBin(string? root, ref BinInfo result);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern int SHEmptyRecycleBin(IntPtr window, string? root, uint flags);

    public static (long Bytes, long Count) Bin()
    {
        var info = new BinInfo { Size = (uint)Marshal.SizeOf<BinInfo>() };
        Marshal.ThrowExceptionForHR(SHQueryRecycleBin(null, ref info));
        return (info.Bytes, info.Items);
    }

    public static void EmptyBin() => Marshal.ThrowExceptionForHR(SHEmptyRecycleBin(IntPtr.Zero, null, 0));

    public static readonly string[] Roots = [
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Temp"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"Temp")
    ];

    static bool PlainDirectory(string path)
    {
        for (var dir = new DirectoryInfo(path); dir != null; dir = dir.Parent)
            if (!dir.Exists || dir.Attributes.HasFlag(FileAttributes.ReparsePoint)) return false;
        return true;
    }

    public static bool Eligible(FileInfo f) => Roots.Contains(f.DirectoryName, StringComparer.OrdinalIgnoreCase)
        && f.Exists && (f.Attributes & (FileAttributes.ReparsePoint | FileAttributes.System | FileAttributes.ReadOnly | FileAttributes.Hidden)) == 0
        && f.LastWriteTimeUtc < DateTime.UtcNow.AddDays(-7)
        && Regex.IsMatch(f.Name, @"^tmp[0-9a-f]{1,16}\.tmp$", RegexOptions.IgnoreCase);

    public static List<Candidate> Scan()
    {
        var files = new List<Candidate>();
        foreach (var root in Roots.Where(PlainDirectory))
        {
            foreach (var path in Directory.EnumerateFiles(root, "*.tmp", new EnumerationOptions { IgnoreInaccessible = true }))
            {
                var f = new FileInfo(path);
                if (Eligible(f)) files.Add(new(path, f.Length, f.LastWriteTimeUtc));
            }
        }
        return files.OrderByDescending(f => f.Bytes).ToList();
    }

    public static string Recycle(IEnumerable<Candidate> preview, Transactions audit)
    {
        int moved = 0;
        var errors = new List<string>();
        foreach (var candidate in preview)
        {
            try
            {
                var file = new FileInfo(candidate.Path);
                if (!Eligible(file) || !PlainDirectory(file.DirectoryName!) ||
                    file.Length != candidate.Bytes || file.LastWriteTimeUtc != candidate.Modified)
                    throw new IOException("Файл изменился");
                FileSystem.DeleteFile(file.FullName, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin, UICancelOption.ThrowException);
                moved++;
                audit.Log("Корзина", candidate.Path);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or OperationCanceledException)
            {
                errors.Add($"{candidate.Path} • {e.Message}");
                audit.Log("Пропуск", candidate.Path, error: e.Message);
            }
        }
        return $"Перемещено в корзину — {moved}. Пропущено — {errors.Count}.\n" + string.Join("\n", errors.Take(5));
    }
}
