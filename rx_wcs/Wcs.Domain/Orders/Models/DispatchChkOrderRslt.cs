using System;
using System.ComponentModel.DataAnnotations;
using Volo.Abp;
using Volo.Abp.Domain.Entities;
using Wcs.Cells;

namespace Wcs.Orders.Models;

public class DispatchChkOrderRslt : Entity<int>
{
    private DispatchChkOrderRslt()
    {

    }

    public DispatchChkOrderRslt(string orderCode, string cellCode, string plateCode, string queryCode = "")
    {
        Check.NotNullOrEmpty(orderCode, nameof(orderCode));
        Check.NotNullOrEmpty(cellCode, nameof(cellCode));
        Check.NotNullOrEmpty(plateCode, nameof(plateCode));
        if (!StockCellResolver.IsValidCode(cellCode))
            throw new Exception($"盘点库位 {cellCode} 格式不正确，须为列-面-层-节-位或历史三段码");
        if (plateCode != "waiting" && plateCode != "empty" && plateCode != "error" && !int.TryParse(plateCode, out int iPlateCode))
            throw new Exception($"档案盒条码可取值为waiting、 empty、 error或整数，当前值为{plateCode}，不符合要求");

        OrderCode = orderCode;
        CellCode = cellCode;
        PlateCode = plateCode;
        QueryCode = queryCode;
    }

    [StringLength(50)]
    [Required]
    public string OrderCode { get; set; } = string.Empty;    //所属的盘点订单Code

    [StringLength(50)]
    [Required]
    public string CellCode { get; set; } = string.Empty;   //盘点的其中一个库位号

    [StringLength(50)]
    [Required]
    public string PlateCode { get; set; } = string.Empty;   //库位中的档案盒号，没有盒子反馈empty，检测失败反馈error，尚未检查默认waiting

    [StringLength(50)]
    [Required]
    public string QueryCode { get; set; } = string.Empty;   //盘点结果查询码
}
