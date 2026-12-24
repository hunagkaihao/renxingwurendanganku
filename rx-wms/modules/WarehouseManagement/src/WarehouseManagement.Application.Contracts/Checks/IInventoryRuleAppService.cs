using System.Threading.Tasks;
using Volo.Abp.Application.Services;
using WarehouseManagement.Checks.Dto;

namespace WarehouseManagement.Checks;

/// <summary>
/// 一体机盘库规则的读取与保存
/// </summary>
public interface IInventoryRuleAppService : IApplicationService
{
    /// <summary>
    /// 读取保存的规则和可选的物理列
    /// </summary>
    Task<InventoryRuleViewDto> GetInventoryRuleAsync();
    /// <summary>
    /// 保存盘点时间、范围及开启状态
    /// </summary>
    Task<InventoryRuleViewDto> SaveInventoryRuleAsync(InventoryRuleDto input);
}
