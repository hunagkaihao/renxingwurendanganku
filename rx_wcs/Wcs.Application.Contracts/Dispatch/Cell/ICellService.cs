using System.Threading.Tasks;
using Volo.Abp.Application.Services;

namespace Wcs.Dispatch;

public interface ICellService : IApplicationService
{
    public Task<ResponseDto> CellSeedsAsync(AddCellsDto cellsDto);

    public Task<ResponseDto> CellsAllClearAsync();

    /// <summary>按存放优先级返回指定仓库和物料规格的五段物理库位码，格式为列-面-层-节-位。</summary>
    Task<string[]> GetRackStorageOrderAsync(int warehouseId, string cellModel);
}
