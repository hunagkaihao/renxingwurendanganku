using System;
using Hangfire;
using Hangfire.Storage;
using WarehouseManagement.Checks;

namespace Lion.AbpPro.Jobs;

/// <summary>通过 WMS 共用的 Hangfire 数据库协调超期出库与盘点调度。</summary>
internal sealed class InventoryDispatchLock : IInventoryDispatchLock
{
    /// <summary>获取仓库共享调度锁。返回的句柄同时管理持锁连接。</summary>
    public IDisposable TryAcquire(TimeSpan timeout)
    {
        var connection = JobStorage.Current.GetConnection();
        try
        {
            return new InventoryLockHandle(
                connection.AcquireDistributedLock("warehouse:inventory-dispatch", timeout), connection);
        }
        catch (DistributedLockTimeoutException)
        {
            connection.Dispose();
            return null;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    /// <summary>负责依次释放排他锁与数据库连接。</summary>
    private sealed class InventoryLockHandle : IDisposable
    {
        private readonly IDisposable _handle;
        private readonly IStorageConnection _connection;

        /// <summary>保存锁句柄和持锁连接。</summary>
        public InventoryLockHandle(IDisposable handle, IStorageConnection connection)
        {
            _handle = handle;
            _connection = connection;
        }

        /// <summary>即使释放锁失败也归还数据库连接。</summary>
        public void Dispose()
        {
            try { _handle.Dispose(); }
            finally { _connection.Dispose(); }
        }
    }
}
