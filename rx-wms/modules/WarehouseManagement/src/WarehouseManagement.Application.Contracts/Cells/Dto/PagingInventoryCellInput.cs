using Lion.AbpPro.Extension.Customs.Dtos;

namespace WarehouseManagement.Cells.Dto
{
    /// <summary>
    /// 第三方库存分页查询参数。
    /// </summary>
    public class PagingInventoryCellInput : PagingBase
    {
        /// <summary>
        /// 库位名称、库位编码或实物条码关键字。
        /// </summary>
        public string Filter { get; set; }
    }
}
