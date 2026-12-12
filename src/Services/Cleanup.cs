using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace NexusOptimizer;

public record Candidate(string Path, long Bytes, DateTime Modified);
public record BinItem(string Name, string ShellId);
public record BinSnapshot(long Bytes, long Count, IReadOnlyList<BinItem> Items)
{
    public void Verify(BinSnapshot current)
    {
        if (Count != Items.Count || Count != current.Count || Bytes != current.Bytes ||
            !Items.SequenceEqual(current.Items))
            throw new IOException("Корзина изменилась или доступна не полностью. Повторите сканирование.");
    }
}

public static class Cleanup
{
    [StructLayout(LayoutKind.Sequential)]
    struct BinInfo { public uint Size; public long Bytes; public long Items; }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern int SHQueryRecycleBin(string? root, ref BinInfo result);

    public static BinSnapshot Bin()
    {
        var info = new BinInfo { Size = (uint)Marshal.SizeOf<BinInfo>() };
        Marshal.ThrowExceptionForHR(SHQueryRecycleBin(null, ref info));
        return new(info.Bytes, info.Items, info.Items == 0 ? [] : ShellRecycle.Items());
    }

    public static void EmptyBin(BinSnapshot confirmed)
    {
        confirmed.Verify(Bin());
        ShellRecycle.Delete(confirmed.Items);
    }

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
                ShellRecycle.Move(file.FullName);
                moved++;
                audit.Log("Корзина", candidate.Path);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or OperationCanceledException or COMException)
            {
                errors.Add($"{candidate.Path} • {e.Message}");
                audit.Log("Пропуск", candidate.Path, error: e.Message);
            }
        }
        return $"Перемещено в корзину — {moved}. Пропущено — {errors.Count}.\n" + string.Join("\n", errors.Take(5));
    }
}
