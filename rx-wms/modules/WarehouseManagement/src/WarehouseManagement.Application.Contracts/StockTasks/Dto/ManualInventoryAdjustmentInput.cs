using System.ComponentModel.DataAnnotations;

namespace WarehouseManagement.StockTasks.Dto;

/// <summary>管理员确认密集架实物已人工放入或取走后的库存补录请求。</summary>
public class ManualInventoryAdjustmentInput
{
    /// <summary>已在 WMS 登记的完整实物条码。</summary>
    [Required]
    public string MaterialBarcode { get; set; }

    /// <summary>实物放入或取走的密集架库位编码。</summary>
    [Required]
    public string CellCode { get; set; }

    /// <summary>true 表示补录放入，false 表示补录取走；须明确指定。</summary>
    [Required]
    public bool? IsStockIn { get; set; }
}
