using System;
using System.Collections.Generic;
using System.Diagnostics.Metrics;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Lion.AbpPro.Extension.Customs.Dtos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Serilog;
using Volo.Abp;
using Volo.Abp.Application.Dtos;
using Volo.Abp.Authorization;
using Volo.Abp.Data;
using Volo.Abp.Domain.Entities;
using Volo.Abp.MultiTenancy;
using Volo.Abp.Uow;
using WarehouseManagement.MaterialBoxs;
using WarehouseManagement.MaterialBoxs.Aggregates;
using WarehouseManagement.Material;
using WarehouseManagement.Cells;
using WarehouseManagement.Checks;
using WarehouseManagement.Goodss;
using WarehouseManagement.Plans;
using WarehouseManagement.Plans.Aggregates;
using WarehouseManagement.Plans.Dto;
using WarehouseManagement.Permissions;
using WarehouseManagement.RfidCodes.Aggregates;
using WarehouseManagement.StockTasks.Aggregates;
using WarehouseManagement.StockTasks.Dto;
using WarehouseManagement.TaskHiss.Aggregates;
using WarehouseManagement.WcsTasks;
using WarehouseManagement.WcsTasks.Dto;

namespace WarehouseManagement.StockTasks
{
    //[Authorize(WarehouseManagementPermissions.StockTaskManagement.Default)]
    public class StockTaskAppService : WarehouseManagementAppService,
         IStockTaskAppService //implement the IStockTaskAppService
    {
        /// <summary>保存柜门和任务的关键业务事件。</summary>
        private static Serilog.ILogger JobLog => WarehouseJobLog.For<StockTaskAppService>();
        /// <summary>作业日志中的会话账号，后台操作或无会话时留空。</summary>
        private string JobLogUserName => LazyServiceProvider?.LazyGetService<Volo.Abp.Users.ICurrentUser>()?.UserName;
        //private readonly IRepository<StockTask, Guid> _stockTaskRepository;
        /// <summary>
        ///  注意 为了快速直接注入仓库层 规范上是不允许的
        ///  这里注入仓储也只是为了查询分页
        ///  如果是其他的操作全部通过对应manger进行操作
        /// </summary>
        private readonly IStockTaskRepository _stockTaskRepository;
        private readonly StockTaskManager _stockTaskManagement;
        private readonly PlanManager _planManager;
        private readonly CellManager _cellManager;
        private readonly WcsApiManager _wcsApiManager;
        private readonly MaterialBoxManager _materialBoxManager;
        private readonly IStockTaskDetailRepository _stockTaskDetailRepository;
        private readonly IGoodsRepository _goodsRepository;
        private readonly ICellRepository _cellRepository;
        private readonly IMaterialBoxRepository _materialBoxRepository;
        private readonly IPlanRepository _planRepository;
        private readonly IMaterialRepository _materialRepository;
        private readonly IDataFilter _dataFilter;
        private readonly IUnitOfWorkManager _unitOfWorkManager;

        public StockTaskAppService( IStockTaskRepository stockTaskRepository, StockTaskManager stockTaskManagement, 
                                    PlanManager planManager,IStockTaskDetailRepository stockTaskDetailRepository, 
                                    IGoodsRepository goodsRepository, ICellRepository cellRepository,
                                    IMaterialBoxRepository materialBoxRepository, CellManager cellManager, 
                                    IPlanRepository planRepository,WcsApiManager wcsApiManager, 
                                    MaterialBoxManager materialBoxManager,IMaterialRepository materialRepository, 
                                    IUnitOfWorkManager unitOfWorkManager, IDataFilter dataFilter)
        {
            _stockTaskRepository = stockTaskRepository;
            _stockTaskManagement = stockTaskManagement;
            _planManager = planManager;
            _stockTaskDetailRepository = stockTaskDetailRepository;
            _goodsRepository = goodsRepository;
            _cellRepository = cellRepository;
            _materialBoxRepository = materialBoxRepository;
            _cellManager = cellManager;
            _planRepository = planRepository;
            _wcsApiManager = wcsApiManager;
            _materialBoxManager = materialBoxManager;
            _materialRepository = materialRepository;
            _unitOfWorkManager = unitOfWorkManager;
            _dataFilter = dataFilter;
        }
        
        /// <summary>
        /// 获取页列表
        /// </summary>
        /// <param name="input"></param>
        /// <returns></returns>
        public async Task<PagedResultDto<StockTaskDto>> GetPagingListAsync(PagingStockTaskListInput input)
        {
            using var disableSoftDeleteFilter = _dataFilter.Disable<ISoftDelete>();

            var queryable = await _stockTaskRepository.GetQueryableAsync();
            var query = queryable.AsQueryable();

            if (input.PlanId.HasValue)
            {
                query = query.Where(stockTask => stockTask.PlanId == input.PlanId.Value);
            }

            if (input.StartCreationTime != default)
            {
                query = query.Where(stockTask => stockTask.CreationTime >= input.StartCreationTime);
            }

            if (input.EndCreationTime != default)
            {
                query = query.Where(stockTask => stockTask.CreationTime <= input.EndCreationTime);
            }

            if (!input.Filter.IsNullOrEmpty())
            {
                var filter = input.Filter.Trim();
                query = query.Where(stockTask => stockTask.MaterialBoxBarcode.Contains(filter));
            }

            if (input.HideCompletedTasks)
            {
                query = query.Where(stockTask =>
                    stockTask.TaskStatus != TaskStatus.Cancel &&
                    stockTask.TaskStatus != TaskStatus.Complete &&
                    stockTask.TaskStatus != TaskStatus.ExceptionComplete);
            }

            TaskStatus? taskStatusFilter = null;
            var taskStatusText = input.TaskStatus;
            if (!string.IsNullOrWhiteSpace(taskStatusText) &&
                !string.Equals(taskStatusText, "All", StringComparison.OrdinalIgnoreCase) &&
                Enum.TryParse<TaskStatus>(taskStatusText, out var parsedTaskStatus))
            {
                taskStatusFilter = parsedTaskStatus;
            }

            if (taskStatusFilter.HasValue)
            {
                var taskStatus = taskStatusFilter.Value;
                query = query.Where(stockTask => stockTask.TaskStatus == taskStatus);
            }

            var totalCount = await AsyncExecuter.CountAsync(query);

            var pagedQuery = query.OrderByDescending(stockTask => stockTask.Id)
                          .Skip(input.SkipCount)
                          .Take(input.PageSize);

            var queryResult = await AsyncExecuter.ToListAsync(pagedQuery);

            var stockTaskDtos = queryResult
                .Select(stockTask => ObjectMapper.Map<StockTask, StockTaskDto>(stockTask))
                .ToList();

            await PopulateTaskMaterialAsync(stockTaskDtos, resolveLegacyBarcode: true);
            return new PagedResultDto<StockTaskDto>(totalCount, stockTaskDtos);
        }

        /// <summary>批量补齐未保存物料信息的任务，分页查询另兼容只记录基础物料码的旧预约。</summary>
        private async Task PopulateTaskMaterialAsync(List<StockTaskDto> tasks, bool resolveLegacyBarcode = false)
        {
            var barcodes = tasks.Where(task => string.IsNullOrEmpty(task.MaterialCode))
                .Select(task => task.MaterialBoxBarcode).Where(barcode => !string.IsNullOrEmpty(barcode)).Distinct().ToList();
            var typeBarcodes = tasks.Where(task => task.TaskTypeCode == TaskType.NPFullStockIn &&
                    string.IsNullOrEmpty(task.MaterialType) && !string.IsNullOrEmpty(task.MaterialBoxBarcode))
                .Select(task => task.MaterialBoxBarcode).Distinct().ToList();
            if (barcodes.Count == 0 && typeBarcodes.Count == 0) return;

            var boxQuery = await _materialBoxRepository.GetQueryableAsync();
            if (barcodes.Count > 0)
            {
                var materialQuery = await _materialRepository.GetQueryableAsync();
                var materialCodes = await AsyncExecuter.ToListAsync(
                    from box in boxQuery
                    from detail in box.Details
                    join material in materialQuery on detail.MaterialId equals material.Id
                    where barcodes.Contains(box.MaterialBoxBarcode) && !detail.IsDeleted
                    select new { box.Id, box.MaterialBoxBarcode, material.MaterialCode });
                var codeByBarcode = materialCodes.OrderByDescending(item => item.Id)
                    .GroupBy(item => item.MaterialBoxBarcode)
                    .ToDictionary(group => group.Key, group => group.First().MaterialCode);
                var legacyMaterialCodes = resolveLegacyBarcode
                    ? await AsyncExecuter.ToListAsync(materialQuery.Where(material => barcodes.Contains(material.MaterialCode))
                        .Select(material => material.MaterialCode))
                    : new List<string>();
                foreach (var task in tasks.Where(task => string.IsNullOrEmpty(task.MaterialCode)))
                {
                    if (task.MaterialBoxBarcode != null &&
                        codeByBarcode.TryGetValue(task.MaterialBoxBarcode, out var code))
                    {
                        task.MaterialCode = code;
                    }
                    else if (legacyMaterialCodes.Contains(task.MaterialBoxBarcode))
                    {
                        // 旧预约只有基础物料码，不能把它当作客户填写的实物条码展示。
                        task.MaterialCode = task.MaterialBoxBarcode;
                        task.MaterialBarcode = null;
                    }
                }
            }
            if (typeBarcodes.Count > 0)
            {
                var boxes = await AsyncExecuter.ToListAsync(boxQuery
                    .Where(box => typeBarcodes.Contains(box.MaterialBoxBarcode))
                    .Select(box => new { box.Id, box.MaterialBoxBarcode, box.CellModel }));
                var typeByBarcode = boxes.OrderByDescending(box => box.Id).GroupBy(box => box.MaterialBoxBarcode)
                    .ToDictionary(group => group.Key, group => group.First().CellModel?.Trim());
                foreach (var task in tasks.Where(task => task.TaskTypeCode == TaskType.NPFullStockIn && string.IsNullOrEmpty(task.MaterialType)))
                {
                    if (task.MaterialBoxBarcode != null && typeByBarcode.TryGetValue(task.MaterialBoxBarcode, out var model) &&
                        CellManager.UsesRackStorageOrder(model))
                        task.MaterialType = model;
                }
            }
        }

        public async Task<PagedResultDto<StockTaskDetailDto>> GetPagingDetailListAsync(PagingStockTaskDetailInput input)
        {
            //Get the IQueryable<Book> from the repository
            var queryable = await _stockTaskDetailRepository.GetQueryableAsync();

            //Prepare a query to join books and authors
            var query = from stockTaskDetail in queryable
                        join goods in await _goodsRepository.GetQueryableAsync() on stockTaskDetail.GoodsId equals goods.Id
                        join stockTask in await _stockTaskRepository.GetQueryableAsync() on stockTaskDetail.StockTaskId equals stockTask.Id
                        where stockTaskDetail.StockTaskId == input.StockTaskId
                        select new { stockTaskDetail, goods, stockTask };

            //Paging
            query = query
                //.OrderBy(NormalizeSorting(input.Sorting))
                .OrderBy(f => f.stockTaskDetail.Id)
                .Skip(input.SkipCount)
                .Take(1000);
            //.Take(input.MaxResultCount);

            //Execute the query and get a list
            var queryResult = await AsyncExecuter.ToListAsync(query);

            //Convert the query result to a list of BookDto objects
            var stockTaskDetailDtos = queryResult.Select(x =>
            {
                var stockTaskDetailDtos = ObjectMapper.Map<StockTaskDetail, StockTaskDetailDto>(x.stockTaskDetail);
                stockTaskDetailDtos.StockBarcode = x.stockTask.MaterialBoxBarcode;
                stockTaskDetailDtos.GoodsCode = x.goods.GoodsCode;
                stockTaskDetailDtos.GoodsName = x.goods.GoodsName;
                stockTaskDetailDtos.GoodsSpec = x.goods.GoodsSpec;
                stockTaskDetailDtos.GoodsBand = x.goods.GoodsConstProperty1;
                stockTaskDetailDtos.GoodsUnits = x.goods.GoodsUnits;
                stockTaskDetailDtos.Quantity = x.stockTaskDetail.ManageListQuantity;

                return stockTaskDetailDtos;
            }).ToList();

            //Get the total count with another query
            //var totalCount = await _stockTaskDetailRepository.GetCountAsync();
            var totalCount = queryResult.Count();

            return new PagedResultDto<StockTaskDetailDto>(
                totalCount,
                stockTaskDetailDtos
            );
        }

        public async Task<PagedResultDto<StockTaskDetailDto>> GetPagingDetailListByMaterialIdAsync(PagingStockTaskDetailInput input)
        {
            //Get the IQueryable<Book> from the repository
            var queryable = await _stockTaskDetailRepository.GetQueryableAsync();

            //Prepare a query to join books and authors
            var query = from stockTaskDetail in queryable
                        join Material in await _materialRepository.GetQueryableAsync() on input.MaterialId equals Material.Id
                        where stockTaskDetail.GoodsId == input.MaterialId
                        select new { stockTaskDetail, Material };

            //Paging
            query = query
                //.OrderBy(NormalizeSorting(input.Sorting))
                .OrderBy(f => f.stockTaskDetail.Id)
                .Skip(input.SkipCount)
                .Take(1000);
            //.Take(input.MaxResultCount);

            //Execute the query and get a list
            var queryResult = await AsyncExecuter.ToListAsync(query);

            //Convert the query result to a list of BookDto objects
            var stockTaskDetailDtos = queryResult.Select(x =>
            {
                var stockTaskDetailDtos = ObjectMapper.Map<StockTaskDetail, StockTaskDetailDto>(x.stockTaskDetail);
                stockTaskDetailDtos.GoodsCode = x.Material.MaterialCode;
                stockTaskDetailDtos.GoodsName = x.Material.MaterialName;
                stockTaskDetailDtos.GoodsSpec = x.stockTaskDetail.Borrower;

                return stockTaskDetailDtos;
            }).ToList();

            //Get the total count with another query
            //var totalCount = await _stockTaskDetailRepository.GetCountAsync();
            var totalCount = queryResult.Count();

            return new PagedResultDto<StockTaskDetailDto>(
                totalCount,
                stockTaskDetailDtos
            );
        }

        /// <summary>
        /// 更新用户
        /// </summary>
        /// <param name="input"></param>
        /// <returns></returns>
        //[Authorize(WarehouseManagementPermissions.StockTaskManagement.Update)]
        public virtual async Task<StockTaskDto> UpdateAsync(UpdateStockTaskDto input)
        {
            var stockTask = await _stockTaskManagement.UpdateAsync(input.Id, input.ManageTypeCode, input.StockBarcode, input.StartCellId, input.EndCellId);
            return base.ObjectMapper.Map<StockTask, StockTaskDto>(stockTask);
        }

        /// <summary>
        /// 删除用户
        /// </summary>
        //[Authorize(WarehouseManagementPermissions.StockTaskManagement.Delete)]
        public virtual async Task DeleteAsync(IdIntInput input)
        {
            await _stockTaskManagement.DeleteAsync(input.Id);
            //await _stockTaskRepository.DeleteAsync(input.Id);
        }
        
        public async Task<StockTaskDto> SetAsCancelAsync(IdIntInput input)
        {
            var stockTask = await _stockTaskManagement.SetAsCancelAsync(input.Id);
            return base.ObjectMapper.Map<StockTask, StockTaskDto>(stockTask);
        }

        public async Task<bool> PickOutTask(List<PickOutDto> input)
        {
            if (input.Count == 0)
                return false;
            if (input[0].Userid == 0)
                return false;
            List<PickOutDto> lists = input.OrderBy(a => a.ArchiveBoxId).ToList();
            int stgId = 0;
            List<StockTaskDetail> stockTaskDetails = new ();
            foreach (PickOutDto pickOut in lists)
            {
                if (stgId != pickOut.ArchiveBoxId & stgId != 0)
                {

                    await _stockTaskManagement.ManageCreateOut(stgId, stockTaskDetails, input[0].Userid);
                    stockTaskDetails.Clear();
                }
                StockTaskDetail stockTaskDetail = new (
                   pickOut.ArchiveId
                );
                stockTaskDetails.Add(stockTaskDetail);
                stgId = pickOut.ArchiveBoxId;
            }
            await _stockTaskManagement.ManageCreateOut(stgId, stockTaskDetails, input[0].Userid);
            return true;
        }
        
        /// <summary>
        ///  创建物料入库预约任务
        /// </summary>
        /// <param name="input"></param>
        /// <returns></returns>
        /// <exception cref="UserFriendlyException"></exception>
        [UnitOfWork]
        public async Task<StockTaskDto> CreateWCSIn(CreateStockInTaskDto input)
        {
            if (string.IsNullOrWhiteSpace(input.MaterialBarcode))
            {
                throw new UserFriendlyException("物料条码不能为空");
            }
            var materialBarcode = input.MaterialBarcode.Trim();
            var existingBox = await _materialBoxRepository.FindByMaterialBoxcodeAsync(materialBarcode);

            if (!DateTime.TryParseExact(
                    input.MaterialCreateTime,
                    "yyyy-MM-dd HH:mm:ss",
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.None,
                    out var materialCreateTime))
            {
                throw new UserFriendlyException("创建时间格式必须为 yyyy-MM-dd HH:mm:ss");
            }

            var materialCode = input.MaterialCode.Trim();
            var material = await _materialRepository.FindByMaterialCodeAsync(materialCode);
            if (material == null)
            {
                throw new UserFriendlyException("基础物料信息无此物料");
            }

            if (existingBox != null)
            {
                if (existingBox.CellId > 0 || !existingBox.MaterialOutTime.HasValue)
                {
                    throw new UserFriendlyException("物料条码已存在且未完成出库，请勿重复预约");
                }

                // 回库沿用原实物及基础物料关联，不能用同一条码改绑为其他物料。
                var materialDetails = existingBox.Details.Where(detail => !detail.IsDeleted).ToList();
                if (materialDetails.Count == 0 || materialDetails.Any(detail => detail.MaterialId != material.Id))
                {
                    throw new UserFriendlyException("回库条码关联的基础物料与请求物料不一致");
                }
            }

            Cell targetCell = null;
            if (input.EndCellId > 0)
            {
                targetCell = await _cellRepository.FindByIdAsync(input.EndCellId);
                if (targetCell == null)
                {
                    throw new UserFriendlyException("目标库位不存在");
                }
            }

            if (!string.IsNullOrWhiteSpace(input.EndCellCode))
            {
                var cellByCode = await _cellManager.FindStockCellByCodeAsync(input.EndCellCode.Trim());
                if (cellByCode == null)
                {
                    throw new UserFriendlyException("目标库位不存在");
                }

                if (targetCell != null && targetCell.Id != cellByCode.Id)
                {
                    throw new UserFriendlyException("目标库位主键与编码不一致");
                }

                targetCell = cellByCode;
            }

            if (targetCell != null)
            {
                targetCell.EnsureCanStockIn();
                if (targetCell.CellType != CellType.Cell || targetCell.RunStatus != CellRunStatus.Enable ||
                    targetCell.CellStatus != CellStatus.Nohave)
                {
                    throw new UserFriendlyException("目标库位不是可用的空闲货架库位");
                }

                var cellModel = existingBox?.CellModel ?? material.MaterialType;
                if (!string.Equals(targetCell.CellModel?.Trim(), cellModel?.Trim(), StringComparison.Ordinal))
                {
                    throw new UserFriendlyException("目标库位规格与物料类型不一致");
                }
            }

            // 首次预约按基础物料建档；已出库条码复用原记录，保留原始物料属性和有效期起算时间。
            var materialBoxObj = existingBox;
            if (materialBoxObj == null)
            {
                materialBoxObj = new MaterialBox(material.MaterialName, materialBarcode)
                {
                    MaterialBoxBarcode = materialBarcode,
                    CellModel = material.MaterialType,
                    MaterialUnit = material.MaterialUnit,
                    RetentionPeriod = (material.ValidityDays ?? 0).ToString(CultureInfo.InvariantCulture),
                    MaterialPeople = input.CreatorUserCode,
                    MaterialInDate = materialCreateTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                    CreationTime = materialCreateTime
                };
                // 使用现有容器明细保存基础物料关联；实物条码用于后续扫码和出入库。
                materialBoxObj.AddDetail(0, material.Id);
                materialBoxObj = await _materialBoxRepository.InsertAsync(materialBoxObj, true);
            }

            // 起点允许按主键或编码指定，缺省时按实物物料类型匹配空闲柜门。
            Cell startCell = null;
            if (input.StartCellId > 0)
            {
                startCell = await _cellRepository.FindByIdAsync(input.StartCellId);
                if (startCell == null) throw new UserFriendlyException("起始柜门不存在");
            }
            if (!string.IsNullOrWhiteSpace(input.StartCellCode))
            {
                var startByCode = await _cellRepository.FindByCodeAsync(input.StartCellCode.Trim());
                if (startByCode == null) throw new UserFriendlyException("起始柜门不存在");
                if (startCell != null && startCell.Id != startByCode.Id)
                    throw new UserFriendlyException("起始柜门主键与编码不一致");
                startCell = startByCode;
            }
            var reservationModel = materialBoxObj.CellModel?.Trim();
            if (string.IsNullOrWhiteSpace(reservationModel))
                throw new UserFriendlyException("物料未设置物料类型，无法分配库位");
            startCell ??= await _cellManager.GetEmptyStation(1, reservationModel);
            targetCell ??= await _cellManager.GetEmptyCell(1, reservationModel, forStorage: true);
            if (startCell == null) throw new UserFriendlyException("没有匹配物料类型的空闲柜门");
            if (targetCell == null) throw new UserFriendlyException("没有匹配物料类型的空闲货架库位");
            startCell.EnsureCanStockIn();
            targetCell.EnsureCanStockIn();
            if (startCell.CellType != CellType.Station || !WcsDoorLayout.Contains(startCell.CellCode) ||
                startCell.RunStatus != CellRunStatus.Enable ||
                startCell.CellStatus != CellStatus.Nohave ||
                !string.Equals(startCell.CellModel?.Trim(), reservationModel, StringComparison.Ordinal))
                throw new UserFriendlyException("起始柜门不是匹配物料类型的可用空闲柜门");
            if (targetCell.CellType != CellType.Cell || targetCell.RunStatus != CellRunStatus.Enable ||
                targetCell.CellStatus != CellStatus.Nohave ||
                !string.Equals(targetCell.CellModel?.Trim(), reservationModel, StringComparison.Ordinal))
                throw new UserFriendlyException("目标库位不是匹配物料类型的可用空闲货架库位");

            // 预约只预留点位，不下发设备指令，仍等待现场扫码执行。
            var stockTask = await _stockTaskManagement.CreateWCSIn(TaskType.NPFullStockIn.ToString(), materialBoxObj, GetExternalTaskOperator());
            stockTask.StartCellId = startCell.Id;
            stockTask.StartCellCode = startCell.CellCode;
            stockTask.EndCellId = targetCell.Id;
            stockTask.EndCellCode = targetCell.CellCode;
            await _cellManager.SetSelectedAsync(startCell.Id);
            await _cellManager.SetSelectedAsync(targetCell.Id);
            stockTask = await _stockTaskRepository.UpdateAsync(stockTask, true);
            
            // 放回结果给前端
            var result = base.ObjectMapper.Map<StockTask, StockTaskDto>(stockTask);
            result.MaterialCode = materialCode;
            result.MaterialBarcode = materialBarcode;
            string operatorName = JobLogUserName;
            CurrentUnitOfWork?.OnCompleted(() =>
            {
                JobLog.Information("留样预约已创建，等待现场扫码 | 操作人={UserName} 预约={TaskId} 条码={Barcode} 柜门={DoorCode} 库位={CellCode}",
                    operatorName, result.Id, materialBarcode, startCell.CellCode, targetCell.CellCode);
                return Task.CompletedTask;
            });
            return result;
        }
        /// <summary>执行已有预约，或直接为扫描的实物条码分配点位并下发普通入库。</summary>
        /// <param name="materialBoxBarcode">完整实物条码。</param>
        /// <param name="cellModel">新条码无法自动识别时指定 ML（膜料）或 LL（粒料）。</param>
        /// <param name="startStationCode">可选留样柜门编码；留空时按现有流程分配或使用预约柜门。</param>
        /// <param name="endCellCode">可选目标货架库位；留空时沿用预约或自动分配。</param>
        /// <returns>WCS 确认建单和开门授权后返回 true。</returns>
        [Authorize]
        [UnitOfWork]
        public async Task<bool> ScanAndDispatchToWCS(string materialBoxBarcode, string cellModel = null, string startStationCode = null, string endCellCode = null)
        {
            var barcode = materialBoxBarcode?.Trim();
            var stationCode = startStationCode?.Trim();
            var targetCode = endCellCode?.Trim();
            if (string.IsNullOrEmpty(barcode))
                throw new UserFriendlyException("请扫描或输入完整物料条码");
            if (!_wcsApiManager.WCSEnable && !_wcsApiManager.WCSSimulation)
                throw new UserFriendlyException("WCS 未启用，无法下发入库任务");

            StockOrderCreateDto order;
            // 将新条码登记、建单和点位占用一起提交，随后发送 WCS 请求，保证回调能够读取任务。
            using (var unitOfWork = _unitOfWorkManager.Begin(requiresNew: true, isTransactional: true,
                isolationLevel: System.Data.IsolationLevel.Serializable))
            {
                var box = await _materialBoxRepository.FindByMaterialBoxcodeAsync(barcode);
                var task = (await _stockTaskRepository.GetListAsync(task =>
                        task.MaterialBoxBarcode == barcode && task.TaskTypeCode == TaskType.NPFullStockIn &&
                        task.TaskStatus == TaskStatus.WaitingExecute))
                    .OrderByDescending(task => task.Id)
                    .FirstOrDefault();
                if (task == null)
                {
                    task = await CreateScannedStockInAsync(barcode, cellModel, box, stationCode, targetCode);
                }
                else
                {
                    if (!string.IsNullOrEmpty(stationCode))
                    {
                        var reservedStation = task.StartCellId > 0 ? await _cellManager.GetByIdAsync(task.StartCellId) : null;
                        if (!string.Equals(reservedStation?.CellCode, stationCode, StringComparison.Ordinal))
                            throw new UserFriendlyException("该条码已有入库预约，请使用预约柜门或选自动分配");
                    }
                    if (!string.IsNullOrEmpty(targetCode))
                    {
                        // 主键比较兼容同一库位的规范码和旧码；已有预约不能改派。
                        var selected = await _cellManager.FindStockCellByCodeAsync(targetCode);
                        if (selected == null || selected.Id != task.EndCellId)
                            throw new UserFriendlyException("所选库位与入库预约不一致，请使用预约库位或留空");
                    }
                }
                order = await _stockTaskManagement.PrepareWcsStockOrderAsync(task.Id);
                await unitOfWork.CompleteAsync();
            }

            if (!await _stockTaskManagement.SendWcsStockOrderAsync(order))
                throw new UserFriendlyException("WCS 未确认入库任务，请刷新任务后核对");

            var door = await _wcsApiManager.OpenDoorForOrder(new OpenDoorDto { OrderCode = order.OrderCode });
            if (door == null || !door.success)
                throw new UserFriendlyException(door?.message ?? "入库任务已下发，WCS 未确认柜门授权");
            return true;
        }

        /// <summary>无预约时按实物类型选位并建单，首次扫码只登记实物容器。</summary>
        private async Task<StockTask> CreateScannedStockInAsync(string barcode, string requestedModel, MaterialBox box,
            string stationCode, string targetCode, bool useConfirmedModel = false, bool isUrgent = false)
        {
            var selectedModel = requestedModel?.Trim().ToUpperInvariant();
            if (!string.IsNullOrEmpty(selectedModel) && !CellManager.UsesRackStorageOrder(selectedModel))
                throw new UserFriendlyException("留样类型必须为膜料 ML 或粒料 LL");

            var model = useConfirmedModel ? selectedModel : MatchSampleDepositType(barcode, box?.CellModel) ?? selectedModel;
            if (string.IsNullOrEmpty(model))
                throw new UserFriendlyException("无法从条码识别留样类型，请选择膜料或粒料");
            if (!string.IsNullOrEmpty(selectedModel) && selectedModel != model)
                throw new UserFriendlyException("所选留样类型与实物条码对应的类型不一致");

            var station = string.IsNullOrEmpty(stationCode)
                ? (box?.CellId > 0 ? await _cellManager.GetByIdAsync(box.CellId) : await _cellManager.GetEmptyStation(1, model))
                : await FindScannedStockInStationAsync(stationCode, model, box);
            if (station == null || station.CellType != CellType.Station)
                throw new UserFriendlyException(box?.CellId > 0 ? "物料已绑定到库位，无法重复入库" : "没有匹配留样类型的空闲柜门");

            var target = string.IsNullOrEmpty(targetCode)
                ? await _cellManager.GetEmptyCell(1, model, forStorage: true)
                : await FindScannedStockInTargetAsync(targetCode, model);
            if (target == null)
                throw new UserFriendlyException("没有匹配留样类型的空闲货架库位");

            if (box == null)
                box = await _materialBoxRepository.InsertAsync(new MaterialBox(barcode, barcode) { CellModel = model }, true);
            else if (string.IsNullOrWhiteSpace(box.CellModel))
                box.CellModel = model;

            var task = await _stockTaskManagement.CreateWCSIn(TaskType.NPFullStockIn.ToString(), box);
            task.StartCellId = station.Id;
            task.StartCellCode = station.CellCode;
            task.EndCellId = target.Id;
            task.EndCellCode = target.CellCode;
            if (isUrgent)
                task.TaskLevel = StockTask.UrgentLevel;
            return await _stockTaskRepository.UpdateAsync(task, true);
        }

        /// <summary>优先使用登记规格，未登记规格时才从完整条码提取 ML 或 LL 前缀。</summary>
        private static string MatchSampleDepositType(string barcode, string registeredModel)
        {
            if (!string.IsNullOrWhiteSpace(registeredModel))
                return registeredModel.Trim();
            var prefix = barcode.Length >= 2 ? barcode.Substring(0, 2).ToUpperInvariant() : null;
            return CellManager.UsesRackStorageOrder(prefix) ? prefix : null;
        }

        /// <summary>按实物条码保存智慧实验室确认的样品名称、物料编码、留样类型和有效期天数。</summary>
        private async Task<MaterialBox> SaveSmartLabSampleAsync(string barcode, MaterialBox box, SmartLabSampleClient.Sample sample)
        {
            var boxExists = box != null;
            box ??= new MaterialBox(barcode, barcode);
            if (!string.IsNullOrWhiteSpace(sample.SampleName))
                box.MaterialBoxName = sample.SampleName.Trim();
            if (!string.IsNullOrWhiteSpace(sample.MaterialCode))
                box.SmartLabMaterialCode = sample.MaterialCode.Trim();
            box.CellModel = sample.MaterialType;
            box.RetentionPeriod = sample.ValidityDays.Value.ToString(CultureInfo.InvariantCulture);
            return boxExists ? await _materialBoxRepository.UpdateAsync(box, true) : await _materialBoxRepository.InsertAsync(box, true);
        }

        /// <summary>读取条码匹配的膜料或粒料类型。无法匹配时返回空字符串，供操作员选择。</summary>
        [Authorize]
        public async Task<string> GetSampleDepositType(string materialBoxBarcode)
        {
            var barcode = materialBoxBarcode?.Trim();
            if (string.IsNullOrEmpty(barcode)) return string.Empty;
            var box = await _materialBoxRepository.FindByMaterialBoxcodeAsync(barcode);
            var model = MatchSampleDepositType(barcode, box?.CellModel);
            return CellManager.UsesRackStorageOrder(model) ? model : string.Empty;
        }

        /// <summary>扫码优先打开已有预约柜门；无预约且未指定类型时由智慧实验室校验后新建。</summary>
        [Authorize]
        public Task<StockTaskDto> BeginSampleDeposit(string materialBoxBarcode, string cellModel = null, string startStationCode = null, string endCellCode = null, bool isUrgent = false) =>
            PrepareSampleDepositDoorAsync(materialBoxBarcode, cellModel, startStationCode, endCellCode, null, isUrgent);

        /// <summary>操作员确认后打开指定预约的柜门。已观察到开门的预约继续等待放料和关门。</summary>
        [Authorize]
        public Task<StockTaskDto> OpenReservedSampleDoor(int taskId, string doorCode) =>
            PrepareSampleDepositDoorAsync(null, null, doorCode, null, taskId);

        /// <summary>共用扫码预约和已预约柜门的校验、占位与 DB500 开锁。</summary>
        private async Task<StockTaskDto> PrepareSampleDepositDoorAsync(string materialBoxBarcode, string cellModel,
            string startStationCode, string endCellCode, int? reservedTaskId, bool isUrgent = false)
        {
            var barcode = materialBoxBarcode?.Trim();
            var model = cellModel?.Trim().ToUpperInvariant();
            var station = startStationCode?.Trim();
            var target = endCellCode?.Trim();
            if (!reservedTaskId.HasValue && string.IsNullOrWhiteSpace(barcode))
                throw new UserFriendlyException("请输入完整物料条码");
            if (!_wcsApiManager.WCSEnable || _wcsApiManager.WCSSimulation)
                throw new UserFriendlyException("留样放料需要连接提供实际柜门反馈的 WCS");

            SmartLabSampleClient.Sample laboratorySample = null;
            StockTask task = null;
            try
            {
                using (var unit = _unitOfWorkManager.Begin(requiresNew: true, isTransactional: true,
                    isolationLevel: System.Data.IsolationLevel.Serializable))
                {
                    if (reservedTaskId.HasValue)
                    {
                        task = await _stockTaskRepository.FindByIdAsync(reservedTaskId.Value);
                        if (task?.TaskTypeCode != TaskType.NPFullStockIn || task.TaskStatus != TaskStatus.WaitingExecute ||
                            !WcsDoorLayout.Contains(task.StartCellCode) || !task.EndCellId.HasValue ||
                            (task.SampleDepositPhase != null && task.SampleDepositPhase != "AwaitingOpen"))
                            throw new UserFriendlyException("该预约当前不能开门，请刷新留样任务核对状态");
                        if (!string.Equals(task.StartCellCode, station, StringComparison.Ordinal))
                            throw new UserFriendlyException("预约柜门已变更，请刷新后重新确认柜门");

                        barcode = task.MaterialBoxBarcode;
                        station = task.StartCellCode;
                        target = task.EndCellCode;
                    }
                    var box = await _materialBoxRepository.FindByMaterialBoxcodeAsync(barcode);
                    if (reservedTaskId.HasValue)
                    {
                        model = box?.CellModel?.Trim();
                        if (!CellManager.UsesRackStorageOrder(model))
                            throw new UserFriendlyException("预约物料须先确认类型为膜料或粒料");
                    }
                    else
                    {
                        var active = await _stockTaskRepository.GetListAsync(t => t.MaterialBoxBarcode == barcode &&
                            t.TaskTypeCode == TaskType.NPFullStockIn && t.TaskStatus != TaskStatus.Complete &&
                            t.TaskStatus != TaskStatus.Cancel && t.TaskStatus != TaskStatus.ExceptionComplete);
                        if (active.Any(t => t.TaskStatus != TaskStatus.WaitingExecute))
                            throw new UserFriendlyException("该样品已有留样任务，请查看任务进度");
                        task = active.OrderByDescending(t => t.Id).FirstOrDefault();
                        if (task == null)
                        {
                            if (string.IsNullOrEmpty(model))
                            {
                                laboratorySample = await LazyServiceProvider.LazyGetRequiredService<SmartLabSampleClient>()
                                    .ScanAsync(materialBoxBarcode);
                                model = laboratorySample.MaterialType;
                            }
                            if (!CellManager.UsesRackStorageOrder(model))
                                throw new UserFriendlyException("留样类型必须为膜料 ML 或粒料 LL");
                            if (!string.IsNullOrWhiteSpace(box?.CellModel) && box.CellModel.Trim() != model)
                                throw new UserFriendlyException("本次留样类型与该实物已登记的类型不一致");
                            if (laboratorySample != null)
                                box = await SaveSmartLabSampleAsync(barcode, box, laboratorySample);
                            task = await CreateScannedStockInAsync(barcode, model, box, station, target, useConfirmedModel: true, isUrgent: isUrgent);
                        }
                        else
                        {
                            // 已预约的类型随实物保存，扫码只复用预约，不重复请求智慧实验室校验。
                            string reservedModel = box?.CellModel?.Trim();
                            if (!CellManager.UsesRackStorageOrder(reservedModel) ||
                                (!string.IsNullOrEmpty(model) && reservedModel != model) ||
                                (!string.IsNullOrEmpty(station) && task.StartCellCode != station) ||
                                (!string.IsNullOrEmpty(target) && (await _cellManager.FindStockCellByCodeAsync(target))?.Id != task.EndCellId))
                                throw new UserFriendlyException("条码已有入库预约，请使用一致的留样类型、柜门和目标库位");
                            model = reservedModel;
                            if (isUrgent && task.TaskLevel != StockTask.UrgentLevel)
                            {
                                task.TaskLevel = StockTask.UrgentLevel;
                                await _stockTaskRepository.UpdateAsync(task, true);
                            }
                            if (task.SampleDepositPhase != null)
                            {
                                await unit.CompleteAsync();
                                return ObjectMapper.Map<StockTask, StockTaskDto>(task);
                            }
                        }
                    }

                    if (!WcsDoorLayout.Contains(task.StartCellCode) || !task.EndCellId.HasValue)
                        throw new UserFriendlyException("预约缺少有效的柜门或目标库位");
                    var door = await _cellManager.GetByIdAsync(task.StartCellId);
                    if (door?.CellCode != task.StartCellCode || door.CellType != CellType.Station ||
                        door.CellModel?.Trim() != model || door.CellStatus != CellStatus.Nohave ||
                        !string.IsNullOrWhiteSpace(door.MaterialCode) ||
                        (door.RunStatus != CellRunStatus.Enable && door.RunStatus != CellRunStatus.Selected))
                        throw new UserFriendlyException("预约柜门规格不符、已有库存或已停用");

                    var signals = await ReadSampleDepositSignalsAsync(task, checkingNewReservation: true);
                    if (signals.DoorState != true || signals.HasArchive != false)
                        throw new UserFriendlyException("预约柜门须关到位且窗口无物料，才能开始本次留样");

                    var conflicts = await _stockTaskRepository.GetListAsync(other => other.Id != task.Id &&
                        other.TaskStatus != TaskStatus.Complete && other.TaskStatus != TaskStatus.Cancel &&
                        other.TaskStatus != TaskStatus.ExceptionComplete &&
                        (other.StartCellId == task.StartCellId || other.EndCellId == task.StartCellId ||
                         other.StartCellId == task.EndCellId || other.EndCellId == task.EndCellId));
                    if (conflicts.Count > 0)
                        throw new UserFriendlyException("柜门或目标库位已被其他任务占用");
                    await _cellManager.SetSelectedAsync(task.StartCellId);
                    await _cellManager.SetSelectedAsync(task.EndCellId.Value);
                    task.SampleDepositPhase = "AwaitingOpen";
                    task.MaterialType ??= model;
                    task.SampleMaterialCode ??= laboratorySample?.MaterialCode?.Trim();
                    await _stockTaskRepository.UpdateAsync(task, true);
                    await unit.CompleteAsync();
                }

                JobLog.Information("留样预约已提交，准备请求开锁 | 操作人={UserName} 入口={Entry} 预约={TaskId} 条码={Barcode} 类型={Model} 柜门={Door} 库位={Target}",
                    JobLogUserName, reservedTaskId.HasValue ? "柜门卡片确认" : "扫码", task.Id, barcode, model, task.StartCellCode, task.EndCellCode);
                var result = await _wcsApiManager.OpenDepositDoorAsync(task.StartCellCode, task.Id);
                if (result?.Success != true)
                    throw new UserFriendlyException($"预约 {task.Id} 已保留，柜门开锁未获确认：{result?.Message ?? "WCS 无响应"}");
                JobLog.Information("留样柜门开锁写入获确认，等待开启信号 | 预约={TaskId} 柜门={Door} WCS响应={Response}",
                    task.Id, task.StartCellCode, result.Message);
                return ObjectMapper.Map<StockTask, StockTaskDto>(task);
            }
            catch (Exception ex)
            {
                JobLog.Warning(ex, "留样预约或开锁受阻 | 操作人={UserName} 预约={TaskId} 条码={Barcode} 类型={Model} 柜门={Door} 库位={Target}",
                    JobLogUserName, task?.Id ?? reservedTaskId, barcode, model, task?.StartCellCode ?? station, task?.EndCellCode ?? target);
                throw;
            }
        }

        /// <summary>记录开门到关门的信号变化，关门且有料后仅下发一次正式入库单。</summary>
        [Authorize]
        public async Task<StockTaskDto> AdvanceSampleDeposit(int taskId, bool manualConfirmation = false)
        {
            StockTask task = null;
            StockOrderCreateDto order = null;
            WcsApiManager.DepositDoorState signals = null;
            try
            {
                using (var unit = _unitOfWorkManager.Begin(requiresNew: true, isTransactional: true,
                    isolationLevel: System.Data.IsolationLevel.Serializable))
                {
                    task = await _stockTaskRepository.FindByIdAsync(taskId);
                    if (task?.TaskTypeCode != TaskType.NPFullStockIn || task.SampleDepositPhase == null)
                        throw new UserFriendlyException("留样放料预约不存在");
                    if (task.TaskStatus != TaskStatus.WaitingExecute)
                        return ObjectMapper.Map<StockTask, StockTaskDto>(task);

                    signals = await ReadSampleDepositSignalsAsync(task,
                        manualConfirmation: manualConfirmation && task.SampleDepositPhase == "AwaitingClose");
                    if (task.SampleDepositPhase == "AwaitingClose" && signals.DoorState == true && signals.HasArchive == true)
                    {
                        task.SampleDepositPhase = StockTask.SampleDepositReady;
                        order = await _stockTaskManagement.PrepareWcsStockOrderAsync(task.Id);
                        await unit.CompleteAsync();
                        JobLog.Information("留样柜门已关且窗口有料，准备下发入库单 | 预约={TaskId} 订单={OrderCode} 条码={Barcode} 柜门={Door} 库位={Target}",
                            task.Id, order.OrderCode, task.MaterialBoxBarcode, task.StartCellCode, task.EndCellCode);
                    }
                    else if (task.SampleDepositPhase == "AwaitingOpen" && signals.DoorState == false)
                    {
                        task.SampleDepositPhase = "AwaitingClose";
                        await _stockTaskRepository.UpdateAsync(task, true);
                        await unit.CompleteAsync();
                        JobLog.Information("留样柜门已打开，等待放料关门 | 预约={TaskId} 条码={Barcode} 柜门={Door} 有料={HasArchive}",
                            task.Id, task.MaterialBoxBarcode, task.StartCellCode, signals.HasArchive);
                    }
                }

                if (order != null)
                {
                    if (!await _stockTaskManagement.SendWcsStockOrderAsync(order))
                        throw new UserFriendlyException("WCS 未确认留样入库单，请按预约号核对 WCS 订单状态");
                    JobLog.Information("WCS 已确认留样入库单 | 预约={TaskId} 订单={OrderCode} 柜门={Door} 库位={Target}",
                        task.Id, order.OrderCode, task.StartCellCode, task.EndCellCode);
                }
                var result = ObjectMapper.Map<StockTask, StockTaskDto>(task);
                result.SampleDepositDoorClosed = signals?.DoorState;
                result.SampleDepositHasArchive = signals?.HasArchive;
                return result;
            }
            catch (Exception ex)
            {
                JobLog.Warning(ex, "留样放料检查或下发受阻 | 预约={TaskId} 阶段={Phase} 条码={Barcode} 柜门={Door} 库位={Target} 订单={OrderCode}",
                    taskId, task?.SampleDepositPhase, task?.MaterialBoxBarcode, task?.StartCellCode, task?.EndCellCode, order?.OrderCode);
                throw;
            }
        }

        /// <summary>仅取消尚未下发的留样预约，已打开过的柜门须关好并清空后才能释放点位。</summary>
        [Authorize]
        public async Task<StockTaskDto> CancelSampleDeposit(int taskId)
        {
            using var unit = _unitOfWorkManager.Begin(requiresNew: true, isTransactional: true,
                isolationLevel: System.Data.IsolationLevel.Serializable);
            var task = await _stockTaskRepository.FindByIdAsync(taskId);
            if (task?.TaskTypeCode != TaskType.NPFullStockIn)
                throw new UserFriendlyException("留样预约不存在");
            if (task.TaskStatus == TaskStatus.Cancel)
                return ObjectMapper.Map<StockTask, StockTaskDto>(task);
            if (task.TaskStatus != TaskStatus.WaitingExecute ||
                (task.SampleDepositPhase != null && task.SampleDepositPhase != "AwaitingClose"))
                throw new UserFriendlyException("预约当前不能取消。请等待开门确认，或刷新核对是否已经下发。");

            if (task.SampleDepositPhase == "AwaitingClose")
            {
                var signals = await ReadSampleDepositSignalsAsync(task);
                if (signals.DoorState != true || signals.HasArchive != false)
                    throw new UserFriendlyException("请取出柜门内的样品并确认柜门关到位后再取消预约");
            }

            var cancelled = await _stockTaskManagement.SetAsCancelAsync(task.Id);
            await unit.CompleteAsync();
            JobLog.Information("一体机留样预约已取消 | 操作人={UserName} 预约={TaskId} 条码={Barcode} 柜门={Door} 库位={Target}",
                JobLogUserName, cancelled.Id, cancelled.MaterialBoxBarcode, cancelled.StartCellCode, cancelled.EndCellCode);
            return ObjectMapper.Map<StockTask, StockTaskDto>(cancelled);
        }

        /// <summary>只确认指定柜门对应的已取消或异常结束预约，包含已归档的记录。</summary>
        [Authorize]
        public async Task<bool> IsSampleDepositAborted(int taskId, string doorCode)
        {
            if (taskId <= 0 || !WcsDoorLayout.Contains(doorCode)) return false;
            using var includeArchived = _dataFilter.Disable<ISoftDelete>();
            var task = await _stockTaskRepository.FindByIdAsync(taskId);
            return task?.TaskTypeCode == TaskType.NPFullStockIn && task.StartCellCode == doorCode &&
                (task.TaskStatus == TaskStatus.Cancel || task.TaskStatus == TaskStatus.ExceptionComplete);
        }

        /// <summary>读取柜门信号。新预约可复位旧模拟门，手动确认可关闭当前预约的模拟门。</summary>
        private async Task<WcsApiManager.DepositDoorState> ReadSampleDepositSignalsAsync(StockTask task,
            bool checkingNewReservation = false, bool manualConfirmation = false)
        {
            var signals = manualConfirmation
                ? await _wcsApiManager.ConfirmDepositDoorAsync(task.StartCellCode, task.Id)
                : await _wcsApiManager.ReadDepositDoorAsync(task.StartCellCode, checkingNewReservation ? task.Id : null);
            Log.Debug("留样柜门信号 | 预约={TaskId} 阶段={Phase} 柜门={Door} 反馈有效={Valid} 关门到位={Closed} 窗口有料={HasArchive} WCS响应={Response}",
                task.Id, task.SampleDepositPhase, task.StartCellCode, signals?.Success, signals?.DoorState, signals?.HasArchive, signals?.Message);
            if (signals?.Success != true || !signals.DoorState.HasValue || !signals.HasArchive.HasValue)
                throw new UserFriendlyException("无法确认留样柜门的关门或物料检测信号，请检查 PLC 点位和 WCS 连接");
            return signals;
        }

        /// <summary>校验手选库位属于本仓库、与样品同规格且空闲，任务提交前还会复核点位冲突。</summary>
        private async Task<Cell> FindScannedStockInTargetAsync(string cellCode, string model)
        {
            var cell = await _cellManager.FindStockCellByCodeAsync(cellCode);
            if (cell == null || cell.CellType != CellType.Cell || cell.WarehouseId != 1)
                throw new UserFriendlyException("所选货架库位不存在或不属于当前仓库");
            if (!string.Equals(cell.CellModel?.Trim(), model, StringComparison.Ordinal))
                throw new UserFriendlyException("所选货架库位规格与样品类型不一致");
            if (cell.RunStatus != CellRunStatus.Enable || cell.CellStatus != CellStatus.Nohave ||
                !string.IsNullOrWhiteSpace(cell.MaterialCode))
                throw new UserFriendlyException("所选货架库位已占用或不可用，请选择其他库位");
            return cell;
        }

        /// <summary>按实体门号校验指定柜门，点位的任务占用在同一事务内下发前复核。</summary>
        private async Task<Cell> FindScannedStockInStationAsync(string stationCode, string model, MaterialBox box)
        {
            if (!WcsDoorLayout.Contains(stationCode))
                throw new UserFriendlyException("请选择有效的留样柜门");

            var station = (await _cellRepository.GetListAsync(cell => cell.CellCode == stationCode &&
                cell.CellType == CellType.Station && cell.WarehouseId == 1)).FirstOrDefault();
            if (station == null)
                throw new UserFriendlyException("所选留样柜门未配置或不可用");
            if (box?.CellId > 0 && box.CellId != station.Id)
                throw new UserFriendlyException("样品已绑定到其他点位，无法使用所选留样柜门");
            if (!string.Equals(station.CellModel?.Trim(), model, StringComparison.Ordinal))
                throw new UserFriendlyException("所选留样柜门规格与样品类型不一致");
            if (station.RunStatus != CellRunStatus.Enable || station.CellStatus != CellStatus.Nohave ||
                !string.IsNullOrWhiteSpace(station.MaterialCode))
                throw new UserFriendlyException("所选留样柜门已占用或不可用，请选择其他柜门");

            return station;
        }
        
        /// <summary>
        /// 下达物料任务分配库位
        /// </summary>
        /// <param name="StockTaskId"></param>
        /// <returns></returns>
        public async Task<Boolean> WCSSetCell(int StockTaskId)
        {
            return await _stockTaskManagement.WCSSetCell(StockTaskId);
        }

        /// <summary>
        /// 与月度盘点共用调度锁，每轮最多下发一个超期出库任务。
        /// </summary>
        [RemoteService(false)]
        [UnitOfWork(IsDisabled = true)]
        public virtual async Task<int> DispatchExpiredStockOutTasksAsync()
        {
            using var gate = LazyServiceProvider.LazyGetRequiredService<IInventoryDispatchLock>()
                .TryAcquire(TimeSpan.FromMilliseconds(250));
            if (gate == null)
                return 0;
            return await TryDispatchExpiredStockOutUnderLockAsync() ? 1 : 0;
        }

        /// <summary>调用方持有仓库调度锁。仅在仓库空闲且有匹配柜门时建立一个超期出库任务。</summary>
        /// <returns>已提交任务时为 true，即使 WCS 回执缺失也保留其出库优先权。</returns>
        internal async Task<bool> TryDispatchExpiredStockOutUnderLockAsync()
        {
            if (!_wcsApiManager.WCSSimulation && !_wcsApiManager.WCSEnable)
                return false;

            using var host = CurrentTenant.Change(null);
            StockOrderCreateDto order = null;
            using (var uow = _unitOfWorkManager.Begin(requiresNew: true, isTransactional: true))
            {
                using (_dataFilter.Disable<IMultiTenant>())
                {
                    var activeTasks = await _stockTaskRepository.GetListAsync(task =>
                        task.TaskStatus != TaskStatus.Complete &&
                        task.TaskStatus != TaskStatus.Cancel &&
                        task.TaskStatus != TaskStatus.ExceptionComplete);
                    if (activeTasks.Count > 0)
                        return false;
                }

                var materialBoxes = await _materialBoxRepository.GetListAsync(box => box.CellId > 0);
                var now = DateTime.Now;
                var unavailableDoorModels = new HashSet<string>(StringComparer.Ordinal);
                foreach (var materialBox in materialBoxes.OrderBy(box => box.RetentionStartDate))
                {
                    var expiry = materialBox.GetRetentionExpiryTime(allowZeroDays: true);
                    if (!expiry.HasValue || expiry.Value > now || unavailableDoorModels.Contains(materialBox.CellModel))
                    {
                        continue;
                    }

                    var cabinetDoor = await _cellManager.GetEmptyStation(1, materialBox.CellModel, forStockOut: true);
                    if (cabinetDoor == null)
                    {
                        // 同一轮只读取一次同规格柜门，下一轮再检查现场状态。
                        unavailableDoorModels.Add(materialBox.CellModel);
                        continue;
                    }

                    var stockTask = await _stockTaskManagement.CreateWCSOut(
                        TaskType.NPSortStockOut.ToString(), materialBox);
                    stockTask.SetEndCell(cabinetDoor.Id, cabinetDoor.CellCode);
                    stockTask.TaskRemark = "物料有效期到期自动出库";
                    await _stockTaskRepository.UpdateAsync(stockTask, true);
                    order = await _stockTaskManagement.PrepareWcsStockOrderAsync(stockTask.Id);
                    break;
                }
                await uow.CompleteAsync();
            }

            if (order == null)
                return false;

            await _stockTaskManagement.SendWcsStockOrderAsync(order);
            return true;
        }
        
        //扫码打开柜门,创建任务
        public async Task<StockTaskDto> OpenDoorAndWCSInExcute(int input)
        {

            var stockTask = await _stockTaskManagement.StockDownloadIn(input);
            return base.ObjectMapper.Map<StockTask, StockTaskDto>(stockTask);
        }
   
        // 一体机按完整物料条码或库位创建并下发普通出库任务。
        [UnitOfWork]
        public async Task<StockTaskDto> ClientOutCell(ClientOutCellInput input)
        {
            try
            {
                var task = await DispatchTerminalSampleOutAsync(input);
                JobLog.Information("一体机取样已下发 | 操作人={UserName} 任务={TaskId} 条码={Barcode} 库位={CellCode} 柜门={DoorCode} 紧急={IsUrgent}",
                    JobLogUserName, task.Id, task.MaterialBarcode, task.StartCellCode, task.EndCellCode, input.IsUrgent);
                return task;
            }
            catch (Exception ex)
            {
                JobLog.Warning(ex, "一体机取样下发失败 | 操作人={UserName} 条码={Barcode} 指定库位={CellCode} 指定柜门={DoorCode}",
                    JobLogUserName, input?.MaterialBarcode, input?.CellCode, input?.EndStationCode);
                throw;
            }
        }

        /// <summary>根据一体机提交的条码或库位确认库存，再创建并下发取样任务。</summary>
        private async Task<StockTaskDto> DispatchTerminalSampleOutAsync(ClientOutCellInput input)
        {
            if (input == null)
            {
                throw new UserFriendlyException(message: "请求参数不能为空!");
            }

            var materialBarcode = input.MaterialBarcode;
            var cellCode = input.CellCode;

            if (string.IsNullOrWhiteSpace(materialBarcode) && string.IsNullOrWhiteSpace(cellCode))
            {
                throw new UserFriendlyException(message: "物料条码和库位不能同时为空!");
            }

            Cell cell = null;
            if (!string.IsNullOrWhiteSpace(cellCode))
            {
                cell = await _cellManager.FindStockCellByCodeAsync(cellCode.Trim());
                if (cell == null)
                {
                    // 同时传入物料条码时，以物料当前绑定的实际库位为准继续出库。
                    // 仅传库位码时仍需明确提示库位不存在。
                    if (string.IsNullOrWhiteSpace(materialBarcode))
                    {
                        throw new UserFriendlyException(message: "库位不存在!");
                    }
                }

                if (cell != null)
                {
                    cell.EnsureCanStockOut();

                    if (!string.IsNullOrWhiteSpace(materialBarcode) &&
                        !string.Equals(cell.MaterialCode, materialBarcode.Trim(), StringComparison.Ordinal))
                    {
                        throw new UserFriendlyException(message: "输入库位中的物料条码与输入物料条码不一致，出库任务下发失败!");
                    }

                    materialBarcode = cell.MaterialCode;
                }
            }

            var box = await _materialBoxManager.GetStockOutBoxAsync(materialBarcode.Trim(), cell?.Id);
            cell ??= await _cellManager.GetByIdAsync(box.CellId);
            if (cell == null || !string.Equals(cell.MaterialCode, box.MaterialBoxBarcode, StringComparison.Ordinal))
                throw new UserFriendlyException("实物条码与容器库位记录不一致，请核对 WMS 库存");

            if ((await _cellRepository.GetListAsync(other => other.Id != cell.Id &&
                other.MaterialCode == box.MaterialBoxBarcode)).Count > 0)
                throw new UserFriendlyException("同一实物条码出现在多个库位，请核对 WMS 库存");

            if (!string.IsNullOrWhiteSpace(input.EndStationCode))
                return await DispatchToRequestedStationAsync(box, input.EndStationCode.Trim(), input.IsUrgent);

            //创建任务
            var stock = await CreateStockOutAsync(new CreateStockOutTaskDto { MaterialBoxId = box.Id }, isUrgent: input.IsUrgent);
            if (stock == null)
            {
                throw new UserFriendlyException(message: "创建任务失败");
            }

            // CreateWCSOut 已在独立事务中提交任务并完成 WCS 下发。
            // 当前 ClientOutCell 的外层事务在 MySQL 可重复读隔离级别下不可见该提交，
            // 不再重复查询，以免将已下发的任务误判为不存在。
            return stock;
        }

        /// <summary>在同一事务内补录密集架库位及实物记录，不生成设备任务。</summary>
        /// <param name="input">已经完成的人工放入或取走操作。</param>
        [Authorize]
        [UnitOfWork(true)]
        public virtual async Task AdjustManualInventoryAsync(ManualInventoryAdjustmentInput input)
        {
            // 复用当前一体机登录会话中的 ABP 角色声明，避免 ASP.NET 角色声明映射不同导致误拒绝。
            if (!CurrentUser.IsAuthenticated || !CurrentUser.IsInRole("admin"))
                throw new AbpAuthorizationException("当前登录账号没有物料补录权限。");

            var barcode = input?.MaterialBarcode?.Trim();
            var cellCode = input?.CellCode?.Trim();
            if (string.IsNullOrEmpty(barcode) || string.IsNullOrEmpty(cellCode) || input?.IsStockIn == null)
                throw new UserFriendlyException("请填写完整物料条码、库位并选择补录方向");

            var cell = await _cellManager.FindStockCellByCodeAsync(cellCode);
            if (cell == null || cell.CellType != CellType.Cell || cell.WarehouseId != 1)
                throw new UserFriendlyException("库位不存在或不属于当前密集架");
            if (cell.RunStatus != CellRunStatus.Enable)
                throw new UserFriendlyException("库位不可用或已被任务占用");

            var activeTasks = await _stockTaskRepository.GetListAsync(task =>
                task.TaskStatus != TaskStatus.Complete && task.TaskStatus != TaskStatus.Cancel &&
                task.TaskStatus != TaskStatus.ExceptionComplete &&
                (task.StartCellId == cell.Id || task.EndCellId == cell.Id || task.MaterialBoxBarcode == barcode));
            if (activeTasks.Count > 0)
                throw new UserFriendlyException("该库位或物料有未完成任务，暂不能补录");

            var boxes = await _materialBoxRepository.GetListAsync(box => box.MaterialBoxBarcode == barcode || box.CellId == cell.Id);
            var relatedCells = await _cellRepository.GetListAsync(other => other.Id != cell.Id && other.MaterialCode == barcode);
            if (relatedCells.Count > 0)
                throw new UserFriendlyException("该实物条码已绑定到其他库位，请核对库存");

            MaterialBox materialBox;
            if (input.IsStockIn.Value)
            {
                cell.EnsureCanStockIn();
                if (cell.CellStatus != CellStatus.Nohave || boxes.Any(box => box.CellId > 0))
                    throw new UserFriendlyException("库位或物料已有库存绑定，请核对后再补录");
                if (boxes.Count != 1 || !string.Equals(boxes[0].MaterialBoxBarcode, barcode, StringComparison.Ordinal))
                    throw new UserFriendlyException("物料条码须已在 WMS 登记且记录唯一");

                materialBox = boxes[0];
                if (string.IsNullOrWhiteSpace(materialBox.CellModel) ||
                    !string.Equals(materialBox.CellModel.Trim(), cell.CellModel?.Trim(), StringComparison.Ordinal))
                    throw new UserFriendlyException("库位规格与物料规格不一致");

                await _cellManager.SetMaterialCodeAsync(cell.Id, barcode);
                await _cellManager.SetAsStockInAsync(cell.Id);
                materialBox.SetCell(cell.Id);
            }
            else
            {
                cell.EnsureCanStockOut();
                var boundBoxes = boxes.Where(box => box.CellId > 0).ToList();
                if (cell.CellStatus != CellStatus.Have || !string.Equals(cell.MaterialCode, barcode, StringComparison.Ordinal) ||
                    boundBoxes.Count != 1 || boundBoxes[0].CellId != cell.Id ||
                    !string.Equals(boundBoxes[0].MaterialBoxBarcode, barcode, StringComparison.Ordinal))
                    throw new UserFriendlyException("实物条码与库位的在库记录不一致，请核对后再补录");

                materialBox = boundBoxes[0];
                await _cellManager.SetMaterialCodeAsync(cell.Id, null);
                await _cellManager.SetAsStockOutAsync(cell.Id);
                materialBox.SetStockOut(false);
            }

            await _materialBoxRepository.UpdateAsync(materialBox);
            string operatorName = JobLogUserName;
            string operation = input.IsStockIn.Value ? "补录入库" : "补录出库";
            CurrentUnitOfWork?.OnCompleted(() =>
            {
                JobLog.Information("物料补录已完成 | 操作人={UserName} 操作={Operation} 条码={Barcode} 库位={CellCode}",
                    operatorName, operation, barcode, cell.CellCode);
                return Task.CompletedTask;
            });
        }

        /// <summary>在同一事务中创建取样任务并占用指定窗口，提交后再下发 WCS。</summary>
        private async Task<StockTaskDto> DispatchToRequestedStationAsync(MaterialBox box, string stationCode, bool isUrgent)
        {
            StockTask task;
            StockOrderCreateDto order;
            using (var unitOfWork = _unitOfWorkManager.Begin(requiresNew: true, isTransactional: true,
                isolationLevel: System.Data.IsolationLevel.Serializable))
            {
                var currentBox = await _materialBoxManager.GetStockOutBoxAsync(box.MaterialBoxBarcode, box.CellId);
                if (currentBox.Id != box.Id)
                    throw new UserFriendlyException("样品库位已变更，请刷新库存后重试");

                task = await _stockTaskManagement.CreateWCSOut(TaskType.NPSortStockOut.ToString(), currentBox, isUrgent: isUrgent);
                order = await _stockTaskManagement.PrepareWcsStockOrderAsync(task.Id, stationCode);
                await unitOfWork.CompleteAsync();
            }

            if (!await _stockTaskManagement.SendWcsStockOrderAsync(order))
                throw new UserFriendlyException("WCS 未确认取样任务，请刷新任务后核对");

            return base.ObjectMapper.Map<StockTask, StockTaskDto>(task);
        }
        
        /// <summary>
        /// 创建物料出库任务
        /// </summary>
        /// <param name="input"></param>
        /// <returns></returns>
        public Task<StockTaskDto> CreateWCSOut(CreateStockOutTaskDto input) => CreateStockOutAsync(input, GetExternalTaskOperator());

        /// <summary>创建并下发普通出库，直接对接调用可指定已识别的外部系统名称。</summary>
        private async Task<StockTaskDto> CreateStockOutAsync(CreateStockOutTaskDto input, string taskOperator = null, bool isUrgent = false)
        {
            if (input == null || (input.MaterialBoxId <= 0 && string.IsNullOrWhiteSpace(input.MaterialCode)))
            {
                throw new UserFriendlyException("物料容器 ID 或物料码不能为空");
            }

            MaterialBox materialBoxObj;
            if (input.MaterialBoxId != 0)
            {
                materialBoxObj = await _materialBoxRepository.FindByIdAsync(input.MaterialBoxId);
            }
            else
            {
                materialBoxObj = await _materialBoxRepository.FindByMaterialBoxcodeAsync(input.MaterialCode.Trim());
            }

            if (materialBoxObj == null)
            {
                throw new UserFriendlyException("物料容器不存在");
            }

            // 任务创建与柜门分配一起提交；现场无可用柜门时回滚，允许关门后重新取样。
            StockTask stockTask;
            StockOrderCreateDto order;
            using (var unitOfWork = _unitOfWorkManager.Begin(requiresNew: true, isTransactional: true,
                isolationLevel: System.Data.IsolationLevel.Serializable))
            {
                stockTask = await _stockTaskManagement.CreateWCSOut(
                    TaskType.NPSortStockOut.ToString(),
                    materialBoxObj, taskOperator, isUrgent);
                order = await _stockTaskManagement.PrepareWcsStockOrderAsync(stockTask.Id);
                await unitOfWork.CompleteAsync();
            }

            if (!await _stockTaskManagement.SendWcsStockOrderAsync(order))
                throw new UserFriendlyException("WCS 未确认取样任务，请刷新任务后核对");
            return base.ObjectMapper.Map<StockTask, StockTaskDto>(stockTask);
        }

        /// <summary>仅以已认证的专用登录账号识别智慧实验室直接调用。</summary>
        private string GetExternalTaskOperator()
        {
            var account = LazyServiceProvider.LazyGetService<IConfiguration>()?["SmartLabSample:WmsCallerUserName"] ?? "smartlab";
            return CurrentUser.IsAuthenticated && !string.IsNullOrWhiteSpace(account) &&
                string.Equals(CurrentUser.UserName, account.Trim(), StringComparison.OrdinalIgnoreCase) ? "智慧实验室" : null;
        }

        [Authorize(WarehouseManagementPermissions.StockTaskManagement.Create)]
        [UnitOfWork]
        public async Task<StockTaskDto> BorrowStockOutAsync(BorrowStockOutInput input)
        {
            if (input == null || string.IsNullOrWhiteSpace(input.MaterialCode))
            {
                throw new UserFriendlyException("物料码不能为空");
            }

            if (string.IsNullOrWhiteSpace(input.BorrowPurpose))
            {
                throw new UserFriendlyException("借用用途不能为空");
            }

            if (input.BorrowDurationHours <= 0)
            {
                throw new UserFriendlyException("借用时长必须大于 0 小时");
            }

            var materialCode = input.MaterialCode.Trim();
            var materialBox = await _materialBoxRepository.FindByMaterialBoxcodeAsync(materialCode);
            if (materialBox == null)
            {
                throw new UserFriendlyException("物料不存在");
            }

            var stockTask = await _stockTaskManagement.CreateWCSOut(
                TaskType.HPSortStockOut.ToString(),
                materialBox);
            stockTask.TaskOperator = CurrentUser.UserName;
            stockTask.TaskRemark = $"临时借用；用途：{input.BorrowPurpose.Trim()}；时长：{input.BorrowDurationHours}小时";
            stockTask = await _stockTaskRepository.UpdateAsync(stockTask, true);

            await WCSSetCell(stockTask.Id);

            var assignedTask = await _stockTaskManagement.FindByIdAsync(stockTask.Id);
            return base.ObjectMapper.Map<StockTask, StockTaskDto>(assignedTask);
        }

        [Authorize(WarehouseManagementPermissions.StockTaskManagement.Create)]
        [UnitOfWork]
        public async Task<StockTaskDto> ReturnStockInAsync(ReturnStockInInput input)
        {
            if (input == null || string.IsNullOrWhiteSpace(input.MaterialCode))
            {
                throw new UserFriendlyException("物料码不能为空");
            }

            var materialBox = await _materialBoxRepository.FindByMaterialBoxcodeAsync(input.MaterialCode.Trim());
            if (materialBox == null)
            {
                throw new UserFriendlyException("物料不存在");
            }

            if (materialBox.CellId > 0)
            {
                throw new UserFriendlyException("物料已在库位中，无法重复归还入库");
            }

            var stockTask = await _stockTaskManagement.CreateWCSIn(
                TaskType.NPFullStockIn.ToString(),
                materialBox);
            stockTask.TaskOperator = CurrentUser.UserName;
            stockTask.TaskRemark = "临时借用归还入库";
            stockTask = await _stockTaskRepository.UpdateAsync(stockTask, true);

            await WCSSetCell(stockTask.Id);

            var assignedTask = await _stockTaskManagement.FindByIdAsync(stockTask.Id);
            return base.ObjectMapper.Map<StockTask, StockTaskDto>(assignedTask);
        }
        
        public async Task<bool> BatBoxInByArea(string areaCode)
        {
            List<int> cellIds = await _cellManager.GetCellidsByAreaCode(areaCode);
            if (cellIds == null || cellIds.Count == 0)
            {
                throw new UserFriendlyException("所选区域未配置库位。");
            }

            // 按库位顺序创建批量出库任务。
            List<int> newcellIds = await _cellManager.OrderCellidsByIds(cellIds);
            return await ManageCreateBatIn(newcellIds, areaCode);
        }

        [UnitOfWork]
        public async Task<bool> ManageCreateBatIn(List<int> cellIds, string areaCode)
        {
            // 批量任务不能与尚未结束的出入库任务并行，已完成任务不影响新计划创建。
            var activeTasks = await _stockTaskRepository.GetListAsync(task =>
                task.TaskStatus != TaskStatus.Cancel &&
                task.TaskStatus != TaskStatus.Complete &&
                task.TaskStatus != TaskStatus.ExceptionComplete);
            if (activeTasks.Count > 0)
            {
                throw new UserFriendlyException("存在出入库任务，请先执行完其它任务。");
            }

            // 创建批量出库计划。
            PlanDto planMain = new PlanDto();
            DateTime.Now.Ticks.ToString();
            planMain.PlanCode = "批量出库" + DateTime.Now.Ticks.ToString();
            planMain.PlanExecuteType = PlanExecuteType.Automatic;
            planMain.PlanStatus = PlanStatus.Waiting;
            planMain.PlanTypeCode = PlanTypeInout.Out.ToString();
            planMain.AreaCode = areaCode;
            var entity = base.ObjectMapper.Map<PlanDto, Plan>(planMain);
            var plan = await _planRepository.InsertAsync(entity, true);

            var createdCount = 0;
            foreach (int cId in cellIds)
            {
                Cell cell = await _cellManager.GetByIdAsync(cId);
                if (cell is null)
                {
                    throw new UserFriendlyException("库位数据错误，请校核。");
                }

                var materialBox = await _materialBoxRepository.FindByCellIdAsync(cId);
                if (materialBox == null)
                {
                    continue;
                }

                if (string.IsNullOrWhiteSpace(materialBox.CellModel))
                {
                    throw new UserFriendlyException($"物料 {materialBox.MaterialBoxBarcode} 未设置物料类型，无法创建批量出库任务。");
                }

                var stockTask = new StockTask(
                    TaskType.HPBatchStockOut,
                    plan.Id,
                    PlanTypeInout.Out.ToString(),
                    materialBox.MaterialBoxBarcode,
                    cell.Id,
                    0,
                    cell.CellCode,
                    null)
                {
                    CellModel = materialBox.CellModel.Trim(),
                    TaskRemark = "批量出库"
                };
                await _stockTaskManagement.CreateCheckAsync(stockTask);
                createdCount++;
            }

            if (createdCount == 0)
            {
                throw new UserFriendlyException("所选区域没有可出库的物料。");
            }

            await CurrentUnitOfWork.SaveChangesAsync();
            JobLog.Information("用户创建了等待执行的批量出库计划 | 计划={PlanId}", plan.Id);
            return true;
        }

        [UnitOfWork]
        public async Task<List<StockTaskDto>> GetInOutTask()
        {
            var manageMainlist =await _stockTaskRepository.GetListAsync(a =>
                a.TaskTypeCode == TaskType.NPFullStockIn ||
                a.TaskTypeCode == TaskType.NPSortStockOut ||
                a.TaskTypeCode == TaskType.HPSortStockOut);
            var listResultDtos = manageMainlist.Select(item => ObjectMapper.Map<StockTask, StockTaskDto>(item)).ToList();
            await PopulateTaskMaterialAsync(listResultDtos.Where(task => task.TaskTypeCode == TaskType.NPFullStockIn).ToList());
            return listResultDtos;
        }

        //一体机打开柜门
        public async Task ControlDoorOpen(int stockId)
        {
            StockTask s  = await _stockTaskManagement.FindByIdAsync(stockId);
            if(s != null)
            {
                //s.StartCellCode
                OpenDoorDto openDoorDto = new (){
                    OrderCode = stockId.ToString(),
                };
                //通知Wcs打开柜门
                await _wcsApiManager.OpenDoorForOrder(openDoorDto);
            }
            else
            {
                throw new UserFriendlyException("任务不存在");
            }
        }
        /// <summary>读取当前可重新开锁的取样任务，供一体机显示柜门号和条码进行二次确认。</summary>
        [Authorize]
        public virtual async Task<StockTaskDto> GetSampleOutDoorReopenAsync(string doorCode)
        {
            var task = await FindSampleOutDoorReopenTaskAsync(doorCode);
            await EnsureSampleOutDoorClosedWithMaterialAsync(doorCode);
            return ObjectMapper.Map<StockTask, StockTaskDto>(task);
        }

        /// <summary>二次确认后重新核对原任务和现场信号，并请求 WCS 按门号开锁。</summary>
        [Authorize]
        [UnitOfWork(IsDisabled = true)]
        public virtual async Task ReopenSampleOutDoorAsync(int taskId, string doorCode)
        {
            using var unit = _unitOfWorkManager.Begin(requiresNew: true, isTransactional: true,
                isolationLevel: System.Data.IsolationLevel.Serializable);
            var task = await FindSampleOutDoorReopenTaskAsync(doorCode);
            if (task.Id != taskId)
                throw new UserFriendlyException("柜门对应的任务已变更，请重新选择柜门");

            await EnsureSampleOutDoorClosedWithMaterialAsync(doorCode);
            var result = await _wcsApiManager.OpenCabinetDoorManuallyAsync(doorCode);
            if (result?.Success != true)
                throw new UserFriendlyException(result?.Message ?? "WCS 未确认柜门开锁请求");

            await unit.CompleteAsync();
            JobLog.Information("取样柜门重开已下发 | 操作人={UserName} 任务={TaskId} 条码={Barcode} 柜门={DoorCode}",
                JobLogUserName, taskId, task.MaterialBoxBarcode, doorCode);
        }

        /// <summary>管理员对空闲且已关闭的实体柜门直接请求 WCS 开锁。</summary>
        [Authorize]
        [UnitOfWork(IsDisabled = true)]
        public virtual async Task OpenCabinetDoorManuallyAsync(string doorCode)
        {
            if (!CurrentUser.IsAuthenticated || !CurrentUser.IsInRole("admin"))
                throw new AbpAuthorizationException("当前登录账号没有手动开柜门权限。");

            using var unit = _unitOfWorkManager.Begin(requiresNew: true, isTransactional: true,
                isolationLevel: System.Data.IsolationLevel.Serializable);
            var door = await FindAvailableCabinetDoorAsync(doorCode);
            if (door.WarehouseId != 1)
                throw new UserFriendlyException("柜门不属于当前仓库");

            var signals = await _wcsApiManager.ReadDepositDoorAsync(doorCode);
            if (signals?.Success != true || !signals.DoorState.HasValue)
                throw new UserFriendlyException("无法确认柜门状态，请检查 WCS 和现场信号");
            if (!signals.DoorState.Value)
                throw new UserFriendlyException("柜门未关闭，无需再次开锁");

            var result = await _wcsApiManager.OpenCabinetDoorManuallyAsync(doorCode);
            if (result?.Success != true)
                throw new UserFriendlyException(result?.Message ?? "WCS 未确认柜门开锁请求");

            await unit.CompleteAsync();
            JobLog.Information("手动柜门开锁已下发 | 操作人={UserName} 柜门={DoorCode}", JobLogUserName, doorCode);
        }

        /// <summary>校验实体门号、设备控制模式、柜门可用状态及 WMS 活动任务占用。</summary>
        private async Task<Cell> FindAvailableCabinetDoorAsync(string doorCode)
        {
            if (!_wcsApiManager.WCSEnable || _wcsApiManager.WCSSimulation)
                throw new UserFriendlyException("当前 WMS 模式无法操作实际柜门");
            if (!WcsDoorLayout.Contains(doorCode))
                throw new UserFriendlyException("请选择有效的柜门");

            var door = await _cellRepository.FindByCodeAsync(doorCode);
            if (door?.CellCode != doorCode || door.CellType != CellType.Station || door.RunStatus != CellRunStatus.Enable)
                throw new UserFriendlyException("柜门未配置、已停用或正在被其他任务使用");

            var tasks = await _stockTaskRepository.GetQueryableAsync();
            if (await AsyncExecuter.AnyAsync(tasks.Where(task =>
                (task.StartCellId == door.Id || task.EndCellId == door.Id) &&
                task.TaskStatus != TaskStatus.Complete && task.TaskStatus != TaskStatus.Cancel &&
                task.TaskStatus != TaskStatus.ExceptionComplete && task.TaskStatus != TaskStatus.LogicFinish)))
                throw new UserFriendlyException("柜门正在被其他任务使用");

            return door;
        }

        /// <summary>确认柜门空闲，且最近一次相关业务是正常完成并把样品送至该门的取样任务。</summary>
        private async Task<StockTask> FindSampleOutDoorReopenTaskAsync(string doorCode)
        {
            var door = await FindAvailableCabinetDoorAsync(doorCode);
            var tasks = await _stockTaskRepository.GetQueryableAsync();
            using var history = LazyServiceProvider.LazyGetRequiredService<IDataFilter>().Disable<ISoftDelete>();
            var latest = await AsyncExecuter.FirstOrDefaultAsync(tasks.Where(task =>
                    (task.StartCellId == door.Id || task.EndCellId == door.Id) && task.TaskStatus != TaskStatus.Cancel)
                .OrderByDescending(task => task.Id));
            if (latest?.TaskStatus != TaskStatus.Complete || latest.EndCellId != door.Id ||
                latest.EndCellCode != doorCode ||
                latest.TaskTypeCode is not (TaskType.NPSortStockOut or TaskType.HPSortStockOut))
                throw new UserFriendlyException("此柜门没有可重新开门的已完成取样任务");

            return latest;
        }

        /// <summary>只在 WCS 同时确认关门到位和窗口有料时允许重开。</summary>
        private async Task EnsureSampleOutDoorClosedWithMaterialAsync(string doorCode)
        {
            var signals = await _wcsApiManager.ReadDepositDoorAsync(doorCode);
            if (signals?.Success != true || !signals.DoorState.HasValue || !signals.HasArchive.HasValue)
                throw new UserFriendlyException("无法确认取样柜门的门状态或物料信号");
            if (!signals.DoorState.Value || !signals.HasArchive.Value)
                throw new UserFriendlyException("只有柜门已关闭且窗口仍有样品时才可重开");
        }

        //一体机任务自动分配
        public async Task TaskAssign(int stockId)
        {
            await WCSSetCell(stockId);
        }
        //疲劳测试
        public async Task CreateBatTest()
        {
            CreateStockOutTaskDto stockTaskDto = new();
            //找到档案盒
            var box = await _materialBoxRepository.GetListAsync(x => x.CellId > 5);
            if (box.Count == 0)
            {
                throw new UserFriendlyException(message: "档案盒不存在!");
            }
            else
            {
                stockTaskDto.MaterialBoxId = box[0].Id;
            }
            //创建任务
            var stock = await CreateWCSOut(stockTaskDto);
            if (stock == null)
            {
                throw new UserFriendlyException(message: "创建任务失败");
            }
        }
        //任务异常强制完成
        public async Task ForceComplete(int stockId)
        {
            await WCSSetCell(stockId);
            var mge = await _stockTaskManagement.FindByIdAsync(stockId);
            
            if (mge.TaskTypeCode == TaskType.HpAnnualCheck)
            {
                //_storageManager.UnLockCell(mge.StartCellId);
                //_storageManager.UnLockCell(mge.EndCellId);
                //设置库位状态
                var endCell = await _cellManager.SetAsStockOutAsync((int)mge.EndCellId);
                var startCell = await _cellManager.SetAsStockOutAsync((int)mge.StartCellId);
                //更新料箱的库位状态
                var box = await _materialBoxManager.UpdateStockCellAsync(mge.MaterialBoxBarcode, endCell.Id);
            }
            else if (mge.TaskTypeCode == TaskType.NpFullStockOut)
            {
                //出库时 库存处理
                var endCell = await _cellManager.SetAsStockOutAsync((int)mge.EndCellId);
                var startCell = await _cellManager.SetAsStockOutAsync((int)mge.StartCellId);
                //CompleteHandleCellOut(mge.StartCellId, mge.EndCellId);
                var box = await _materialBoxManager.UpdateStockOutCellAsync(mge.MaterialBoxBarcode);
            }
            else if (mge.TaskTypeCode == TaskType.HPBatchStockIn)
            {
                //设置库位状态
                var endCell = await _cellManager.SetAsStockOutAsync((int)mge.EndCellId);
                var startCell = await _cellManager.SetAsStockOutAsync((int)mge.StartCellId);
                //批量上架时将异常的库位未NOHAVING   识别异常的需要取出档案
                // CompleteHandleCellOut(mge.StartCellId, mge.EndCellId);
            }
            else
            {
                //库位解锁以及库位状态的变更   盘点时不变更库位状态
                //设置库位状态
                var endCell = await _cellManager.SetAsStockOutAsync((int)mge.EndCellId);
                var startCell = await _cellManager.SetAsStockOutAsync((int)mge.StartCellId);
                //CompleteHandleCell(mge.StartCellId, mge.EndCellId);
            }

            List<int> ids = new();
            ids.Add(stockId);
            //wcs强制完成任务
            await WcsForceComplete(ids);


            //更新任务状态
            mge.TaskEndTime = DateTime.Now.ToString();
            mge.TaskStatus = TaskStatus.Complete;
            await _stockTaskRepository.UpdateAsync(mge);
            await CurrentUnitOfWork.SaveChangesAsync();
        }
        //Wcs强制完成
        public async Task WcsForceComplete(List<int> ids)
        {
            //暂停执行
            await _wcsApiManager.Pause();

            //强制完成
            if(ids.Count != 0)
            {
                foreach (int id in ids)
                {
                    await _wcsApiManager.CancelOrder(id);
                }
            }

            //恢复执行
            await _wcsApiManager.Restart();
        }

        /// <summary>
        /// 接收 WCS 主动推送的任务生命周期状态。
        /// </summary>
        public async Task<ResultWcsTaskDto> WcsSetStockTaskStatus(WcsCallBackRequest input)
        {
            return await _stockTaskManagement.WcsCallBack(input);
        }
        

    }
}
