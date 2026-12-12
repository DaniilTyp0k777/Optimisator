namespace NexusOptimizer;

public partial class MainViewModel
{
    record FirmwareSnapshot(DateTimeOffset Date, string Board, string Version, string Memory, string Boot);

    async Task Verify()
    {
        await Scan();
        var pc = computer!;
        var current = new FirmwareSnapshot(DateTimeOffset.Now, pc.Board, pc.Firmware, pc.Memory, pc.Boot);
        var prior = File.Exists(verified) ? Files.Read<FirmwareSnapshot>(verified) : null;
        Files.Save(verified, current);
        if (prior == null || prior.Board != current.Board || Machine.Known(current.Board) == null)
            comparison = "Сохранён первый снимок для сравнения. Повторите проверку после перезагрузки.";
        else
        {
            string Diff(string name, string before, string after) => before.Contains(Wmi.Unknown) || after.Contains(Wmi.Unknown)
                ? $"{name} • {BiosGuide.ManualCheck}" : before == after ? $"{name} • без изменений" : $"{name} • {before} → {after}";
            comparison = $"Сравнение с {prior.Date.LocalDateTime:g}\n" +
                Diff("Версия (возможен ручной ввод)", prior.Version, current.Version) + "\n" +
                Diff("Память SMBIOS", prior.Memory, current.Memory) + "\n" + Diff("Загрузка", prior.Boot, current.Boot);
        }
        Display();
    }

    List<object> Bios(Machine pc)
    {
        var vendor = new Field("Производитель", Machine.Known(pc.Vendor));
        var model = new Field("Точная модель", Machine.Known(pc.Board));
        var version = new Field("Версия BIOS", Machine.Known(pc.Firmware));
        var result = new List<object>
        {
            new Block("SMBIOS   /   WMI",$"{pc.Vendor} • {pc.Board}",
                $"BIOS {pc.Firmware}   /   {pc.BiosDate}\n{pc.Cpu}\n{pc.Ram}\n{pc.Memory}\n{pc.Security}\n{comparison}",
                Do("VERIFY BIOS SETTINGS",Verify,true)),
            new Block("ЕСЛИ ДАННЫЕ НЕДОСТУПНЫ","Уточнить конфигурацию",
                "Заполните пропуски по маркировке и экрану UEFI. Значения из Windows имеют приоритет. Введённые вручную сведения не подтверждают изменение прошивки.",
                Do("Сохранить",async () =>
                {
                    Save(prefs with { Vendor = vendor.Input, Board = model.Input, Bios = version.Input });
                    await Scan();
                })) { Fields = [vendor,model,version] }
        };
        var guide = BiosGuide.Match(pc.Vendor, pc.Board, pc.Firmware);
        if (guide == null)
        {
            var link = BiosGuide.Vendor(pc.Vendor) switch
            {
                "ASUS" => "https://www.asus.com/support/download-center/",
                "MSI" => "https://www.msi.com/support",
                "GIGABYTE" => "https://www.gigabyte.com/Support",
                "ASRock" => "https://www.asrock.com/support/",
                _ => null
            };
            result.Add(new Block("BIOS UPDATE ASSISTANT", "Нет подтверждённого руководства для этой конфигурации",
                $"Проверьте модель, ревизию и версию BIOS. {BiosGuide.ManualCheck}",
                link == null ? [] : [Open("Сайт производителя", link)]));
            return result;
        }
        result.Add(new Block("ПЕРЕД ПРОВЕРКОЙ", "Сверьте модель, ревизию и поддержку CPU и RAM",
            "Проверьте способ возврата, наличие ключа восстановления BitLocker и сфотографируйте исходные значения. При сомнениях выйдите без сохранения. Меняйте по одному параметру, затем проверяйте загрузку, температуры CPU и GPU и стабильность памяти. RESTORE DEFAULTS работает только с Windows."));
        var links = new List<ActionItem>
        {
            Open("Руководство производителя",guide.Url),
            Open("Сравнить версии",guide.Support)
        };
        if (guide.Vendor == "ASUS")
            links.Add(Do("Проверить каталог ASUS", async () => Tell(await BiosGuide.CheckAsus(pc.Firmware))));
        result.Add(new Block("BIOS UPDATE ASSISTANT", guide.Update,
            $"Текущая версия {pc.Firmware}. Сравните её с версией для вашей ревизии на сайте производителя. Инструкции в разделе {guide.Update} руководства. Обновление оправдано исправлениями безопасности, совместимости или стабильности. Потеря питания при прошивке может вывести плату из строя.",
            links.ToArray()));
        foreach (var tip in BiosGuide.Checks(guide, pc))
        {
            var warning = tip.Risk == Risk.High ? "\nВысокий риск потери данных или загрузки. Только сверка значений." : "";
            result.Add(new Block($"{tip.Risk.ToString().ToUpperInvariant()}   /   {tip.Effect}   /   НУЖНА ПЕРЕЗАГРУЗКА",
                tip.Name, $"{BiosGuide.ManualCheck}\n{tip.Value} • {tip.Reason}\n{guide.Board} • доступность зависит от ревизии и прошивки.{warning}",
                Click("HOW TO FIND IN BIOS", () => Tell(
                    $"1. Сверьте ревизию {guide.Board} с руководством.\n2. Перезапустите ПК. При старте нажмите {guide.Entry}.\n" +
                    $"3. Найдите {tip.Menu}. Название может отличаться.\n4. Сфотографируйте исходное состояние. {tip.Reason}\n" +
                    (tip.Risk == Risk.High ? "5. Выйдите без сохранения." :
                    "5. Проверьте совместимость и возможность возврата. Сохраняйте только одно проверенное изменение через Save & Exit. При сомнениях выйдите без сохранения.\n6. Проверьте стабильность и повторите VERIFY BIOS SETTINGS.")))));
        }
        return result;
    }
}
