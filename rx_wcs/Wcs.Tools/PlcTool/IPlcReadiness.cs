namespace Wcs.PlcTool;

/// <summary>同一宿主内的 PLC 通信状态，用于避免读取离线缓存或向未就绪设备下发。</summary>
public interface IPlcReadiness
{
    /// <summary>设备已连接并完成最新点位读取时返回 true。</summary>
    bool IsReady(string plcName);
}
