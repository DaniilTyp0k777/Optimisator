using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Text.Json;

namespace NexusOptimizer.Tests;

[TestClass]
public class OptimizerTests
{
    class Platform : IPlatform
    {
        public bool Supported { get; set; } = true;
        public bool Elevated { get; set; } = true;
        public bool DenyRestore { get; set; }
        public string? FailAfter { get; set; }
        public string? Ignore { get; set; }
        public int Checkpoints { get; private set; }
        public List<string> Writes { get; } = [];
        public Dictionary<string, Setting> Values { get; } = new()
        {
            ["glass"] = new("DWord", "1"),
            ["animation"] = new("String", "1"),
            ["ultimate"] = new("Plan", "original"),
            ["parking"] = new("AC", "20")
        };
        public string Checkpoint()
        {
            if (DenyRestore) throw new IOException("unverified");
            return (++Checkpoints).ToString();
        }

        public Change Inspect(string id)
        {
            Setting target = id switch
            {
                "game" => new("DWord", "1"),
                "animation" => new("String", "0"),
                "ultimate" => new("Plan", "ultimate"),
                "parking" => new("AC", "100"),
                _ => new("DWord", "0")
            };
            return new(id, Values.GetValueOrDefault(id, new("Absent", "")), target);
        }

        public Setting Read(Change c) => Inspect(c.Id).Before;

        public void Write(Change c, bool reverse)
        {
            if (Checkpoints == 0) throw new InvalidOperationException();
            Writes.Add((reverse ? "-" : "+") + c.Id);
            if (Ignore == c.Id) return;
            var value = reverse ? c.Before : c.After;
            if (value.Type == "Absent") Values.Remove(c.Id);
            else Values[c.Id] = value;
            if (!reverse && c.Id == FailAfter) throw new IOException("partial");
        }
    }

    readonly string root = Path.Combine(Path.GetTempPath(), "NexusTests", Guid.NewGuid().ToString());
    readonly Platform platform = new();
    Transactions Journal => new(platform, root);
    string Apply(params string[] ids) => Journal.Apply(Journal.Preview(ids), "Safe");
    Change[] RestorePlan(string? id = null) => Transactions.RestorePlan(Journal.History().Select(h => h.Batch), id);
    string Restore(string? id = null) => Journal.Restore(id, RestorePlan(id));

    [TestMethod]
    public void StalePreferencesRequireRefreshBeforeSaving()
    {
        var path = Path.Combine(root, "settings.json");
        var initial = Preferences.Load(path);
        var gaming = initial with { Profile = "Gaming" };
        initial.SaveIfCurrent(path, gaming);
        Assert.ThrowsException<InvalidOperationException>(() =>
            initial.SaveIfCurrent(path, initial with { Game = "Fortnite" }));
        var refreshed = Preferences.Load(path);
        refreshed.SaveIfCurrent(path, refreshed with { Game = "Fortnite" });
        Assert.AreEqual(gaming with { Game = "Fortnite" }, Preferences.Load(path));
    }

    [TestMethod]
    public void RestoreRejectsChangesAddedAfterConfirmation()
    {
        Apply("glass");
        var plan = RestorePlan();
        Apply("animation");
        Assert.ThrowsException<InvalidOperationException>(() => Journal.Restore(null, plan));
        CollectionAssert.AreEqual(new[] { "+glass", "+animation" }, platform.Writes);
        Assert.AreEqual(2, RestorePlan().Length);
    }

    [TestCleanup]
    public void Cleanup()
    {
        if (Directory.Exists(root)) Directory.Delete(root, true);
    }

    [TestMethod]
    public void PreviewIsReadOnly()
    {
        Assert.AreEqual(3, Journal.Preview(Catalog.Profile("Safe")).Count);
        Assert.IsFalse(Directory.Exists(root));
        Assert.AreEqual(0, platform.Checkpoints);
        Assert.AreEqual(0, platform.Writes.Count);
    }

    [TestMethod]
    public void PersistedSnapshotIncludesValuesAndPoint()
    {
        Apply("glass", "game");
        var saved = Journal.History().Single().Batch;
        Assert.AreEqual(2, saved.Pending.Count);
        Assert.AreEqual("1", saved.RestorePoint);
        Assert.AreEqual(new Setting("DWord", "1"), saved.Original.First().Before);
        Assert.IsTrue(File.ReadAllText(Journal.LogPath).Contains("glass"));
    }

    [TestMethod]
    public void RestoresKindsAndDeletesOnlyAbsentValues()
    {
        Apply("glass", "animation", "game");
        Restore("glass");
        Assert.AreEqual(new Setting("DWord", "1"), platform.Values["glass"]);
        Assert.AreEqual(new Setting("String", "0"), platform.Values["animation"]);
        Restore();
        Assert.IsFalse(platform.Values.ContainsKey("game"));
        Assert.AreEqual(new Setting("String", "1"), platform.Values["animation"]);
        Assert.AreEqual(0, Journal.History().Single().Batch.Pending.Count);
    }

