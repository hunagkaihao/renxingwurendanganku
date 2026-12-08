using System.Collections.Concurrent;

namespace PlcServer.Core;

/// <summary>记录已经完成本轮连接和点位读取、可以处理指令的 PLC。</summary>
public sealed class PlcConnectionStatus
{
    private readonly ConcurrentDictionary<string, byte> _readyDevices = new();

    /// <summary>指定 PLC 已就绪且宿主未进入停机阶段时返回 true。</summary>
    public bool IsReady(string plcName) => _readyDevices.ContainsKey(plcName);

    /// <summary>在设备线程更新连接状态时发布读写就绪结果。</summary>
    internal void SetReady(string plcName, bool ready)
    {
        if (ready)
            _readyDevices.TryAdd(plcName, 0);
        else
            _readyDevices.TryRemove(plcName, out _);
    }
}
