using System.Collections.Concurrent;
using System.Reflection;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Wcs.ConfigTool;
using Wcs.Mjj;
using Wcs.PlcTool;
using Wcs.RedisTool;

int assertions = 0;
void Check(bool condition, string message)
{
    if (!condition) throw new Exception(message);
    assertions++;
}
async Task Until(Func<bool> condition, string message)
{
    var end = DateTime.UtcNow.AddSeconds(4);
    while (!condition() && DateTime.UtcNow < end) await Task.Delay(10);
    Check(condition(), message);
}
string Command(int number, int job, int length = 28)
{
    var bytes = new byte[length];
    bytes[0] = (byte)(number >> 8); bytes[1] = (byte)number;
    bytes[2] = (byte)(job >> 8); bytes[3] = (byte)job;
    return Encoding.Latin1.GetString(bytes);
}
byte[] Response(PlcHelper helper, string tag = "Lm_Response") => Encoding.Latin1.GetBytes(helper.ReadPlcTag("Plc1", tag).Value);

// 逐字节比对 DB500 现场文档，包含插入的面号及其后所有偏移。
var stockFrame = Db500GantryCommand.Transfer(8, 0x1234, 25, 1, 9, 3, 4, 0x0123, 2, 22, 0x12345678);
Check(stockFrame.SequenceEqual(Convert.FromHexString("00081234001900010009000300040123000200160000123456780000")),
    "DB500 stock layout and UInt byte order");
var inventoryFrame = Db500GantryCommand.Inventory(4, 0x4321, 2, 2, 6, 1, 15, 3, 4, 3, 16, 5);
Check(inventoryFrame.SequenceEqual(Convert.FromHexString("000443210002000200060001000F0003000400060003001000050000")),
    "DB500 inventory end row, level, section, position and product");
Check(Db500GantryCommand.Motion(1, 0x1234).SequenceEqual(Convert.FromHexString(
    "00011234000000000000000000000000000000000000000000000000")), "DB500 motion frame");

// 校验膜料区和两个粒料区交界，尤其是同一列的左右面。
foreach (var (column, face, expected) in new (ushort, ushort, int)[]
{
    (1, 2, 1), (2, 1, 1), (2, 2, 1), (3, 1, 2),
    (12, 2, 2), (13, 1, 2), (13, 2, 3), (14, 1, 3), (25, 1, 3)
})
{
    Check(Db500GantryCommand.ProductNumberForRack(column, face) == expected,
        $"DB500 product number for column {column}, face {face}");
}

var wireSnapshot = new PlcTagValue(null)
{
    Quality = EnumQuality.Good,
    Value = Encoding.Latin1.GetString(new byte[] { 255, 2, 3, 0, 255, 255, 255, 254, 7 })
};
Check(PlcInventorySnapshot.TryParse(wireSnapshot, out var parsed) &&
    parsed == new PlcInventorySnapshot(255, 2, 3, -2, 7), "DB501 layout and DInt byte order");
Check(PlcInventorySnapshot.CounterDelta(255, 0) == 1 &&
    PlcInventorySnapshot.CounterDelta(255, 1) == 2, "DB501 counters wrap and retain gap detection");
wireSnapshot.Quality = EnumQuality.Bad;
Check(!PlcInventorySnapshot.TryParse(wireSnapshot, out _), "Bad snapshot rejected");
var device = DispatchProxy.Create<IRedisClient, RedisProbe>();
var business = DispatchProxy.Create<IRedisClient, RedisProbe>();
var deviceProbe = (RedisProbe)device;
var rack = new MjjManager(DispatchProxy.Create<IRedisClient, RedisProbe>(), NullLogger<MjjManager>.Instance, Options.Create(new ConfigOptions
{
    MjjColCnt = 25, WmsRowCnt = 48, WmsFirstRowPos = "Left", WmsFirstRowNo = 0
}));
Check(rack.GetMjjColFromWmsCellRow(1) == 1 && rack.GetMjjZYNoFromCellRow(1) == 2 &&
    rack.GetMjjColFromWmsCellRow(2) == 2 && rack.GetMjjZYNoFromCellRow(2) == 1 &&
    rack.GetMjjColFromWmsCellRow(3) == 2 && rack.GetMjjZYNoFromCellRow(3) == 2 &&
    rack.GetMjjColFromWmsCellRow(48) == 25 && rack.GetMjjZYNoFromCellRow(48) == 1 &&
    rack.GetMjjColFromWmsCellRow(49) == -1, "25-column mapping respects both end faces");
