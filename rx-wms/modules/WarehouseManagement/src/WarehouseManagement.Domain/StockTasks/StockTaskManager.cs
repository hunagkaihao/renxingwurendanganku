using Volo.Abp.Data;
using Abp.Domain.Entities;
using Lion.AbpPro.ConfigurationOptions;
using Lion.AbpPro.Extension.Customs.Dtos;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using Newtonsoft.Json;
using Serilog;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using System.Text;
using System.Threading.Tasks;
using Volo.Abp;
using Volo.Abp.Domain.Entities;
using Volo.Abp.Identity;
using Volo.Abp.Uow;
using Volo.Abp.Users;
using WarehouseManagement.MaterialBoxs;
using WarehouseManagement.MaterialBoxs.Aggregates;
using WarehouseManagement.Material;
using WarehouseManagement.Cells;
using WarehouseManagement.Checks;
using WarehouseManagement.Goodss;
using WarehouseManagement.Plans;
using WarehouseManagement.Plans.Aggregates;
using WarehouseManagement.StockTasks.Aggregates;
using WarehouseManagement.StockTasks.Dto;
using WarehouseManagement.TaskHiss;
using WarehouseManagement.TaskHiss.Aggregates;
using WarehouseManagement.WcsTasks;
using WarehouseManagement.WcsTasks.Dto;
using static System.Collections.Specialized.BitVector32;
using static WarehouseManagement.Permissions.WarehouseManagementPermissions;

namespace WarehouseManagement.StockTasks
{
    public class StockTaskManager : StockTaskDomainService
    {
        /// <summary>保存出入库任务下发和实际状态变化。</summary>
        private static Serilog.ILogger JobLog => WarehouseJobLog.For<StockTaskManager>();
        /// <summary>
        /// 将 WMS 业务任务类型转换为发送给 WCS 的粗粒度任务类型。
        /// WCS 当前只接收该值，实际类型仍由起点和终点推导。
        /// </summary>
        private static string ToWcsTaskType(TaskType taskType)
        {
            return taskType switch
            {
                TaskType.NPFullStockIn or
                TaskType.HPFullStockIn or
                TaskType.NPSupllyStockIn or
                TaskType.HPSupplyStockIn or
                TaskType.FullSotckUp or
                TaskType.EmptyStockIn or
                TaskType.HPBatchStockIn or
                TaskType.SurplusIn => "StockIn",

                TaskType.NPSortStockOut or
                TaskType.HPSortStockOut or
                TaskType.FullStockDown or
                TaskType.EmptyStockOut or
                TaskType.SealedGoodsDown or
                TaskType.NpFullStockOut or
                TaskType.HPBatchStockOut or
                TaskType.LossOut => "StockOut",

                TaskType.HpAnnualCheck => "CheckDown",
                _ => taskType.ToString()
            };
        }

        /// <summary>
        /// 仅在查询任务终态时读取软删除记录，保留租户过滤。
        /// </summary>
        private readonly IDataFilter _statusDataFilter;
        private readonly IStockTaskRepository _stockTaskRepository;
        private readonly IStockTaskDetailRepository _stockTaskDetailRepository;
        private readonly ICellRepository _cellRepository;
        private readonly ICurrentUser _currentUser;
        private readonly GoodsManager _goodsManager;
        private readonly CellManager _cellManager;
        private readonly MaterialBoxManager _materialBoxManager;
        private readonly MaterialManager _archiveManager;
        private readonly FbqOptions _fbqOptions;
        private readonly WcsApiManager _wcsApiManager;
        private readonly CheckManager _checkManager;
        private readonly PlanManager _planManager;
        private readonly IIdentityUserAppService identityUserAppService;
        //private readonly IWcsTaskService _wcsTaskService;

        public string FbqEnable { get; set; }
        //private readonly IDistributedCache<StockTask> _cache;//设置缓存

        //    public StockTaskManager(
        //IStockTaskRepository StockTaskRepository,
        //IDistributedCache<StockTaskDto> cache)
        //    {
        //        _StockTaskRepository = StockTaskRepository;
        //        _cache = cache;
        //    }

        public StockTaskManager(
            IStockTaskRepository stockTaskRepository, ICellRepository cellRepository
            , GoodsManager goodsManager
            , CellManager cellManager
            , ICurrentUser currentUser
            , IStockTaskDetailRepository stockTaskDetailRepository
            , IOptionsSnapshot<FbqOptions> fbqOptions
            , WcsApiManager wcsApiManager
            , MaterialBoxManager materialBoxManager
            , CheckManager checkManager
            , PlanManager planManager
            , MaterialManager materialManager
            , IDataFilter statusDataFilter
            )
        {
            _stockTaskRepository = stockTaskRepository;
            _cellRepository = cellRepository;
            _goodsManager = goodsManager;
            _cellManager = cellManager;
            _currentUser = currentUser;
            _stockTaskDetailRepository = stockTaskDetailRepository;
            FbqEnable = fbqOptions.Value.Enable;
            _wcsApiManager = wcsApiManager;
            _materialBoxManager = materialBoxManager;
            _checkManager = checkManager;
            _planManager = planManager;
            _archiveManager = materialManager;
            _statusDataFilter = statusDataFilter;
        }
        //public async Task<StockTask> CreateAsync(StockTask stockTask, List<StockTaskDetail> stockTaskDetails)
        //{
        //    var entity = new StockTask(stockTask, stockTaskDetails);
        //    return await _stockTaskRepository.InsertAsync(entity);
        //}
        
        public async Task DeleteAsync(int stockTaskId)
        {
            var entity = await _stockTaskRepository.FindByIdAsync(stockTaskId);
            if (entity == null)
                throw new UserFriendlyException(message: "物料盒不存在");
            await _stockTaskRepository.DeleteAsync(entity);
        }
        public async Task<StockTask> UpdateAsync(int id, string manageTypeCode, string stockBarcode, int startCellId, int endCellId)
        {
            var entity = await _stockTaskRepository.FindByIdAsync(id);
            if (entity == null)
                throw new UserFriendlyException(message: "物料盒不存在");
            string startCellCode = null;
            if (startCellId != 0)
            {
                var startCell = await _cellRepository.FindAsync(startCellId);
                if (startCell.CellStatus != CellStatus.Nohave || startCell.RunStatus != CellRunStatus.Enable)
                    throw new UserFriendlyException(message: "开始库位状态错误");
                startCellCode = startCell.CellCode;
            }
            //startCell.
            string endCellCode = null;
            if (endCellId != 0)
            {
                var endCell = await _cellRepository.FindAsync(endCellId);
                if (endCell.CellStatus != CellStatus.Nohave || endCell.RunStatus != CellRunStatus.Enable)
                    throw new UserFriendlyException(message: "目标库位状态错误");
                endCellCode = endCell.CellCode;
            }
            entity.Update(manageTypeCode, stockBarcode, startCellId, endCellId, startCellCode, endCellCode);
            return await _stockTaskRepository.UpdateAsync(entity);
        }

