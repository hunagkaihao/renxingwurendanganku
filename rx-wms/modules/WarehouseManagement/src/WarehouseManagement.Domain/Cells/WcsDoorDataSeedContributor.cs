using System.Linq;
using System.Threading.Tasks;
using Volo.Abp.Data;
using Volo.Abp.DependencyInjection;
using Volo.Abp.MultiTenancy;
using WarehouseManagement.Warehouses;

namespace WarehouseManagement.Cells;

/// <summary>为无人库仓库补齐 22 个实体门档案。新增门等待确认规格后再启用。</summary>
public sealed class WcsDoorDataSeedContributor : IDataSeedContributor, ITransientDependency
{
    /// <summary>出入库自动分配使用的无人库仓库编号。</summary>
    private const int WarehouseId = 1;

    private readonly ICellRepository _cells;
    private readonly IWarehouseRepository _warehouses;
    private readonly ICurrentTenant _currentTenant;

    public WcsDoorDataSeedContributor(ICellRepository cells, IWarehouseRepository warehouses, ICurrentTenant currentTenant)
    {
        _cells = cells;
        _warehouses = warehouses;
        _currentTenant = currentTenant;
    }

    /// <summary>只补齐缺失门号，保留既有记录、规格和占用状态。</summary>
    public async Task SeedAsync(DataSeedContext context)
    {
        using var tenant = _currentTenant.Change(context.TenantId);
        if (await _warehouses.FindByIdAsync(WarehouseId) == null)
            return;

        var doorCodes = WcsDoorLayout.Codes.ToArray();
        var existing = await _cells.GetListAsync(cell => doorCodes.Contains(cell.CellCode));
        var existingCodes = existing.Select(cell => cell.CellCode).ToHashSet();
        for (int index = 0; index < doorCodes.Length; index++)
        {
            string code = doorCodes[index];
            if (existingCodes.Contains(code))
                continue;

            var door = new Cell(code, nameof(CellType.Station), $"存取件窗口{index + 1}", WarehouseId)
            {
                CellModel = string.Empty,
                TenantId = context.TenantId
            };
            door.SetRunStatus(nameof(CellRunStatus.Disable));
            await _cells.InsertAsync(door);
        }
    }
}