var physicalDoorCodes = Enumerable.Range(1, 22).Select(i => $"12{i:D3}").ToArray();
var options = new ConfigOptions { PlcSimulation = true, PlcSimulationDelayMs = 100, RemovePlcTagTempValueOnStart = true, DoorCodes = physicalDoorCodes.ToList() };
options.DoorCodes.Add("11001");
using var plc = new PlcHelper(Options.Create(options), NullLogger<PlcHelper>.Instance, device, business);
Check(plc.IsSimulation, "Simulation enabled");
Check(deviceProbe.Calls.Count == 0, "Simulation must not connect/register to PLC Redis");
Check(new DoorConfiguration(Options.Create(options)).Contains("11001") &&
    plc.IsPlcTagExist("Plc1", "Door11001_Cmd") == true, "Local film door is available in simulation");
Check(plc.ReadPlcTag("Plc1", "Lm_State").Value == "1", "Ready condition");
Check(plc.ReadPlcTag("Plc1", "Lm_Zero").Value == "1", "Home condition");
Check(plc.IsPlcTagExist("OtherPlc", "Lm_State") == false, "Unknown PLC rejected");
Check(plc.IsPlcTagExist("Plc1", "Typo") == false, "Unknown point rejected");
Check(!plc.WritePlcTag("Plc1", "Lm_Cmd", "short"), "Malformed frame rejected");
Check(!plc.WritePlcTag("Plc1", "Lm_Cmd", Command(8, 1, 26)), "Old DB500 frame rejected");
Check(!plc.WritePlcTag("Plc1", "Lm_Cmd", Command(99, 1)), "Unknown command rejected");
var events = new ConcurrentQueue<string>();
Check(await plc.SubscribeAsync("Plc1", "Lm_State", (_, _, value) => events.Enqueue(value.Value)), "Async subscription");
Check(plc.Subscribe("Plc1", "Lm_Response", (_, _, _) => { }), "Sync subscription");

// Exercise all ordinary commands in order: stock in, stock out, relocation, avoid, home.
int job = 300;
foreach (int command in new[] { 7, 8, 2, 3, 11, 12, 5, 1 })
{
    job++;
    string frame = Command(command, job);
    Check(await plc.WritePlcTagAsync("Plc1", "Lm_Cmd", frame), $"Command {command} accepted");
    Check(Response(plc)[5] == 1, "Executing is not completed immediately");
    Check(plc.ReadPlcTag("Plc1", "Lm_State").Value == "0", "Device busy");
    Check(plc.WritePlcTag("Plc1", "Lm_Cmd", frame), "In-flight retry is idempotent");
    Check(!plc.WritePlcTag("Plc1", "Lm_Cmd", Command(command, job + 1)), "Cannot overwrite running job");
    await Until(() => Response(plc)[5] == 2, $"Command {command} completed");
    byte[] response = Response(plc);
    Check(response.Length == 12 && response[1] == command && ((response[2] << 8) | response[3]) == job, "Response belongs to exact job and command");
    Check((await plc.ReadPlcTagAsync("Plc1", "Lm_State")).Value == "1", "Next step ready");
}
Check(plc.ReadPlcTag("Plc1", "Lm_Zero").Value == "1" && plc.ReadPlcTag("Plc1", "Lm_SafePos").Value == "1", "Home restores ready positions");
Check(plc.WritePlcTag("Plc1", "Lm_Cmd", Encoding.Latin1.GetString(stockFrame)), "Encoded stock frame accepted");
await Until(() => Response(plc)[5] == 2, "Encoded stock job completes");
Check(Response(plc).Skip(6).Take(4).SequenceEqual(Convert.FromHexString("12345678")),
    "DB502 response picks up the barcode at new DB500 offsets");
Check(events.Contains("0") && events.Contains("1"), "Monitors receive state changes");
var copy = plc.ReadPlcTag("Plc1", "Lm_State"); copy.Value = "corrupt";
Check(plc.ReadPlcTag("Plc1", "Lm_State").Value == "1", "Read snapshot isolated");

