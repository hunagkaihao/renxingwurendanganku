using Lion.AbpPro.Extension.Customs.Dtos;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Configuration;
using Swashbuckle.AspNetCore.Annotations;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Volo.Abp.Application.Dtos;
using Volo.Abp.Authorization;
using WarehouseManagement.StockTasks.Dto;
using WarehouseManagement.WcsTasks.Dto;

namespace WarehouseManagement.StockTasks
{
    [Route("api/StockTasks")]
    public class StockTasksController : WarehouseManagementController, IStockTaskAppService
    {
        private readonly IStockTaskAppService _stockTaskAppService;

        /// <summary>终端刷新配置来源，支持读取当前应用配置值。</summary>
        private readonly IConfiguration _configuration;

        public StockTasksController(IStockTaskAppService stockTaskAppService, IConfiguration configuration)
        {
            _stockTaskAppService = stockTaskAppService;
            _configuration = configuration;
        }

        /// <summary>获取留样任务自动刷新间隔，单位秒；允许 1～86400 秒，缺失或无效时返回 60 秒。</summary>
        [HttpGet("retentionRefreshInterval")]
        [SwaggerOperation(summary: "获取留样任务刷新间隔（秒）", Tags = new[] { "StockTasks" })]
        public int GetRetentionRefreshInterval()
        {
            return int.TryParse(_configuration["Terminal:RetentionTaskRefreshSeconds"], out var seconds)
                && seconds >= 1 && seconds <= 86400 ? seconds : 60;
        }
        /// <summary>获取取样任务自动刷新间隔，单位秒；允许 1～86400 秒，缺失或无效时返回 60 秒。</summary>
        [HttpGet("samplingRefreshInterval")]
        [SwaggerOperation(summary: "获取取样任务刷新间隔（秒）", Tags = new[] { "StockTasks" })]
        public int GetSamplingRefreshInterval()
        {
            return int.TryParse(_configuration["Terminal:SamplingTaskRefreshSeconds"], out var seconds)
                && seconds >= 1 && seconds <= 86400 ? seconds : 60;
        }

        /// <summary>一体机管理员创建入库预约，创建人取当前登录账号，复用现有物料校验和点位分配。</summary>
        [Authorize]
        [HttpPost("terminalReservation")]
        [SwaggerOperation(summary: "管理员创建入库预约", Tags = new[] { "StockTasks" })]
        public async Task<StockTaskDto> CreateTerminalReservationAsync(CreateStockInTaskDto input)
        {
            // 沿用 ABP 会话角色判断，与终端人员注册及应用配置保持一致。
            // ASP.NET IsInRole 使用 ClaimsIdentity.RoleClaimType，可能与 ABP 的角色声明类型不同。
            if (!CurrentUser.IsAuthenticated || !CurrentUser.IsInRole("admin"))
                throw new AbpAuthorizationException("请使用具有 admin 角色的管理员账号创建入库预约。");
            input.CreatorUserCode = CurrentUser.UserName;
            return await _stockTaskAppService.CreateWCSIn(input);
        }

        [HttpPost("delete")]
        [SwaggerOperation(summary: "删除任务", Tags = new[] { "StockTasks" })]
        public async Task DeleteAsync(IdIntInput input)
        {
            await _stockTaskAppService.DeleteAsync(input);
        }
        [HttpPost("page")]
        [SwaggerOperation(summary: "获取任务清单", Tags = new[] { "StockTasks" })]
        public async Task<PagedResultDto<StockTaskDto>> GetTaskListAsync(TaskListQueryInput input)
        {
            return await _stockTaskAppService.GetPagingListAsync(new PagingStockTaskListInput
            {
                PageIndex = input.PageIndex,
                PageSize = input.PageSize,
                Filter = input.Filter,
                StartCreationTime = input.StartCreationTime,
                EndCreationTime = input.EndCreationTime,
                TaskStatus = input.TaskStatus
            });
        }

