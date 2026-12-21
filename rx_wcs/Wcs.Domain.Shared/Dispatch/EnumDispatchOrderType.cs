namespace Wcs.Dispatch
{
    public enum EnumDispatchOrderType
    {
        StockIn, //入库
        StockOut, //出库
        CheckDown, //盘点
        Move, //移库
        /// <summary>盘点暂停或结束时单独执行的龙门回零订单。</summary>
        InventoryHome
    }
}
