using System;
using System.Buffers.Binary;
using Wcs.ConfigTool;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;

namespace Wcs.PlcTool;

/// <summary>
/// WCS 本地 PLC 点位。与真实 PLC Redis 完全隔离，仍返回原协议的命令号、JobId 和执行状态。
/// </summary>
public sealed class LocalPlcSimulation : IDisposable
{
    private readonly object _gate = new();
    private readonly Dictionary<string, PlcTagValue> _tags = new();
    private readonly Dictionary<string, List<PlcTagValueChanged>> _subscribers = new();
    private readonly Dictionary<string, PendingCommand> _pending = new();
    private readonly Timer _timer;
    private readonly int _delayMs;
    private readonly Action<Exception> _onError;
    private bool _disposed;
    private readonly Dictionary<string, string> _doorStatusTags = new();
    /// <summary>DB501 的手动开门请求位及其对应的关门到位传感器。</summary>
    private readonly Dictionary<string, string> _manualDoorStatusTags = new();
    /// <summary>按新版 DB501 字节 8–18 发布同一帧，真实 PLC 和模拟使用相同的解码。</summary>
    private readonly byte[] _inventoryFrame = new byte[PlcInventorySnapshot.FrameLength];

    private sealed class PendingCommand
    {
        public string Tag;
        public byte[] Frame;
        public DateTime Due;
        public Queue<(int Section, int Column)> Cells;
        public bool AwaitingCell;
    }

    public LocalPlcSimulation(int delayMs, Action<Exception> onError, IEnumerable<string> doorCodes)
    {
        _delayMs = Math.Max(50, delayMs);
        _onError = onError;
        Add("Lm_Cmd", EnumPlcTagType.U8Array, Frame(Db500GantryCommand.FrameLength));
        Add("Lm_Response", EnumPlcTagType.U8Array, Frame(12));
        foreach (string name in new[] { "Lm_State", "Lm_Zero", "Lm_SafePos", "Mjj_SafePos" })
            Add(name, EnumPlcTagType.U8, "1");
        Add("Mover_Cmd", EnumPlcTagType.U8Array, Frame(8));
        Add("Mover_Response", EnumPlcTagType.U8Array, Frame(8));
        Add("Mover_Pos", EnumPlcTagType.U8, "2");
        foreach (string name in new[] { "CellChkFinished", "AllCheckFinished", "RackColumnChked", "FaceNoChked",
            "LayerNoChked", "SectionNoChked", "ColNoChked" })
            Add(name, EnumPlcTagType.U8, "0");
        Add("BarcodeChked", EnumPlcTagType.I32, "0");
        Add("WcsReceived", EnumPlcTagType.U32, "0");
        Add(PlcInventorySnapshot.TagName, EnumPlcTagType.U8Array, Frame(_inventoryFrame.Length));
        Add("EmergencyStop", EnumPlcTagType.U8, "1");
        Add("HeartBeatFromPlc", EnumPlcTagType.U8, "0");
        Add("HeartBeatToPlc", EnumPlcTagType.Bit, "False");
        foreach (string code in doorCodes)
        {
            string command = DoorConfiguration.CommandTag(code);
            Add(command, EnumPlcTagType.U8Array, Frame(12));
            Add(DoorConfiguration.ResponseTag(code), EnumPlcTagType.U8Array, Frame(12));
            string status = $"Status_{code}";
            string manualCommand = $"Cmd_{code}";
            Add(status, EnumPlcTagType.Bit, bool.TrueString);
            Add(manualCommand, EnumPlcTagType.Bit, bool.FalseString);
            Add($"WindowHasArchive_{code}", EnumPlcTagType.Bit, bool.FalseString);
            _doorStatusTags.Add(command, status);
            _manualDoorStatusTags.Add(manualCommand, status);
        }
        _timer = new Timer(Tick, null, 50, 50);
    }

    private static string Frame(int length) => Encoding.Latin1.GetString(new byte[length]);
    private void Add(string name, EnumPlcTagType type, string value) => _tags.Add(name,
        new PlcTagValue(new PlcTag(name, $"Simulation:{name}", type, EnumTagAccess.ReadWrite, true))
        { Value = value, Quality = EnumQuality.Good });

    public bool Exists(string plc, string tag)
    {
        lock (_gate) return !_disposed && plc == "Plc1" && _tags.ContainsKey(tag);
    }

    public PlcTagValue Read(string plc, string tag)
    {
        lock (_gate) return Exists(plc, tag) ? Copy(_tags[tag]) : null;
    }

