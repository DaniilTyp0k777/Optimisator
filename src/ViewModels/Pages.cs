using Microsoft.Win32;
using System.Diagnostics;

namespace NexusOptimizer;

public partial class MainViewModel
{
    string? processes;
    string? services;
    string? adapters;
    string? gpuInfo;
    readonly Field host = new("Адрес сервера или шлюза");
    PingResult? ping;
    Frames? frames;
    readonly string measurements = Path.Combine(Files.Root, "measurements.json");
    List<Candidate>? files;
    (long Bytes, long Count)? bin;
    readonly string verified = Path.Combine(Files.Root, "bios.json");
    string? comparison;

    ActionItem GamePath(string exe, string label) => Do(label, async () =>
    {
        var dialog = new OpenFileDialog { Filter = $"{exe}|{exe}" };
        if (dialog.ShowDialog() != true) return;
        if (!GamesFinder.Valid(dialog.FileName, exe)) throw new InvalidDataException("Выберите локальный файл " + exe);
        Save(exe == GamesFinder.Cs2 ? prefs with { Cs2 = dialog.FileName } : prefs with { Fortnite = dialog.FileName });
        await Scan();
    });

    List<object> Gaming(Machine pc)
    {
        var actions = new[] { "Counter-Strike 2", "Fortnite", "Universal Gaming" }.Select(name =>
            Click(name, () => Save(prefs with { Game = name }), prefs.Game == name));
        var tips = prefs.Game switch
        {
            "Counter-Strike 2" => "GTX 1070 • сравните Reflex On и Off в одинаковой сцене. Начните с низкого MSAA, уменьшите детализацию частиц при упоре в GPU. Для проверки 1% low повторите один и тот же демофайл.",
            "Fortnite" => "Сравните Performance Mode и DX12 после прогрева шейдеров на одном маршруте. Снизьте тени и эффекты, проверьте Reflex On. Подберите устойчивый предел FPS.",
            _ => "Сначала запишите базовый замер. При загрузке GPU около 100% сравните снижение качества графики и ограничение FPS. При упоре в CPU проверьте фоновые задачи."
        };
        return [
            new Block("ИГРА",prefs.Game,tips,actions.ToArray()),
            new Block("STEAM   /   EPIC GAMES","Пути к играм",pc.Games,GamePath(GamesFinder.Cs2,"Выбрать CS2"),GamePath(GamesFinder.Fortnite,"Выбрать Fortnite")),
            new Block("WINDOWS","Режим игры и запись","Проверьте фактическое состояние в Windows. Политики и версии Game Bar могут переопределять настройки пользователя.",
                Open("Game Mode","ms-settings:gaming-gamemode"),Open("Game Bar","ms-settings:gaming-gamebar"),
                Open("Запись","ms-settings:gaming-gamedvr"),Go("Замеры","Benchmarks")),
            ..Catalog.All.Values.Where(t => t.Category == "Gaming").Select(TweakCard)
        ];
    }

    List<object> SystemPage(Machine pc)
    {
        var result = new List<object>
        {
            new Block("ДИАГНОСТИКА","Приложения и службы",
                "В Windows проверьте разрешения фоновой работы у каждого приложения. Оставьте игровые компоненты и системные службы активными. Дополнительные диагностические данные можно изменить в параметрах конфиденциальности.",
                Open("Приложения","ms-settings:appsfeatures"),Open("Диагностика","ms-settings:privacy-feedback"),
                Open("Диспетчер задач",Path.Combine(Environment.SystemDirectory,"Taskmgr.exe"))),
            new Block("МОНИТОРИНГ","Состояние процессов и служб","Процессы упорядочены по CPU и объёму частной памяти.",
                Do("Процессы",async () => { processes = await Task.Run(Measurement.Processes); services = null; Display(); }),
                Click("Службы",() => { services = pc.Services; processes = null; Display(); }),
                Click("Скрыть список",() => { services = processes = null; Display(); }))
        };
        if (processes != null || services != null)
            result.Add(new Block("ТОЛЬКО ЧТЕНИЕ", processes == null ? "Службы" : "Процессы", processes ?? services!));
        result.AddRange(Catalog.All.Values.Where(t => t.Category == "System").Select(TweakCard));
        return result;
    }

