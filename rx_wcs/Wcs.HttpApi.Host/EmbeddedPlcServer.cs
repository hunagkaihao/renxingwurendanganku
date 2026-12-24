using Microsoft.Extensions.DependencyInjection;
using PlcServer.Core;
using PlcServer.Devices.IDeviceServices;
using PlcServer.Hosting;
using StackExchange.Redis;
using System;
using System.Linq;
using Wcs.ConfigTool;
using Wcs.PlcTool;

namespace Wcs;

/// <summary>将独立 PLCServer 的通信模块接入 WCS 宿主。</summary>
internal static class EmbeddedPlcServer
{
    /// <summary>内嵌真机模式下校验 Redis 对端并注册通信模块。本地模拟及外置模式保持原有路径。</summary>
    public static void AddEmbeddedPlcServer(this IServiceCollection services, ConfigOptions options)
    {
        if (!options.EmbeddedPlcServerEnabled || options.PlcSimulation)
            return;

        var plcSettings = Shared.Config.Settings.ConfigData;
        if (string.IsNullOrWhiteSpace(plcSettings.RedisConnString) || string.IsNullOrWhiteSpace(options.RedisConnStr))
            throw new InvalidOperationException("WCS 和内嵌 PLCServer 都必须配置 Redis 连接。");

        var plcRedis = ConfigurationOptions.Parse(plcSettings.RedisConnString);
        var wcsRedis = ConfigurationOptions.Parse(options.RedisConnStr);
        if (plcSettings.RedisDBNumForPlcCache != options.PlcRedisNo ||
            !plcRedis.EndPoints.All(wcsRedis.EndPoints.Contains) ||
            plcRedis.EndPoints.Count != wcsRedis.EndPoints.Count)
            throw new InvalidOperationException("内嵌 PLCServer 的 Redis 地址及点位 DB 编号必须与 WCS 一致。");

        services.AddPlcServer(includeConfiguredJobs: false);
        var deviceService = services.Last(service => service.ServiceType == typeof(IDeviceService));
        var nodes = EmbeddedPlcDeviceService.LoadNodes();
        services.Remove(deviceService);
        services.AddTransient<IDeviceService>(provider => new EmbeddedPlcDeviceService(
            (IDeviceService)ActivatorUtilities.CreateInstance(provider, deviceService.ImplementationType), nodes));
        services.AddSingleton<IPlcReadiness, EmbeddedPlcReadiness>();
        Serilog.Log.Information("内嵌 PLCServer 已加载新版 DB500–DB502 点位定义 | 来源={Source} 点位数={Count}",
            plcSettings.PlcSettingSource, nodes.Count);
    }

    /// <summary>把 PLCServer 的设备就绪状态提供给 WCS 的点位读写入口。</summary>
    private sealed class EmbeddedPlcReadiness : IPlcReadiness
    {
        private readonly PlcConnectionStatus _status;

        public EmbeddedPlcReadiness(PlcConnectionStatus status) => _status = status;

        public bool IsReady(string plcName) => _status.IsReady(plcName);
    }
}
