using System.ComponentModel;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Input;

namespace NexusOptimizer;

public record Page(string Name, string Icon, string Title);
public record Block(string Tag, string Title, string Detail, params ActionItem[] Actions)
{
    public Field[] Fields { get; init; } = [];
}
public record Hero(string Caption, string Title, string Body, ActionItem Action);
public record Overview(Block[] Left, Block[] Right);
public class Field(string label, string? value = null)
{
    public string Label { get; } = label;
    public string Value { get; set; } = value ?? "";
    public string? Input => Machine.Known(Value);
}

public class ActionItem(string label, Func<Task> run, bool primary = false) : ICommand
{
    public string Label => label;
    public string Color => primary ? "#6656E7" : "#292F42";
    public event EventHandler? CanExecuteChanged { add { } remove { } }
    public bool CanExecute(object? parameter) => true;
    public async void Execute(object? parameter) => await run();
}

public partial class MainViewModel : INotifyPropertyChanged
{
    public Page[] Pages { get; } = [
        new("Dashboard","\uE80F","Обзор системы"), new("Gaming","\uE7FC","Игровые профили"),
        new("System","\uE770","Windows 11"), new("CPU & GPU","\uE950","Процессор и графика"),
        new("Network","\uE968","Сеть"), new("Cleanup","\uE74D","Очистка"),
        new("BIOS Guide","\uE90F","BIOS OPTIMIZATION GUIDE"), new("Benchmarks","\uE9D9","До и после"),
        new("Backup & Restore","\uE777","Резервирование и откат"), new("Settings","\uE713","Настройки")
    ];
    readonly WindowsPlatform system = new();
    readonly Transactions transactions;
    readonly string settings = Path.Combine(Files.Root, "settings.json");
    readonly HashSet<string> custom = [];
    readonly Dictionary<string, Change> state = [];
    readonly Dictionary<string, string> unavailable = [];
    readonly List<Batch> history = [];
    readonly Dictionary<string, Change> pending = [];
    Preferences prefs = new();
    Machine? computer;
    string power = Wmi.Unknown;
    string report = "";
    Page selected;
    public Page Selected
    {
        get => selected;
        set
        {
            if (value == null || selected == value) return;
            selected = value;
            Notify();
            Display();
        }
    }
    public string Access => system.Elevated ? "Администратор" : "Обычный доступ";
    public string BuildVersion { get; } = "v" + typeof(MainViewModel).Assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0];
    public ActionItem Refresh { get; }
    public bool Busy { get; private set; }
    public bool Ready => !Busy;
    public string Status { get; private set; } = "Подготовка";
    public List<object> Content { get; private set; } = [];
    public event PropertyChangedEventHandler? PropertyChanged;
    void Notify([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new(name));

    public MainViewModel()
    {
        selected = Pages[0];
        transactions = new(system, Files.Root);
        Refresh = Do("Обновить", Scan);
    }

    ActionItem Do(string label, Func<Task> run, bool primary = false) => new(label, async () =>
    {
        if (Busy) return;
        Busy = true;
        Status = label + "…";
        Notify(nameof(Status));
        Notify(nameof(Busy));
        Notify(nameof(Ready));
        try
        {
            await run();
            Status = $"Готово  •  {DateTime.Now:T}     /     {prefs.Profile}   •   {prefs.Game}";
        }
        catch (Exception e)
        {
            Status = "Операция прервана • " + e.Message;
            MessageBox.Show(e.Message, "NEXUS OPTIMIZER", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            Busy = false;
            Notify(nameof(Status));
            Notify(nameof(Busy));
            Notify(nameof(Ready));
        }
    }, primary);

    ActionItem Click(string label, Action run, bool primary = false) =>
        Do(label, () => { run(); return Task.CompletedTask; }, primary);
    ActionItem Go(string label, string page) => Click(label, () => Selected = Pages.Single(p => p.Name == page));
    ActionItem Open(string label, string target) => Click(label, () => Launch(target));
    static void Launch(string target) => Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
    static void Tell(string text) => MessageBox.Show(text, "NEXUS OPTIMIZER", MessageBoxButton.OK, MessageBoxImage.Information);
    static bool Confirm(string text) => MessageBox.Show(text, "Подтверждение • NEXUS", MessageBoxButton.YesNo,
        MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;

    async Task Scan()
    {
        await Task.Run(() =>
        {
            prefs = File.Exists(settings) ? Files.Read<Preferences>(settings) : new();
            if (prefs.Profile is not ("Safe" or "Gaming" or "Custom"))
                prefs = prefs with { Profile = "Safe" };
            computer = Machine.Scan(prefs);
            try { power = Power.Status(); }
            catch (Exception e) { power = e.Message; }
            state.Clear();
            unavailable.Clear();
            foreach (var id in Catalog.All.Keys)
            {
                try { state[id] = system.Inspect(id); }
                catch (Exception e) { unavailable[id] = e.Message; }
            }
            history.Clear();
            pending.Clear();
            history.AddRange(transactions.History().Select(h => h.Batch));
            foreach (var c in history.SelectMany(h => h.Pending)) pending.TryAdd(c.Id, c);
        });
        Display();
    }

    void Save(Preferences next)
    {
        Files.Save(settings, next);
        prefs = next;
        Display();
    }

    void Display()
    {
        if (computer == null) return;
        try
        {
            Content = Selected.Name switch
            {
                "Dashboard" => Dashboard(computer),
                "Gaming" => Gaming(computer),
                "System" => SystemPage(computer),
                "CPU & GPU" => Hardware(computer),
                "BIOS Guide" => Bios(computer),
                "Cleanup" => CleanupPage(),
                "Network" => NetworkPage(),
                "Backup & Restore" => Backup(),
                "Benchmarks" => Benchmarks(),
                _ => Settings()
            };
        }
        catch (Exception e) { Content = [new Block("ОШИБКА", "Данные недоступны", e.Message)]; }
        Notify(nameof(Content));
    }

    string[] Selection => prefs.Profile == "Custom" ? custom.ToArray() : Catalog.Profile(prefs.Profile);
    static string Describe(Change c) => $"{Catalog.All[c.Id].Name} • {c.Before} → {c.After}";

    async Task Optimize(string? id = null)
    {
        await Scan();
        var ids = id == null ? Selection : [id];
        if (ids.Length == 0) { Tell("Выберите параметры в Custom."); return; }
        var plan = transactions.Preview(ids);
        if (plan.Count == 0) { Tell("Выбранные параметры уже настроены."); return; }
        string changes = string.Join("\n\n", plan.Select(c =>
        {
            var meta = Catalog.All[c.Id];
            return $"{Describe(c)} • {meta.Risk}\n{meta.Description} {meta.Effect}";
        }));
        string reboot = plan.Any(c => Catalog.All[c.Id].RequiresReboot) ? "После записи перезагрузите ПК." : "Перезагрузка не требуется.";
        if (!Confirm($"{computer!.OS}\n{power}\n{computer.AntiCheats}\n\n{changes}\n\n{reboot}\nБудет создана точка восстановления и журнал. Применить?")) return;
        try
        {
            report = await Task.Run(() => transactions.Apply(plan, id == null ? prefs.Profile : "Custom"));
            Tell(report + "\n" + reboot);
        }
        finally { await Scan(); }
    }

    ActionItem Rollback(string? id = null) => Do(id == null ? "RESTORE DEFAULTS" : "Откатить", async () =>
    {
        var plan = Transactions.RestorePlan(history, id);
        var names = plan.Select(c => $"{Catalog.All[c.Id].Name} → {c.Before}");
        if (!Confirm("Восстановить значения из журнала?\n" + string.Join("\n", names))) return;
        try
        {
            report = await Task.Run(() => transactions.Restore(id, plan));
            Tell(report + "\nДля обновления оболочки и игровых компонентов перезагрузите ПК.");
        }
        finally { await Scan(); }
    });

    Block TweakCard(Tweak t)
    {
        var tag = $"{t.Category.ToUpperInvariant()}    /    {t.Risk.ToString().ToUpperInvariant()}    /    " +
            (t.RequiresReboot ? "ПЕРЕЗАГРУЗКА" : "БЕЗ ПЕРЕЗАГРУЗКИ");
        var actions = new List<ActionItem>();
        var text = $"{t.Description} {t.Effect}\n";
        if (state.TryGetValue(t.Id, out var c))
        {
            var original = pending.GetValueOrDefault(t.Id)?.Before ?? c.Before;
            text += $"Сейчас   {c.Before}     /     Исходное   {original}     /     Цель   {c.After}";
            if (c.Before != c.After && !pending.ContainsKey(t.Id))
            {
                actions.Add(Do("Применить", () => Optimize(t.Id)));
                if (prefs.Profile == "Custom")
                    actions.Add(Click(custom.Contains(t.Id) ? "Убрать из профиля" : "Выбрать", () =>
                    {
                        if (!custom.Add(t.Id)) custom.Remove(t.Id);
                        Display();
                    }, custom.Contains(t.Id)));
            }
            else if (c.Before == c.After) text += "   •   Настроено";
        }
        else text += unavailable.GetValueOrDefault(t.Id, "Недоступно");
        if (pending.ContainsKey(t.Id)) actions.Add(Rollback(t.Id));
        return new(tag, t.Name, text, actions.ToArray());
    }

    List<object> Dashboard(Machine pc)
    {
        var modes = new[] { "Safe", "Gaming", "Custom" }.Select(mode =>
            Click(mode.ToUpperInvariant() + " MODE", () => Save(prefs with { Profile = mode }), prefs.Profile == mode));
        var count = state.Count(p => p.Value.Before == p.Value.After);
        var description = string.Join(" • ", Selection.Select(id => Catalog.All[id].Name));
        var blocks = new List<object>
        {
            new Hero($"{prefs.Profile.ToUpperInvariant()} MODE   /   {prefs.Game.ToUpperInvariant()}",
                pending.Count == 0 ? "Подготовка к игре" : $"В журнале изменений — {pending.Count}",
                $"{count} из {Catalog.All.Count} параметров совпадают с целевыми. Перед записью вы увидите список изменений.",
                Do("OPTIMIZE MY PC",() => Optimize(),true)),
            new Overview([new("CPU",pc.Cpu, power),new("ПАМЯТЬ",pc.Ram,pc.Disk)],
                [new("GPU","Графический адаптер",pc.Gpu),new("WINDOWS",pc.OS,$"Резервных копий — {history.Count}")]),
            new Block("ПРОФИЛЬ","Набор изменений",description.Length > 0 ? description : "Выберите параметры ниже.",modes.ToArray()),
            new Block("ДИАГНОСТИКА","Защита и совместимость",$"{pc.Security}\n{pc.AntiCheats}\nСлужбы, драйверы и защита Windows остаются под управлением системы. Обновления античитов могут менять требования.",
                Go("Резервные копии","Backup & Restore"),Go("Выбрать игру","Gaming"),Go("Очистка","Cleanup"))
        };
        blocks.AddRange(Catalog.All.Values.Where(t => prefs.Profile == "Custom" || Selection.Contains(t.Id)).Select(TweakCard));
        return blocks;
    }

    List<object> Backup()
    {
        var list = new List<object>
        {
            new Block("SYSTEM RESTORE","Защита системного диска",
                "Каждое применение требует новой подтверждённой точки Windows. При ограничении частоты дождитесь следующего разрешённого создания.",
                Open("Защита системы",Path.Combine(Environment.SystemDirectory,"SystemPropertiesProtection.exe")),
                Open("Восстановление Windows",Path.Combine(Environment.SystemDirectory,"rstrui.exe"))),
            new Block("ЖУРНАЛ", $"Активных изменений — {pending.Count}",report.Length > 0 ? report : "Откат идёт в обратном порядке. Внешние изменения отмечаются как конфликт.",
                Rollback(),Click("Открыть журнал",() =>
                {
                    if (File.Exists(transactions.LogPath))
                        Process.Start(Path.Combine(Environment.SystemDirectory,"notepad.exe"),$"\"{transactions.LogPath}\"");
                    else Tell("Журнал ещё пуст.");
                }),Click("Папка данных",() => { Directory.CreateDirectory(Files.Root); Launch(Files.Root); }))
        };
        foreach (var batch in history)
            list.Add(new Block(batch.Profile, $"{batch.Date.LocalDateTime:g} • осталось {batch.Pending.Count}",
                $"{batch.RestorePoint}\n" + string.Join("\n", batch.Original.Select(Describe))));
        list.AddRange(pending.Keys.Select(k => TweakCard(Catalog.All[k])));
        return list;
    }
}