    private static PlcTagValue Copy(PlcTagValue value) => new(value.Tag)
    { Value = value.Value, Quality = value.Quality, TimeStamp = value.TimeStamp };

    public bool Subscribe(string plc, string tag, PlcTagValueChanged handler)
    {
        lock (_gate)
        {
            if (!Exists(plc, tag)) return false;
            if (!_subscribers.TryGetValue(tag, out var handlers))
                _subscribers[tag] = handlers = new List<PlcTagValueChanged>();
            handlers.Add(handler);
            return true;
        }
    }

    // 点位更新和通知在同一锁内按序进行；读返回副本，避免消费者改写设备状态。
    private void Set(string tag, string value)
    {
        if (_tags[tag].Value == value) return;
        _tags[tag].Value = value;
        _tags[tag].TimeStamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
        if (!_subscribers.TryGetValue(tag, out var handlers)) return;
        foreach (var handler in handlers.ToArray())
        {
            try { handler("Plc1", tag, Copy(_tags[tag])); }
            catch (Exception ex) { _onError?.Invoke(ex); }
        }
    }

    public bool Write(string plc, string tag, string value, IEnumerable<(int Section, int Column)> cells = null)
    {
        lock (_gate)
        {
            if (!Exists(plc, tag) || value == null) return false;
            if (tag.EndsWith("_Cmd", StringComparison.Ordinal))
            {
                byte[] frame = Encoding.Latin1.GetBytes(value);
                int expected = tag == "Lm_Cmd" ? Db500GantryCommand.FrameLength : tag == "Mover_Cmd" ? 8 : 12;
                if (frame.Length != expected) return false;
                int command = (frame[0] << 8) | frame[1];
                bool supported = tag == "Lm_Cmd"
                    ? new[] { 1, 2, 3, 4, 5, 7, 8, 11, 12 }.Contains(command)
                    : tag == "Mover_Cmd" ? command == 11 || command == 12 : command == 10;
                if (!supported) return false;
                var scan = command == 4 && tag == "Lm_Cmd" ? cells?.ToList() : null;
                if (command == 4 && tag == "Lm_Cmd" && (scan == null || scan.Count == 0)) return false;
                if (scan?.Any(cell => cell.Section < 0 || cell.Section > byte.MaxValue ||
                                      cell.Column < 0 || cell.Column > byte.MaxValue) == true) return false;
                if (_pending.ContainsKey(tag)) return _tags[tag].Value == value;
                Set(tag, value);
                var pending = new PendingCommand
                {
                    Tag = tag, Frame = frame, Due = DateTime.UtcNow.AddMilliseconds(_delayMs),
                    Cells = scan == null ? null : new Queue<(int, int)>(scan)
                };
                _pending[tag] = pending;
                if (tag == "Lm_Cmd")
                {
                    Set("Lm_State", "0");
                    Set("Lm_Zero", "0");
                    Set("Lm_SafePos", "0");
                }
                Respond(pending, 1);
                return true;
            }
            if (_tags[tag].Tag.TagType == EnumPlcTagType.Bit && !bool.TryParse(value, out _)) return false;
            Set(tag, value);
            return true;
        }
    }

    /// <summary>关闭模拟柜门，同时设置窗口有料信号。正在开锁时不改变传感器。</summary>
    public bool TryCloseDepositDoor(string doorCode, bool hasArchive)
    {
        lock (_gate)
        {
            var commandTag = DoorConfiguration.CommandTag(doorCode);
            if (_disposed || !_doorStatusTags.TryGetValue(commandTag, out var statusTag) || _pending.ContainsKey(commandTag))
                return false;

            Set($"WindowHasArchive_{doorCode}", hasArchive.ToString());
            Set(statusTag, bool.TrueString);
            return true;
        }
    }

    private void Respond(PendingCommand command, byte status)
    {
        byte[] response = new byte[command.Tag == "Mover_Cmd" ? 8 : 12];
        Array.Copy(command.Frame, response, 4);
        response[5] = status;
        if (command.Tag == "Lm_Cmd" && command.Frame[1] != 4)
            Array.Copy(command.Frame, Db500GantryCommand.BarcodeOffset, response, 6, 4);
        Set(command.Tag.Replace("_Cmd", "_Response"), Encoding.Latin1.GetString(response));
    }

