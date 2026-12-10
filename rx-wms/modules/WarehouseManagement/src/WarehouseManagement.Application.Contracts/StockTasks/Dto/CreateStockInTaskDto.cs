using System.ComponentModel.DataAnnotations;

namespace WarehouseManagement.StockTasks.Dto
{
    /// <summary>
    /// 创建入库预约任务的请求参数。
    /// 物料名称、类型、单位和有效期由服务端按物料码从基础物料信息中读取，不允许由客户端传入。
    /// </summary>
    public class CreateStockInTaskDto
    {
        /// <summary>
        /// 客户填写的实物条码，例如 ML010033-20260929010；用于区分同种物料并扫码执行任务。
        /// </summary>
        [Required]
        public string MaterialBarcode { get; set; }

        /// <summary>
        /// 基础物料编码。
        /// </summary>
        [Required]
        public string MaterialCode { get; set; }

        /// <summary>
        /// 预约创建用户的外部标识。
        /// </summary>
        public string CreatorUserCode { get; set; }

        /// <summary>
        /// 预约创建时间，格式为 yyyy-MM-dd HH:mm:ss。
        /// </summary>
        [Required]
        public string MaterialCreateTime { get; set; }

        /// <summary>
        /// 入库起始柜门主键；与编码均未指定时，预约创建阶段按物料类型分配空闲柜门。
        /// </summary>
        public int StartCellId { get; set; }

        /// <summary>
        /// 入库任务起始点位编码。
        /// </summary>
        public string StartCellCode { get; set; }

        /// <summary>
        /// 指定目标库位的主键；与编码均未指定时，预约创建阶段按物料类型分配并预留空闲货架库位。
        /// </summary>
        public int EndCellId { get; set; }

        /// <summary>
        /// WMS 库位编码或已映射的 WCS 物理库位码（列-面-层-节-位）；与主键均未指定时自动分配，同时指定时必须对应同一库位。
        /// </summary>
        public string EndCellCode { get; set; }
    }
}