        public async Task<StockTask> UpdateAsync(StockTask stockTask)
        {
            return await _stockTaskRepository.UpdateAsync(stockTask);
        }
        
        public async Task<StockTask> SetAsCancelAsync(int stockTaskId)
        {
            var entity = await _stockTaskRepository.FindByIdAsync(stockTaskId);
            if (entity == null)
                throw new UserFriendlyException(message: "任务不存在");
            if(entity.TaskStatus == TaskStatus.WaitingExecute)
            {
                // 未下发的入库预约取消后释放独占的预留点位，避免空闲柜门、货架一直被锁定。
                if (entity.TaskTypeCode == TaskType.NPFullStockIn)
                {
                    foreach (var cellId in new[] { entity.StartCellId, entity.EndCellId ?? 0 }.Distinct())
                    {
                        if (cellId <= 0) continue;
                        var cell = await _cellManager.GetByIdAsync(cellId);
                        var otherTasks = await _stockTaskRepository.GetListAsync(task => task.Id != entity.Id &&
                            task.TaskStatus != TaskStatus.Complete && task.TaskStatus != TaskStatus.Cancel &&
                            task.TaskStatus != TaskStatus.ExceptionComplete &&
                            (task.StartCellId == cellId || task.EndCellId == cellId));
                        if (cell != null && cell.RunStatus == CellRunStatus.Selected &&
                            cell.CellStatus == CellStatus.Nohave && string.IsNullOrWhiteSpace(cell.MaterialCode) &&
                            otherTasks.Count == 0)
                            await _cellManager.SetAsEnableAsync(cellId);
                    }
                }
                //await _stockTaskRepository.DeleteAsync(stockTaskId);
                //return null;
                entity.SetAsCancel();
                StockTask stockTaskRtn = await _stockTaskRepository.UpdateAsync(entity);
                JobLog.Information("任务已取消 | 操作人={UserName} 任务={TaskId}", _currentUser?.UserName, stockTaskRtn.Id);
                return stockTaskRtn;
            }
            else
            {
                entity.SetAsCancel();
                //await _wcsTaskService.CancelTask();
                //await _wcsApiManager.Pause();
                //await _wcsApiManager.ForceDone(entity.Id);
                //await _wcsApiManager.Restart();
                StockTask stockTaskRtn = await _stockTaskRepository.UpdateAsync(entity);
                JobLog.Information("任务已取消 | 操作人={UserName} 任务={TaskId}", _currentUser?.UserName, stockTaskRtn.Id);
                return stockTaskRtn;
            }  
        }

        public async Task<StockTask> FindByIdAsync(int stockTaskId)
        {
            return await _stockTaskRepository.FindByIdAsync(stockTaskId);
        }
       

        /// <summary>
        /// 是否存在出入库任务
        /// </summary>
        /// <returns></returns>
        public async Task<bool> ExistInOutManage()
        {
            if (await _stockTaskRepository.GetPagingCountAsync() > 0)
                return true;
            else
                return false;
        }



        //检查档案盒任务是否重复
        public virtual async Task<bool> ValidateStockManageExist(string boxRfid)
        {
            try
            {
                if (boxRfid == "")
                {
                    return false;
                }
                var mMain = await _stockTaskRepository.GetListAsync(a => a.MaterialBoxBarcode == boxRfid & (a.TaskStatus != TaskStatus.Complete & a.TaskStatus != TaskStatus.Cancel));
                if (mMain.Count > 0)
                {
                    return true;
                }
                return false;
            }
            catch
            {
                return false;
            }


        }

        public async Task<List<StockTaskDetail>> GetTaskDetailsByGoodsCodeAndBatchNoAsync(string goodsCode, string goodsBatchNo)
        {
            //获取物料基础信息
            var goods = await _goodsManager.GetByCodeAsync(goodsCode);
            if (goods == null)
                throw new UserFriendlyException(message: "物料不存在");
            //在任务表中查找物料
            return await _stockTaskDetailRepository.GetListAsync(f => f.GoodsId == goods.Id & 
                                                                                   f.GoodsBatchNo == goodsBatchNo & 
                                                                                  (f.StorageListStatus != TaskStatus.Complete & 
                                                                                   f.StorageListStatus != TaskStatus.Cancel));
        }

        public async Task<StockTask> UpdateDetailQuantityAsync(int stockTaskDetailId, int stockTaskId, decimal manageListQuantity)
        {
            var entity = await _stockTaskRepository.FindByIdAsync(stockTaskId, true);
            if (entity == null)
                //throw new DataDictionaryDomainException(message: "数据字典不存在");
                throw new UserFriendlyException(message: "任务不存在");
            var detail = entity.Details.FirstOrDefault(e => e.Id == stockTaskDetailId);
            if (null == detail)
            {
                throw new UserFriendlyException(message: "任务明细不存在");
            }

            detail.UpdatemanageListQuantity(stockTaskId, manageListQuantity);
            return await _stockTaskRepository.UpdateAsync(entity);
        }

