using System.Text.Json;

namespace NexusOptimizer;

public record Setting(string Type, string Data)
{
    public override string ToString() => Type switch
    {
        "Absent" => "Отсутствует",
        "Plan" => Data,
        "AC" => Data + "%",
        _ => $"{Data} ({Type})"
    };
}
public record Change(string Id, Setting Before, Setting After, Guid? Scheme = null, bool Created = false);
public record Batch(DateTimeOffset Date, string Version, string RestorePoint, string Profile,
    List<Change> Pending, List<Change> Original);

public interface IPlatform
{
    bool Elevated { get; }
    bool Supported { get; }
    string Checkpoint();
    Change Inspect(string id);
    Setting Read(Change change);
    void Write(Change change, bool reverse);
}

public class Transactions(IPlatform system, string root)
{
    readonly string backups = Path.Combine(root, "Backups");
    readonly string logs = Path.Combine(root, "Logs");
    public string LogPath => Path.Combine(logs, "operations.jsonl");

    IDisposable Lock()
    {
        Directory.CreateDirectory(root);
        return File.Open(Path.Combine(root, "operation.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    }

    public IEnumerable<(string Path, Batch Batch)> History()
    {
        if (!Directory.Exists(backups)) yield break;
        foreach (string path in Directory.GetFiles(backups, "*.json").OrderDescending())
            yield return (path, Files.Read<Batch>(path));
    }

    public void Log(string action, string result, Change? change = null, string? error = null)
    {
        var entry = new
        {
            Date = DateTimeOffset.Now,
            Action = action,
            Change = change,
            Result = result,
            Error = error,
            Reboot = change != null && Catalog.All[change.Id].RequiresReboot
        };
        AuditFile.Append(LogPath, JsonSerializer.Serialize(entry));
    }

    public List<Change> Preview(IEnumerable<string> ids)
    {
        var active = History().SelectMany(h => h.Batch.Pending).Select(c => c.Id).ToHashSet();
        var plan = new List<Change>();
        foreach (var id in ids.Distinct().OrderBy(id => id == "ultimate" ? 0 : id == "parking" ? 2 : 1))
        {
            if (!Catalog.All.TryGetValue(id, out var t) || t.Risk == Risk.High) throw new InvalidDataException(id);
            var change = system.Inspect(id);
            if (id == "parking" && plan.Any(c => c.Id == "ultimate"))
            {
                // Read and back up the new scheme's AC value only after activation.
                plan.Add(change with { Before = new("Pending", "После смены схемы"), Scheme = null });
                continue;
            }
            if (change.Before == change.After) continue;
            if (id == "ultimate" && active.Contains("parking"))
                throw new InvalidOperationException("Сначала отмените Core Parking для текущей схемы.");
            if (active.Contains(id)) throw new InvalidOperationException($"{t.Name} уже есть в журнале. Проверьте откат.");
            plan.Add(change);
        }
        return plan;
    }

    void Guard()
    {
        if (!system.Supported) throw new PlatformNotSupportedException("Для изменений нужна Windows 11 x64.");
        if (!system.Elevated) throw new UnauthorizedAccessException("Запустите от имени администратора этой же учётной записи.");
    }

    public string Checkpoint()
    {
        Guard();
        try
        {
            var result = system.Checkpoint();
            Log("System Restore", result);
            return result;
        }
        catch (Exception e)
        {
            Log("System Restore", "Ошибка", error: e.Message);
            throw;
        }
    }

    public string Apply(List<Change> confirmed, string profile)
    {
        using var exclusive = Lock();
        Guard();
        if (!Preview(confirmed.Select(c => c.Id)).SequenceEqual(confirmed))
            throw new InvalidOperationException("Состояние изменилось. Повторите проверку.");
        if (confirmed.Count == 0) return "Уже настроено.";
        var point = Checkpoint();
        var batch = new Batch(DateTimeOffset.UtcNow, typeof(Transactions).Assembly.GetName().Version!.ToString(), point, profile, [], []);
        var path = Path.Combine(backups, $"{batch.Date:yyyyMMdd_HHmmss_fffffff}.json");
        Change? current = null;
        try
        {
            foreach (var request in confirmed)
            {
                var item = request.Before.Type == "Pending" ? system.Inspect(request.Id) : request;
                if (item.Id == "parking" && confirmed.Find(c => c.Id == "ultimate") is { } selected &&
                    item.Scheme != selected.Scheme)
                    throw new IOException("Активная схема изменилась после подтверждения.");
                if (item.Before == item.After) continue;
                current = item;
                if (system.Read(item) != item.Before) throw new IOException("Состояние изменилось после проверки");
                batch.Pending.Add(item);
                batch.Original.Add(item);
                Files.Save(path, batch);
                system.Write(item, false);
                if (system.Read(item) != item.After) throw new IOException("Проверка записи не пройдена.");
                Log("Применение", "Проверено", item);
            }
            return $"Проверено изменений — {batch.Pending.Count}. Точка восстановления {point}.";
        }
        catch (Exception e)
        {
            var result = Undo(path, batch, null);
            Log("Применение", "Ошибка", current, e.Message);
            throw new InvalidOperationException($"{e.Message}\nАвтоматический откат\n{result}", e);
        }
    }

    public static Change[] RestorePlan(IEnumerable<Batch> batches, string? id) =>
        batches.SelectMany(batch => batch.Pending).Where(change => id == null || change.Id == id).ToArray();

    public string Restore(string? id, IReadOnlyList<Change> confirmed)
    {
        using var exclusive = Lock();
        Guard();
        var history = History().ToList();
        if (!RestorePlan(history.Select(h => h.Batch), id).SequenceEqual(confirmed))
            throw new InvalidOperationException("Журнал изменился. Проверьте список повторно.");
        if (id == "ultimate" && history.Any(h => h.Batch.Pending.Any(c => c.Id == "parking")))
            throw new InvalidOperationException("Сначала верните Core Parking или выберите полный откат.");
        var report = new List<string>();
        foreach (var (path, batch) in history)
        {
            if (!batch.Pending.Any(c => id == null || c.Id == id)) continue;
            report.Add(Undo(path, batch, id, () => history.Any(h => h.Batch.Pending.Any(c => c.Id == "parking"))));
        }
        return report.Count == 0 ? "Нет активных изменений" : string.Join("\n", report);
    }

    string Undo(string path, Batch batch, string? id, Func<bool>? parkingPending = null)
    {
        var lines = new List<string>();
        foreach (var item in batch.Pending.AsEnumerable().Reverse().ToArray())
        {
            if (id != null && item.Id != id) continue;
            try
            {
                if (item.Id == "ultimate" && (parkingPending?.Invoke() ?? batch.Pending.Any(c => c.Id == "parking")))
                    throw new IOException("Сначала восстановите Core Parking.");
                var actual = system.Read(item);
                if (actual != item.Before && actual != item.After) throw new IOException("Конфликт с внешним изменением");
                if (actual != item.Before || item.Created) system.Write(item, true);
                if (system.Read(item) != item.Before) throw new IOException("Ошибка проверки отката");
                var updated = batch.Pending.Where(c => c != item).ToList();
                Files.Save(path, batch with { Pending = updated });
                batch.Pending.Remove(item);
                Log("Откат", "Проверено", item);
                lines.Add($"{Catalog.All[item.Id].Name} • восстановлено и проверено, {item.Before}");
            }
            catch (Exception e)
            {
                lines.Add($"{item.Id} • ошибка, {e.Message}");
                try { Log("Откат", "Ошибка", item, e.Message); }
                catch (Exception logError) when (logError is IOException or UnauthorizedAccessException)
                {
                    lines.Add("Журнал недоступен");
                }
            }
        }
        return string.Join("\n", lines);
    }
}
