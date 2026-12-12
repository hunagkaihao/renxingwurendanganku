using System;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Volo.Abp;
using Volo.Abp.DependencyInjection;
using Wcs.Cells.Models;
using Wcs.Mjj;

namespace Wcs.Cells;

/// <summary>统一解析订单和调度任务使用的搬运库位码。</summary>
public class StockCellResolver : ISingletonDependency
{
    private readonly ICellRepository _cells;
    private readonly MjjManager _rackLayout;

    public StockCellResolver(ICellRepository cells, MjjManager rackLayout)
    {
        _cells = cells;
        _rackLayout = rackLayout;
    }

    /// <summary>按原有三段库位码或物理列-面-层-节-位查找唯一库位。不存在时返回空。</summary>
    public async Task<DispatchCell> FindAsync(string code)
    {
        if (!TryParseCode(code, out var parts))
            return null;
        if (parts.Length == 3)
            return await _cells.FindByCellCodeAsync(code).ConfigureAwait(false);

        string physicalCode = FormattableString.Invariant($"{parts[0]}-{parts[1]}-{parts[2]}-{parts[3]}-{parts[4]}");
        var physicalCell = await _cells.FindByCellCodeAsync(physicalCode).ConfigureAwait(false);
        if (physicalCell != null)
            return physicalCell;

        int row = _rackLayout.GetWmsRowFromRackPosition((byte)parts[0], (byte)parts[1]);
        if (row < 1)
            return null;

        int layer = parts[2], section = parts[3], position = parts[4];
        var cells = await _cells.GetListAsync(cell => cell.Row == row && cell.LayerForPlc == layer &&
            cell.SectNoForPlc == section && cell.ColNoInSectForPlc == position).ConfigureAwait(false);
        var legacyCells = cells.Where(cell => TryParseCode(cell.CellCode, out var address) && address.Length == 3).ToList();
        if (legacyCells.Count > 1)
            throw new UserFriendlyException($"物理库位 {code} 对应多个库位，请先校正库位资料");

        return legacyCells.SingleOrDefault();
    }

    /// <summary>获取库位的物理列和面。已迁移库位直接读取五段码，旧库位按原排号转换。</summary>
    public static (int Column, int Face) GetRackPosition(DispatchCell cell, MjjManager layout)
    {
        return TryParseCode(cell.CellCode, out var address) && address.Length == 5
            ? (address[0], address[1])
            : (layout.GetMjjColFromWmsCellRow(cell.Row), layout.GetMjjZYNoFromCellRow(cell.Row));
    }

    /// <summary>将库位转换为用于判断同面和相邻过道的逻辑排号。</summary>
    public int GetRackRow(DispatchCell cell)
    {
        var (column, face) = GetRackPosition(cell, _rackLayout);
        return column is >= 1 and <= byte.MaxValue && face is 1 or 2
            ? _rackLayout.GetWmsRowFromRackPosition((byte)column, (byte)face)
            : -1;
    }

    /// <summary>校验搬运库位码格式，物理面为 1 左或 2 右，库位是否存在由查询时校验。</summary>
    public static bool IsValidCode(string code) => TryParseCode(code, out _);

    /// <summary>解析三段 WMS 地址或五段 PLC 物理地址，各分量均为正整数。</summary>
    private static bool TryParseCode(string code, out ushort[] parts)
    {
        parts = null;
        if (string.IsNullOrEmpty(code) || code.Length > 50)
            return false;

        string[] segments = code.Split('-');
        if (segments.Length is not (3 or 5))
            return false;

        parts = new ushort[segments.Length];
        for (int i = 0; i < segments.Length; i++)
        {
            if (!ushort.TryParse(segments[i], NumberStyles.None, CultureInfo.InvariantCulture, out parts[i]) || parts[i] == 0)
                return false;
        }

        return parts.Length == 3 || (parts[0] <= byte.MaxValue && parts[1] is 1 or 2);
    }
}