        [UnitOfWork]
        public async Task<bool> ManageCreateOut(int archiveBoxId, List<StockTaskDetail> stockTaskDetails, int userid)
        {
            //查询档案盒ID
            StockTaskDto stockTask = new();
            MaterialBox materialBox;
            string exMessage = null;
            try
            {
                exMessage = "未查询到档案盒";
                materialBox = await _materialBoxManager.GetArchiveBoxById(archiveBoxId);
                if (materialBox.MaterialBoxBarcode.IsNullOrEmpty())
                {
                    exMessage = "档案盒未绑定标签";
                    throw new UserFriendlyException("档案盒未绑定标签");
                }
                stockTask.MaterialBoxBarcode = materialBox.MaterialBoxBarcode;

                if (materialBox.CellId == 0)
                {
                    exMessage = "档案盒不在库位中，无法出库";
                    throw new UserFriendlyException("档案盒不在库位中，无法出库");
                }
                stockTask.TaskTypeCode = TaskType.HPSortStockOut;
                stockTask.TaskStatus = TaskStatus.WaitingExecute;
                stockTask.StartCellId = materialBox.CellId;
            }
            catch
            {
                throw new UserFriendlyException(exMessage);
            }
            //step1 该档案盒是否存在任务
            if (await ValidateStockManageExist(materialBox.MaterialBoxBarcode))
            {
                throw new UserFriendlyException("档案盒已存在任务");
            }
            var startCell = await _cellManager.GetByIdAsync(materialBox.CellId);
            //try
            //{
            //    var user = _userManager.GetUserById(userid);
            //    if (user == null)
            //    {
            //        throw new UserFriendlyException("未查询到用户");
            //    }
            //}
            //catch
            //{
            //    throw new UserFriendlyException("未查询到用户");
            //}

            StockTask s = new(TaskType.HPSortStockOut.ToString(),stockTask.MaterialBoxBarcode, startCell.CellCode ,startCell.Id);
            //会出现部分ID丢失的情况
            //if (s != null)
            //{
                if (materialBox != null)
                {
                    //查询档案盒所包含的档案文件
                    List<MaterialBoxDetail> archiveBoxDetails = materialBox.Details;
                    Boolean flag = false;
                    for (int i = 0; i < archiveBoxDetails.Count; i++)
                    {
                        //商品ID是否存在
                        try
                        {
                            await _archiveManager.GetArchiveById(archiveBoxDetails[i].MaterialId);
                        }
                        catch
                        {
                            throw new UserFriendlyException("档案文件不存在");
                        }

                        foreach (var stockTaskDetail in stockTaskDetails)
                        {
                            if (stockTaskDetail.GoodsId == archiveBoxDetails[i].MaterialId)
                            {
                                s.AddDetail(archiveBoxDetails[i].Id, archiveBoxDetails[i].MaterialId, _currentUser.Name);
                                await _stockTaskRepository.InsertAsync(s,true);
                                flag = true;
                            }
                        }


                    }
                    if (!flag & stockTaskDetails.Count > 0)
                    {
                        throw new UserFriendlyException("档案文件和档案盒不匹配");
                    }
                }
            //}
            //else
            //{
            //    throw new UserFriendlyException("数据同步异常");
            //}
            //step2锁定库位
            if (stockTask.StartCellId != 0)
            {
               // _storageManager.LockCell(mainObj.StartCellId);
            }
            if (stockTask.EndCellId != 0)
            {
                //_storageManager.LockCell(mainObj.EndCellId);
            }

            //20220423记录日志
            Log.Debug("用户:" + "创建了出库任务，任务ID：" + "  方法名:" + System.Reflection.MethodBase.GetCurrentMethod().Name);
            return true;
        }
        /// <summary>
        /// 创建入库任务
        /// </summary>
        /// <param name="manageTypeCode">任务类型</param>
        /// <param name="materialBox">物料码</param>
        /// <returns></returns>
        /// <exception cref="UserFriendlyException"></exception>
        /// <param name="taskOperator">外部系统展示名称，未指定时记录当前登录账号。</param>
        public async Task<StockTask> CreateWCSIn(string manageTypeCode, MaterialBox materialBox, string taskOperator = null)
        {
            Cell boundCell = null;
            if (materialBox.CellId > 0)
            {
                boundCell = await _cellManager.GetByIdAsync(materialBox.CellId);
                if (boundCell == null)
                {
                    throw new UserFriendlyException("物料绑定的库位不存在");
                }

                // 一体机可先把物料绑定到柜门，只有货架库存禁止重复入库。
                if (boundCell.CellType != CellType.Station)
                {
                    throw new UserFriendlyException("物料已在库，不能重复入库");
                }
                if (!WcsDoorLayout.Contains(boundCell.CellCode))
                    throw new UserFriendlyException("物料绑定的柜门不在 WCS 实体窗口 12001–12022 范围内");
            }

            // 更新聚合的并发戳后再判断活动任务，防止同条码并发回库分别创建任务。
            await _materialBoxManager.PrepareStockInAsync(materialBox);
            var activeTasks = await _stockTaskRepository.GetListAsync(task =>
                task.MaterialBoxBarcode == materialBox.MaterialBoxBarcode &&
                task.TaskStatus != TaskStatus.Complete && task.TaskStatus != TaskStatus.Cancel);
            if (activeTasks.Count > 0)
            {
                throw new UserFriendlyException("物料条码已存在未完成任务，请勿重复入库");
            }

            StockTask entity = null;
            try
            {
                entity = new StockTask(manageTypeCode, materialBox.MaterialBoxBarcode)
                {
                    SampleMaterialCode = materialBox.SmartLabMaterialCode,
                    TaskOperator = taskOperator ?? _currentUser?.UserName
                };
                if (boundCell != null)
                {
                    entity.StartCellId = boundCell.Id;
                    entity.StartCellCode = boundCell.CellCode;
                }
                entity = await _stockTaskRepository.InsertAsync(entity, true);
                JobLog.Information("已创建入库任务 | 任务={TaskId} 条码={Barcode}", entity.Id, materialBox.MaterialBoxBarcode);
                return await _stockTaskRepository.UpdateAsync(entity, true);
            }
            catch (Exception ex)
            {
                JobLog.Error(ex, "创建入库任务失败 | 条码={Barcode}", materialBox.MaterialBoxBarcode);
                throw new UserFriendlyException(message: "创建入库任务失败");
            }

        }
        /// <summary>
        /// 自动分配库位
        /// </summary>
        /// <param name="StockTaskId">任务id</param>
        /// <param name="requestedStationCode">普通取样的指定窗口编码；为空时沿用原分配逻辑。</param>
        /// <returns></returns>
        /// <exception cref="UserFriendlyException"></exception>
        [UnitOfWork]
      public async Task<StockOrderCreateDto> PrepareWcsStockOrderAsync(int StockTaskId, string requestedStationCode = null)
        {
            // 查询任务
            var stockTask = await _stockTaskRepository.FindByIdAsync(StockTaskId);
            if (stockTask != null)
            {
              if (stockTask.TaskStatus == TaskStatus.WaitingExecute)
              {
                  if (stockTask.SampleDepositPhase != null && stockTask.SampleDepositPhase != StockTask.SampleDepositReady)
                      throw new UserFriendlyException("请完成柜门放料并关门，等待传感器确认后再下发留样任务");

                  var box = stockTask.TaskTypeCode == TaskType.NPSortStockOut && stockTask.StartCellId > 0
                      ? await _materialBoxManager.GetStockOutBoxAsync(stockTask.MaterialBoxBarcode, stockTask.StartCellId)
                      : await _materialBoxManager.GetMaterialBoxByRfidCode(stockTask.MaterialBoxBarcode);
                  if (box == null || string.IsNullOrWhiteSpace(box.CellModel))
                  {
                      throw new UserFriendlyException("物料容器未设置物料类型，无法分配库位!");
                  }

                  var cellModel = box.CellModel.Trim();
                    bool isSampleOut = stockTask.TaskTypeCode is TaskType.NPSortStockOut or TaskType.HPSortStockOut;
                  Cell startCell;
                  Cell endCell = null;
                    
                    // 分配起始库位
                    if (stockTask.StartCellId == 0)
                    {
                        // 分配入库规格
                        startCell = await _cellManager.GetEmptyStation(1, cellModel);
                        if (stockTask.TaskTypeCode == TaskType.NpFullStockOut)
                        {
                          startCell = await _cellManager.GetEmptyCell(1, cellModel);
                        }
                        if (startCell == null) throw new UserFriendlyException("没有空闲的柜格.");
                        
                        stockTask.StartCellId = startCell.Id;
                        stockTask.StartCellCode = startCell.CellCode;
                    }
                    else
                    { 
                        // 物料出库
                        startCell = await _cellManager.GetByIdAsync((int)stockTask.StartCellId);
                        if (startCell == null || !string.Equals(startCell.CellModel, cellModel, StringComparison.Ordinal))
                        {
                            throw new UserFriendlyException("起始库位类型与物料类型不一致，无法下发任务!");
                        }

                        stockTask.StartCellCode = startCell.CellCode;
                    }

                    if (stockTask.TaskTypeCode == TaskType.NPSortStockOut)
                        EnsureStockOutSourceMatches(startCell, box.MaterialBoxBarcode);

                    // 分配目标库位
                    if (!string.IsNullOrEmpty(requestedStationCode))
                    {
                        endCell = await FindRequestedOutStationAsync(stockTask, startCell, cellModel, requestedStationCode);
                        stockTask.EndCellId = endCell.Id;
                        stockTask.EndCellCode = endCell.CellCode;
                    }
                    else if (stockTask.EndCellId == 0 || stockTask.EndCellId == null)
                    {
                        // 膜料和粒料按物理顺序分配，其他规格优先沿用上次出库库位。
                        if(stockTask.TaskTypeCode != TaskType.NPSortStockOut &&
                           stockTask.TaskTypeCode != TaskType.HPSortStockOut &&
                           stockTask.TaskTypeCode != TaskType.HPBatchStockOut)
                        {
                            if (!CellManager.UsesRackStorageOrder(cellModel))
                            {
                                var last = (await _stockTaskRepository.GetListAsync(task =>
                                    task.MaterialBoxBarcode == stockTask.MaterialBoxBarcode &&
                                    (task.TaskTypeCode == TaskType.NpFullStockOut || task.TaskTypeCode == TaskType.LossOut) &&
                                    task.TaskStatus == TaskStatus.Complete))
                                    .OrderByDescending(task => task.Id).FirstOrDefault();
                                if (last != null)
                                    endCell = await _cellManager.GetByIdAsync(last.StartCellId);
                            }

                            if (endCell == null || endCell.CellType != CellType.Cell ||
                                endCell.RunStatus != CellRunStatus.Enable || endCell.CellStatus != CellStatus.Nohave ||
                                !string.IsNullOrWhiteSpace(endCell.MaterialCode) ||
                                !string.Equals(endCell.CellModel, cellModel, StringComparison.Ordinal))
                            {
                                // 原库位不可用或规格不符时，按物料类型重新分配入库库位。
                                endCell = await _cellManager.GetEmptyCell(1, cellModel, forStorage: true);
                            }
                        }
                        else
                        {
                            endCell = await _cellManager.GetEmptyStation(1, cellModel, forStockOut: isSampleOut);
                            if (endCell == null && isSampleOut)
                                throw new UserFriendlyException("没有已关到位且无料的可用取样柜门");
                        }
                        if (endCell == null) throw new UserFriendlyException("没有空闲的柜格或库位.");
                        
                        stockTask.EndCellId = endCell.Id;
                        stockTask.EndCellCode = endCell.CellCode;
                    }
                    else
                    {
                        endCell = await _cellManager.GetByIdAsync((int)stockTask.EndCellId);
                        if (endCell == null)
                        {
                            throw new UserFriendlyException("目标库位不存在");
                        }

                        if (stockTask.TaskTypeCode == TaskType.NPFullStockIn)
                        {
                            endCell.EnsureCanStockIn();
                            startCell.EnsureCanStockIn();
                            if (startCell.CellType != CellType.Station || startCell.CellStatus != CellStatus.Nohave ||
                                (startCell.RunStatus != CellRunStatus.Enable && startCell.RunStatus != CellRunStatus.Selected))
                                throw new UserFriendlyException("预约起始柜门当前不可用，无法下发任务");
                            // 预约创建时已预留终点，允许当前任务继续使用，禁止占用其他活动任务的点位。
                            var conflictingTasks = await _stockTaskRepository.GetListAsync(task =>
                                task.Id != stockTask.Id &&
                                task.TaskStatus != TaskStatus.Complete && task.TaskStatus != TaskStatus.Cancel &&
                                task.TaskStatus != TaskStatus.ExceptionComplete &&
                                (task.StartCellId == endCell.Id || task.EndCellId == endCell.Id ||
                                 task.StartCellId == startCell.Id || task.EndCellId == startCell.Id));
                            if (conflictingTasks.Count > 0)
                                throw new UserFriendlyException("预约点位已被其他任务占用，无法下发任务");
                            if (endCell.CellType != CellType.Cell ||
                                (endCell.RunStatus != CellRunStatus.Enable && endCell.RunStatus != CellRunStatus.Selected) ||
                                endCell.CellStatus != CellStatus.Nohave)
                            {
                                throw new UserFriendlyException("目标库位不是可用的空闲货架库位");
                            }
                        }
                        else
                        {
                            endCell.EnsureCanStockIn(box.MaterialBoxBarcode);
                            if (isSampleOut && endCell.CellType == CellType.Station &&
                                !await _cellManager.IsStockOutStationReadyAsync(endCell))
                                throw new UserFriendlyException("目标取样柜门状态未确认或未满足关到位且无料的条件");
                        }
                        if (!string.Equals(endCell.CellModel?.Trim(), cellModel, StringComparison.Ordinal))
                        {
                            throw new UserFriendlyException("目标库位规格与物料类型不一致");
                        }

                        stockTask.EndCellCode = endCell.CellCode;
                    }

                    if ((startCell.CellType == CellType.Station && !WcsDoorLayout.Contains(startCell.CellCode)) ||
                        (endCell.CellType == CellType.Station && !WcsDoorLayout.Contains(endCell.CellCode)))
                        throw new UserFriendlyException("任务柜门不在 WCS 实体窗口 12001–12022 范围内，无法下发任务");

                    // WMS 继续保存库存库位码，只在下发报文中使用 WCS 物理码。
                    var startNode = startCell.CellType == CellType.Cell
                        ? _wcsApiManager.ResolveWcsStockCellForDispatch(startCell.CellCode) : (Code: startCell.CellCode, ProductType: (int?)null);
                    var endNode = endCell.CellType == CellType.Cell
                        ? _wcsApiManager.ResolveWcsStockCellForDispatch(endCell.CellCode) : (Code: endCell.CellCode, ProductType: (int?)null);
                    // 移库两端产品号无法共用时，由 WCS 按各自库位推导。
                    int? productType = (startCell.CellType, endCell.CellType) switch
                    {
                        (CellType.Cell, CellType.Cell) => startNode.ProductType == endNode.ProductType ? startNode.ProductType : null,
                        (CellType.Cell, _) => startNode.ProductType,
                        (_, CellType.Cell) => endNode.ProductType,
                        _ => null
                    };

                    stockTask.TaskStatus = TaskStatus.OrderCatched;
                    stockTask.TaskBeginTime = DateTime.Now.ToString();
                    //更新库位状态
                    await _cellManager.SetSelectedAsync((int)stockTask.StartCellId);
                    await _cellManager.SetSelectedAsync((int)stockTask.EndCellId);
                    //记录用户？
                    await _stockTaskRepository.UpdateAsync(stockTask, true);
                    var reqCode = StockTaskId.ToString();
                    //创建WCS任务
                    return new StockOrderCreateDto(
                        reqCode,
                        box.MaterialBoxBarcode,
                        startNode.Code,
                        endNode.Code,
                        ToWcsTaskType(stockTask.TaskTypeCode),
                        stockTask.TaskLevel == StockTask.UrgentLevel ? 2 : 1,
                        productType);
                }
                else
                {
                    throw new UserFriendlyException("任务状态不为等待执行,不再重复下发任务给WCS");
                }
            }
            else
            {
                throw new UserFriendlyException("任务不存在");
            }
        }

