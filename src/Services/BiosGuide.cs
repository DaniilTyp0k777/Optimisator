using System.Net.Http;
using System.Text.Json;

namespace NexusOptimizer;

public record Manual(string Vendor, string Board, string Entry, string Cpu, string Memory, string Pcie, string Boot,
    string Update, string Url, string Support);

public record Advice(string Name, string Value, string Reason, string Effect, Risk Risk, string Menu);

public static class BiosGuide
{
    public const string ManualCheck = "MANUAL VERIFICATION REQUIRED";
    static readonly Manual[] Manuals =
    [
        new("MSI","Z390-A PRO","DEL → F7","OC → CPU Features","OC → Extreme Memory Profile (X.M.P.)",
            "Settings → Advanced → PCI Subsystem Settings","Settings → Advanced → Windows OS Configuration",
            "M-FLASH","https://download.msi.com/archive/mnu_exe/mb/E7B98v1.2.pdf",
            "https://www.msi.com/Motherboard/Z390-A-PRO/support"),
        new("ASUS","PRIME Z390-A","DEL или F2 → F7","Advanced → CPU Configuration → CPU Power Management Configuration",
            "Ai Tweaker → Ai Overclock Tuner → XMP I / II","Advanced → System Agent (SA) Configuration • точный пункт уточните в руководстве",
            "Boot → CSM / Secure Boot","ASUS EZ Flash 3, раздел 3.11.2",
            "https://dlcdnets.asus.com/pub/ASUS/mb/LGA1151/PRIME_Z390-A/E15017_PRIME_Z390-A_UM_V2_WEB.pdf",
            "https://www.asus.com/motherboards-components/motherboards/prime/prime-z390-a/helpdesk_bios/"),
        new("GIGABYTE","Z390 GAMING X","DEL","M.I.T. → Advanced Frequency Settings → Advanced CPU Core Settings",
            "M.I.T. → Advanced Memory Settings → Extreme Memory Profile","M.I.T. → Miscellaneous Settings → Max Link Speed",
            "BIOS → CSM Support / Secure Boot","Q-Flash",
            "https://download.gigabyte.com/FileList/Manual/mb_manual_z390-gaming-x_v1_e.pdf",
            "https://www.gigabyte.com/Motherboard/Z390-GAMING-X-rev-10/support"),
        new("ASRock","Z390 Pro4","F2 или DEL → Advanced Mode","OC Tweaker → CPU Configuration",
            "OC Tweaker → DRAM Configuration • точное расположение XMP зависит от версии",
            "Advanced → Chipset Configuration","Boot → CSM или Security → Secure Boot",
            "Tool → Instant Flash","https://download.asrock.com/Manual/Z390%20Pro4.pdf",
            "https://www.asrock.com/mb/Intel/Z390%20Pro4/index.asp#BIOS")
    ];

    public static string Vendor(string vendor) => vendor.ToUpperInvariant() switch
    {
        "MSI" or "MICRO-STAR INTERNATIONAL CO., LTD." or "MICRO-STAR INTERNATIONAL CO., LTD" => "MSI",
        "ASUSTEK COMPUTER INC." or "ASUS" => "ASUS",
        "ASROCK" or "ASROCK INC." => "ASRock",
        "GIGABYTE TECHNOLOGY CO., LTD." or "GIGABYTE" => "GIGABYTE",
        _ => ""
    };

    public static Manual? Match(string vendor, string board, string bios)
    {
        if (Machine.Known(bios) == null) return null;
        var name = board.ToUpperInvariant() switch
        {
            "Z390-A PRO (MS-7B98)" => "Z390-A PRO",
            "Z390 GAMING X-CF" => "Z390 GAMING X",
            _ => board
        };
        return Manuals.FirstOrDefault(m => m.Vendor == Vendor(vendor) && m.Board.Equals(name, StringComparison.OrdinalIgnoreCase));
    }

