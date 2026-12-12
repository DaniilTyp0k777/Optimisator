using Microsoft.Win32;
using System.Management;
using System.Security.Principal;
using System.Runtime.InteropServices;

namespace NexusOptimizer;

public static class Wmi
{
    public const string Unknown = "Нет данных";
    public static List<Dictionary<string, string>> Read(string table, string columns,
        string scope = @"root\cimv2", string filter = "")
    {
        var rows = new List<Dictionary<string, string>>();
        try
        {
            using var search = new ManagementObjectSearcher(scope, $"SELECT {columns} FROM {table} {filter}");
            search.Options.Timeout = TimeSpan.FromSeconds(10);
            using var items = search.Get();
            foreach (ManagementObject item in items)
            {
                using (item)
                {
                    var row = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var key in columns.Split(','))
                        row[key] = item[key]?.ToString()?.Trim() ?? Unknown;
                    rows.Add(row);
                }
            }
        }
        catch (Exception e) when (e is ManagementException or UnauthorizedAccessException or
            System.Runtime.InteropServices.COMException or TimeoutException)
        { rows.Clear(); }
        return rows;
    }

    public static string Value(this Dictionary<string, string>? row, string key) =>
        row?.GetValueOrDefault(key) is { Length: > 0 } s ? s : Unknown;
}