        /// <summary>校验指定窗口属于样品所在仓库，规格匹配，且未被库存或活动任务占用。</summary>
        private async Task<Cell> FindRequestedOutStationAsync(StockTask task, Cell startCell, string cellModel, string stationCode)
        {
            if (task.TaskTypeCode != TaskType.NPSortStockOut || !WcsDoorLayout.Contains(stationCode))
                throw new UserFriendlyException("请选择有效的取样窗口");

            var station = (await _cellRepository.GetListAsync(cell => cell.CellCode == stationCode &&
                cell.CellType == CellType.Station && cell.WarehouseId == startCell.WarehouseId)).FirstOrDefault();
            if (station == null || station.Id == startCell.Id)
                throw new UserFriendlyException("所选取样窗口未配置或不可用");
            if (!string.Equals(station.CellModel?.Trim(), cellModel, StringComparison.Ordinal))
                throw new UserFriendlyException("所选取样窗口规格与样品类型不一致");
            if (station.RunStatus != CellRunStatus.Enable || station.CellStatus != CellStatus.Nohave ||
                !string.IsNullOrWhiteSpace(station.MaterialCode))
                throw new UserFriendlyException("所选取样窗口已占用或不可用，请选择其他窗口");

            var activeTasks = await _stockTaskRepository.GetListAsync(other => other.Id != task.Id &&
                other.TaskStatus != TaskStatus.Complete && other.TaskStatus != TaskStatus.Cancel &&
                other.TaskStatus != TaskStatus.ExceptionComplete &&
                (other.StartCellId == station.Id || other.EndCellId == station.Id));
            if (activeTasks.Count > 0)
                throw new UserFriendlyException("所选取样窗口已被其他任务占用，请选择其他窗口");
            if (!await _cellManager.IsStockOutStationReadyAsync(station))
                throw new UserFriendlyException("所选取样窗口状态未确认或未满足关到位且无料的条件");

            return station;
        }

