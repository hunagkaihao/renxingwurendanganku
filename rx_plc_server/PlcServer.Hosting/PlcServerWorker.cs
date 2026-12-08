using Microsoft.Extensions.Hosting;
using PlcServer.Core;

namespace PlcServer.Hosting;

/// <summary>把 PLC 通信的运行和退出绑定到 .NET 宿主生命周期。</summary>
public sealed class PlcServerWorker : BackgroundService
{
    private readonly PlcCore _core;
    private readonly IHostApplicationLifetime _lifetime;

    public PlcServerWorker(PlcCore core, IHostApplicationLifetime lifetime)
    {
        _core = core;
        _lifetime = lifetime;
    }

    /// <summary>启动通信循环，宿主停止时立即停止接单并等待连接关闭。</summary>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var applicationStop = _lifetime.ApplicationStopping.Register(_core.StopWork);
        using var workerStop = stoppingToken.Register(_core.StopWork);
        await _core.WorkAsync().ConfigureAwait(false);
    }
}