        /// <summary>
        /// 管理页面使用的任务查询，保留计划过滤和隐藏结束任务的选项。
        /// </summary>
        [HttpPost("management/page")]
        [ApiExplorerSettings(IgnoreApi = true)]
        public async Task<PagedResultDto<StockTaskDto>> GetPagingListAsync(PagingStockTaskListInput input)
        {
            return await _stockTaskAppService.GetPagingListAsync(input); ;
        }
        [HttpPost("pageDetail")]
        [SwaggerOperation(summary: "获取任务清单明细", Tags = new[] { "StockTasks" })]
        public async Task<PagedResultDto<StockTaskDetailDto>> GetPagingDetailListAsync(PagingStockTaskDetailInput input)
        {
            return await _stockTaskAppService.GetPagingDetailListAsync(input);
        }
        [HttpPost("pageDetailByMaterialId")]
        [SwaggerOperation(summary: "获取物料出入库任务清单明细", Tags = new[] { "StockTasks" })]
        public async Task<PagedResultDto<StockTaskDetailDto>> GetPagingDetailListByMaterialIdAsync(PagingStockTaskDetailInput input)
        {
            return await _stockTaskAppService.GetPagingDetailListByMaterialIdAsync(input);
        }
        [HttpPost("update")]
        [SwaggerOperation(summary: "修改物料盒", Tags = new[] { "StockTasks" })]
        public async Task<StockTaskDto> UpdateAsync(UpdateStockTaskDto input)
        {
            return await _stockTaskAppService.UpdateAsync(input);
        }
        [HttpPost("taskCancel")]
        [SwaggerOperation(summary: "取消任务", Tags = new[] { "StockTasks" })]
        public async Task<StockTaskDto> SetAsCancelAsync(IdIntInput input)
        {
            return await _stockTaskAppService.SetAsCancelAsync(input);
        }
        [HttpPost("pickOutTask")]
        [SwaggerOperation(summary: "创建借用出库任务", Tags = new[] { "StockTasks" })]
        public async Task<bool> PickOutTask(List<PickOutDto> input)
        {
            return await _stockTaskAppService.PickOutTask(input);
        }
        [HttpPost("createWCSIn")]
        [SwaggerOperation(summary: "创建物料入库预约任务", Tags = new[] { "StockTasks" })]
        public async Task<StockTaskDto> CreateWCSIn(CreateStockInTaskDto input)
        {
            return await _stockTaskAppService.CreateWCSIn(input);
        }
        [Authorize]
        [HttpPost("scanAndDispatchToWCS")]
        [SwaggerOperation(summary: "一体机扫码选位并下发入库任务", Tags = new[] { "StockTasks" })]
        public async Task<bool> ScanAndDispatchToWCS(string materialBoxBarcode, string cellModel = null, string startStationCode = null, string endCellCode = null)
        {
            return await _stockTaskAppService.ScanAndDispatchToWCS(materialBoxBarcode, cellModel, startStationCode, endCellCode);
        }
        /// <summary>一体机预约留样位置并请求开门。</summary>
        [Authorize]
        [HttpPost("sampleDeposit/begin")]
        public Task<StockTaskDto> BeginSampleDeposit(string materialBoxBarcode, string cellModel = null, string startStationCode = null, string endCellCode = null, bool isUrgent = false) =>
            _stockTaskAppService.BeginSampleDeposit(materialBoxBarcode, cellModel, startStationCode, endCellCode, isUrgent);

        /// <summary>返回当前条码匹配的留样类型。</summary>
        [Authorize]
        [HttpGet("sampleDeposit/type")]
        public Task<string> GetSampleDepositType(string materialBoxBarcode) => _stockTaskAppService.GetSampleDepositType(materialBoxBarcode);

        /// <summary>读取柜门信号并推进留样预约。</summary>
        [Authorize]
        [HttpPost("sampleDeposit/advance")]
        public Task<StockTaskDto> AdvanceSampleDeposit(int taskId, bool manualConfirmation = false) =>
            _stockTaskAppService.AdvanceSampleDeposit(taskId, manualConfirmation);

        /// <summary>取消尚未下发的留样预约。</summary>
        [Authorize]
        [HttpPost("sampleDeposit/cancel")]
        public Task<StockTaskDto> CancelSampleDeposit(int taskId) => _stockTaskAppService.CancelSampleDeposit(taskId);

        /// <summary>供 WCS 核对指定柜门开锁等待所关联的留样预约终态。</summary>
        [Authorize]
        [HttpPost("sampleDeposit/isAborted")]
        public Task<bool> IsSampleDepositAborted(int taskId, string doorCode) =>
            _stockTaskAppService.IsSampleDepositAborted(taskId, doorCode);

        /// <summary>二次确认后打开指定留样预约的柜门。</summary>
        [Authorize]
        [HttpPost("sampleDeposit/openReservedDoor")]
        public Task<StockTaskDto> OpenReservedSampleDoor(int taskId, string doorCode) =>
            _stockTaskAppService.OpenReservedSampleDoor(taskId, doorCode);

