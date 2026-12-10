using Volo.Abp.Application.Dtos;

namespace Wcs.Dispatch;

/// <summary>
/// 出入库订单
/// </summary>
public class AddStockOrderDto : EntityDto
{
    public string orderCode { get; set; } = string.Empty;    //调度订单Code，不可重复

    public string plateCode { get; set; } = string.Empty;   //托盘或物料承载物条码

    /// <summary>物流起点。设备填节点编码，库位按列-面-层-节-位填写，兼容旧排-列-层编码。</summary>
    public string startNode { get; set; } = string.Empty;

    /// <summary>物流终点。设备填节点编码，库位按列-面-层-节-位填写，兼容旧排-列-层编码。</summary>
    public string endNode { get; set; } = string.Empty;

    /// <summary>
    /// WMS 传入的任务类型。当前 WCS 仅接收该字段，实际任务类型仍按起点和终点推导。
    /// </summary>
    public string taskType { get; set; } = string.Empty;

    /// <summary>PLC DB500 产品号，1 为膜料，2 和 3 为两区粒料。空值由 WCS 按库位推导。</summary>
    public int? productType { get; set; }

    public int priority { get; set; }
}
