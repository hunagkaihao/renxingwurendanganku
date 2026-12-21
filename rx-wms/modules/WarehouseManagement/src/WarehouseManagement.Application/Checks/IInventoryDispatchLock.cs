using System;

namespace WarehouseManagement.Checks;

/// <summary>在 WMS 实例间串行处理总开关、盘点计划及逐库位下发。</summary>
public interface IInventoryDispatchLock
{
    /// <summary>尝试获取共享锁。超过等待时间返回空，调用方负责释放锁。</summary>
    IDisposable TryAcquire(TimeSpan timeout);
}