    static void NvidiaPanel()
    {
        var panel = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"NVIDIA Corporation\Control Panel Client\nvcplui.exe");
        if (File.Exists(panel)) Launch(panel);
        else Process.Start(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"),
            @"shell:AppsFolder\NVIDIACorp.NVIDIAControlPanel_56jybvy8sckqj!NVIDIACorp.NVIDIAControlPanel");
    }

    static async Task<string> NvidiaStatus()
    {
        var path = Path.Combine(Environment.SystemDirectory, "nvidia-smi.exe");
        if (!File.Exists(path)) return "nvidia-smi недоступен. Проверьте датчики в ПО производителя.";
        using var p = Process.Start(new ProcessStartInfo(path, "--query-gpu=name,pstate,temperature.gpu,clocks.gr --format=csv")
        { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true })!;
        var output = await p.StandardOutput.ReadToEndAsync().WaitAsync(TimeSpan.FromSeconds(10));
        if (p.ExitCode != 0) throw new IOException("Не удалось получить показания NVIDIA.");
        return output;
    }

    List<object> Hardware(Machine pc) =>
    [
        new Block("ПИТАНИЕ",pc.Cpu,$"{power}\n{Machine.Scheduler}\nПриоритет и привязка потоков остаются штатными. Сравните нагрев и частоты процессора под одинаковой нагрузкой.",
            Open("Электропитание","ms-settings:powersleep"),Open("Графика","ms-settings:display-advancedgraphics"),Go("BIOS","BIOS Guide")),
        new Block("ДРАЙВЕР   /   СТАТУС",pc.Gpu,
            "NVIDIA → Управление параметрами 3D → Программные настройки → Режим управления электропитанием. Сравните обычный режим с максимальной производительностью только для игры. Политика драйвера проверяется вручную.\n" + gpuInfo,
            Click("NVIDIA Control Panel",NvidiaPanel),Do("Состояние GPU",async () => { gpuInfo = await NvidiaStatus(); Display(); })),
        ..Catalog.All.Values.Where(t => t.Category == "Power").Select(TweakCard)
    ];

    List<object> NetworkPage() =>
    [
        new Block("ICMP    /    10 ЗАПРОСОВ","Проверка соединения",ping?.ToString() ?? "Сервер может фильтровать ICMP. Jitter — средняя абсолютная разница соседних успешных ответов.",
            Do("Запустить тест",async () => { ping = await Network.Test(host.Value.Trim()); Display(); },true)) { Fields = [host] },
        new Block("АДАПТЕРЫ","Подключение и DNS",adapters ?? "Проверьте активный интерфейс и скорость согласования линии.",
            Do("Проверить",async () => { adapters = await Task.Run(Network.Interfaces); Display(); })),
        new Block("ПРОТОКОЛЫ","CS2 и Fortnite используют преимущественно UDP",
            "TCPNoDelay управляет объединением сегментов TCP, TcpAckFrequency — частотой подтверждений. Для UDP оба неприменимы. NetworkThrottlingIndex и SystemResponsiveness относятся к мультимедийной нагрузке. QoS полезен при подтверждённой конкуренции за канал. Сравните показатели с фоновыми загрузками и без них.")
    ];

    async Task PreviewFiles()
    {
        files = await Task.Run(Cleanup.Scan);
        bin = Cleanup.Bin();
        Display();
    }

    List<object> CleanupPage()
    {
        var output = new List<object>
        {
            new Block("ПРЕДПРОСМОТР","Временные файлы",
                "Проверяются только старые файлы вида tmp1234.tmp в корне двух папок Temp. Минимальный возраст — 7 дней. Проверьте список. Восстановление файлов выполняется из корзины.",
                Do("Сканировать",PreviewFiles,true))
        };
        if (files == null || bin == null) return output;
        foreach (var group in files.GroupBy(f => Path.GetDirectoryName(f.Path)!))
        {
            var selectedFiles = group.ToArray();
            output.Add(new Block("TEMP", group.Key, $"{group.Count()} файлов • {group.Sum(f => f.Bytes) / 1048576d:F2} МБ\n" +
                string.Join("\n", group.Select(f => $"{Path.GetFileName(f.Path)}   {f.Bytes / 1024d:N1} КБ")),
                Do("В корзину", async () =>
                {
                    if (!Confirm($"Переместить показанные файлы ({selectedFiles.Length}) в корзину? RESTORE DEFAULTS не возвращает файлы.")) return;
                    await Task.Run(transactions.Checkpoint);
                    try { Tell(Cleanup.Recycle(selectedFiles, transactions)); }
                    finally { await PreviewFiles(); }
                })));
        }
        if (files.Count == 0) output.Add(new Block("TEMP", "Подходящих файлов нет", "Недоступные папки пропущены."));
        output.Add(new Block("НЕОБРАТИМО", "Корзина", $"{bin.Value.Count} объектов • {bin.Value.Bytes / 1048576d:N1} МБ на всех дисках. Очистка удаляет также ваши прежние файлы.",
            Open("Просмотреть корзину", "shell:RecycleBinFolder"), Do("Очистить корзину", async () =>
            {
                if (Cleanup.Bin() != bin) throw new IOException("Содержимое изменилось. Повторите сканирование.");
                if (!Confirm("Безвозвратно удалить ВСЁ содержимое корзины на всех дисках? Точка восстановления не возвращает личные файлы.")) return;
                await Task.Run(transactions.Checkpoint);
                if (Cleanup.Bin() != bin) throw new IOException("Корзина изменилась, повторите проверку.");
                try
                {
                    Cleanup.EmptyBin();
                    transactions.Log("Очистка корзины", $"Осталось объектов — {Cleanup.Bin().Count}");
                }
                catch (Exception e) { transactions.Log("Корзина", "Ошибка", error: e.Message); throw; }
                finally { await PreviewFiles(); }
            })));
        return output;
    }

    List<object> Benchmarks()
    {
        var list = File.Exists(measurements) ? Files.Read<List<Measurement>>(measurements) : [];
        var result = new List<object>
        {
            new Block("PRESENTMON   /   CSV","Снимок показателей",
                "Снимите показатели до и после в одинаковых условиях. CSV для одной игры и одного swap chain. Один замер расходует текущие данные CSV и теста сети.\n" +
                (frames?.ToString() ?? "CSV не выбран") + "\n" + (ping?.ToString() ?? "Нет теста сети"),
                Click("Импорт CSV",() =>
                {
                    var picker = new OpenFileDialog { Filter = "PresentMon|*.csv" };
                    if (picker.ShowDialog() == true) { frames = Frames.Import(picker.FileName); Display(); }
                }),Go("Тест сети","Network"),
                Do("Сохранить замер",async () =>
                {
                    list.Add(await Task.Run(() => Measurement.Take(prefs,ping,frames)));
                    Files.Save(measurements,list);
                    frames = null;
                    ping = null;
                    Display();
                },true))
        };
        if (list.Count >= 2) result.Add(new Overview([new("ПРЕДЫДУЩИЙ", "До", list[^2].ToString())], [new("ПОСЛЕДНИЙ", "После", list[^1].ToString())]));
        else if (list.Count == 1) result.Add(new Block("ПЕРВЫЙ ЗАМЕР", "До", list[0].ToString()));
        result.AddRange(list.AsEnumerable().Reverse().Skip(2).Select(m => new Block("ИСТОРИЯ", m.Game, m.ToString())));
        return result;
    }

    List<object> Settings() =>
    [
        new Block("ДОСТУП",Access,"Диагностика доступна при обычном запуске. Для применения закройте приложение и запустите его от имени администратора под той же учётной записью. Подтверждение потребуется и в программе."),
        new Block("ЛОКАЛЬНЫЕ ДАННЫЕ","Профиль, пути и замеры",Files.Root,
            Go("Изменить профиль","Dashboard"),Go("Настроить пути","Gaming"),
            Do("Сбросить настройки приложения",async () =>
            {
                if (!Confirm("Сбросить профиль, пути и введённые данные платы?")) return;
                custom.Clear();
                Save(new());
                await Scan();
            }))
    ];
}