public record Machine(string OS, string Cpu, string Gpu, string Ram, string Disk, string Vendor,
    string Board, string Firmware, string BiosDate, string Memory, string Security,
    string Services, string AntiCheats, string Games, string Boot)
{
    [DllImport("kernel32.dll")]
    static extern bool GetFirmwareType(out uint firmwareType);

    public static bool Admin()
    {
        using var current = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(current).IsInRole(WindowsBuiltInRole.Administrator);
    }

    public static bool Supported() => Environment.Is64BitOperatingSystem && OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000)
        && Wmi.Read("Win32_OperatingSystem", "ProductType").FirstOrDefault().Value("ProductType") == "1";

    public static string? Known(string? s) => string.IsNullOrWhiteSpace(s) || s == Wmi.Unknown ||
        s.ToLowerInvariant() is "default string" or "system product name" or "unknown" or "none" or "not applicable" ||
        s.StartsWith("To be filled", StringComparison.OrdinalIgnoreCase) ? null : s.Trim();

    public static readonly string[] AntiCheatNames = ["FACEIT", "vgc", "vgk", "EasyAntiCheat", "BEService", "BEDaisy", "BattlEye"];
    public static readonly string[] Critical = ["WinDefend","wuauserv","MpsSvc","CryptSvc","Audiosrv",
        "Dhcp","Dnscache","PlugPlay","RpcSs","Winmgmt","Steam Client Service", ..AntiCheatNames];
    public static bool Protected(string name) => Critical.Any(s => name.Contains(s, StringComparison.OrdinalIgnoreCase));

    static string Reg(string key, string value)
    {
        try { return Registry.GetValue(@"HKEY_LOCAL_MACHINE\" + key, value, null)?.ToString() ?? Wmi.Unknown; }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException or System.Security.SecurityException) { return Wmi.Unknown; }
    }

    public static string Scheduler =>
        "Win32PrioritySeparation = " + Reg(@"SYSTEM\CurrentControlSet\Control\PriorityControl", "Win32PrioritySeparation") +
        " • HwSchMode = " + Reg(@"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode") +
        "\nПараметры планировщика показаны как значения реестра. Поддержку HAGS проверьте на странице параметров графики.";
    public static Machine Scan(Preferences prefs)
    {
        var cpu = Wmi.Read("Win32_Processor", "Name,NumberOfCores,NumberOfLogicalProcessors").FirstOrDefault();
        var gpu = Wmi.Read("Win32_VideoController", "Name,DriverVersion,Status");
        var os = Wmi.Read("Win32_OperatingSystem", "Caption,BuildNumber,TotalVisibleMemorySize").FirstOrDefault();
        var board = Wmi.Read("Win32_BaseBoard", "Manufacturer,Product").FirstOrDefault();
        var bios = Wmi.Read("Win32_BIOS", "SMBIOSBIOSVersion,ReleaseDate").FirstOrDefault();
        var date = bios.Value("ReleaseDate");
        var memory = Wmi.Read("Win32_PhysicalMemory", "Capacity,SMBIOSMemoryType,ConfiguredClockSpeed,DeviceLocator");
        var modules = memory.Select(row =>
        {
            var type = row["SMBIOSMemoryType"] switch { "26" => "DDR4", "34" => "DDR5", "24" => "DDR3", "30" => "LPDDR4", _ => Wmi.Unknown };
            return $"{row["DeviceLocator"]} • {type} • {row["ConfiguredClockSpeed"]} MT/s";
        });
        double gb = memory.Sum(row => double.TryParse(row["Capacity"], out var bytes) ? bytes / 1073741824 : 0);
        var ram = gb > 0 ? $"{gb:0.#} ГБ • {memory.Count} мод." : Wmi.Unknown;
        if (gb == 0)
        {
            var system = Wmi.Read("Win32_ComputerSystem", "TotalPhysicalMemory").FirstOrDefault();
            if (long.TryParse(system.Value("TotalPhysicalMemory"), out var total) && total > 0)
                ram = $"{total / 1073741824d:0.#} ГБ • данные Windows";
            else if (long.TryParse(os.Value("TotalVisibleMemorySize"), out var visible) && visible > 0)
                ram = $"{visible / 1048576d:0.#} ГБ доступно ОС";
        }
        var tpm = Wmi.Read("Win32_Tpm", "SpecVersion,IsEnabled_InitialValue", @"root\CIMV2\Security\MicrosoftTpm").FirstOrDefault();
        var defender = Wmi.Read("MSFT_MpComputerStatus", "RealTimeProtectionEnabled", @"root\Microsoft\Windows\Defender").FirstOrDefault();
        var services = Wmi.Read("Win32_Service", "Name,State,DisplayName");
        var drivers = Wmi.Read("Win32_SystemDriver", "Name,State,DisplayName");
        string Service(Dictionary<string, string> row) => row["DisplayName"] + " • " + row["State"];
        var anti = services.Concat(drivers).Where(row => AntiCheatNames.Any(s =>
            row["Name"].Contains(s, StringComparison.OrdinalIgnoreCase))).Select(Service).ToList();
        var drive = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory)!);
        var firmware = GetFirmwareType(out var type) ? type switch { 1 => "Legacy BIOS", 2 => "UEFI", _ => Wmi.Unknown } : Wmi.Unknown;
        var secure = Reg(@"SYSTEM\CurrentControlSet\Control\SecureBoot\State", "UEFISecureBootEnabled") switch
        {
            "1" => "Secure Boot включён",
            "0" => "Secure Boot выключен",
            _ => "Secure Boot • " + Wmi.Unknown
        };
        var boot = $"{firmware} • {secure}";
        var security = $"{boot}   /   TPM {tpm.Value("SpecVersion")} • Enabled {tpm.Value("IsEnabled_InitialValue")}" +
            $"\nDefender • защита в реальном времени {defender.Value("RealTimeProtectionEnabled")}";
        return new($"{os.Value("Caption")} • {os.Value("BuildNumber")}",
            $"{cpu.Value("Name")} • {cpu.Value("NumberOfCores")}C / {cpu.Value("NumberOfLogicalProcessors")}T",
            gpu.Count == 0 ? Wmi.Unknown : string.Join("\n", gpu.Select(g => $"{g["Name"]} • {g["DriverVersion"]} • {g["Status"]}")),
            ram, $"{drive.Name}   {drive.AvailableFreeSpace / 1073741824d:N1} ГБ свободно",
            Known(board.Value("Manufacturer")) ?? prefs.Vendor ?? Wmi.Unknown,
            Known(board.Value("Product")) ?? prefs.Board ?? Wmi.Unknown,
            Known(bios.Value("SMBIOSBIOSVersion")) ?? prefs.Bios ?? Wmi.Unknown,
            date.Length >= 8 && char.IsDigit(date[0]) ? $"{date[6..8]}.{date[4..6]}.{date[..4]}" : Wmi.Unknown,
            memory.Count == 0 ? Wmi.Unknown : string.Join("\n", modules), security,
            services.Count == 0 ? Wmi.Unknown : string.Join("\n", services.OrderByDescending(r => Protected(r["Name"])).ThenBy(r => r["Name"]).Select(Service)),
            anti.Count == 0 ? "Античиты не обнаружены или недоступны" : string.Join("\n", anti),
            GamesFinder.Find(prefs), boot);
    }
}
