using System.Threading.Tasks;
using Wcs.Controllers;
using Microsoft.AspNetCore.Mvc;

namespace Wcs.Dispatch;

[Route("wcs/dispatch")]
[ApiController]
public class CellController : WcsController, ICellService
{
    private readonly ICellService _cellService;

    public CellController(ICellService cellService)
    {
        _cellService = cellService;
    }

    [HttpPost("cellsClear")]
    [MiddlewareFilter(typeof(ApiLogPipeline))]
    public async Task<ResponseDto> CellsAllClearAsync()
    {
        return await _cellService.CellsAllClearAsync().ConfigureAwait(false);
    }

    [HttpPost("cellSeed")]
    [MiddlewareFilter(typeof(ApiLogPipeline))]
    public async Task<ResponseDto> CellSeedsAsync(AddCellsDto cellsDto)
    {
        return await _cellService.CellSeedsAsync(cellsDto).ConfigureAwait(false);
    }

    /// <summary>返回按入库优先级排列的膜料或粒料货架库位码，格式为列-面-层-节-位。</summary>
    [HttpGet("rackStorageOrder")]
    public Task<string[]> GetRackStorageOrderAsync(int warehouseId, string cellModel)
    {
        return _cellService.GetRackStorageOrderAsync(warehouseId, cellModel);
    }
}
