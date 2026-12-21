using System;
using System.Collections.Generic;
using System.Text;
using Volo.Abp.Application.Dtos;

namespace WarehouseManagement.Cells.Dto
{
    public class CellDto : AuditedEntityDto<int>
    {
        /// <summary>货架物理库位码为列-面-层-节-位，兼容原三段库位码。</summary>
        public string CellCode { get; set; }
        public string CellName { get; set; }
        public string CellType { get; set; }
        public string CellModel { get; set; }
        /// <summary>点位所属仓库的主键。</summary>
        public int WarehouseId { get; set; }
        public string MaterialCode { get; set; }
        /// <summary>
        /// 库存查询返回的在库实物条码，用于区分同种物料的不同实物。
        /// 其他库位接口未填充时为空。
        /// </summary>
        public string MaterialBarcode { get; set; }
        /// <summary>在库实物登记的样品名称，未登记时为空。</summary>
        public string SampleName { get; set; }
        /// <summary>在库样品的物料规格码，ML 为膜料，LL 为粒料。</summary>
        public string MaterialType { get; set; }
        /// <summary>在库样品登记的有效期，数值以天为单位。</summary>
        public string RetentionPeriod { get; set; }
        /// <summary>库存查询时的剩余有效期，单位为天。不足一天向上取整，到期为 0，未设置有效期或数据缺失时为空。</summary>
        public int? RemainingRetentionDays { get; set; }
        /// <summary>在库样品的入库时间，沿用 WMS 保存的本地时间字符串。</summary>
        public string MaterialInDate { get; set; }
        public string DeviceCode { get; set; }
        public int Cell_x { get; set; }
        public int Cell_y { get; set; }
        public int Cell_z { get; set; }
        public string CellStatus { get; set; }
        public string RunStatus { get; set; }

    }
}