        /// <summary>
        /// 提交任务状态和库位锁定后，再向 WCS 下发任务。
        /// </summary>
        public async Task<bool> WCSSetCell(int stockTaskId)
        {
            StockOrderCreateDto stockOrder;
            using (var unitOfWork = UnitOfWorkManager.Begin(requiresNew: true))
            {
                stockOrder = await PrepareWcsStockOrderAsync(stockTaskId);
                await unitOfWork.CompleteAsync();
            }

            return await SendWcsStockOrderAsync(stockOrder);
        }

        /// <summary>将已落库的出入库任务下发至 WCS，允许 WCS 直接回调。</summary>
        public async Task<bool> SendWcsStockOrderAsync(StockOrderCreateDto stockOrder)
        {
            try
            {
                var result = await _wcsApiManager.StockOrderCreate(stockOrder);

                if (result == null)
                {
                    JobLog.Warning("WCS 未返回订单回执 | 订单={OrderCode}", stockOrder.OrderCode);
                    return false;
                }

                if (!result.Success)
                    throw new UserFriendlyException(result.Message);

                JobLog.Information("WCS 已确认出入库订单 | 订单={OrderCode} 回执={Response}", stockOrder.OrderCode, result.Message);
                return true;
            }
            catch (Exception ex)
            {
                JobLog.Warning(ex, "WCS 出入库订单下发失败 | 订单={OrderCode}", stockOrder.OrderCode);
                throw;
            }
        }

        /// <summary>
        /// 为批量出库计划中等待执行的任务分配同规格的空柜门并下发。
        /// 柜门不可用时保留任务的等待状态，待已有任务完成后再次调用。
        /// </summary>
        public async Task DispatchPendingBatchStockOutTasks(int planId)
        {
            var pendingTasks = (await _stockTaskRepository.GetListAsync(task =>
                    task.PlanId == planId &&
                    task.TaskTypeCode == TaskType.HPBatchStockOut &&
                    task.TaskStatus == TaskStatus.WaitingExecute))
                .OrderBy(task => task.Id)
                .ToList();

            foreach (var pendingTask in pendingTasks)
            {
                var materialBox = await _materialBoxManager.GetMaterialBoxByRfidCode(pendingTask.MaterialBoxBarcode);
                if (materialBox == null || string.IsNullOrWhiteSpace(materialBox.CellModel))
                {
                    JobLog.Warning("批量出库任务的物料容器或类型不存在，保留等待状态 | 任务={TaskId}", pendingTask.Id);
                    continue;
                }

                // 先检查该物料类型的柜门是否空闲，避免无可用库位时把等待任务当作异常处理。
                var station = await _cellManager.GetEmptyStation(1, materialBox.CellModel.Trim());
                if (station == null)
                {
                    continue;
                }

                await WCSSetCell(pendingTask.Id);
            }
        }