    private void Tick(object state)
    {
        lock (_gate)
        {
            if (_disposed) return;
            try
            {
                // DB501.DBB6 的 PLC 心跳每秒递增，达到 255 后回绕。
                Set("HeartBeatFromPlc", ((DateTime.UtcNow.Ticks / TimeSpan.TicksPerSecond) % 256).ToString());
                // 模拟 PLC 接收手动请求并清位。手动请求不生成调度任务反馈。
                foreach (var (request, status) in _manualDoorStatusTags)
                {
                    if (_tags[request].Value != bool.TrueString) continue;
                    Set(status, bool.FalseString);
                    Set(request, bool.FalseString);
                }
                foreach (var command in _pending.Values.ToArray())
                {
                    if (command.AwaitingCell || command.Due > DateTime.UtcNow) continue;
                    if (command.Cells != null && command.Cells.Count > 0)
                    {
                        var cell = command.Cells.Dequeue();
                        // DB500 起点列、面、层为大端 UInt，盘点反馈使用其低字节。
                        _inventoryFrame[1] = command.Frame[5];
                        _inventoryFrame[2] = command.Frame[7];
                        _inventoryFrame[3] = command.Frame[9];
                        _inventoryFrame[4] = (byte)cell.Section;
                        _inventoryFrame[5] = (byte)cell.Column;
                        Set("RackColumnChked", _inventoryFrame[1].ToString());
                        Set("FaceNoChked", _inventoryFrame[2].ToString());
                        Set("LayerNoChked", _inventoryFrame[3].ToString());
                        Set("SectionNoChked", cell.Section.ToString());
                        Set("ColNoChked", cell.Column.ToString());
                        Set("BarcodeChked", "0"); // 明确的模拟空位，不冒用 WMS 账面库存。
                        _inventoryFrame[0] = unchecked((byte)(_inventoryFrame[0] + 1));
                        Set("CellChkFinished", _inventoryFrame[0].ToString());
                        Set(PlcInventorySnapshot.TagName, Encoding.Latin1.GetString(_inventoryFrame));
                        command.AwaitingCell = true;
                        continue;
                    }
                    if (command.Tag == "Lm_Cmd" && BinaryPrimitives.ReadUInt16BigEndian(command.Frame) == 7)
                    {
                        // 模拟龙门从柜门取走样品，下一笔留样仍可检查到空窗口。
                        var door = BinaryPrimitives.ReadUInt16BigEndian(command.Frame.AsSpan(Db500GantryCommand.DoorOffset));
                        var archiveTag = $"WindowHasArchive_{door}";
                        if (_tags.ContainsKey(archiveTag)) Set(archiveTag, bool.FalseString);
                    }
                    Respond(command, 2);
                    if (command.Tag == "Lm_Cmd")
                    {
                        Set("Lm_State", "1");
                        if (command.Frame[1] == 1) Set("Lm_Zero", "1");
                        if (command.Frame[1] == 1 || command.Frame[1] == 5) Set("Lm_SafePos", "1");
                        if (command.Cells != null)
                        {
                            _inventoryFrame[10] = unchecked((byte)(_inventoryFrame[10] + 1));
                            Set("AllCheckFinished", _inventoryFrame[10].ToString());
                            Set(PlcInventorySnapshot.TagName, Encoding.Latin1.GetString(_inventoryFrame));
                        }
                    }
                    else if (command.Tag == "Mover_Cmd") Set("Mover_Pos", command.Frame[1] == 11 ? "1" : "2");
                    else if (_doorStatusTags.TryGetValue(command.Tag, out var statusTag))
                        Set(statusTag, bool.FalseString);
                    _pending.Remove(command.Tag);
                }
            }
            catch (Exception ex) { _onError?.Invoke(ex); }
        }
    }

    // 盘点结果落库后才推进下一库位，避免轮询慢时覆盖未消费的扫描结果。
    public void AcknowledgeCheckCell()
    {
        lock (_gate)
        {
            if (_pending.TryGetValue("Lm_Cmd", out var command) && command.AwaitingCell)
            {
                command.AwaitingCell = false;
                command.Due = DateTime.UtcNow.AddMilliseconds(_delayMs);
            }
        }
    }

    public void StopCheck()
    {
        lock (_gate)
        {
            if (_pending.TryGetValue("Lm_Cmd", out var command) && command.Cells != null)
            {
                _pending.Remove("Lm_Cmd");
                Set("Lm_State", "1");
            }
        }
    }

    public void Dispose()
    {
        lock (_gate) { _disposed = true; _pending.Clear(); _subscribers.Clear(); }
        _timer.Dispose();
    }
}
