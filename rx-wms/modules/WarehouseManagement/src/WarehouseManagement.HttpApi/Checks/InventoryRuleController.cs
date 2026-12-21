using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using WarehouseManagement.Checks.Dto;

namespace WarehouseManagement.Checks;

/// <summary>一体机管理员查询和保存仓库盘库规则的接口。</summary>
[Authorize(Roles = "admin")]
[Route("api/Checks/inventory-rule")]
public class InventoryRuleController : WarehouseManagementController
{
    private readonly IInventoryRuleAppService _checks;

    /// <summary>注入盘点规则与调度服务。</summary>
    public InventoryRuleController(IInventoryRuleAppService checks) => _checks = checks;

    /// <summary>返回已保存的规则与当前仓库列。</summary>
    [HttpGet]
    public Task<InventoryRuleViewDto> GetAsync() => _checks.GetInventoryRuleAsync();

    /// <summary>保存月度时间、列范围和盘点总开关。</summary>
    [HttpPut]
    public Task<InventoryRuleViewDto> SaveAsync([FromBody] InventoryRuleDto input) =>
        _checks.SaveInventoryRuleAsync(input);
}