        /// <summary>
        /// 执行已创建的批量出库计划，并开始下发其中等待执行的任务。
        /// </summary>
        public async Task<bool> ExecuteBatchStockOutPlan(Plan plan)
        {
            if (plan.PlanStatus != PlanStatus.Waiting)
            {
                throw new UserFriendlyException("计划不能重复下达!");
            }

            var tasks = await _stockTaskRepository.GetListAsync(task =>
                task.PlanId == plan.Id && task.TaskTypeCode == TaskType.HPBatchStockOut);
            if (tasks.Count == 0)
            {
                throw new UserFriendlyException("该计划没有批量出库任务。");
            }

            plan.PlanBeginTime = DateTime.Now.ToString();
            plan.PlanStatus = PlanStatus.Executing;
            await _planManager.Update(plan);

            await DispatchPendingBatchStockOutTasks(plan.Id);
            return true;
        }

        //指定库位分配
        //public async

        //任务下达WCS
        public async Task<StockTask> StockDownloadIn(int StockTaskId)
        {
            return await _stockTaskRepository.FindAsync(StockTaskId);
        }
        //获取未完成任务
        public async Task<List<StockTask>> GetNoCompleteAsync()
        {
            return await _stockTaskRepository.GetListAsync(f =>
                f.TaskStatus != TaskStatus.Cancel &&
                f.TaskStatus != TaskStatus.Complete &&
                f.TaskStatus != TaskStatus.ExceptionComplete &&
                f.TaskStatus != TaskStatus.WaitingExecute);
        }

        /// <summary>
        /// 创建出库任务
        /// </summary>
        /// <param name="taskTypeCode"></param>
        /// <param name="materialBox"></param>
        /// <returns></returns>
        /// <exception cref="UserFriendlyException"></exception>
        /// <param name="taskOperator">外部系统展示名称，未指定时记录当前登录账号。</param>
        /// <param name="isUrgent">为 true 时持久化紧急优先级，供 WCS 建单使用。</param>
        public async Task<StockTask> CreateWCSOut(string taskTypeCode, MaterialBox materialBox, string taskOperator = null, bool isUrgent = false)
        {
            // 判断物料容器状态
            if (materialBox.CellId == 0)
            {
                throw new UserFriendlyException(message: "物料不在库位");
            }
            // 查询起始库位
            var startCell = await _cellManager.GetByIdAsync(materialBox.CellId);
            
            // 判断物料容器是否存在库位任务
            if (await ValidateStockManageExist(materialBox.MaterialBoxBarcode))
            {
                throw new UserFriendlyException(message: "物料已存在出库任务");
            }
            StockTask entity = null;
            try
            {
                entity = new StockTask(taskTypeCode, materialBox.MaterialBoxBarcode, startCell.CellCode, startCell.Id)
                {
                    SampleMaterialCode = materialBox.SmartLabMaterialCode,
                    TaskOperator = taskOperator ?? _currentUser?.UserName,
                    TaskLevel = isUrgent ? StockTask.UrgentLevel : null
                };
                
                entity = await _stockTaskRepository.InsertAsync(entity, true);
                JobLog.Information("已创建出库任务 | 任务={TaskId} 条码={Barcode} 起始库位={StartCell}",
                    entity.Id, materialBox.MaterialBoxBarcode, startCell.CellCode);
                return entity;
            }
            catch (Exception ex)
            {
                JobLog.Error(ex, "创建出库任务失败 | 条码={Barcode}", materialBox.MaterialBoxBarcode);
                throw new UserFriendlyException(message: "创建出库任务失败");
            }

        }
        
        /// <summary>
        /// 更新 WCS 任务状态；已结束的任务不再重复更新库存或写入历史。
        /// </summary>
        /// <param name="stockTaskId">WMS 任务 ID。</param>
        /// <param name="status">WCS 上报的状态。</param>
        /// <returns>处理后或已结束的任务。</returns>
        [UnitOfWork]
        public async Task<StockTask> UpdateStatusAsync(int stockTaskId, WcsTaskStatus status)
        {
            return await ProcessWcsStatusAsync(stockTaskId, status)
                ?? throw new UserFriendlyException("出入库任务不存在或已完成");
        }

        /// <summary>
        /// 回调与轮询的共用入口，在独立事务内锁定任务，提交库存和历史后才释放行锁。
        /// </summary>
        /// <returns>任务不存在或非终态记录已删除时返回 null。</returns>
        private async Task<StockTask> ProcessWcsStatusAsync(int stockTaskId, WcsTaskStatus status)
        {
            using var unitOfWork = UnitOfWorkManager.Begin(requiresNew: true, isTransactional: true,
                isolationLevel: System.Data.IsolationLevel.ReadCommitted);
            await _stockTaskRepository.LockStatusUpdateAsync(stockTaskId);
            StockTask entity;
            using (_statusDataFilter.Disable<Volo.Abp.ISoftDelete>())
            {
                entity = await _stockTaskRepository.FindByIdAsync(stockTaskId);
            }

            if (entity == null)
                return null;

            if (entity.TaskStatus == TaskStatus.Complete || entity.TaskStatus == TaskStatus.Cancel ||
                entity.TaskStatus == TaskStatus.ExceptionComplete)
            {
                Log.Debug($"Task:{stockTaskId} 已结束（{entity.TaskStatus}），忽略重复或过期的 WCS 状态 {status}。");
                await unitOfWork.CompleteAsync();
                return entity;
            }

            if (entity.IsDeleted)
                return null;

            var previousStatus = entity.TaskStatus;
            // 盘点任务仍由专用的结果确认流程收尾。
            if (entity.TaskTypeCode != TaskType.HpAnnualCheck)
                entity = await ApplyWcsStatusAsync(entity, status);
            await unitOfWork.CompleteAsync();
            if (entity.TaskStatus != previousStatus)
                JobLog.Information("WCS 任务状态已更新 | 任务={TaskId} 类型={TaskType} 原操作人={UserName} 条码={Barcode} 起点={StartCell} 终点={EndCell} 状态={PreviousStatus} → {CurrentStatus} WCS状态={WcsStatus}",
                    stockTaskId, entity.TaskTypeCode, entity.TaskOperator, entity.MaterialBoxBarcode, entity.StartCellCode,
                    entity.EndCellCode, previousStatus, entity.TaskStatus, status);
            return entity;
        }

