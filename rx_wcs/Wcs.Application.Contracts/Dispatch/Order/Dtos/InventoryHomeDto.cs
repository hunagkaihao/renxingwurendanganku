using System.ComponentModel.DataAnnotations;

namespace Wcs.Dispatch;

/// <summary>为已结束且需回零的单库位扫描请求回零。</summary>
public class InventoryHomeDto
{
    /// <summary>已结束的盘点扫描订单号，普通查询复用最近的回零订单。</summary>
    [Required]
    [RegularExpression(@"^INV-[0-9]+$")]
    public string scanOrderCode { get; set; } = string.Empty;

    /// <summary>人工重新确认取消时，可对已取消或强制结束的回零订单重新建单。</summary>
    public bool retryInterrupted { get; set; }
}
