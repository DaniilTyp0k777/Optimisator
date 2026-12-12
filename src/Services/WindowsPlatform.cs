using Microsoft.Win32;
using System.Management;
using System.Globalization;

namespace NexusOptimizer;

public class WindowsPlatform : IPlatform
{
    const string Dvr = @"Software\Microsoft\Windows\CurrentVersion\GameDVR";
    const string Bar = @"Software\Microsoft\GameBar";
    const string Advanced = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
    static readonly Dictionary<string, (string Key, string Name, Setting Target)> Entries = new()
    {
        ["game"] = (Bar, "AutoGameModeEnabled", new("DWord", "1")),
        ["dvr"] = (@"System\GameConfigStore", "GameDVR_Enabled", new("DWord", "0")),
        ["capture"] = (Dvr, "AppCaptureEnabled", new("DWord", "0")),
        ["history"] = (Dvr, "HistoricalCaptureEnabled", new("DWord", "0")),
        ["bar"] = (Bar, "UseNexusForGameBarEnabled", new("DWord", "0")),
        ["glass"] = (@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "EnableTransparency", new("DWord", "0")),
        ["animation"] = (@"Control Panel\Desktop\WindowMetrics", "MinAnimate", new("String", "0")),
        ["taskbar"] = (Advanced, "TaskbarAnimations", new("DWord", "0")),
        ["extensions"] = (@"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager", "SubscribedContent-338393Enabled", new("DWord", "0"))
    };

    public bool Elevated => Machine.Admin();
    public bool Supported => Machine.Supported();
    public string Checkpoint()
    {
        foreach (var key in new[] { @"SOFTWARE\Policies\Microsoft\Windows NT\SystemRestore", @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\SystemRestore" })
        {
            using var settings = Registry.LocalMachine.OpenSubKey(key);
            if (settings?.GetValue("DisableSR") is 1)
                throw new InvalidOperationException("Защита системы отключена.");
        }

        var volume = Wmi.Read("Win32_Volume", "DeviceID,DriveLetter").FirstOrDefault(r =>
            r["DriveLetter"].Equals(Environment.SystemDirectory[..2], StringComparison.OrdinalIgnoreCase));
        var volumeId = volume?.GetValueOrDefault("DeviceID")?.Split('{').Last().TrimEnd('}', '\\');
        if (!Guid.TryParse(volumeId, out var drive) || !Wmi.Read("Win32_ShadowStorage", "Volume").Any(r =>
            r["Volume"].Contains(drive.ToString(), StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("Не удалось подтвердить защиту системного диска. Проверьте хранилище теневых копий и защиту системы.");
        using var restore = new ManagementClass(@"root\default:SystemRestore");
        restore.Get();
        var label = $"NEXUS {Guid.NewGuid():N}";
        using var parameters = restore.GetMethodParameters("CreateRestorePoint");
        parameters["Description"] = label;
        parameters["RestorePointType"] = 12u;
        parameters["EventType"] = 100u;
        using var response = restore.InvokeMethod("CreateRestorePoint", parameters, null);
        if (response?["ReturnValue"] == null)
            throw new IOException("System Restore не вернул результат операции.");
        if (Convert.ToUInt32(response["ReturnValue"]) != 0)
            throw new IOException($"System Restore вернул код {response["ReturnValue"]}. Проверьте защиту системы.");
        var point = Wmi.Read("SystemRestore", "Description,SequenceNumber", @"root\default").FirstOrDefault(r => r["Description"] == label);
        if (point == null) throw new IOException("Новая точка не подтверждена. Проверьте защиту диска и лимит частоты создания точек Windows.");
        return $"{point["SequenceNumber"]} • {label}";
    }

    public Change Inspect(string id)
    {
        if (id is "ultimate" or "parking") return Power.Inspect(id);
        var entry = Entries[id];
        var before = RegistryValue(Registry.CurrentUser, entry.Key, entry.Name);
        if (before.Type != "Absent" && before.Type != entry.Target.Type)
            throw new InvalidDataException($"Неожиданный тип {before.Type}");
        return new(id, before, entry.Target);
    }

    public Setting Read(Change change)
    {
        if (change.Id is "ultimate" or "parking") return Power.Read(change);
        var entry = Entries[change.Id];
        return RegistryValue(Registry.CurrentUser, entry.Key, entry.Name);
    }

    public void Write(Change change, bool reverse)
    {
        if (change.Id is "ultimate" or "parking") Power.Write(change, reverse);
        else
        {
            var entry = Entries[change.Id];
            var value = reverse ? change.Before : entry.Target;
            if (value.Type != "Absent" && value.Type != entry.Target.Type) throw new InvalidDataException();
            SetValue(Registry.CurrentUser, entry.Key, entry.Name, value);
        }
    }

    public static Setting RegistryValue(RegistryKey root, string path, string name)
    {
        using var key = root.OpenSubKey(path);
        var data = key?.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        if (data == null) return new("Absent", "");
        var kind = key!.GetValueKind(name);
        if (kind is not (RegistryValueKind.DWord or RegistryValueKind.String)) throw new InvalidDataException("Тип не поддерживается");
        return new(kind.ToString(), Convert.ToString(data, CultureInfo.InvariantCulture)!);
    }

    public static void SetValue(RegistryKey root, string path, string name, Setting value)
    {
        if (value.Type == "Absent")
        {
            using var existing = root.OpenSubKey(path, true);
            existing?.DeleteValue(name, false);
            return;
        }
        using var key = root.CreateSubKey(path);
        if (value.Type == "DWord") key.SetValue(name, int.Parse(value.Data, CultureInfo.InvariantCulture), RegistryValueKind.DWord);
        else if (value.Type == "String") key.SetValue(name, value.Data, RegistryValueKind.String);
        else throw new InvalidDataException();
    }
}
