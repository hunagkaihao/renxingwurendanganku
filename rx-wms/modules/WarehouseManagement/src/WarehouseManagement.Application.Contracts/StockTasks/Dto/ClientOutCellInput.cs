namespace WarehouseManagement.StockTasks.Dto
{
    /// <summary>
    /// 客户端物料出库任务下发请求
    /// </summary>
    public class ClientOutCellInput
    {
        /// <summary>是否在当前执行任务结束后优先取样，默认普通任务。</summary>
        public bool IsUrgent { get; set; }

        /// <summary>
        /// 物料条码，用于区分同种物料的不同实物。与库位至少填写一个。
        /// </summary>
        public string MaterialBarcode { get; set; }

        /// <summary>
        /// WMS 库位编码、库位名称或已登记、映射的物理库位码（列-面-层-节-位）。与物料条码至少填写一个。
        /// </summary>
        public string CellCode { get; set; }

        /// <summary>
        /// 可选取样窗口编码，例如 12001。留空时按物料规格自动分配。
        /// </summary>
        public string EndStationCode { get; set; }
    }
}
