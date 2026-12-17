using BmwDs2Scan.Ds2;
using BmwDs2Scan.Hardware;
using BmwDs2Scan.Simulation;

namespace BmwDs2Scan.Tests;

[TestClass]
public class Ds2FrameTests
{
    [TestMethod]
    public void IdentRequestForTheEngineModule()
    {
        // 0x12 ^ 0x04 ^ 0x00 = 0x16
        CollectionAssert.AreEqual(new byte[] { 0x12, 0x04, 0x00, 0x16 }, Ds2Frame.Build(0x12, [0x00]));
        Assert.AreEqual("12 04 00 16", Ds2Frame.Hex(Ds2Frame.Build(0x12, [0x00])));
    }

    [TestMethod]
    public void ValidityChecksLengthAndChecksum()
    {
        var frame = Ds2Frame.Build(0xA4, [0xA0, 0x01, 0x02]);
        Assert.IsTrue(Ds2Frame.IsValid(frame));
        var badChecksum = (byte[])frame.Clone();
        badChecksum[^1] ^= 1;
        Assert.IsFalse(Ds2Frame.IsValid(badChecksum));
        var badLength = (byte[])frame.Clone();
        badLength[1]++;
        Assert.IsFalse(Ds2Frame.IsValid(badLength));
        Assert.IsFalse(Ds2Frame.IsValid([0x12, 0x02]));
    }

    [TestMethod]
    public void ResponseSplitsStatusAndData()
    {
        var r = Ds2Response.Parse(Ds2Frame.Build(0x12, [0xA0, 0x37, 0x35]));
        Assert.AreEqual(Ds2Status.Ok, r.Status);
        CollectionAssert.AreEqual(new byte[] { 0x37, 0x35 }, r.Data);
        Assert.ThrowsException<Ds2Exception>(() => Ds2Response.Parse([0x12, 0x04, 0xA0, 0x00]));
    }
}

[TestClass]
public class Ds2ClientTests
{
    private static readonly Ds2Options Fast = new()
    {
        AnswerTimeout = TimeSpan.FromMilliseconds(5),
        ByteTimeout = TimeSpan.FromMilliseconds(5),
        Gap = TimeSpan.Zero,
    };

    private static (Ds2Client Client, SimulatedKLine Line, List<string> Trace) Setup(bool echo = true, Ds2Options? options = null)
    {
        var line = SimulatedKLine.DemoE39();
        if (!echo) line = new SimulatedKLine(line.Modules.Values, echo: false);
        var client = new Ds2Client(line, options ?? Fast);
        var trace = new List<string>();
        client.Trace += trace.Add;
        return (client, line, trace);
    }

    [TestMethod]
    public async Task EchoIsDroppedAndTheAnswerParsed()
    {
        var (client, _, trace) = Setup();
        var r = await client.ExchangeAsync(0x12, 0x00);
        Assert.AreEqual(Ds2Status.Ok, r.Status);
        Assert.AreEqual("7500001", System.Text.Encoding.ASCII.GetString(r.Data, 0, 7));
        Assert.AreEqual("→ 12 04 00 16", trace[0]);
        StringAssert.StartsWith(trace[1], "← 12 ");
    }

    [TestMethod]
    public async Task AnAbsentModuleTimesOutWithoutRetries()
    {
        var (client, line, _) = Setup();
        await Assert.ThrowsExceptionAsync<Ds2TimeoutException>(() => client.ExchangeAsync(0x60, 0x00));
        Assert.AreEqual(1, line.Requests.Count, "no point asking a missing module again");
    }

    [TestMethod]
    public async Task ACorruptAnswerIsRetried()
    {
        var (client, line, trace) = Setup();
        line.CorruptNext = 1;
        Assert.IsTrue((await client.ExchangeAsync(0x12, 0x00)).IsOk);
        Assert.AreEqual(2, line.Requests.Count);
        Assert.IsTrue(trace.Any(t => t.Contains("Checksum error") && t.Contains("retrying")));
    }

    [TestMethod]
    public async Task ACutOffAnswerIsRetried()
    {
        var (client, line, _) = Setup();
        line.TruncateNextTo = 5;
        Assert.IsTrue((await client.ExchangeAsync(0x12, 0x00)).IsOk);
        Assert.AreEqual(2, line.Requests.Count);
    }

    [TestMethod]
    public async Task BusyIsRetriedThenGivenUp()
    {
        var (client, line, _) = Setup();
        line.BusyNext = 1;
        Assert.IsTrue((await client.ExchangeAsync(0x12, 0x00)).IsOk);

        line.BusyNext = 10;
        var e = await Assert.ThrowsExceptionAsync<Ds2Exception>(() => client.ExchangeAsync(0x12, 0x00));
        StringAssert.Contains(e.Message, "busy");
    }

    [TestMethod]
    public async Task AdaptersWithoutEchoWorkInEchoModeNone()
    {
        var (client, _, _) = Setup(echo: false, Fast with { Echo = EchoMode.None });
        Assert.IsTrue((await client.ExchangeAsync(0xA4, 0x00)).IsOk);
    }

    [TestMethod]
    public async Task ExpectingAnEchoThatDoesNotComeIsReported()
    {
        var (client, _, _) = Setup(echo: false);
        await Assert.ThrowsExceptionAsync<Ds2Exception>(() => client.ExchangeAsync(0xA4, 0x00));
    }

    [TestMethod]
    public async Task AdapterProbeRecognisesAPlainKLineAdapter()
    {
        Assert.AreEqual(AdapterKind.PlainKLineWithEcho, (await AdapterProbe.RunAsync(SimulatedKLine.DemoE39())).Kind);
        Assert.AreEqual(AdapterKind.NoEcho, (await AdapterProbe.RunAsync(new SimulatedKLine([], echo: false))).Kind);
    }
}
