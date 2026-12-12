using Microsoft.VisualBasic.FileIO;
using System.Globalization;
using System.Net.NetworkInformation;

namespace NexusOptimizer;

public record PingResult(DateTimeOffset Date, string Host, double Loss, double? Mean, long? Max, double? Jitter)
{
    public override string ToString() => $"{Date.LocalDateTime:g} • {Host} • потери {Loss:P0} • среднее {Mean?.ToString("F1") ?? "—"} мс • макс. {Max?.ToString() ?? "—"} мс • jitter {Jitter?.ToString("F1") ?? "—"} мс";
}

public static class Network
{
    public static string Interfaces() => string.Join("\n\n", NetworkInterface.GetAllNetworkInterfaces()
        .Where(n => n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
        .OrderByDescending(n => n.OperationalStatus == OperationalStatus.Up)
        .Select(n => $"{n.Name} • {n.OperationalStatus} • {n.Speed / 1000000} Мбит/с\n{n.Description}\nDNS   {string.Join(", ", n.GetIPProperties().DnsAddresses)}"));

    public static async Task<PingResult> Test(string host)
    {
        if (Uri.CheckHostName(host) == UriHostNameType.Unknown) throw new ArgumentException("Нужен IP или имя одного узла.");
        var address = (await System.Net.Dns.GetHostAddressesAsync(host).WaitAsync(TimeSpan.FromSeconds(5))).First();
        using var ping = new Ping();
        var times = new List<long>();
        var deltas = new List<double>();
        long? previous = null;
        const int count = 10;
        for (int i = 0; i < count; i++)
        {
            var reply = await ping.SendPingAsync(address, 1000);
            if (reply.Status == IPStatus.Success)
            {
                times.Add(reply.RoundtripTime);
                if (previous.HasValue) deltas.Add(Math.Abs(reply.RoundtripTime - previous.Value));
                previous = reply.RoundtripTime;
            }
            else previous = null;
            await Task.Delay(150);
        }
        return new(DateTimeOffset.Now, host, 1 - times.Count / (double)count,
            times.Count == 0 ? null : times.Average(), times.Count == 0 ? null : times.Max(),
            deltas.Count == 0 ? null : deltas.Average());
    }
}

public record Frames(double Fps, double Low, double Time, int Count)
{
    public static Frames Import(string path)
    {
        using var csv = new TextFieldParser(path);
        csv.SetDelimiters(",");
        var header = csv.ReadFields() ?? throw new InvalidDataException("Пустой CSV");
        int column = Array.FindIndex(header, s => s is "MsBetweenPresents" or "msBetweenPresents" or "FrameTime");
        if (column < 0) throw new InvalidDataException("Нужна колонка MsBetweenPresents или FrameTime (мс).");
        var identity = new[] { "Application", "ProcessID", "SwapChainAddress" }.Select(s => Array.IndexOf(header, s)).Where(i => i >= 0).ToArray();
        var values = new List<double>();
        string? stream = null;
        while (!csv.EndOfData)
        {
            var row = csv.ReadFields()!;
            if (row.Length != header.Length) throw new InvalidDataException("Повреждён CSV.");
            var key = string.Join("|", identity.Select(i => row[i]));
            stream ??= key;
            if (stream != key) throw new InvalidDataException("Выберите запись одного процесса и одной цепочки вывода.");
            if (row[column] is "NA" or "") continue;
            if (!double.TryParse(row[column], NumberStyles.Float, CultureInfo.InvariantCulture, out double value)
                || !double.IsFinite(value) || value < 0) throw new InvalidDataException("Некорректная длительность кадра.");
            if (value > 0) values.Add(value);
        }
        if (values.Count < 100) throw new InvalidDataException("Нужно от 100 кадров.");
        var slow = values.OrderDescending().Take((int)Math.Ceiling(values.Count / 100d)).Average();
        return new(1000 / values.Average(), 1000 / slow, values.Average(), values.Count);
    }
    public override string ToString() => $"{Count} кадров • {Fps:F1} FPS • 1% low {Low:F1} • {Time:F2} мс";
}

public record Measurement(DateTimeOffset Date, string Profile, string Game, double? RamGb, double? Cpu, double? Gpu,
    PingResult? Ping, Frames? Frames)
{
    public static List<Measurement> History(string path) =>
        File.Exists(path) ? Files.Read<List<Measurement>>(path) : [];

    public async Task AppendAsync(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        // Lock a separate file because Files.Save atomically replaces the history.
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                using var exclusive = File.Open(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
                var history = History(path);
                history.Add(this);
                Files.Save(path, history);
                return;
            }
            catch (IOException e) when ((e.HResult & 0xffff) == 32 && attempt < 40)
            {
                await Task.Delay(50);
            }
        }
    }

