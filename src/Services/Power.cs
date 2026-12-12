using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace NexusOptimizer;

public static class Power
{
    public static readonly Guid Ultimate = new("e9a42b02-d5df-448d-aa00-03f14749eb61");
    static readonly Guid Owned = new("9758b043-7c22-4f3e-996d-55cc3958abcf");
    static readonly Guid Processor = new("54533251-82be-4824-96c1-47b60b740d00");
    static readonly Guid Parking = new("0cc5b647-c1df-4637-891a-dec35c318583");
    static readonly Guid Boost = new("be337238-0d82-4146-a960-4f3749d470c7");

    [DllImport("powrprof.dll")]
    static extern uint PowerGetActiveScheme(IntPtr root, out IntPtr scheme);
    [DllImport("powrprof.dll")]
    static extern uint PowerReadACValueIndex(IntPtr root, in Guid scheme, in Guid group, in Guid setting, out uint value);

    public static Guid Active()
    {
        if (PowerGetActiveScheme(IntPtr.Zero, out var ptr) != 0) throw new IOException("Схема недоступна");
        try { return Marshal.PtrToStructure<Guid>(ptr); }
        finally { Marshal.FreeHGlobal(ptr); }
    }

    static Dictionary<Guid, string> Plans()
    {
        var plans = new Dictionary<Guid, string>();
        using var root = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Power\User\PowerSchemes")
            ?? throw new IOException("Не удалось прочитать список схем");
        foreach (var name in root.GetSubKeyNames().Where(n => Guid.TryParse(n, out _)))
        {
            using var scheme = root.OpenSubKey(name);
            var label = scheme?.GetValue("FriendlyName")?.ToString() ?? name;
            if (label.StartsWith('@'))
            {
                var fields = label.Split([',', ';'], 3);
                label = fields.Length == 3 ? fields[2].Trim() : name;
            }
            plans.Add(Guid.Parse(name), label);
        }
        return plans;
    }

    public static string Status()
    {
        var active = Active();
        var boost = PowerReadACValueIndex(IntPtr.Zero, active, Processor, Boost, out var value) == 0 ?
            (value == 0 ? "отключён политикой схемы" : $"индекс {value}") : Wmi.Unknown;
        return $"{Plans().GetValueOrDefault(active, active.ToString())} • CPU Boost AC — {boost}";
    }

    static Setting Minimum(Guid scheme)
    {
        if (PowerReadACValueIndex(IntPtr.Zero, scheme, Processor, Parking, out var value) != 0)
            throw new NotSupportedException("Core Parking недоступен для этой схемы");
        return new("AC", value.ToString());
    }

    public static Change Inspect(string id)
    {
        var active = Active();
        if (id == "parking") return new(id, Minimum(active), new("AC", "100"), active);
        var plans = Plans();
        var target = plans.Keys.OrderByDescending(k => k == active).FirstOrDefault(k => k == Ultimate || k == Owned ||
            plans[k].Equals("Ultimate Performance", StringComparison.OrdinalIgnoreCase) ||
            plans[k].Equals("Максимальная производительность", StringComparison.OrdinalIgnoreCase));
        bool create = target == Guid.Empty;
        if (create) target = Owned;
        return new(id, new("Plan", active.ToString()), new("Plan", target.ToString()), target, create);
    }

    public static Setting Read(Change change) => change.Id == "parking" ?
        Minimum(change.Scheme!.Value) : new("Plan", Active().ToString());

    static void Run(string arguments)
    {
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "powercfg.exe"), arguments)
        { UseShellExecute = false, CreateNoWindow = true };
        using var process = Process.Start(start) ?? throw new IOException("powercfg недоступен");
        process.WaitForExit();
        if (process.ExitCode != 0) throw new IOException($"powercfg {arguments} — код {process.ExitCode}");
    }

    public static void Write(Change change, bool reverse)
    {
        var value = reverse ? change.Before : change.After;
        var scheme = change.Scheme!.Value;
        if (change.Id == "parking")
        {
            if (!reverse && Active() != scheme) throw new IOException("Активная схема изменилась.");
            if (!uint.TryParse(value.Data, out var percent) || percent > 100) throw new InvalidDataException();
            Run($"/setacvalueindex {scheme} {Processor} {Parking} {percent}");
            if (Active() == scheme) Run($"/setactive {scheme}");
            return;
        }
        if (change.Created && scheme != Owned) throw new InvalidDataException();
        if (change.Created && !reverse) Run($"/duplicatescheme {Ultimate} {Owned}");
        Run($"/setactive {Guid.Parse(value.Data)}");
        if (reverse && change.Created && Plans().ContainsKey(Owned))
        {
            Run($"/delete {Owned}");
            if (Plans().ContainsKey(Owned)) throw new IOException("Не удалось удалить копию схемы");
        }
    }
}
