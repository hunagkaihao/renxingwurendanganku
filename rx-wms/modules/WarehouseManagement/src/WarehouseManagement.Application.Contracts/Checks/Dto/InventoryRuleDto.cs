using System;
using System.ComponentModel.DataAnnotations;

namespace WarehouseManagement.Checks.Dto;

/// <summary>一体机盘库规则，每月按北京时间执行一次。</summary>
public class InventoryRuleDto
{
    /// <summary>盘点总开关。关闭后结束当前库位并取消剩余库位。</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>每月盘点日期，取值 1～31，短月份按月末执行。</summary>
    [Range(1, 31)]
    public int DayOfMonth { get; set; } = 1;

    /// <summary>北京时间，24 小时制 HH:mm。</summary>
    [Required, RegularExpression(@"^(?:[01][0-9]|2[0-3]):[0-5][0-9]$")]
    public string TimeOfDay { get; set; } = "01:00";

    /// <summary>选中的物理列号，空数组表示整个仓库。</summary>
    [Required]
    public int[] Columns { get; set; } = Array.Empty<int>();
}

/// <summary>已保存的盘库规则和当前仓库可选择的物理列。</summary>
public class InventoryRuleViewDto : InventoryRuleDto
{
    /// <summary>从货架库位资料读取的物理列号，按升序排列。</summary>
    public int[] AvailableColumns { get; set; }
}
