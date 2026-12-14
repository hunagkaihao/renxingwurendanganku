using Wcs.Dispatch.Device;
using Wcs.ConfigTool;
using Wcs.Jobs;
using Wcs.LogTool;
using Wcs.Nodes;
using Wcs.Nodes.Models;
using Wcs.PlcMonitor;
using Wcs.PlcTool;
using Microsoft.Extensions.Logging;
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Wcs.Dispatch;

public class DeviceService : WcsAppService, IDeviceService
{
    /// <summary>串行检查并写入手动开锁请求，防止并发请求重复使用柜门命令槽。</summary>
    private static readonly SemaphoreSlim ManualDoorGate = new(1, 1);
    /// <summary>每扇门最近一次已下发、待 DB502 确认的手动开锁任务号。</summary>
    private static readonly Dictionary<string, int> PendingDoorJobs = new(StringComparer.Ordinal);
    private readonly PlcMonitorManager _plcMonitorManager;
    private readonly NodeManager _nodeManager;
    private readonly JobManager _jobManager;
    private readonly PlcHelper _plcHelper;
    private readonly DoorConfiguration _doorCodes;
    private readonly ILogger<DeviceService> _logger;

    public DeviceService(
        PlcMonitorManager plcMonitorManager,
        NodeManager nodeManager,
        PlcHelper plcHelper,
        ILogger<DeviceService> logger,
        DoorConfiguration doorCodes,
        JobManager jobManager)
    {
        _plcMonitorManager = plcMonitorManager;
        _nodeManager = nodeManager;
        _plcHelper = plcHelper;
        _logger = logger;
        _doorCodes = doorCodes;
        _jobManager = jobManager;
    }

    public async Task<DeviceConnStatesDto> GetDeviceConnStateAsync()
    {
        try
        {
            DeviceConnStatesDto result = new DeviceConnStatesDto
            {
                commuStates = new List<DeviceConnState>()
                {
                    new DeviceConnState() { objectName = "PLC", state = false }
                }
            };

            var monitorTags = await _plcMonitorManager.GetAllMonitorValuesAsync().ConfigureAwait(false);
            if(monitorTags != null)
            {
                foreach(var tag in monitorTags)
                {
                    if(tag.monitorTagName == "Plc1.HeartBeatFromPlc")
                    {
                        if(tag.monitorTagQuality == "Good" && tag.monitorTagValue.ToLower() == "true")
                            result.commuStates[0].state = true;
                        break;
                    }
                }
            }

            return result;
        }
        catch(Exception ex)
        {
            _logger.Error(ex.Message);
            return new DeviceConnStatesDto
            {
                commuStates = new List<DeviceConnState>()
                {
                    new DeviceConnState() { objectName = "PLC", state = false }
                }
            };
        }
    }

