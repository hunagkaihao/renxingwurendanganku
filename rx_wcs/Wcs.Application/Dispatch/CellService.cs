using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Wcs.Cells;
using Wcs.Cells.Models;
using Wcs.LogTool;
using Microsoft.Extensions.Logging;
using Volo.Abp;
using Volo.Abp.Domain.Repositories;
using Wcs.Mjj;
using Wcs.PlcTool;

namespace Wcs.Dispatch;

public class CellService : WcsAppService, ICellService
{
    private readonly CellManager _cellManager;
    private readonly ICellRepository _cellRepository;
    /// <summary>负责按当前设备配置换算并校验 PLC 物理列面。</summary>
    private readonly MjjManager _rackLayout;
    private ILogger<CellService> _logger;

    public CellService(
        CellManager cellManager, 
        ICellRepository cellRepository,
        ILogger<CellService> logger,
        MjjManager rackLayout)
    {
        _cellManager = cellManager;
        _cellRepository = cellRepository;
        _logger = logger;
        _rackLayout = rackLayout;
    }

    /// <summary>膜料从 1 列右面正排，粒料从 25 列左面反排；每面按 PLC 层、节、位升序。</summary>
    /// <param name="warehouseId">WCS 库位所属仓库。</param>
    /// <param name="cellModel">WMS 物料类型，ML 为膜料，LL 为粒料。</param>
    /// <returns>按存放优先级排列的五段物理库位码，格式为列-面-层-节-位。</returns>
    public async Task<string[]> GetRackStorageOrderAsync(int warehouseId, string cellModel)
    {
        if (cellModel is not ("ML" or "LL"))
            throw new UserFriendlyException("物料规格必须为 ML 或 LL");

        bool film = cellModel == "ML";
        // WMS 物料类型与 WCS 档案盒规格使用不同编码；物料分区按 PLC 产品号判定。
        var cells = await _cellRepository.GetListAsync(cell => cell.WarehouseId == warehouseId);
        var positions = cells.Select(cell => (Cell: cell, Position: StockCellResolver.GetRackPosition(cell, _rackLayout)))
            .Select(item => (item.Cell, item.Position.Column, item.Position.Face))
            .Where(position => position.Column is >= 1 and <= 25 && position.Face is 1 or 2 &&
                (position.Column != 1 || position.Face == 2) && (position.Column != 25 || position.Face == 1) &&
                _rackLayout.IsMjjPosCanReach((byte)position.Column, (byte)position.Face, out _) &&
                (Db500GantryCommand.ProductNumberForRack((ushort)position.Column, (ushort)position.Face) == 1) == film);

        var ordered = film
            ? positions.OrderBy(position => position.Column).ThenBy(position => position.Face)
            : positions.OrderByDescending(position => position.Column).ThenByDescending(position => position.Face);
        return ordered.ThenBy(position => position.Cell.LayerForPlc)
            .ThenBy(position => position.Cell.SectNoForPlc)
            .ThenBy(position => position.Cell.ColNoInSectForPlc)
            .Select(position => FormattableString.Invariant(
                $"{position.Column}-{position.Face}-{position.Cell.LayerForPlc}-{position.Cell.SectNoForPlc}-{position.Cell.ColNoInSectForPlc}"))
            .ToArray();
    }

    public async Task<ResponseDto> CellSeedsAsync(AddCellsDto cellsDto)
    {
        try
        {
            int column = _rackLayout.GetMjjColFromWmsCellRow(cellsDto.rowNo);
            int face = _rackLayout.GetMjjZYNoFromCellRow(cellsDto.rowNo);
            if (column < 1 || face < 1 || !_rackLayout.IsMjjPosCanReach((byte)column, (byte)face, out _))
                return new ResponseDto { success = false, message = "库位排号未对应可达的密集架列面" };

            List<DispatchCell> cells = await _cellManager.CreateCells(
                cellsDto.rowNo, 
                cellsDto.colCnt, 
                cellsDto.startLayerNo,
                cellsDto.layerCnt, 
                cellsDto.rowNoForPlc,
                cellsDto.layerConsistence,
                cellsDto.sectConsistence,
                cellsDto.colConsistence,
                cellsDto.warehouseId, 
                cellsDto.cellSpecs,
                cellsDto.colCntInSect,
                cellsDto.relativeNode).ConfigureAwait(false);
            if(cells == null)
                return new ResponseDto(){ success = false, message = "创建失败" };
            foreach (var cell in cells)
                cell.SetPhysicalAddress(column, face);

            var codes = cells.Select(cell => cell.CellCode).ToList();
            var existing = await _cellRepository.GetListAsync(cell => codes.Contains(cell.CellCode)).ConfigureAwait(false);
            if (existing.Count > 0 || codes.Distinct(StringComparer.Ordinal).Count() != codes.Count)
                return new ResponseDto { success = false, message = "五段库位码已存在或重复" };

            foreach(var cell in cells)
            {
                await Task.Delay(1).ConfigureAwait(false);
                await _cellRepository.InsertAsync(cell).ConfigureAwait(false);
            }
            return new ResponseDto(){success = true, message = "创建成功"};
        }
        catch(Exception e)
        {
            _logger.Error(e.Message);
            return new ResponseDto(){ success = false, message = e.Message };
        }
    }

    public async Task<ResponseDto> CellsAllClearAsync()
    {
        try
        {
            await _cellRepository.DeleteAsync(o => o.Id > 0).ConfigureAwait(false);
            return new ResponseDto(){ success = true, message = "删除成功" };
        }
        catch(Exception e)
        {
            _logger.Error(e.Message);
            return new ResponseDto(){ success = false, message = e.Message };
        }
    }

}