        /// <summary>在已持有任务行锁的事务内执行原有状态和库存更新。</summary>
        private async Task<StockTask> ApplyWcsStatusAsync(StockTask entity, WcsTaskStatus status)
        {
            var stockTaskId = entity.Id;
            try
            {
                Log.Debug($"Task:{stockTaskId} 更新任务状态为 {status}。");
                switch (status)
                {
                    case WcsTaskStatus.Unknown:
                        // 未知状态不改变库存和任务状态。
                        Log.Warning($"Task:{stockTaskId} 收到未知的 WCS 任务状态。");
                        return entity;

                    case WcsTaskStatus.Accepted:
                        // WCS 已受理，任务可能正在排队或等待资源。
                        entity.SetManageStatus(TaskStatus.OrderCatched);
                        break;

                    case WcsTaskStatus.Executing:
                        // WCS 已获得资源并开始执行设备动作。
                        entity.SetManageStatus(TaskStatus.Executing);
                        break;

                    case WcsTaskStatus.Completed:
                        // WCS 正常完成，按 WMS 任务类型提交库存变化。
                        if (entity.TaskTypeCode == TaskType.NPSortStockOut ||
                            entity.TaskTypeCode == TaskType.HPSortStockOut ||
                            entity.TaskTypeCode == TaskType.NpFullStockOut ||
                            entity.TaskTypeCode == TaskType.HPBatchStockOut)
                        {
                            // 出库完成：释放起终点库位并将档案盒标记为出库。
                            if (entity.TaskTypeCode == TaskType.NPSortStockOut)
                                EnsureStockOutSourceMatches(await _cellManager.GetByIdAsync(entity.StartCellId), entity.MaterialBoxBarcode);

                            await _materialBoxManager.UpdateStockOutCellAsync(
                                entity.MaterialBoxBarcode,
                                entity.TaskTypeCode == TaskType.HPSortStockOut,
                                entity.TaskTypeCode == TaskType.NPSortStockOut ? entity.StartCellId : (int?)null);
                            await _cellManager.SetAsStockOutAsync((int)entity.EndCellId);
                            await _cellManager.SetAsStockOutAsync((int)entity.StartCellId);
                            await _cellManager.SetMaterialCodeAsync((int)entity.StartCellId, null);
                            entity.SetAsCompleted();
                        }
                        else if (entity.TaskTypeCode == TaskType.NPFullStockIn)
                        {
                            // 入库完成：目标库位入库、起点释放并绑定档案盒新库位。
                            var endCell = await _cellManager.SetAsStockInAsync((int)entity.EndCellId);
                            await _cellManager.SetMaterialCodeAsync(endCell.Id, entity.MaterialBoxBarcode);
                            await _cellManager.SetAsStockOutAsync((int)entity.StartCellId);
                            await _materialBoxManager.UpdateStockCellAsync(entity.MaterialBoxBarcode, endCell.Id);
                            entity.SetAsCompleted();
                        }
                        else
                        {
                            // 尚未定义库存收尾的任务类型只记录告警，不擅自修改库存。
                            JobLog.Warning("任务类型尚未实现完成库存处理 | 任务={TaskId} 类型={TaskType}", stockTaskId, entity.TaskTypeCode);
                        }
                        break;

                    case WcsTaskStatus.Canceled:
                        // WCS 已取消任务，WMS 标记取消；资源释放逻辑后续按业务补充。
                        entity.SetAsCancel();
                        break;

                    case WcsTaskStatus.ForceCompleted:
                        // WCS 强制结束，实际库存位置需人工核对，不按正常完成提交库存。
                        entity.SetManageStatus(TaskStatus.ExceptionComplete);
                        break;

                    default:
                        Log.Warning($"Task:{stockTaskId} 收到未支持的 WCS 任务状态 {status}。");
                        return entity;
                }

                StockTask stockTaskRtn = await _stockTaskRepository.UpdateAsync(entity, true);
                if (status == WcsTaskStatus.Completed &&
                    (entity.TaskTypeCode == TaskType.NPSortStockOut ||
                     entity.TaskTypeCode == TaskType.HPSortStockOut ||
                     entity.TaskTypeCode == TaskType.HPBatchStockOut))
                {
                    // 任一出库完成都会释放柜门；据此重试所有执行中的批量出库计划。
                    var executingPlans = await _planManager.GetExcetingPlan();
                    foreach (var executingPlan in executingPlans)
                    {
                        await DispatchPendingBatchStockOutTasks(executingPlan.Id);
                    }

                    if (entity.TaskTypeCode == TaskType.HPBatchStockOut && entity.PlanId.HasValue)
                    {
                        var planTasks = await _stockTaskRepository.GetListAsync(task => task.PlanId == entity.PlanId);
                        if (planTasks.Count > 0 && planTasks.All(task => task.TaskStatus == TaskStatus.Complete))
                        {
                            await _planManager.SetAsCompletedAsync(entity.PlanId.Value);
                        }
                    }
                }
                return stockTaskRtn;
            }
            catch(Exception ex)
            {
                JobLog.Error(ex, "处理 WCS 任务状态失败 | 任务={TaskId} WCS状态={WcsStatus}", stockTaskId, status);
                throw new UserFriendlyException(ex.Message);
            }
        }


        /// <summary>普通取样起点仍须登记当前实物，避免下发或回写其他样品的库位。</summary>
        private static void EnsureStockOutSourceMatches(Cell startCell, string barcode)
        {
            if (startCell == null || !string.Equals(startCell.MaterialCode, barcode, StringComparison.Ordinal))
                throw new UserFriendlyException("取样起点的实物条码已变更，请核对 WMS 库存");
        }

        /// <summary>
        /// 创建盘点任务
        /// </summary>
        /// <param name="stockTask"></param>
        /// <returns></returns>
        public async Task<StockTask> CreateCheckAsync(StockTask stockTask)
        {
            return await _stockTaskRepository.InsertAsync(stockTask, true);
        }

        /// <summary>核对整批盘点条码后批量写入任务，刷写一次以取得任务编号供明细引用。</summary>
        public async Task CreateQueuedCheckTasksAsync(List<StockTask> tasks)
        {
            var barcodes = tasks.Select(task => task.MaterialBoxBarcode).Where(code => !string.IsNullOrEmpty(code)).ToArray();
            if (barcodes.Distinct(StringComparer.OrdinalIgnoreCase).Count() != barcodes.Length ||
                (barcodes.Length > 0 && (await _stockTaskRepository.GetListAsync(task =>
                    Enumerable.Contains(barcodes, task.MaterialBoxBarcode) && task.TaskStatus != TaskStatus.Complete &&
                    task.TaskStatus != TaskStatus.Cancel, includeDetails: false)).Count > 0))
                throw new UserFriendlyException("盘点范围内存在重复物料条码或已有任务的物料");

            await _stockTaskRepository.InsertManyAsync(tasks, autoSave: true);
        }
        /// <summary>读取盘点任务，可按计划 ID 限定查询范围。</summary>
        public async Task<List<StockTask>> GetCheckList(int? planId = null)
        {
            return await _stockTaskRepository.GetListAsync(x => x.TaskTypeCode == TaskType.HpAnnualCheck &&
                (!planId.HasValue || x.PlanId == planId.Value));
        }