    /// <summary>向 DB500 对应柜门槽下发开锁任务。接口返回写入结果，DB502 回传任务状态。</summary>
    public async Task<ResponseDto> OpenDoorAsync(string doorCode)
    {
        await ManualDoorGate.WaitAsync().ConfigureAwait(false);
        try
        {
            doorCode = _doorCodes.RequireDoor(doorCode);
            var node = await _nodeManager.GetNodeByNodeCodeAsync(doorCode).ConfigureAwait(false);
            if (node == null || node.NodeTypeCode != "12")
                throw new InvalidOperationException($"柜门 {doorCode} 缺少取件柜节点配置");
            if (node.TaskIdOwnIt > 0 || node.NodeState != EnumDispatchNodeState.Idle)
                throw new InvalidOperationException($"柜门 {doorCode} 当前不可手动开门");

            const ushort unlockFunction = 10;
            string[] address = node.CmdTagName?.Split('.');
            string feedbackTag = DoorConfiguration.ResponseTag(doorCode);
            if (address?.Length != 2 || string.IsNullOrWhiteSpace(address[0]) || address[1] != DoorConfiguration.CommandTag(doorCode)
                || node.ResponseTagName != $"{address[0]}.{feedbackTag}")
                throw new InvalidOperationException($"柜门 {doorCode} 的 DB500 命令或 DB502 反馈点位配置不正确");

            var response = await _plcHelper.ReadPlcTagAsync(address[0], feedbackTag).ConfigureAwait(false);
            bool hasPendingJob = PendingDoorJobs.TryGetValue(doorCode, out int pendingId);
            string expected = hasPendingJob ? $"功能码={unlockFunction}，任务号={pendingId}，状态=2" : "当前无手动待确认任务，允许状态=0 或 2";
            if (response?.Quality != EnumQuality.Good || response.Value?.Length != Db500DoorCommand.FrameLength)
            {
                _logger.LogError("柜门 {DoorCode} 手动开锁未下发 | DB502 反馈不可用 | 点位={FeedbackTag} | 地址={FeedbackAddress} | 预期={Expected} | 质量={Quality} | 实际字节数={ActualLength} | 要求字节数={ExpectedLength} | 反馈时间={FeedbackTimestamp}",
                    doorCode, node.ResponseTagName, response?.Tag?.TagAddr ?? "未取得", expected,
                    response?.Quality.ToString() ?? "未取得", response?.Value?.Length, Db500DoorCommand.FrameLength, response?.TimeStamp ?? "未取得");
                return new ResponseDto() { success = false, message = $"柜门 {doorCode} 的 DB502 反馈不可用" };
            }

            byte[] feedback = Encoding.Latin1.GetBytes(response.Value);
            ushort function = BinaryPrimitives.ReadUInt16BigEndian(feedback);
            ushort feedbackJobId = BinaryPrimitives.ReadUInt16BigEndian(feedback.AsSpan(2));
            ushort state = BinaryPrimitives.ReadUInt16BigEndian(feedback.AsSpan(4));
            if (state is not (0 or 2) || (hasPendingJob && (state != 2 || feedbackJobId != pendingId || function != unlockFunction)))
            {
                string reason = state switch
                {
                    0 => "反馈处于初始状态，WCS 仍在等待上次下发的任务完成",
                    1 => "PLC 反馈任务正在执行",
                    2 => "完成反馈的功能码或任务号与待确认任务不一致",
                    _ => "PLC 反馈的任务状态未定义"
                };
                _logger.LogError("柜门 {DoorCode} 手动开锁未下发 | 原因={Reason} | 点位={FeedbackTag} | 地址={FeedbackAddress} | 预期={Expected} | 实际功能码={Function}，实际任务号={FeedbackJobId}，实际状态={FeedbackState} | 质量={Quality} | 反馈时间={FeedbackTimestamp} | 反馈HEX={FeedbackHex}",
                    doorCode, reason, node.ResponseTagName, response.Tag?.TagAddr ?? "未取得", expected,
                    function, feedbackJobId, state, response.Quality, response.TimeStamp ?? "未取得", Convert.ToHexString(feedback));
                return new ResponseDto() { success = false, message = $"柜门 {doorCode} 有任务待确认，请查看 DB502 反馈" };
            }
            PendingDoorJobs.Remove(doorCode);

            var command = await _nodeManager.GetNodeCmdAsync("12", WcsConsts.NodeType_DoorOpen).ConfigureAwait(false);
            if (command?.NodeCmdValue != unlockFunction)
                throw new InvalidOperationException("柜门开锁功能码应为 10，请核对 WCS 节点命令配置");
            int jobId = await _jobManager.GetNextJobIdAsync().ConfigureAwait(false);
            if (jobId is < 1 or > ushort.MaxValue)
                throw new InvalidOperationException("无法分配柜门开锁任务号");

            string payload = Encoding.Latin1.GetString(Db500DoorCommand.Open(unlockFunction, (ushort)jobId));
            bool ret = _plcHelper.WritePlcTag(address[0], address[1], payload,
                action: $"手动开取档口（{nameof(DeviceService)}.{nameof(OpenDoorAsync)}）");
            if (!ret)
                return new ResponseDto() { success = false, message = $"向 {node.CmdTagName} 下发开锁任务 {jobId} 未获写入确认" };

            PendingDoorJobs[doorCode] = jobId;
            return new ResponseDto() { success = true, message = $"向 {node.CmdTagName} 下发开锁任务 {jobId} 成功，请查看柜门状态" };
        }
        catch (Exception ex)
        {
            _logger.Error(ex.Message);
            return new ResponseDto() { success = false, message = ex.Message };
        }
        finally
        {
            ManualDoorGate.Release();
        }
    }

    public async Task<DoorStateDto> GetDoorStateAsync(string doorCode)
    {
        try
        {
            doorCode = _doorCodes.RequireDoor(doorCode);
            PlcTagValue value = await _plcHelper.ReadPlcTagAsync("Plc1", $"Status_{doorCode}");
            if (value?.Quality != EnumQuality.Good)
                return new DoorStateDto() { success = false, message = $"读取变量 Plc1.Status_{doorCode} 失败", doorState = false };
            if (bool.TryParse(value.Value, out bool state))
            {
                var archive = await _plcHelper.ReadPlcTagAsync("Plc1", $"WindowHasArchive_{doorCode}");
                bool? hasArchive = archive?.Quality == EnumQuality.Good && bool.TryParse(archive.Value, out bool detected)
                    ? detected : null;
                return new DoorStateDto() { success = true, message = string.Empty, doorState = state, hasArchive = hasArchive };
            }
            else
                return new DoorStateDto() { success = false, message = $"读取变量 Plc1.Status_{doorCode} 失败", doorState = false };
        }
        catch (Exception ex)
        {
            _logger.Error(ex.Message);
            return new DoorStateDto() { success = false, message = ex.Message, doorState = false };
        }
    }
}