foreach (string code in physicalDoorCodes)
{
    int door = DoorConfiguration.Number(code);
    Check(plc.WritePlcTag("Plc1", $"Door{door}_Cmd", Command(10, 500 + door, 12)), $"Door {code} command accepted");
    await Until(() => Response(plc, $"Door{door}_Response")[5] == 2, $"Door {code} command completes");
    Check(plc.ReadPlcTag("Plc1", $"Status_{code}").Value == "True", $"Door {code} sensor reflects completion");
}
Check(plc.WritePlcTag("Plc1", "Status_12001", "False"), "Reset simulated door sensor");
Check(plc.WritePlcTag("Plc1", "Cmd_12001", "True"), "Direct door API accepted");
await Until(() => plc.ReadPlcTag("Plc1", "Status_12001").Value == "True", "Direct door API completes");
Check(plc.WritePlcTag("Plc1", "Mover_Cmd", Command(11, 601, 8)), "Mover extend");
await Until(() => plc.ReadPlcTag("Plc1", "Mover_Pos").Value == "1", "Mover extended");
Check(plc.WritePlcTag("Plc1", "Mover_Cmd", Command(12, 602, 8)), "Mover retract");
await Until(() => plc.ReadPlcTag("Plc1", "Mover_Pos").Value == "2", "Mover retracted");

Check(!plc.WritePlcTag("Plc1", "Lm_Cmd", Command(4, 700)), "Scan requires real configured cells");
PlcInventorySnapshot Inventory()
{
    if (!PlcInventorySnapshot.TryParse(plc.ReadPlcTag("Plc1", PlcInventorySnapshot.TagName), out var snapshot))
        throw new Exception("Missing DB501 inventory snapshot");
    return snapshot;
}
for (int scan = 0; scan < 2; scan++)
{
    var baseline = Inventory();
    byte previousCellCounter = baseline.CellCounter;
    var cells = new[] { (1, 2), (1, 3), (2, 1) };
    Check(plc.WriteSimulatedCheck("Plc1", "Lm_Cmd", Command(4, 700 + scan), cells), "Multi-cell check accepted");
    foreach (var cell in cells)
    {
        await Until(() => PlcInventorySnapshot.CounterDelta(previousCellCounter, Inventory().CellCounter) == 1, "Scan signal observed");
        var snapshot = Inventory();
        Check(snapshot.Section == cell.Item1 && snapshot.Column == cell.Item2, "Exact scan coordinates");
        Check(snapshot.Barcode == 0, "Scan explicitly empty");
        await Task.Delay(180);
        Check(Inventory() == snapshot && Response(plc)[5] == 1, "No dropped cells: wait for result acknowledgement");
        previousCellCounter = snapshot.CellCounter;
        plc.AcknowledgeSimulatedCheckCell();
    }
    await Until(() => PlcInventorySnapshot.CounterDelta(baseline.TaskCounter, Inventory().TaskCounter) == 1, "All-check signal after last acknowledgement");
    Check(Response(plc)[5] == 2 && plc.ReadPlcTag("Plc1", "Lm_State").Value == "1", "Scan releases device");
}
Check(plc.WriteSimulatedCheck("Plc1", "Lm_Cmd", Command(4, 800), new[] { (1, 1) }), "Start cancellable scan");
plc.StopSimulatedCheck();
Check(plc.WritePlcTag("Plc1", "Lm_Cmd", Command(1, 801)), "Stopped check does not block next job");
await Until(() => Response(plc)[5] == 2, "Home after check stop");
// Use the unchanged production command builder and completion parser, not only simulator assertions.
var nodeRepo = DispatchProxy.Create<Volo.Abp.Domain.Repositories.IRepository<Wcs.Nodes.Models.DispatchNode, int>, RepositoryProbe<Wcs.Nodes.Models.DispatchNode>>();
((RepositoryProbe<Wcs.Nodes.Models.DispatchNode>)nodeRepo).Items.Add(new Wcs.Nodes.Models.DispatchNode(1)
{
    NodeCode = "13001", CmdTagName = "Plc1.Lm_Cmd", ResponseTagName = "Plc1.Lm_Response"
});
var cmdRepo = DispatchProxy.Create<Volo.Abp.Domain.Repositories.IRepository<Wcs.Nodes.Models.DispatchNodeCmd, int>, RepositoryProbe<Wcs.Nodes.Models.DispatchNodeCmd>>();
((RepositoryProbe<Wcs.Nodes.Models.DispatchNodeCmd>)cmdRepo).Items.Add(new Wcs.Nodes.Models.DispatchNodeCmd("13", Wcs.WcsConsts.NodeType_LMToZeroPos, 1));
var nodes = new Wcs.Nodes.NodeManager(nodeRepo, null, cmdRepo, null, NullLogger<Wcs.Nodes.NodeManager>.Instance);
var commandHelper = new Wcs.Jobs.JobCmds.JobCmdHelper(Options.Create(options), null, null, null, null, null, nodes, null, null, null, plc);
var home = new Wcs.Jobs.JobCmds.LMToZeroPosCmd(NullLogger<Wcs.Jobs.JobCmds.LMToZeroPosCmd>.Instance, plc, nodes, commandHelper);
var worker = new TestWorker { MyJob = new Wcs.Jobs.Models.DispatchJob(850) { NodeCode = "13001", OrderCode = "local-test" } };
home.Owner = worker;
Check(home.SendCmdValue().IsOK, "Production home command sends through simulated PLC boundary");
Check(!home.IsCmdFinished().IsOK, "Production parser waits while executing");
await Until(() => home.IsCmdFinished().IsOK, "Production parser accepts simulated completion");
worker.MyJob = new Wcs.Jobs.Models.DispatchJob(851) { NodeCode = "13001" };
Check(!home.IsCmdFinished().IsOK, "Production parser rejects completion for previous job");

