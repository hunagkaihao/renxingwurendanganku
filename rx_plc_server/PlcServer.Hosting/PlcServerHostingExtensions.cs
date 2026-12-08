using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using PlcServer.Cache;
using PlcServer.Core;
using PlcServer.Devices.DeviceServices.DeviceServiceByFile;
using PlcServer.Devices.DeviceServices.DeviceServiceByMySql;
using PlcServer.Devices.IDeviceServices;
using PlcServer.Driver.Siemens;
using PlcServer.Driver.Simulation;
using PlcServer.Jobs;
using Shared.Config;
using Shared.Logger.LogRegister;
using Shared.Redis.IRedisCli;
using Shared.Redis.RedisCliByStaEx;

namespace PlcServer.Hosting;

/// <summary>供 WCS 和独立 PLCServer 进程共用的设备服务注册。</summary>
public static class PlcServerHostingExtensions
{
    /// <summary>
    /// 注册点位来源、驱动和后台通信。WCS 内嵌时关闭附加作业，使用实际设备反馈；
    /// 独立宿主可沿用设备配置中的模拟或其他附加作业。
    /// </summary>
    public static IServiceCollection AddPlcServer(this IServiceCollection services, bool includeConfiguredJobs)
    {
        var settings = Settings.ConfigData;
        services.RegisterLogger();
        services.TryAddTransient<IRedisClient, RedisClientByStaEx>();
        services.TryAddSingleton<ICache, CacheInRedis>();
        services.TryAddTransient<SiemensPlc>();
        services.TryAddTransient<SimulationPlc>();
        services.TryAddSingleton<PlcConnectionStatus>();
        services.TryAddSingleton<PlcCore>();
        services.TryAddTransient<JobHelper>();

        switch (settings.PlcSettingSource)
        {
            case "File":
                services.TryAddTransient<IDeviceService, DeviceServiceInFile>();
                break;
            case "MySQL":
                services.TryAddTransient<IDeviceService, DeviceServiceInMySql>();
                break;
            default:
                throw new InvalidOperationException("PLCServer 的 PlcSettingSource 必须为 File 或 MySQL。");
        }

        services.AddHostedService<PlcServerWorker>();
        if (includeConfiguredJobs)
        {
            var assembly = typeof(JobHelper).Assembly;
            foreach (var job in settings.BackGroundJobs)
            {
                var type = assembly.GetType($"PlcServer.Jobs.{job.BGJobName}");
                if (type != null && typeof(IHostedService).IsAssignableFrom(type))
                    services.TryAddEnumerable(ServiceDescriptor.Singleton(typeof(IHostedService), type));
            }
        }

        return services;
    }
}