        [HttpPost("wcsInSetCell")]
        [SwaggerOperation(summary: "物料任务分配库位", Tags = new[] { "StockTasks" })]
        public async Task<Boolean> WCSSetCell(int input)
        {
            return await _stockTaskAppService.WCSSetCell(input);
        }
        [HttpPost("openDoorAndWCSInExcute")]
        [SwaggerOperation(summary: "扫码打开柜门下达给WCS", Tags = new[] { "StockTasks" })]
        public async Task<StockTaskDto> OpenDoorAndWCSInExcute(int input)
        {
            return await _stockTaskAppService.OpenDoorAndWCSInExcute(input);
        }
        [HttpPost("batBoxInByArea")]
        [SwaggerOperation(summary: "创建物料批量出库任务", Tags = new[] { "StockTasks" })]
        public async Task<bool> BatBoxInByArea(string input)
        {
            return await _stockTaskAppService.BatBoxInByArea(input);
        }
        [HttpPost("createWCSOut")]
        [SwaggerOperation(summary: "创建物料出库预约任务", Tags = new[] { "StockTasks" })]
        public async Task<StockTaskDto> CreateWCSOut(CreateStockOutTaskDto input)
        {
            return await _stockTaskAppService.CreateWCSOut(input);
        }
        [HttpPost("borrowStockOut")]
        [SwaggerOperation(summary: "创建临时借用出库任务", Tags = new[] { "StockTasks" })]
        public async Task<StockTaskDto> BorrowStockOutAsync(BorrowStockOutInput input)
        {
            return await _stockTaskAppService.BorrowStockOutAsync(input);
        }
        [HttpPost("returnStockIn")]
        [SwaggerOperation(summary: "创建临时借用归还入库任务", Tags = new[] { "StockTasks" })]
        public async Task<StockTaskDto> ReturnStockInAsync(ReturnStockInInput input)
        {
            return await _stockTaskAppService.ReturnStockInAsync(input);
        }
        [HttpPost("clientOutCell")]
        [SwaggerOperation(summary: "一体机创建物料出库任务", Tags = new[] { "StockTasks" })]
        public async Task<StockTaskDto> ClientOutCell(ClientOutCellInput input)
        {
            return await _stockTaskAppService.ClientOutCell(input);
        }

        /// <summary>提交管理员人工放入或取走后的密集架库存补录。</summary>
        /// <param name="input">实物条码、库位及补录方向。</param>
        [Authorize]
        [HttpPost("manualInventoryAdjustment")]
        public Task AdjustManualInventoryAsync([FromBody] ManualInventoryAdjustmentInput input)
        {
            return _stockTaskAppService.AdjustManualInventoryAsync(input);
        }
        [HttpPost("allInOutTask")]
        [SwaggerOperation(summary: "一体机物料任务", Tags = new[] { "StockTasks" })]
        public async Task<List<StockTaskDto>> GetInOutTask()
        {
            return await _stockTaskAppService.GetInOutTask();
        }
        [HttpPost("openDoor")]
        [SwaggerOperation(summary: "一体机物料开门任务", Tags = new[] { "StockTasks" })]
        public async Task ControlDoorOpen(int stockId)
        {
            await _stockTaskAppService.ControlDoorOpen(stockId);
        }

        /// <summary>获取柜门当前可以重开的已完成取样任务。</summary>
        [Authorize]
        [HttpGet("sampleOut/reopenDoor")]
        public Task<StockTaskDto> GetSampleOutDoorReopenAsync(string doorCode) =>
            _stockTaskAppService.GetSampleOutDoorReopenAsync(doorCode);

        /// <summary>终端确认取样任务和柜门后，请求按门号重新开锁。</summary>
        [Authorize]
        [HttpPost("sampleOut/reopenDoor")]
        public Task ReopenSampleOutDoorAsync(int taskId, string doorCode) =>
            _stockTaskAppService.ReopenSampleOutDoorAsync(taskId, doorCode);

        /// <summary>管理员手动打开指定的柜门。</summary>
        [Authorize]
        [HttpPost("manualCabinetDoor/open")]
        public Task OpenCabinetDoorManuallyAsync(string doorCode) =>
            _stockTaskAppService.OpenCabinetDoorManuallyAsync(doorCode);

        [HttpPost("taskAssign")]
        [SwaggerOperation(summary: "一体机任务自动分配", Tags = new[] { "StockTasks" })]
        public async Task TaskAssign(int stockId)
        {
            await _stockTaskAppService.TaskAssign(stockId);
        }
        [HttpPost("forceComplete")]
        [SwaggerOperation(summary: "一体机任务强制完成任务", Tags = new[] { "StockTasks" })]
        public async Task ForceComplete(int stockId)
        {
            await _stockTaskAppService.ForceComplete(stockId);
        }
        [HttpPost("createBatTest")]
        [SwaggerOperation(summary: "疲劳测试", Tags = new[] { "StockTasks" })]
        public async Task CreateBatTest()
        {
            await _stockTaskAppService.CreateBatTest();
        }
        [HttpPost("~/wms/stockTask/wcsSetStockTaskStatus")]
        [SwaggerOperation(summary: "接收WCS任务状态", Tags = new[] { "StockTasks" })]
        public async Task<ResultWcsTaskDto> WcsSetStockTaskStatus(WcsCallBackRequest input)
        {
            return await _stockTaskAppService.WcsSetStockTaskStatus(input);
        }
        
    }
}