var deviceController = new Wcs.Dispatch.DeviceController(null, plc, nodes);
Check(deviceController.ArmHome().success, "Manual home API sends the DB500 command");
byte[] manualHome = Encoding.Latin1.GetBytes(plc.ReadPlcTag("Plc1", "Lm_Cmd").Value);
Check(manualHome.Length == 28 && manualHome.Take(4).SequenceEqual(new byte[] { 0, 1, 3, 231 }) &&
    manualHome.Skip(4).All(value => value == 0), "Manual home sends function 1, job 999 and reserved zeros");
await Until(() => Response(plc)[5] == 2 && plc.ReadPlcTag("Plc1", "Lm_Zero").Value == "1",
    "Simulated PLC completes manual home");
Check(deviceProbe.Calls.Count == 0, "No real PLCServer calls throughout simulated workflow");

var realDevice = DispatchProxy.Create<IRedisClient, RedisProbe>();
var realBusiness = DispatchProxy.Create<IRedisClient, RedisProbe>();
var realOptions = Options.Create(new ConfigOptions { DoorCodes = options.DoorCodes });
using var real = new PlcHelper(realOptions, NullLogger<PlcHelper>.Instance, realDevice, realBusiness);
Check(!real.IsSimulation, "Default is real mode");
var realDoors = new DoorConfiguration(realOptions);
Check(!realDoors.Contains("11001") && realDoors.Codes.SequenceEqual(physicalDoorCodes), "Real mode exposes exactly the 22 physical doors");
bool localEndpointRejected = false;
try { realDoors.ValidateEndpoint("11001"); }
catch (ArgumentException) { localEndpointRejected = true; }
Check(localEndpointRejected, "Real orders reject simulation-only endpoints");
((RepositoryProbe<Wcs.Nodes.Models.DispatchNode>)nodeRepo).Items.Add(new Wcs.Nodes.Models.DispatchNode(2)
{
    NodeCode = "11001", CmdTagName = "Plc1.Door1_Cmd", ResponseTagName = "Plc1.Door1_Response"
});
var realCommands = new Wcs.Jobs.JobCmds.JobCmdHelper(realOptions, null, null, null, null, null, nodes, null, null, null, real);
Check(!realCommands.GetPlcCmdTagAddrOfNode("11001", out _, out _, out _) &&
    !realCommands.GetPlcResponseTagAddrOfNode("11001", out _, out _, out _), "Real dispatch rejects historical simulation door aliases");