        /// <summary>
        /// 标记单库位盘点执行任务完成。
        /// 此方法只结束任务生命周期，不修改档案盒绑定和库位库存状态；
        /// 盘点只返回现场结果和账实差异，不要求人工确认，也不自动调整正式库存。
        /// </summary>
        public async Task<StockTask> CompleteCheckTaskAsync(int stockTaskId)
        {
            StockTask entity = await _stockTaskRepository.FindByIdAsync(stockTaskId);
            if (entity == null)
                throw new UserFriendlyException("盘点任务不存在或已完成");

            entity.TaskEndTime = DateTime.Now.ToString();
            entity.SetAsCompleted();
            return await _stockTaskRepository.UpdateAsync(entity, true);
        }

        //WCS回调接口
        public async Task<ResultWcsTaskDto> WcsCallBack(WcsCallBackRequest input)
        {
            if (!int.TryParse(input.OrderCode, out var stockTaskId))
                return new ResultWcsTaskDto(false, "订单号格式不正确");

            var stockTask = await ProcessWcsStatusAsync(stockTaskId, input.Status);
            if (stockTask == null)
                return new ResultWcsTaskDto(false, "任务不存在或已完成");

            if (stockTask.TaskTypeCode == TaskType.HpAnnualCheck)
            {
                // 盘点任务使用独立的盘点结果确认流程，不在普通库存状态处理器中提交库存。
                return new ResultWcsTaskDto(true, "盘点任务状态已接收");
            }

            return new ResultWcsTaskDto(true, "任务状态已更新");

        }

        //计划任务结果处理
        public async Task PlanResults(int stockId, string plateCode)
        {
            var entity = await _stockTaskRepository.FindByIdAsync(stockId);
            if (entity == null)
               throw new UserFriendlyException(message: "出入库任务不存在或已完成");
            //WCS盘点执行完成
            if (plateCode != "empty")
            {
                 //设置库位状态
                 var endCell = await _cellManager.SetAsStockInAsync((int)entity.EndCellId);
                 await _materialBoxManager.UpdateStockCellAsync(plateCode, endCell.Id);
                 entity.MaterialBoxBarcode = plateCode;

            }
            
            entity.SetAsCompleted();
            await _stockTaskRepository.UpdateAsync(entity, true);

        }

        //执行计划
        public async Task<bool> ExecutePlan(Plan plan)
        {
            //?判断是否存在出入库任务
            if (await ExistInOutManage())
            {
                throw new UserFriendlyException("计划下达过程中不允许有出入库任务!");
            }
            try
            {
                if (plan.PlanStatus != PlanStatus.Waiting)
                {
                    throw new UserFriendlyException("计划不能重复下达!");
                }
                //获取区域所在的库位列表
                List<Cell> cells = await _cellManager.GetCellsByAreaCode(plan.AreaCode);
                CheckOrderCreateDto checkOrderCreate = new()
                {
                    Priority = 1,
                    Orders = new(),
                };
                if (cells.Count > 0)
                {
                    if (plan.PlanTypeCode == "Battest")
                    {
                        for (int i = 0; i < cells.Count; i++)
                        {
                            var s = await CreateBatTest(cells[i].CellCode);
                        }
                    }
                    else
                    {
                        for (int i = 0; i < cells.Count; i++)
                        {
                            //下达任务并执行
                            var stock = await CreatePlanStock(cells[i].Id, plan.Id, plan.PlanTypeCode, cells[i].CellCode);
                            OrderDto order = new();
                            order.OrderCode = stock.Id.ToString();
                            order.CellCode = stock.EndCellCode;
                            checkOrderCreate.Orders.Add(order);
                        }
                        var req = await _wcsApiManager.CheckOrderCreate(checkOrderCreate);
                        plan.HdDefineStr1 = req.QueryCode; 
                    }
                    plan.PlanBeginTime = DateTime.Now.ToString();
                    plan.PlanStatus = PlanStatus.Executing;
                    await _planManager.Update(plan);
                }
                return true;
            }
            catch(Exception ex)
            {
                throw new UserFriendlyException("计划下达过程失败!"+  ex.ToString());
            }
            
        }

        //创建计划任务
        [UnitOfWork]
        public async Task<StockTask> CreatePlanStock(int cellId ,int planId, string planType , string cellCode)
        {
            StockTaskDto stockTask = new();
            try
            {
                var archiveBox = await _materialBoxManager.GetArchiveBoxByCellId(cellId);
                if (archiveBox != null)
                {
                    stockTask.MaterialBoxBarcode = archiveBox.MaterialBoxBarcode;
                }
                else
                {
                    stockTask.MaterialBoxBarcode = "";
                }

                stockTask.PlanId = planId;
                stockTask.PlanTypeCode = planType;
                stockTask.EndCellId = cellId;
                stockTask.TaskTypeCode = TaskType.HpAnnualCheck;
                stockTask.TaskStatus = TaskStatus.OrderCatched;
                stockTask.StartCellId = cellId;
                stockTask.StartCellCode = cellCode;
                stockTask.EndCellCode = cellCode;

                //增加操作者ID
            }
            catch
            {
                throw new UserFriendlyException("ManageCreateCheckByCell异常");
            }
            if (await ValidateStockManageExist(stockTask.MaterialBoxBarcode))
            {
                throw new UserFriendlyException("档案盒已存在任务");
            }
            var stock = base.ObjectMapper.Map<StockTaskDto, StockTask>(stockTask);
            var st = await CreateCheckAsync(stock);

            //创捷计划明细
            //await CreateCheckList(checkId, st);

            //锁定库位
            if (stockTask.StartCellId != 0)
            {
                await _cellManager.SetSelectedAsync(stockTask.StartCellId);
            }

            //自动执行盘点任务
            //await CheckDownLoadAsync(st.Id , cellCode);

            //添加工作单元、事务处理 
            //await CurrentUnitOfWork.SaveChangesAsync();
            return stock;
        }

        //取消执行中的计划任务
        public async Task<bool> CancelExecutingPlan(int planId)
        {
            var stocks = await _stockTaskRepository.GetListAsync(f => f.PlanId == planId);
            if(stocks != null)
            {
                foreach (var stock in stocks)
                {
                    var s = await _stockTaskRepository.FindByIdAsync(stock.Id);
                    s.SetAsCancel();
                    await _stockTaskRepository.UpdateAsync(s);
                }
            }
            return true;
        }
        //创建测试任务
        public async Task<StockTask> CreateBatTest(string endcell)
        {
            //var entity = new StockTask(manageTypeCode, archiveBox.ArchiveBoxRfid);
            //return await _stockTaskRepository.InsertAsync(entity, true);

            return null;
        }

    }
}