    [TestMethod]
    public void DeniesNonAdmin()
    {
        platform.Elevated = false;
        Assert.ThrowsException<UnauthorizedAccessException>(() => Apply("game"));
        Assert.AreEqual(0, platform.Checkpoints);
        Assert.AreEqual(0, platform.Writes.Count);
    }

    [TestMethod]
    public void DeniesUnsupportedSystem()
    {
        platform.Supported = false;
        Assert.ThrowsException<PlatformNotSupportedException>(() => Apply("game"));
        Assert.AreEqual(0, platform.Writes.Count);
    }

    [TestMethod]
    public void RequiresVerifiedCheckpoint()
    {
        platform.DenyRestore = true;
        Assert.ThrowsException<IOException>(() => Apply("game"));
        Assert.AreEqual(0, platform.Writes.Count);
        Assert.AreEqual(0, Journal.History().Count());
    }

    [TestMethod]
    public void PartialWriteRollsBackInReverseAndStops()
    {
        platform.FailAfter = "game";
        Assert.ThrowsException<InvalidOperationException>(() => Apply("glass", "game", "animation"));
        CollectionAssert.AreEqual(new[] { "+glass", "+game", "-game", "-glass" }, platform.Writes);
        Assert.AreEqual("1", platform.Values["glass"].Data);
        Assert.IsFalse(platform.Values.ContainsKey("game"));
    }

    [TestMethod]
    public void DetectsUnsuccessfulWrites()
    {
        platform.Ignore = "animation";
        Assert.ThrowsException<InvalidOperationException>(() => Apply("glass", "animation"));
        Assert.AreEqual("1", platform.Values["glass"].Data);
    }

    [TestMethod]
    public void RepeatingApplyAndRestoreIsIdempotent()
    {
        Apply("game", "game");
        Apply("game");
        Restore();
        Restore();
        Assert.AreEqual(1, platform.Checkpoints);
        CollectionAssert.AreEqual(new[] { "+game", "-game" }, platform.Writes);
    }

    [TestMethod]
    public void RejectsStaleConfirmation()
    {
        var plan = Journal.Preview(["glass"]);
        platform.Values["glass"] = new("DWord", "0");
        Assert.ThrowsException<InvalidOperationException>(() => Journal.Apply(plan, "Safe"));
        Assert.AreEqual(0, platform.Writes.Count);
    }

    [TestMethod]
    public void ConflictOnlyBlocksDependentSettingsAcrossBatches()
    {
        Apply("glass", "ultimate");
        Apply("parking");
        platform.Values["parking"] = new("AC", "50");
        StringAssert.Contains(Restore(), "Конфликт");
        Assert.AreEqual("1", platform.Values["glass"].Data);
        Assert.AreEqual("ultimate", platform.Values["ultimate"].Data);
        platform.Values["parking"] = new("AC", "100");
        Restore();
        Assert.AreEqual("original", platform.Values["ultimate"].Data);
    }

    [TestMethod]
    public void PreservesExternalChangesAndAllowsRetry()
    {
        Apply("game");
        platform.Values["game"] = new("DWord", "2");
        StringAssert.Contains(Restore(), "Конфликт");
        Assert.AreEqual(1, Journal.History().Single().Batch.Pending.Count);
        platform.Values["game"] = new("DWord", "1");
        Restore();
        Assert.IsFalse(platform.Values.ContainsKey("game"));
    }

    [TestMethod]
    public void RepeatingGamingOnExistingUltimatePlanPreservesParkingBackup()
    {
        platform.Values["ultimate"] = new("Plan", "ultimate");
        Apply("ultimate", "parking");
        Apply("ultimate", "parking");
        Assert.AreEqual(1, platform.Checkpoints);
        Restore();
        Assert.AreEqual("20", platform.Values["parking"].Data);
        CollectionAssert.AreEqual(new[] { "+parking", "-parking" }, platform.Writes);
    }

    [TestMethod]
    public void PowerDependsOnSelectedScheme()
    {
        Apply("parking", "ultimate");
        Assert.ThrowsException<InvalidOperationException>(() => Restore("ultimate"));
        Restore();
        CollectionAssert.AreEqual(new[] { "+ultimate", "+parking", "-parking", "-ultimate" }, platform.Writes);
        Assert.AreEqual("20", platform.Values["parking"].Data);
        Assert.AreEqual("original", platform.Values["ultimate"].Data);
    }

    [TestMethod]
    public void CatalogRejectsMissingFieldsAndInvalidDefaults()
    {
        Assert.ThrowsException<JsonException>(() => Catalog.Parse("[{}]"));
        var t = Catalog.All["game"] with { Risk = Risk.High };
        Assert.ThrowsException<InvalidDataException>(() => Catalog.Parse(JsonSerializer.Serialize(new[] { t })));
        Assert.IsTrue(Catalog.Profile("Safe").All(id => Catalog.All[id].Risk == Risk.Low));
        Assert.AreEqual(0, Catalog.Profile("Custom").Length);
    }

