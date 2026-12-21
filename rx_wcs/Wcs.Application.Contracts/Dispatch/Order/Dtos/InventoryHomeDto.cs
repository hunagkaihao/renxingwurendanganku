using System.ComponentModel.DataAnnotations;

namespace Wcs.Dispatch;

/// <summary>为已完成且未回零的单库位扫描请求回零。</summary>
public class InventoryHomeDto
{
    /// <summary>已完成的盘点扫描订单号，同一个订单号只生成一次回零任务。</summary>
    [Required]
    [RegularExpression(@"^INV-[0-9]+$")]
    public string scanOrderCode { get; set; } = string.Empty;
}
