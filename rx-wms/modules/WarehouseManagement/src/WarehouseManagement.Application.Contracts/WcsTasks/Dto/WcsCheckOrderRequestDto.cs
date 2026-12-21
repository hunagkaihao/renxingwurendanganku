namespace WarehouseManagement.WcsTasks.Dto;

/// <summary>
/// WMS 向 WCS 下发的单个连续盘点扫描段。
/// 一个扫描段必须位于同一排、同一层，WCS/PLC 在起终点之间连续扫码。
/// </summary>
public class WcsCheckOrderRequestDto
{
    /// <summary>扫描段唯一订单号。</summary>
    public string OrderCode { get; set; }

    /// <summary>盘点结果查询码。逐库位下发时每个订单使用独立查询码。</summary>
    public string QueryCode { get; set; }

    /// <summary>扫描段起始库位。</summary>
    public string StartCellCode { get; set; }

    /// <summary>扫描段终止库位。</summary>
    public string EndCellCode { get; set; }

    /// <summary>调度优先级。</summary>
    public int Priority { get; set; }

    /// <summary>扫描后是否回零；空值沿用 WCS 原有的盘点结束判定。</summary>
    public bool? ReturnHomeAfterScan { get; set; }
}