Check(((RedisProbe)realDevice).Calls.Contains("Build") && ((RedisProbe)realDevice).Calls.Contains("Publish"), "Real mode still builds and registers");
real.IsPlcTagExist("Plc1", "Lm_State");
await real.ReadPlcTagAsync("Plc1", "Lm_State");
Check(((RedisProbe)realDevice).Calls.Contains("IsKeyExist") && ((RedisProbe)realDevice).Calls.Contains("GetStringValueAsync"), "Real reads remain routed to Redis");

var embeddedRedis = DispatchProxy.Create<IRedisClient, RedisProbe>();
var embeddedCalls = ((RedisProbe)embeddedRedis).Calls;
var readiness = new PlcReadinessProbe();
using var embedded = new PlcHelper(realOptions, NullLogger<PlcHelper>.Instance, embeddedRedis, realBusiness, readiness);
Check(!embeddedCalls.Contains("Publish"), "Embedded client defers Redis registration until the driver is ready");
Check(embedded.ReadPlcTag("Plc1", "Lm_Cmd") == null && await embedded.ReadPlcTagAsync("Plc1", "Lm_Cmd") == null &&
    !embedded.WritePlcTag("Plc1", "Lm_Cmd", Command(1, 901)) &&
    !await embedded.WritePlcTagAsync("Plc1", "Lm_Cmd", Command(1, 901)) &&
    embeddedCalls.SequenceEqual(new[] { "Build" }), "Offline embedded mode blocks cached reads and writes");
readiness.Ready = true;
await embedded.ReadPlcTagAsync("Plc1", "Lm_Cmd");
Check(embeddedCalls.Contains("GetStringValueAsync"), "Ready embedded mode uses the existing Redis point protocol");

plc.Dispose();
Check(!plc.WritePlcTag("Plc1", "Lm_Cmd", Command(1, 900)), "Disposed simulation rejects commands");
Console.WriteLine($"PASS: {assertions} assertions; PLCServer-free command flows, scan acknowledgement, default real routing.");

// 用于模拟同进程驱动的连接与掉线。
public sealed class PlcReadinessProbe : IPlcReadiness
{
    public bool Ready { get; set; }
    public bool IsReady(string plcName) => Ready && plcName == "Plc1";
}

public class RedisProbe : DispatchProxy
{
    public ConcurrentQueue<string> Calls { get; } = new();
    private readonly ConcurrentDictionary<string, string> _hash = new();
    protected override object Invoke(MethodInfo method, object[] args)
    {
        Calls.Enqueue(method.Name);
        if (method.Name == "GetHashValue") return _hash.TryGetValue(args[0] + ":" + args[1], out var value) ? value : null;
        if (method.Name == "SetHashValue") { _hash[args[0] + ":" + args[1]] = (string)args[2]; return null; }
        if (method.ReturnType == typeof(void)) return null;
        if (method.ReturnType == typeof(bool)) return true;
        if (method.ReturnType == typeof(string[])) return Array.Empty<string>();
        if (method.ReturnType == typeof(Task<string>)) return Task.FromResult<string>(null);
        if (method.ReturnType == typeof(Task<bool>)) return Task.FromResult(true);
        if (method.ReturnType == typeof(Task)) return Task.CompletedTask;
        return null;
    }
}

public class RepositoryProbe<T> : DispatchProxy
{
    public List<T> Items { get; } = new();
    protected override object Invoke(MethodInfo method, object[] args)
    {
        if (method.Name == "GetListAsync")
        {
            var predicate = args.OfType<System.Linq.Expressions.Expression<Func<T, bool>>>().FirstOrDefault();
            return Task.FromResult(predicate == null ? Items.ToList() : Items.Where(predicate.Compile()).ToList());
        }
        throw new NotSupportedException(method.Name);
    }
}

public class TestWorker : Wcs.Jobs.JobWorker.IJobWorker
{
    public Wcs.Jobs.Models.DispatchJob MyJob { get; set; }
    public Wcs.Jobs.JobCmds.IJobCmd MyJobCmd { get; set; }
    public Task Execute() => throw new NotSupportedException();
    public void ForceDone() => throw new NotSupportedException();
    public void RedoCurStep() => throw new NotSupportedException();
    public void ForceDoneCurStep() => throw new NotSupportedException();
    public string GenerateLog(string content) => content;
}
