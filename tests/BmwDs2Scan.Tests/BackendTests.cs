using BmwDs2Scan.Backends;
using BmwDs2Scan.Ds2;
using BmwDs2Scan.Modules;
using BmwDs2Scan.Simulation;

namespace BmwDs2Scan.Tests;

[TestClass]
public class CatalogTests
{
    private readonly ModuleCatalog _catalog = ModuleCatalog.BuiltIn();

    [TestMethod]
    public void BuiltInListLoads()
    {
        Assert.IsTrue(_catalog.Modules.Count >= 10);
        Assert.AreEqual(_catalog.Modules.Count, _catalog.Modules.Select(m => (m.Address, m.Name)).Distinct().Count());
    }

    [TestMethod]
    public void ModulesAreFoundByNameOrAddress()
    {
        Assert.AreEqual(0x12, _catalog.Find("DME")!.Address);
        Assert.AreEqual(0x12, _catalog.Find("dde")!.Address);
        Assert.AreEqual("SRS", _catalog.Find("0xA4")!.Name);
        Assert.AreEqual("SRS", _catalog.Find("a4")!.Name);
        Assert.AreEqual("Unlisted module", _catalog.Find("0x99")!.Title);
        Assert.IsNull(_catalog.Find("nonsense"));
    }

    [TestMethod]
    public void ChassisFilter()
    {
        var e39 = _catalog.ForChassis("E39").Select(m => m.Name).ToList();
        CollectionAssert.Contains(e39, "SRS");
        CollectionAssert.DoesNotContain(e39, "OBC");
        Assert.AreEqual(_catalog.Modules.Count, _catalog.ForChassis(null).Count());
    }

    [TestMethod]
    public void AUserListReplacesTheBuiltInOne()
    {
        var json = """{ "modules": [ { "address": "0x12", "name": "DME", "sgbd": "MS42", "chassis": ["E39"], "verified": true } ] }""";
        var c = ModuleCatalog.Parse(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(json)));
        Assert.AreEqual("MS42", c.Modules.Single().Sgbd);
        Assert.AreEqual("DME", c.Modules.Single().Title, "title defaults to the name");
    }
}

[TestClass]
public class Ds2BackendTests
{
    private static (Ds2Backend Backend, SimulatedKLine Car) Demo()
    {
        var car = SimulatedKLine.DemoE39();
        var client = new Ds2Client(car, new Ds2Options { AnswerTimeout = TimeSpan.FromMilliseconds(5), ByteTimeout = TimeSpan.FromMilliseconds(5), Gap = TimeSpan.Zero });
        return (new Ds2Backend(client), car);
    }

    [TestMethod]
    public async Task ScanFindsTheModulesOfTheDemoCar()
    {
        var (backend, _) = Demo();
        var results = await backend.ScanAsync(ModuleCatalog.BuiltIn().ForChassis("E39"), null, CancellationToken.None);
        var answered = results.Where(r => r.State == ModuleState.Answered).Select(r => r.Module.Address).Order().ToArray();
        CollectionAssert.AreEqual(new byte[] { 0x00, 0x12, 0x32, 0x44, 0x56, 0x5B, 0x80, 0xA4, 0xD0 }, answered);
        Assert.AreEqual("part 7500001", results.Single(r => r.Module.Address == 0x12).Message);
        Assert.AreEqual(ModuleState.NoAnswer, results.Single(r => r.Module.Address == 0x60).State);
    }

    [TestMethod]
    public async Task IdentShowsThePartNumber()
    {
        var (backend, _) = Demo();
        var r = await backend.IdentAsync(ModuleCatalog.BuiltIn().Find("DME")!, CancellationToken.None);
        Assert.AreEqual("7500001", r.Fields.Single(f => f.Name.StartsWith("Part number", StringComparison.Ordinal)).Value);
        StringAssert.StartsWith(r.Raw, "37 35 30 30 30 30 31");
    }

    [TestMethod]
    public async Task FaultsAreRawThenEmptyAfterClearing()
    {
        var (backend, car) = Demo();
        var srs = ModuleCatalog.BuiltIn().Find("SRS")!;
        var before = await backend.ReadFaultsAsync(srs, CancellationToken.None);
        Assert.IsFalse(before.Decoded);
        Assert.AreEqual("01 22 40 02", before.Raw);
        StringAssert.Contains(before.Note, ".prg");

        await backend.ClearFaultsAsync(srs, CancellationToken.None);
        Assert.AreEqual(1, car.Modules[0xA4].ClearCount);
        var after = await backend.ReadFaultsAsync(srs, CancellationToken.None);
        Assert.AreEqual("The module returned no fault data.", after.Note);
    }

    [TestMethod]
    public async Task UnknownCommandsAreRejectedByTheModule()
    {
        var car = new SimulatedKLine([new SimulatedModule(0x12, [0x31], [])]);
        var client = new Ds2Client(car, new Ds2Options { AnswerTimeout = TimeSpan.FromMilliseconds(5), ByteTimeout = TimeSpan.FromMilliseconds(5), Gap = TimeSpan.Zero });
        Assert.AreEqual(Ds2Status.Rejected, (await client.ExchangeAsync(0x12, 0x99)).Status);
    }

    [TestMethod]
    public void PartNumbersAreFoundInsideOtherBytes()
    {
        Assert.AreEqual("1234567", Ds2Backend.PartNumber([0x01, 0x02, .. "1234567"u8.ToArray(), 0x00]));
        Assert.IsNull(Ds2Backend.PartNumber([0x01, 0x31, 0x32]));
        Assert.AreEqual("··12", Ds2Backend.Printable([0x01, 0xFF, 0x31, 0x32]));
    }

    [TestMethod]
    public void DemoBackendNeedsNoPort()
    {
        using var backend = BackendFactory.Create(BackendKind.Demo, null, null, null, null);
        StringAssert.Contains(backend.Name, "simulated");
        Assert.ThrowsException<ArgumentException>(() => BackendFactory.Create(BackendKind.Ds2, null, null, null, null));
    }
}