    public static IEnumerable<Advice> Checks(Manual m, Machine pc)
    {
        if (pc.Cpu.Contains("9400F", StringComparison.OrdinalIgnoreCase))
        {
            yield return new("Intel Turbo Boost", "Enabled", "До 4,10 ГГц при наличии запаса по температуре, мощности и току. Множитель заблокирован.", "Производительность", Risk.Low, m.Cpu + " → Turbo Mode / Intel Turbo Boost");
            yield return new("Intel SpeedStep / EIST", "Auto или Enabled", "Регулирует частоту по нагрузке и снижает нагрев в простое.", "Рекомендуется", Risk.Low, m.Cpu);
            if (m.Vendor != "ASUS")
                yield return new("Intel Speed Shift", "Сохранить штатное значение", "Процессор может быстрее выбирать рабочую частоту.", "Рекомендуется", Risk.Low, m.Cpu);
            var idle = m.Vendor == "ASRock" ? "Advanced → CPU Configuration" : m.Cpu;
            yield return new("CPU C-States", "Auto", "Состояния простоя экономят энергию и оставляют тепловой запас.", "Влияние на FPS не доказано", Risk.Low, idle);
            if (m.Vendor is "ASRock" or "MSI")
                yield return new("Package C-State Limit", "Штатное значение", "Ограничение сна всего пакета может увеличить нагрев.", "Влияние на FPS не доказано", Risk.Medium, idle);
            if (m.Vendor != "ASUS")
                yield return new("PL1 / PL2", "Штатные лимиты Intel", "Сверьте длительный и краткосрочный лимиты. При снижении частот сначала проверьте охлаждение и температуры под нагрузкой.", "Стабильность", Risk.High, m.Cpu + " → Power Limit");
            if (pc.Memory.Contains("DDR4"))
            {
                yield return new("XMP • частота DDR4", "Только совместимый профиль", "Контроллер i5-9400F штатно поддерживает до DDR4-2666. Сверьте QVL платы и паспорт каждого модуля. Если профиль выходит за пределы спецификации, оставьте Auto.", "Производительность", Risk.Medium, m.Memory);
                yield return new("Тайминги и DRAM Voltage", "Оставить штатными", "Ошибки памяти могут повредить данные. Сверьте значения с паспортом комплекта.", "Стабильность", Risk.High, "Документация → Memory / DRAM. Расположение полей зависит от прошивки.");
                yield return new("Dual Channel", "Проверить парные слоты", "Сверьте схему установки двух модулей в руководстве. Количество модулей само по себе не подтверждает режим.", "Производительность", Risk.Low, "Руководство → установка DIMM. Проверка расположения только при выключенном питании.");
            }
        }
        if (pc.Gpu.Contains("GTX 1070"))
        {
            yield return new("PCIe Link Speed", "Auto", "GTX 1070 использует PCIe 3.0. Сверьте слот и режим линии под нагрузкой, проверьте охлаждение GPU.", "Стабильность", Risk.Low, m.Pcie);
            if (m.Vendor is "GIGABYTE" or "ASRock")
                yield return new("PCIe ASPM", "Оставить штатным", "Управляет питанием линии в простое.", "Влияние на FPS не доказано", Risk.Medium, m.Vendor == "GIGABYTE" ? "Power → PEG ASPM" : m.Pcie);
            if (m.Vendor != "ASUS")
                yield return new("Above 4G Decoding", "Сохранить текущий режим", "Распределение адресного пространства PCIe. Для GTX 1070 Resizable BAR не предлагается.", "Влияние на FPS не доказано", Risk.Medium, m.Vendor == "GIGABYTE" ? "Chipset → Above 4G Decoding" : m.Pcie);
        }
        yield return new("UEFI / CSM / Secure Boot", "Сохранить режим загрузки и защиту", "Переключение режима или изменение ключей может помешать загрузке Windows и вызвать запрос BitLocker.", "Стабильность", Risk.High, m.Boot);
        if (m.Vendor is "ASRock" or "GIGABYTE")
            yield return new("TPM 2.0 / Intel PTT", "Сохранить защиту", "Не очищайте TPM. Он может хранить ключи, необходимые Windows.", "Стабильность", Risk.High, m.Vendor == "GIGABYTE" ? "Peripherals → Intel Platform Trust Technology" : "Security → Intel Platform Trust Technology");
    }

    public static async Task<string> CheckAsus(string installed)
    {
        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        using var result = JsonDocument.Parse(await client.GetStringAsync(
            "https://www.asus.com/support/api/product.asmx/GetPDBIOS?website=global&model=PRIME%20Z390-A"));
        var version = result.RootElement.GetProperty("Result").GetProperty("Obj")[0].GetProperty("Files")[0].GetProperty("Version").GetString();
        if (!int.TryParse(installed, out var local) || !int.TryParse(version, out var remote)) return ManualCheck;
        return $"ASUS PRIME Z390-A • установлена {installed}, первая в каталоге {version}. " +
            (remote > local ? "Найдена более новая версия. Проверьте статус и перечень исправлений." : "Более новая версия не подтверждена.");
    }
}
