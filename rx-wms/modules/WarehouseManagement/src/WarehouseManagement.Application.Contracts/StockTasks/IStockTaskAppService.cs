using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using Volo.Abp.Application.Services;
using Volo.Abp.Application.Dtos;
using Lion.AbpPro.Extension.Customs.Dtos;
using WarehouseManagement.StockTasks.Dto;
using WarehouseManagement.WcsTasks.Dto;

namespace WarehouseManagement.StockTasks
{
    public interface IStockTaskAppService : IApplicationService
    {

        Task<PagedResultDto<StockTaskDto>> GetPagingListAsync(PagingStockTaskListInput input);

        Task<PagedResultDto<StockTaskDetailDto>> GetPagingDetailListAsync(PagingStockTaskDetailInput input);

        Task<PagedResultDto<StockTaskDetailDto>> GetPagingDetailListByMaterialIdAsync(PagingStockTaskDetailInput input);

        /// <summary>
        /// 更新书籍
        /// </summary>
        /// <param name="input"></param>
        /// <returns></returns>
        Task<StockTaskDto> UpdateAsync(UpdateStockTaskDto input);

        /// <summary>
        /// 删除书籍
        /// </summary>
        Task DeleteAsync(IdIntInput input);

        //档案借阅出库
        Task<bool> PickOutTask(List<PickOutDto> input);

        Task<StockTaskDto> SetAsCancelAsync(IdIntInput input);



        /// <summary>
        /// 创建档案入库任务
        /// </summary>
        /// <param name="input"></param>
        /// <returns></returns>
        Task<StockTaskDto> CreateWCSIn(CreateStockInTaskDto input);
        /// <summary>
        /// 扫码分配库位下发任务
        /// </summary>
        /// <param name="materialBoxBarcode">物料容器条码</param>
        /// <param name="cellModel">可选物料规格，供无法识别条码类型时使用。</param>
        /// <param name="startStationCode">可选留样柜门编码，留空时按现有规则分配。</param>
        /// <param name="endCellCode">可选留样货架库位编码，留空时按存放顺序分配。</param>
        /// <returns>WCS 已受理入库和柜门授权时返回 true。</returns>
        Task<bool> ScanAndDispatchToWCS(string materialBoxBarcode, string cellModel = null, string startStationCode = null, string endCellCode = null);

        /// <summary>预约留样位置并请求开门。</summary>
        Task<StockTaskDto> BeginSampleDeposit(string materialBoxBarcode, string cellModel = null, string startStationCode = null, string endCellCode = null, bool isUrgent = false);

        /// <summary>按条码查找膜料或粒料类型。</summary>
        Task<string> GetSampleDepositType(string materialBoxBarcode);

        /// <summary>二次确认后打开指定留样预约的柜门。</summary>
        Task<StockTaskDto> OpenReservedSampleDoor(int taskId, string doorCode);

        /// <summary>按柜门实测信号推进放料预约和正式入库。</summary>
        Task<StockTaskDto> AdvanceSampleDeposit(int taskId, bool manualConfirmation = false);

        /// <summary>取消尚未下发的留样预约并释放预留点位。</summary>
        Task<StockTaskDto> CancelSampleDeposit(int taskId);

        /// <summary>核对指定柜门的留样预约是否已取消或异常结束。</summary>
        Task<bool> IsSampleDepositAborted(int taskId, string doorCode);
        /// <summary>
        /// 档案入库分配库位
        /// </summary>
        /// <param name="input"></param>
        /// <returns></returns>
        Task<Boolean> WCSSetCell(int input);
        Task<StockTaskDto> OpenDoorAndWCSInExcute(int input);
        /// <summary>
        /// 创建Wcs出库
        /// </summary>
        /// <param name="input"></param>
        /// <returns></returns>
        Task<StockTaskDto> CreateWCSOut(CreateStockOutTaskDto input);

        /// <summary>
        /// 创建临时借用出库任务，并下发至存取一体机窗口。
        /// </summary>
        Task<StockTaskDto> BorrowStockOutAsync(BorrowStockOutInput input);

        /// <summary>
        /// 创建临时借用物料的归还入库任务，并自动分配目标库位。
        /// </summary>
        Task<StockTaskDto> ReturnStockInAsync(ReturnStockInInput input);

        /// <summary>
        /// 批量出库任务
        /// </summary>
        /// <param name="areaCode"></param>
        /// <returns></returns>
        Task<bool> BatBoxInByArea(string areaCode);

        //Task<bool> BatInSetExecute();


        /// <summary>
        /// 一体机出库
        /// </summary>
        /// <param name="input">客户端出库请求</param>
        /// <returns></returns>
        Task<StockTaskDto> ClientOutCell(ClientOutCellInput input);

        /// <summary>管理员按已经发生的实物操作补录密集架库存。</summary>
        /// <param name="input">实物条码、密集架库位及补录方向。</param>
        Task AdjustManualInventoryAsync(ManualInventoryAdjustmentInput input);

        /// <summary>
        /// 获取出入库任务
        /// </summary>
        /// <returns></returns>
        Task<List<StockTaskDto>> GetInOutTask();

        /// <summary>
        /// 一体机任务自动下达
        /// </summary>
        /// <param name="input"></param>
        /// <returns></returns>
        Task TaskAssign(int stockId);
        /// <summary>
        /// 创建疲劳任务
        /// </summary>
        /// <returns></returns>
        Task CreateBatTest();
        //手动完成任务

        //指定库位下达

        //批量取消任务
        //Task ManyDeleteTask(int stockId);

        //通过任务ID开门
        Task ControlDoorOpen (int stockId);

        /// <summary>核对已完成的取样任务及关门有料信号，供终端显示重开确认。</summary>
        Task<StockTaskDto> GetSampleOutDoorReopenAsync(string doorCode);

        /// <summary>复核终端确认的取样任务并请求 WCS 打开对应柜门。</summary>
        Task ReopenSampleOutDoorAsync(int taskId, string doorCode);

        /// <summary>管理员按实体门号直接请求 WCS 开锁。</summary>
        Task OpenCabinetDoorManuallyAsync(string doorCode);

        //强制完成任务
        Task ForceComplete(int stockId);

        /// <summary>
        /// 接收 WCS 主动推送的任务生命周期状态。
        /// </summary>
        Task<ResultWcsTaskDto> WcsSetStockTaskStatus(WcsCallBackRequest input);




    }
}