    static double? Number(string? s) => double.TryParse(s, out var n) ? n : null;
    public static Measurement Take(Preferences prefs, PingResult? ping, Frames? frames)
    {
        var ram = Wmi.Read("Win32_OperatingSystem", "TotalVisibleMemorySize,FreePhysicalMemory").FirstOrDefault();
        var used = (Number(ram.Value("TotalVisibleMemorySize")) - Number(ram.Value("FreePhysicalMemory"))) / 1048576;
        var cpu = Wmi.Read("Win32_PerfFormattedData_PerfOS_Processor", "PercentProcessorTime", filter: "WHERE Name='_Total'").FirstOrDefault();
        var engines = Wmi.Read("Win32_PerfFormattedData_GPUPerformanceCounters_GPUEngine", "Name,UtilizationPercentage")
            .Where(r => r["Name"].Contains("engtype_3D") && r["Name"].Contains("luid_"))
            .GroupBy(r => r["Name"].Split("luid_").Last()).Select(g => g.Sum(r => Number(r["UtilizationPercentage"]) ?? 0)).ToList();
        return new(DateTimeOffset.Now, prefs.Profile, prefs.Game, used, Number(cpu.Value("PercentProcessorTime")),
            engines.Count == 0 ? null : Math.Min(100, engines.Max()), ping, frames);
    }
    public override string ToString() => $"{Date.LocalDateTime:g} • {Profile} • {Game}\n" +
        $"RAM {RamGb?.ToString("F1") ?? "—"} ГБ   /   CPU {Cpu?.ToString("F0") ?? "—"}%   /   GPU 3D max {Gpu?.ToString("F0") ?? "—"}%\n" +
        (Frames?.ToString() ?? "Нет данных PresentMon") + "\n" + (Ping?.ToString() ?? "Нет замера сети");

    public static string Processes()
    {
        var rows = Wmi.Read("Win32_PerfFormattedData_PerfProc_Process", "Name,IDProcess,PercentProcessorTime,WorkingSetPrivate");
        var lines = rows.Where(r => r["IDProcess"] != "0").OrderByDescending(r => Number(r["PercentProcessorTime"]))
            .ThenByDescending(r => Number(r["WorkingSetPrivate"])).Select(r =>
            {
                var name = r["Name"].Split('#')[0];
                var purpose = name.ToLowerInvariant() switch
                {
                    "chrome" or "msedge" or "firefox" => "Браузер • сохраните вкладки, можно закрыть вручную",
                    "discord" or "teams" => "Связь • завершите звонок перед закрытием",
                    "steam" or "epicgameslauncher" => "Игровая платформа • оставьте для запуска игр",
                    "explorer" => "Оболочка Windows • оставить",
                    "svchost" => "Узел служб Windows • оставить",
                    _ => Machine.Protected(name) ? "Защищённый компонент • оставить" : "Назначение не подтверждено • оставить"
                };
                return $"{name}  ·  PID {r["IDProcess"]}    CPU {Number(r["PercentProcessorTime"]) / Environment.ProcessorCount:F1}%   RAM {Number(r["WorkingSetPrivate"]) / 1048576:F0} МБ\n{purpose}";
            });
        return rows.Count == 0 ? Wmi.Unknown : string.Join("\n\n", lines);
    }
}
