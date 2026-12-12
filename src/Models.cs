using System.Text.Json;
using System.Text.Json.Serialization;

namespace NexusOptimizer;

public enum Risk { Low, Medium, High }
public record Tweak(string Id, string Name, string Category, Risk Risk, string Description,
    string Effect, bool RequiresReboot, bool EnabledByDefault)
{
    public bool RequiresAdmin => true;
    public bool Reversible => true;
    public bool RequiresRestorePoint => true;
}

public static class Catalog
{
    public static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    public static readonly Dictionary<string, Tweak> All = Load();
    public static string[] Profile(string mode) => All.Values.Where(t => t.Risk != Risk.High &&
        (mode == "Safe" && t.EnabledByDefault || mode == "Gaming" && (t.EnabledByDefault || t.Id is "ultimate" or "parking")))
        .Select(t => t.Id).ToArray();

    public static Dictionary<string, Tweak> Parse(string source)
    {
        var items = JsonSerializer.Deserialize<Tweak[]>(source, Json) ?? throw new InvalidDataException();
        if (items.Length == 0 || items.Any(t => string.IsNullOrWhiteSpace(t.Id) ||
            string.IsNullOrWhiteSpace(t.Name) || string.IsNullOrWhiteSpace(t.Effect) ||
            !Enum.IsDefined(t.Risk) || (t.EnabledByDefault && t.Risk != Risk.Low)))
            throw new InvalidDataException("Некорректная конфигурация");
        return items.ToDictionary(t => t.Id);
    }

    static Dictionary<string, Tweak> Load()
    {
        using var file = typeof(Catalog).Assembly.GetManifestResourceStream("NexusOptimizer.Configuration.tweaks.json");
        using var reader = new StreamReader(file!);
        return Parse(reader.ReadToEnd());
    }
}

public record Preferences(string? Cs2 = null, string? Fortnite = null, string? Board = null,
    string? Bios = null, string? Vendor = null, string Profile = "Safe", string Game = "Universal Gaming")
{
    public static Preferences Load(string path)
    {
        var saved = File.Exists(path) ? Files.Read<Preferences>(path) : new();
        return saved.Profile is "Safe" or "Gaming" or "Custom" ? saved : saved with { Profile = "Safe" };
    }

    public void SaveIfCurrent(string path, Preferences next)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var exclusive = File.Open(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        if (Load(path) != this)
            throw new InvalidOperationException("Настройки изменились в другом окне. Нажмите «Обновить» и повторите действие.");
        Files.Save(path, next);
    }
}

public static class Files
{
    public static readonly string Root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NexusOptimizer");

    public static void Save<T>(string path, T data)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + "." + Guid.NewGuid() + ".tmp";
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, data, Catalog.Json);
                stream.Flush(true);
            }
            File.Move(temp, path, true);
        }
        finally { File.Delete(temp); }
    }

    public static T Read<T>(string path) =>
        JsonSerializer.Deserialize<T>(File.ReadAllText(path), Catalog.Json) ?? throw new InvalidDataException(path);
}
