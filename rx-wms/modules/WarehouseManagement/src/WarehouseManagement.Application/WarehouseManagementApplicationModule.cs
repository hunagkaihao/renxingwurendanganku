using Microsoft.Extensions.DependencyInjection;
using Volo.Abp.AutoMapper;
using System;
using System.Net.Http;
using WarehouseManagement.StockTasks;
using Volo.Abp.Modularity;
using Volo.Abp.Application;

namespace WarehouseManagement;

[DependsOn(
    typeof(WarehouseManagementDomainModule),
    typeof(WarehouseManagementApplicationContractsModule),
    typeof(AbpDddApplicationModule),
    typeof(AbpAutoMapperModule)
    )]
public class WarehouseManagementApplicationModule : AbpModule
{
    public override void ConfigureServices(ServiceConfigurationContext context)
    {
        context.Services.AddAutoMapperObjectMapper<WarehouseManagementApplicationModule>();
        context.Services.AddHttpClient<SmartLabSampleClient>(client => client.Timeout = TimeSpan.FromSeconds(8))
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
        Configure<AbpAutoMapperOptions>(options =>
        {
            options.AddMaps<WarehouseManagementApplicationModule>(validate: true);
        });
    }
}