    [TestMethod]
    [DataRow("WinDefend")]
    [DataRow("wuauserv")]
    [DataRow("MpsSvc")]
    [DataRow("FACEITService")]
    [DataRow("vgc")]
    [DataRow("vgk")]
    [DataRow("EasyAntiCheat_EOS")]
    [DataRow("BEService")]
    [DataRow("Steam Client Service")]
    public void ServiceAndDriverNamesAreNeverActions(string name)
    {
        Assert.IsTrue(Machine.Protected(name));
        Assert.ThrowsException<InvalidDataException>(() => Apply(name));
        Assert.AreEqual(0, platform.Writes.Count);
    }

    [TestMethod]
    public void RequiresExactBoardVendorAndVersion()
    {
        Assert.IsNull(BiosGuide.Match("MSI", "Z390-A PRO MAX", "1"));
        Assert.IsNull(BiosGuide.Match("ASUS", "Z390-A PRO", "1"));
        Assert.IsNull(BiosGuide.Match("MSI", "Z390-A PRO", ""));
        Assert.IsNotNull(BiosGuide.Match("MSI", "Z390-A PRO (MS-7B98)", "1"));
        Assert.IsNotNull(BiosGuide.Match("Gigabyte", "Z390 GAMING X-CF", "F10"));
    }

    [TestMethod]
    public void FrameTimesProduceWeightedAverageAndSlowTail()
    {
        Directory.CreateDirectory(root);
        var path = Path.Combine(root, "sample.csv");
        File.WriteAllLines(path, ["Application,MsBetweenPresents", .. Enumerable.Repeat("cs2.exe,10", 99), "cs2.exe,20"]);
        var frames = Frames.Import(path);
        Assert.AreEqual(50d, frames.Low);
        Assert.AreEqual(1000 / 10.1, frames.Fps, .001);
        File.AppendAllText(path, "another.exe,20\n");
        Assert.ThrowsException<InvalidDataException>(() => Frames.Import(path));
    }

    [TestMethod]
    public void ReadOnlyWindowsIntegration()
    {
        var machine = Machine.Scan(new());
        Assert.IsTrue(machine.OS.Contains("Windows"), machine.OS);
        Console.WriteLine(machine.OS);
        Assert.AreNotEqual(Wmi.Unknown, machine.Ram);
        Assert.IsFalse(Power.Status().StartsWith('@'));
        var windows = new WindowsPlatform();
        foreach (var id in Catalog.All.Keys.Where(id => id != "parking"))
            Assert.AreEqual(windows.Inspect(id).Before, windows.Read(windows.Inspect(id)));
        Assert.IsNotNull(Measurement.Take(new(), null, null));
        Assert.IsNotNull(Network.Interfaces());
    }

    [TestMethod]
    public async Task ConcurrentMeasurementSavesKeepExistingAndNewEntries()
    {
        var path = Path.Combine(root, "measurements.json");
        var first = new Measurement(DateTimeOffset.Now, "Safe", "CS2", null, null, null, null, null);
        Files.Save(path, new[] { first });
        var second = first with { Profile = "Gaming" };
        var third = first with { Game = "Fortnite" };
        await Task.WhenAll(Task.Run(() => second.AppendAsync(path)), Task.Run(() => third.AppendAsync(path)));
        CollectionAssert.AreEquivalent(new[] { first, second, third }, Measurement.History(path));
    }

    [TestMethod]
    public void RecyclingRequiresShellEvidence()
    {
        var sink = new RecycleProgress();
        Assert.ThrowsException<OperationCanceledException>(() => sink.PreDeleteItem(0, IntPtr.Zero));
        sink.PreDeleteItem(0x80, IntPtr.Zero);
        sink.PostDeleteItem(0x80, IntPtr.Zero, 0, IntPtr.Zero);
        Assert.IsFalse(sink.Confirmed);
        sink.PostDeleteItem(0x80, IntPtr.Zero, -1, new IntPtr(1));
        Assert.IsFalse(sink.Confirmed);
        sink.PostDeleteItem(0x80, IntPtr.Zero, 0, new IntPtr(1));
        Assert.IsTrue(sink.Confirmed);
    }

    [TestMethod]
    public void RecycleBinRejectsSameSizeReplacementWithSameName()
    {
        var snapshot = new BinSnapshot(128, 1, [new("tmp1.tmp", "first")]);
        snapshot.Verify(new BinSnapshot(128, 1, [new("tmp1.tmp", "first")]));
        var replaced = new BinSnapshot(128, 1, [new("tmp1.tmp", "second")]);
        Assert.ThrowsException<IOException>(() => snapshot.Verify(replaced));
    }

    [TestMethod]
    public void CleanupPreviewReadsNativeRecycleBinOnX64()
    {
        var info = NexusOptimizer.Cleanup.Bin();
        Assert.IsTrue(info.Bytes >= 0 && info.Count >= 0);
        Assert.IsNotNull(NexusOptimizer.Cleanup.Scan());
    }
}
