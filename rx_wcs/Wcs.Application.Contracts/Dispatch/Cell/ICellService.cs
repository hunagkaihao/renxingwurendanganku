using System.Threading.Tasks;
using Volo.Abp.Application.Services;

namespace Wcs.Dispatch;

public interface ICellService : IApplicationService
{
    public Task<ResponseDto> CellSeedsAsync(AddCellsDto cellsDto);

    public Task<ResponseDto> CellsAllClearAsync();

    /// <summary>按密集架物理顺序返回指定仓库、物料规格可存放的 WMS 库位码。</summary>
    Task<string[]> GetRackStorageOrderAsync(int warehouseId, string cellModel);
}
