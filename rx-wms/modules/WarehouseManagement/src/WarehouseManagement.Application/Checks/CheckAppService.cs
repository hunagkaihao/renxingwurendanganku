using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Lion.AbpPro.Extension.Customs.Dtos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Volo.Abp;
using Volo.Abp.Application.Dtos;
using Volo.Abp.Uow;
using Volo.Abp.Users;
using WarehouseManagement.MaterialBoxs;
using WarehouseManagement.MaterialBoxs.Aggregates;
using WarehouseManagement.Cells;
using WarehouseManagement.CheckHiss;
using WarehouseManagement.CheckHiss.Aggregates;
using WarehouseManagement.CheckHiss.Dto;
using WarehouseManagement.Checks.Aggregates;
using WarehouseManagement.Checks.Dto;
using WarehouseManagement.Goodss;
using WarehouseManagement.StockTasks;
using WarehouseManagement.StockTasks.Aggregates;
using WarehouseManagement.StockTasks.Dto;
using WarehouseManagement.TaskHiss;
using WarehouseManagement.TaskHiss.Aggregates;
using WarehouseManagement.TaskHiss.Dto;
using WarehouseManagement.WcsTasks;
using WarehouseManagement.WcsTasks.Dto;
using Check = WarehouseManagement.Checks.Aggregates.Check;
using TaskStatus = WarehouseManagement.StockTasks.TaskStatus;

namespace WarehouseManagement.Checks
{
    //[Authorize(WarehouseManagementPermissions.CheckManagement.Default)]
    public class CheckAppService : WarehouseManagementAppService,
         ICheckAppService //implement the ICheckAppService
    {
        //private readonly IRepository<Check, Guid> _checkRepository;
        /// <summary>
        ///  注意 为了快速直接注入仓库层 规范上是不允许的
        ///  这里注入仓储也只是为了查询分页
        ///  如果是其他的操作全部通过对应manger进行操作
        /// </summary>
        private readonly ICheckRepository _checkRepository;
        private readonly ICheckDetailRepository _checkDetailRepository;
        private readonly IGoodsRepository _goodsRepository;
        private readonly CheckManager _checkManagement;
        private readonly CellManager _cellManager;
        private readonly StockTaskManager _stockTaskManager;
        private readonly MaterialBoxManager _materialBoxManager;
        private readonly WcsApiManager _wcsApiManager;
        private readonly CheckDetailManager _checkDetailManager;
        private readonly CheckHisManager _checkHisManager;
        private readonly CheckDetailHisManager _checkDetailHisManager;
        private readonly ICurrentUser _currentUser;
        private readonly TaskHisManager _taskHisManager;

        /// <summary>
        /// 将 WMS 选中的库位规划为 WCS 可执行的连续扫描段。
        /// 按物理列、面、层、节分组，再按位号拆分连续区间，避免跨过本次未选中的位置。
        /// </summary>
        private List<OrderDto> BuildCheckSegments(int checkId, IReadOnlyCollection<Cell> cells)
        {
            List<OrderDto> segments = new();
            int sequence = 1;
            bool reverseDirection = false;

            var positions = cells.Where(cell => cell.CellType == CellType.Cell).Select(cell =>
            {
                var code = _wcsApiManager.ResolveWcsStockCellForDispatch(cell.CellCode).Code;
                Cell.TryParsePhysicalCellCode(code, out var parts);
                return (Code: code, Column: parts[0], Face: parts[1], Layer: parts[2], Section: parts[3], Position: parts[4]);
            }).ToList();
            if (positions.Select(cell => cell.Code).Distinct(StringComparer.Ordinal).Count() != positions.Count)
                throw new UserFriendlyException("盘点范围内存在重复物理库位，请核对库位资料");
            var groups = positions.GroupBy(cell => (cell.Column, cell.Face, cell.Layer, cell.Section))
                .OrderBy(group => group.Key);

            foreach (var group in groups)
            {
                var orderedCells = group.OrderBy(cell => cell.Position);
                var continuousCells = new List<(string Code, ushort Position)>();

                void AddSegment()
                {
                    if (continuousCells.Count == 0)
                        return;

                    var start = reverseDirection ? continuousCells[^1] : continuousCells[0];
                    var end = reverseDirection ? continuousCells[0] : continuousCells[^1];

                    segments.Add(new OrderDto
                    {
                        OrderCode = $"{checkId}-{sequence:D4}",
                        StartCellCode = start.Code,
                        EndCellCode = end.Code,
                        Sequence = sequence
                    });

                    sequence++;
                    reverseDirection = !reverseDirection;
                    continuousCells.Clear();
                }

                foreach (var cell in orderedCells)
                {
                    if (continuousCells.Count > 0 && cell.Position != continuousCells[^1].Position + 1)
                        AddSegment();

                    continuousCells.Add((cell.Code, cell.Position));
                }

                AddSegment();
            }

            return segments;
        }

        public CheckAppService(ICheckRepository checkRepository, CheckManager checkManagement
            , IGoodsRepository goodsRepository, ICheckDetailRepository checkDetailRepository
            , ICurrentUser currentUser, CellManager cellManager, StockTaskManager stockTaskManager,
            MaterialBoxManager materialBoxManager,CheckDetailHisManager checkDetailHisManager
            ,WcsApiManager wcsApiManager ,CheckDetailManager checkDetailManager,CheckHisManager checkHisManager
            ,TaskHisManager taskHisManager)
        {
            _checkRepository = checkRepository;
            _checkManagement = checkManagement;
            _goodsRepository = goodsRepository;
            _checkDetailRepository = checkDetailRepository;
            _currentUser = currentUser;
            _cellManager = cellManager;
            _stockTaskManager = stockTaskManager;
            _materialBoxManager = materialBoxManager;
            _wcsApiManager = wcsApiManager;
            _checkDetailManager = checkDetailManager;
            _checkHisManager = checkHisManager;
            _checkDetailHisManager = checkDetailHisManager;
            _taskHisManager = taskHisManager;
        }
        //[Authorize(WarehouseManagementPermissions.CheckManagement.Create)]
        /// <summary>
        /// 创建盘点计划
        /// </summary>
        /// <param name="input"></param>
        /// <returns></returns>
        [AllowAnonymous]
        public async Task<CheckDto> CreateCheckByAreaAsync(CreateCheckDto input)
        {
            var entity = new Check(input.AreaCode)
            {
                CheckCode = "LY" + DateTime.Now.ToString("yyyyMMddHHmmss"),
                CheckStatus = CheckStatus.Waiting,
                CheckType = CheckType.AreaCodeAuto,
                AreaCode = input.AreaCode,
                AccuracyFlag = 1
            };

            var check = await _checkManagement.CreateByAreaCodeAsync(entity);
            return  base.ObjectMapper.Map<Check, CheckDto>(check);
        }

        /// <summary>
        /// 执行盘点计划，返回下达结果及计划、WCS 批次标识。
        /// </summary>
        /// <param name="input">待执行的盘点计划 ID。</param>
        /// <returns>WCS 接收任务且计划进入执行中后的结果，不代表盘点完成。</returns>
        /// <exception cref="UserFriendlyException"></exception>
        [AllowAnonymous]
        public async Task<CheckExecuteResultDto> SetAsExecutingAsync(IdIntInput input)
        {
            // 盘点期间不允许出入库任务改变现场物料位置，
            // 否则 WMS 冻结的账面快照会与扫描过程发生并发漂移。
            if (await _stockTaskManager.ExistInOutManage())
            {
                throw new UserFriendlyException("盘点计划下达过程中不允许有物料的出入库任务!");
            }
            try
            {
                Check mCheckMain = await _checkRepository.FindByIdAsync(input.Id);
                // 避免同一盘点计划，多次下达。
                if (mCheckMain.CheckStatus != CheckStatus.Waiting)
                {
                    throw new UserFriendlyException("计划不能重复下达!");
                }
                List<Cell> cells = mCheckMain.CheckType switch
                {
                    // 五个维度均为 0 表示全库盘点。
                    CheckType.AnnualCheck => await _cellManager.GetCellsByAreaCode("0-0-0-0-0"),

                    // 分区盘点只加载人工选择区域内的库位。
                    CheckType.AreaCodeAuto => await _cellManager.GetCellsByAreaCode(mCheckMain.AreaCode),

                    _ => throw new UserFriendlyException($"盘点类型 {mCheckMain.CheckType} 暂未实现自动下发")
                };

                if (cells == null || cells.Count == 0)
                    throw new UserFriendlyException("盘点范围内没有可执行的库位");

                List<OrderDto> segments = BuildCheckSegments(mCheckMain.Id, cells);
                if (segments.Count == 0)
                    throw new UserFriendlyException("盘点范围无法生成有效的连续扫描段");

                // 在向 WCS 下发前逐库位创建 StockTask 和 CheckDetail。
                // StockTask.ArchiveBoxRfid 与 CheckDetail.StockBarcode 保存此刻的账面绑定，
                // 这就是本次盘点冻结快照；后续必须与 WCS 回传的现场条码精确比较。
                foreach (Cell cell in cells)
                    await ManageCreateCheckByCell(cell.Id, mCheckMain.Id, cell.CellCode);


                CheckOrderCreateDto checkOrderCreate = new()
                {
                    QueryCode = mCheckMain.CheckCode,
                    Priority = 1,
                    Orders = segments
                };

                ResultWcsTaskDto req = await _wcsApiManager.CheckOrderCreate(checkOrderCreate);
                if (req == null || !req.Success)
                    throw new UserFriendlyException(req?.Message ?? "WCS盘点任务下发失败");

                mCheckMain.BatchNo = req.QueryCode;
                mCheckMain.BeginTime = DateTime.Now.ToString();
                mCheckMain.CheckStatus = CheckStatus.Executing;
                await _checkManagement.UpdateAsync(mCheckMain, true);

                return new CheckExecuteResultDto
                {
                    Success = true,
                    Message = "盘点计划下达成功",
                    CheckId = mCheckMain.Id,
                    CheckCode = mCheckMain.CheckCode,
                    BatchNo = mCheckMain.BatchNo
                };
            }
            catch (Exception ex)
            {
                var exceptionClassName = ex.GetType().ToString();
                //如果是自定义异常，则使用原抛出
                if (!exceptionClassName.Contains("UserFriendlyException"))
                {
                    throw new UserFriendlyException("下达盘点任务失败!" + ex.ToString());
                }
                else
                {
                    throw;
                }
            }
        }

        //创建盘点任务
        public async Task<StockTask> ManageCreateCheckByCell(int cellId, int checkId, string cellCode)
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

                stockTask.PlanId = checkId;
                stockTask.PlanTypeCode = "Check";
                stockTask.EndCellId = cellId;
                stockTask.TaskTypeCode = TaskType.HpAnnualCheckDown;
                stockTask.TaskStatus = TaskStatus.Executing;
                stockTask.StartCellId = cellId;
                stockTask.StartCellCode = cellCode;
                stockTask.EndCellCode = cellCode;

                //增加操作者ID
            }
            catch
            {
                throw new UserFriendlyException("ManageCreateCheckByCell异常");
            }
            if (await _stockTaskManager.ValidateStockManageExist(stockTask.MaterialBoxBarcode))
            {
                throw new UserFriendlyException("档案盒已存在任务");
            }
            var stock = base.ObjectMapper.Map<StockTaskDto, StockTask>(stockTask);
            var st = await _stockTaskManager.CreateCheckAsync(stock);

            //创捷盘点明细
            await CreateCheckList(checkId, st);

            //锁定库位
            if (stockTask.StartCellId != 0 )
            {
                await _cellManager.SetSelectedAsync(stockTask.StartCellId);
            }

            //自动执行盘点任务
            //await CheckDownLoadAsync(st.Id , cellCode);

            //添加工作单元、事务处理 
            await CurrentUnitOfWork.SaveChangesAsync();
            return stock;
        }
        
        //创建盘点明细
        public async Task CreateCheckList(int checkId , StockTask stock)
        {
            CheckDetailDto checkDetail = new()
            {
                CheckId = checkId,
                ManageId = stock.Id,
                CompleteFlag = 0,
            };
            if(stock != null)
            {
                if (stock.MaterialBoxBarcode != "")
                {
                    var archiveBox = await _materialBoxManager.GetMaterialBoxByRfidCode(stock.MaterialBoxBarcode);
                    if(archiveBox == null)
                    {
                        throw new UserFriendlyException("档案盒标签不存在！");
                    }
                    //List<ArchiveBoxDetail> archiveBoxDetails = await _archiveBoxManager.GetArchiveBoxByRfidCode(stock.ArchiveBoxRfid);
                    if(archiveBox.CellId > 0)
                    {
                        var cell = await _cellManager.GetByIdAsync(archiveBox.CellId);
                        if(cell != null)
                        {
                            checkDetail.CellName = cell.CellName;
                        }
                    }
                    else
                    {
                        //var cell = await _cellManager.GetByIdAsync((int)stock.EndCellId);
                        checkDetail.CellName = stock.EndCellCode;
                    }
                    checkDetail.StockBarcode = stock.MaterialBoxBarcode;
                    checkDetail.Account = 1;
                    checkDetail.GoodsId = 0;
                    checkDetail.BoxBarcode = "";
                }
                else
                {
                    //记录无库存的盘点记录的库位
                    checkDetail.CellName = (await _cellManager.GetByIdAsync((int)stock.EndCellId)).CellName;
                    //20220331 无库存的盘点数量修改为0
                    checkDetail.Account = 0;
                    checkDetail.GoodsId = 0;
                    checkDetail.BoxBarcode = "";
                }
                await _checkDetailManager.CreateCheckDetailAsync(checkDetail);
            }
            else
            {
                throw new UserFriendlyException("盘点任务异常！");
            }
        }

        //盘点任务执行
        [UnitOfWork]
        public async Task CheckDownLoadAsync(int stockId , string cellCode)
        {
            var stock= await _stockTaskManager.FindByIdAsync(stockId);
            if (stock != null)
            {
                if(stock.TaskStatus == TaskStatus.WaitingExecute)
                {
                    //创建WCS任务
                    var res = await DownloadToWcsAsync(stockId, cellCode);
                    //保存结果查询码
                    stock.TaskRemark = res.QueryCode;
                    //更新库位状态到执行中
                    stock.TaskStatus = TaskStatus.Executing;
                    stock.TaskBeginTime = DateTime.Now.ToString();
                    await _stockTaskManager.UpdateAsync(stock);

                    //更新库位状态
                    await _cellManager.SetSelectedAsync((int)stock.StartCellId);
                    await CurrentUnitOfWork.SaveChangesAsync();
                }
            }
            else
            {
                throw new UserFriendlyException("任务不存在");
            }

        }
        //下达至WCS
        [UnitOfWork]
        public async Task<ResultWcsTaskDto> DownloadToWcsAsync(int orderCode, string cellCode)
        {

            try
            {
                CheckOrderCreateDto checkOrderCreate = new()
                {
                    Priority = 1,
                    Orders = new(),
                };
                OrderDto order = new()
                {
                    OrderCode = orderCode.ToString(),
                    CellCode = cellCode
                };
                checkOrderCreate.Orders.Add(order);
                
                return await _wcsApiManager.CheckOrderCreate(checkOrderCreate);
            }
            catch
            {
                throw new UserFriendlyException("创建WCS任务出错.");
            }
        }
        
        /// <summary>
        /// 原子确认一个库位的最终盘点结果。
        /// 该方法把写盘点历史、释放库位运行锁和完成单库位任务放在同一个工作单元中，
        /// 避免出现“历史已经写入，但库位仍为 Selected 或 StockTask 未完成”的半完成状态。
        /// </summary>
        /// <remarks>
        /// 这里只把 Cell.RunStatus 从 Selected 恢复为 Enable，不修改 CellStatus 和档案盒正式绑定；
        /// 盘点仅记录实扫结果和账实差异，返回结果后即完成流程，不直接调整正式库存。
        /// </remarks>
        [UnitOfWork]
        public virtual async Task<bool> CompleteCheckCellAsync(
            int stockId,
            int flag,
            string remark,
            string actualPlateCode)
        {
            StockTask stockTask = await _stockTaskManager.FindByIdAsync(stockId);
            bool historyExists = await _checkDetailHisManager.ExistsByTaskIdAsync(stockId);

            // StockTask 已被完成事件转入历史并删除时，历史记录就是本次结果已经成功处理的证据。
            // WCS 的查询接口每次返回整批结果，因此同一库位被重复轮询属于正常情况，应幂等成功。
            if (stockTask == null)
            {
                if (historyExists)
                    return true;

                throw new UserFriendlyException($"盘点任务{stockId}不存在，且未找到对应盘点历史");
            }

            List<CheckDetail> activeDetails = await _checkDetailManager.GetCheckDetailByStockId(stockId);
            if (activeDetails.Count == 0)
            {
                if (!historyExists)
                    throw new UserFriendlyException($"盘点任务{stockId}没有执行明细，也没有对应盘点历史");

                // 兼容修复历史半完成数据：盘点历史已存在但任务尚未结束时，
                // 不重复写历史，只补做库位解锁和任务完成。
                if (stockTask.EndCellId == null || stockTask.EndCellId == 0)
                    throw new UserFriendlyException($"盘点任务{stockId}没有有效的目标库位，无法释放库位运行锁");

                await _cellManager.SetAsEnableAsync((int)stockTask.EndCellId);
                await _stockTaskManager.CompleteCheckTaskAsync(stockId);
                return true;
            }

            // 先保存账面快照与现场实扫值的比较结果；后续任一步失败时由工作单元统一回滚。
            await Complete(stockId, flag, remark, actualPlateCode);

            if (stockTask.EndCellId == null || stockTask.EndCellId == 0)
                throw new UserFriendlyException($"盘点任务{stockId}没有有效的目标库位，无法释放库位运行锁");

            // 盘点只占用库位执行权，完成后仅释放运行锁，不能改变原来的 Have/Nohave 账面状态。
            await _cellManager.SetAsEnableAsync((int)stockTask.EndCellId);
            await _stockTaskManager.CompleteCheckTaskAsync(stockId);
            return true;
        }

        //完成盘点任务
        public async Task<bool> Complete(int stockId, int flag, string remark, string actualPlateCode)
        {
            bool bResult = true;
            try
            {
                List<CheckDetail> checkDetail = await _checkDetailManager.GetCheckDetailByStockId(stockId);
                if(checkDetail.Count == 0)
                {
                    throw new UserFriendlyException("CHECK_LIST中未找到索引");
                }
                else
                {
                    Check check = await _checkManagement.GetCheck(checkDetail[0].CheckId);
                    if(check == null)
                    {
                        throw new UserFriendlyException("CHECK_MAIN中未找到索引");
                    }
                    //check.CheckStatus = CheckStatus.Complete;
                    // 判断历史记录中有无该年度盘点单号 没有则新建
                    CheckHis checkHis = (await _checkHisManager.GetHisAsync(check.CheckCode)).FirstOrDefault();
                    int checkHisId = 0;
                    if(checkHis == null)
                    {
                        checkHisId = await CreateCheckHis(check);
                    }
                    else
                    {
                        checkHisId = checkHis.Id;
                    }
                    foreach(CheckDetail ck in checkDetail)
                    {
                        //盘点子表加入历史表
                        bResult = await CreateCheckDetailHis(checkHisId, ck, flag, remark, actualPlateCode);
                        if (!bResult)
                        {
                            return bResult;
                        }
                        //删除盘点子表
                        await _checkDetailRepository.DeleteAsync(ck.Id);
                    }

                    // DeleteAsync 的删除状态尚未写入数据库时，紧随其后的查询仍会读取到旧明细，
                    // 导致最后一个库位已完成但主盘点计划无法从 Executing 收口为 Complete。
                    // 这里仍处于 CompleteCheckCellAsync 的同一工作单元内，刷写失败会由事务统一回滚。
                    await CurrentUnitOfWork.SaveChangesAsync();

                    await CompleteCheckIfNoActiveDetailsAsync(check.Id);
                }
                return bResult;
            }
            catch(Exception ex)
            {
                throw new UserFriendlyException(ex.ToString());
            }
        }

        /// <summary>
        /// 在所有盘点明细均已落入历史后，统一收口盘点主表和盘点历史状态。
        /// 该方法可被 WCS 回调和定时轮询重复调用，已完成或仍有明细时均不会重复写入。
        /// </summary>
        [UnitOfWork]
        public virtual async Task<bool> CompleteCheckIfNoActiveDetailsAsync(int checkId)
        {
            Check check = await _checkManagement.GetCheck(checkId);
            if (check == null || check.CheckStatus != CheckStatus.Executing)
                return false;

            List<CheckDetail> checkDetails = await _checkDetailManager.GetCheckDetail(checkId);
            if (checkDetails.Count != 0)
                return false;

            CheckHis checkHis = (await _checkHisManager.GetHisAsync(check.CheckCode)).FirstOrDefault();
            if (checkHis == null)
            {
                int checkHisId = await CreateCheckHis(check);
                checkHis = await _checkHisManager.GetHisByIdAsync(checkHisId);
            }

            check.CheckStatus = CheckStatus.Complete;
            check.IsDeleted = true;
            await _checkManagement.UpdateAsync(check, true);

            if (checkHis != null)
            {
                checkHis.FinishTime = DateTime.Now.ToString();
                checkHis.CheckStatus = CheckStatus.Complete.ToString();
                await _checkHisManager.UpdateAsync(checkHis);
            }

            return true;
        }

        //创建盘点任务历史记录
        public async Task<int> CreateCheckHis(Check check)
        {
            try
            {
                CheckHisDto checkHisDto = new();
                checkHisDto.CheckCode = check.CheckCode;
                checkHisDto.CheckStatus = check.CheckStatus.ToString();
                checkHisDto.CheckType = check.CheckType.ToString();
                checkHisDto.CreateTime = check.CreateTime;
                checkHisDto.BeginTime = check.BeginTime;
                checkHisDto.FinishTime = check.FinishTime;
                checkHisDto.MaterialCode = check.MaterialCode;
                checkHisDto.BatchNo = check.BatchNo;
                checkHisDto.AreaCode = check.AreaCode;
                checkHisDto.Supplier = check.Supplier;
                var entity = base.ObjectMapper.Map<CheckHisDto, CheckHis>(checkHisDto);
                var checkHis = await _checkHisManager.CreateAsync(entity);
                if (checkHis.Id <= 0)
                {
                    throw new UserFriendlyException("盘点历史主记录创建失败，未获取有效历史编号");
                }
                return checkHis.Id;
            }
            catch (Exception ex)
            {
                throw new UserFriendlyException(ex.ToString());
            }
        }

        //创建盘点明细历史记录
        public async Task<bool> CreateCheckDetailHis(
            int checkHisId,
            CheckDetail checkDetail,
            int flag,
            string remark,
            string actualPlateCode)
        {
            bool bResult = true;
            try
            {
                CheckDetailHisDto checkDetailHisDto = new()
                {
                    CheckId = checkHisId,
                    TaskId = checkDetail.ManageId,
                    Remark = checkDetail.Remark,
                    StockBarcode = checkDetail.StockBarcode,
                    CellName = checkDetail.CellName,
                    GoodsId = checkDetail.GoodsId,
                    Supplier = checkDetail.Supplier,
                    Account = checkDetail.Account,
                    RealAmount_1 = checkDetail.RealAmount_1,
                    RealAmount_2 = checkDetail.RealAmount_2,
                    ProfitLossAmount = checkDetail.ProfitLossAmount,
                    Checker = checkDetail.Checker,
                    BeginTime = checkDetail.BeginTime,
                    FinishTime = DateTime.Now.ToString(),
                    // StockBarcode 保存 WMS 冻结的账面条码，BoxBarcode 保存 WCS/PLC 现场实扫条码。
                    // 两个值同时保留，便于查询盘点时的账实差异，无需人工确认。
                    BoxBarcode = actualPlateCode ?? string.Empty
                };
                checkDetailHisDto.Remark = remark;
                checkDetailHisDto.Checker = "system";
                //盘点一致
                if (flag == 2)
                {
                    checkDetailHisDto.RealAmount_1 = checkDetail.Account;
                    checkDetailHisDto.ProfitLossAmount = 0;
                }
                //盘亏
                else if (flag == 3)
                {
                    checkDetailHisDto.RealAmount_1 = 0;
                    checkDetailHisDto.ProfitLossAmount = 1;
                }
                //空库位 盘盈
                else if (flag == 4)
                {
                    checkDetailHisDto.RealAmount_1 = 1;
                    checkDetailHisDto.ProfitLossAmount = -1;
                }
                //错位：账面和现场都有档案盒，但实际条码与账面条码不一致。
                else if (flag == 5)
                {
                    checkDetailHisDto.RealAmount_1 = 1;
                    checkDetailHisDto.ProfitLossAmount = 0;
                    checkDetailHisDto.Remark = remark;
                }
                //扫描或设备异常：保留账面快照，不自动形成库存调整数量。
                else if (flag == 6)
                {
                    checkDetailHisDto.RealAmount_1 = 0;
                    checkDetailHisDto.ProfitLossAmount = 0;
                    checkDetailHisDto.Remark = remark;
                }
                else
                {
                    checkDetailHisDto.Remark = "任务被强制完成，反馈信息不规范";
                }
                var entity = base.ObjectMapper.Map<CheckDetailHisDto, CheckDetailHis>(checkDetailHisDto);
                var checkdetailHis = await _checkDetailHisManager.CreateAsync(entity);
                
                return bResult;
            }
            catch (Exception ex)
            {
                throw new UserFriendlyException(ex.ToString());
            }
        }

        public async Task<PagedResultDto<CheckDto>> GetPagingListAsync(PagingCheckListInput input)
        {

            var result = new PagedResultDto<CheckDto>();
            var totalCount = await _checkRepository.GetPagingCountAsync(input.Filter);
            result.TotalCount = totalCount;
            if (totalCount <= 0) return result;

            var entities = await _checkRepository.GetPagingListAsync(input.Filter, input.PageSize,
                input.SkipCount, false);
            result.Items = ObjectMapper.Map<List<Check>, List<CheckDto>>(entities);

            return result;
        }

        public async Task<PagedResultDto<CheckDetailDto>> GetPagingDetailListAsync(
PagingCheckDetailInput input)
        {
            //Get the IQueryable<Book> from the repository
            var queryable = await _checkDetailRepository.GetQueryableAsync();

            //Prepare a query to join books and authors
            var query = from checkDetail in queryable
                        //join goods in await _goodsRepository.GetQueryableAsync() on checkDetail.GoodsId equals goods.Id
                        //join taskHis in await _checkDetailRepository.GetQueryableAsync() on taskHisDetail.CheckId equals taskHis.Id
                        where checkDetail.CheckId == input.CheckId & checkDetail.StockBarcode.Contains(input.StockBarcode.IsNullOrEmpty() ? "" : input.StockBarcode.Trim())
                        select new { checkDetail};

            var totalCount = await AsyncExecuter.CountAsync(query);
            var pageSize = input.PageSize > 0 ? input.PageSize : 10;
            var pageIndex = input.PageIndex > 0 ? input.PageIndex : 1;
            var skipCount = (pageIndex - 1) * pageSize;

            var queryResult = await AsyncExecuter.ToListAsync(query
                .OrderBy(f => f.checkDetail.Id)
                .Skip(skipCount)
                .Take(pageSize));

            //Convert the query result to a list of BookDto objects
            var checkDetailDtos = queryResult.Select(x =>
            {
                var checkDetailDtos = ObjectMapper.Map<CheckDetail, CheckDetailDto>(x.checkDetail);
                //checkDetailDtos.StockBarcode = x.taskHis.StockBarcode;
                //checkDetailDtos.GoodsCode = x.goods.GoodsCode;
                //checkDetailDtos.GoodsName = x.goods.GoodsName;
                return checkDetailDtos;
            }).ToList();

            return new PagedResultDto<CheckDetailDto>(
                totalCount,
                checkDetailDtos
            );
        }

        /// <summary>
        /// 兼容旧调用方的结束入口；执行结果收齐后即可结束，无需审核盘点明细。
        /// </summary>
        /// <param name="checkCode">要结束的盘点计划编号。</param>
        /// <returns>结束成功时返回 true。</returns>
        [UnitOfWork]
        public async Task<bool> CheckComplete(string checkCode)
        {
            CheckHis checkHis = (await _checkHisManager.GetHisAsync(checkCode)).FirstOrDefault();
            if (checkHis == null)
            {
                throw new UserFriendlyException("盘点计划结果不存在");
            }
            if(checkHis.CheckStatus == CheckStatus.Finish.ToString())
            {
                throw new UserFriendlyException("盘点计划已结束，不需要重复完成");
            }
            //获取盘点任务
            List<StockTask> stockTasks = await _stockTaskManager.GetCheckList();
            if (stockTasks.Count > 0)
            {
                throw new UserFriendlyException("盘点任务还未执行完毕，不能完成盘点计划");
            }
            checkHis.CheckStatus = CheckStatus.Finish.ToString();
            await _checkHisManager.UpdateAsync(checkHis);
            //完成后删除盘点任务
            //await _checkManagement.DeleteByCheckCodeAsync(checkCode);
            return true;
        }
        //盘点历史结果盘亏确认
        public async Task<bool> InventoryLossConfirm(IdIntInput input)
        {
            CheckDetailHis checkDetailHis = await _checkDetailHisManager.GetById(input.Id);
            if (checkDetailHis.VerifyFlag == 1)
            {
                throw new UserFriendlyException("该条盘点记录已确认，不需要重复确认");
            }
            MaterialBox materialBox = await _materialBoxManager.GetArchiveBoxByBoxName(checkDetailHis.StockBarcode);
            if(materialBox == null)
            {
                throw new UserFriendlyException("档案盒不存在，无法进行盘亏处理");
            }
            if (materialBox.Id > 0)
            {
                throw new UserFriendlyException("需先处理错误库位库存，才能进行盘亏确认");
            }

            checkDetailHis.VerifyUser = _currentUser.UserName;
            checkDetailHis.VerifyAmount = 0;
            checkDetailHis.VerifyFinishTime = DateTime.Now.ToString();
            checkDetailHis.VerifyFlag = 1;
            await _checkDetailHisManager.UpdateAsync(checkDetailHis);
            return true;
        }
        //盘点历史结果账实一致确认
        public async Task<bool> InventoryConfirm(IdIntInput input)
        {
            CheckDetailHis checkDetailHis = await _checkDetailHisManager.GetById(input.Id);
            if(checkDetailHis.VerifyFlag == 1)
            {
                throw new UserFriendlyException("该条盘点记录已确认，不需要重复确认");
            }
            checkDetailHis.VerifyUser = _currentUser.UserName;
            checkDetailHis.VerifyAmount = 1;
            checkDetailHis.VerifyFinishTime = DateTime.Now.ToString();
            checkDetailHis.VerifyFlag = 1;
            await _checkDetailHisManager.UpdateAsync(checkDetailHis);
            return true;
        }
        //盘点历史结果盘盈确认
        public async Task<bool> InventorySurplusConfirm(IdIntInput input)
        {
            CheckDetailHis checkDetailHis = await _checkDetailHisManager.GetById(input.Id);
            if (checkDetailHis.VerifyFlag == 1)
            {
                throw new UserFriendlyException("该条盘点记录已确认，不需要重复确认");
            }
            if (checkDetailHis.ProfitLossAmount >= 0)
            {
                throw new UserFriendlyException("该条盘点记录不是盘盈结果，无法进行盘盈确认");
            }

            checkDetailHis.VerifyUser = _currentUser.UserName;
            checkDetailHis.VerifyAmount = 1;
            checkDetailHis.VerifyFinishTime = DateTime.Now.ToString();
            checkDetailHis.VerifyFlag = 1;
            await _checkDetailHisManager.UpdateAsync(checkDetailHis);
            return true;
        }
        //盘盈入库
        [UnitOfWork]
        public async Task CreateSurplusIn(string ArBoxRfid, string cellName)
        {
            //step1 获取是否存在库位终
            var archiveBox = await _materialBoxManager.GetMaterialBoxByRfidCode(ArBoxRfid);
            if(archiveBox == null)
            {
                throw new UserFriendlyException("档案盒不存在，无法执行盘盈入库：");
            }
            if (archiveBox.CellId != 0)
            {
                var cellnameE = await _cellManager.GetByIdAsync(archiveBox.CellId);
                if (cellnameE.CellName != cellName)
                {
                    throw new UserFriendlyException("无法执行操作，档案盒已存在于库位：" + cellnameE);
                }
            }


            //step2 入库库存处理
            //库位解锁以及库位状态的变更   盘点时不变更库位状态
            var currentCell = await _cellManager.GetByNameAsync(cellName);
            //设置库位状态
            var startCell = await _cellManager.SetAsStockInAsync(currentCell.Id);

            //step3 库存处理
            //更新档案盒的库位
            await _materialBoxManager.UpdateStockCellAsync(ArBoxRfid, currentCell.Id);
            //List<StorageList> storageLists = _storageListRepository.GetAllList(a => a.StorageId == stg.Id);
            //foreach (var storageList in storageLists)
            //{
            //    GoodsMain goodsMain = _goodsMainRepository.Get(storageList.GoodsId);
            //    goodsMain.GoodsFlag = Enums.Achive_STATUS.StockIn.ToString();
            //    _goodsMainRepository.Update(goodsMain);
            //}

            //step4 创建历史记录
            StockTaskDto taskhis = new StockTaskDto()
            {
                StartCellCode = null,
                EndCellCode = cellName,
                TaskTypeCode = TaskType.SurplusIn,
                TaskStatus = TaskStatus.Complete,
                //ManageOperator = _currentUser.UserName,
                //ManageCreateTime = DateTime.Now.ToString(),//增加创建时间
                //ManageBeginTime = DateTime.Now.ToString(),
                //ManageEndTime = DateTime.Now.ToString(),
                MaterialBoxBarcode = ArBoxRfid,
            };
            var entiety = base.ObjectMapper.Map<StockTaskDto, StockTask>(taskhis);
            var stockhis =await _taskHisManager.CreateAsync(entiety, entiety.Details);

            await CurrentUnitOfWork.SaveChangesAsync();

        }
        //盘亏出库
        [UnitOfWork]
        public async Task CreateLossOut(string ArBoxRfid, string cellName)
        {
            //step1 获取是否存在库位终
            var stg = await _materialBoxManager.GetMaterialBoxByRfidCode(ArBoxRfid);
            if (stg.CellId != 0)
            {
                var cellnameE =await _cellManager.GetByIdAsync(stg.CellId);
                if (cellnameE.CellName != cellName)
                {
                    throw new UserFriendlyException("无法执行操作，档案盒已存在于库位：" + cellnameE);
                }
            }


            //step2 入库库存处理
            //库位解锁以及库位状态的变更   盘点时不变更库位状态
            var currentCell = await _cellManager.GetByNameAsync(cellName);
            //设置库位状态
            var startCell = await _cellManager.SetAsStockOutAsync(currentCell.Id);
            

            //step3 库存处理
            //更新档案盒的库位
            await _materialBoxManager.UpdateStockOutCellAsync(ArBoxRfid);

            //List<StorageList> storageLists = _storageListRepository.GetAllList(a => a.StorageId == stg.Id);
            //foreach (var storageList in storageLists)
            //{
            //    GoodsMain goodsMain = _goodsMainRepository.Get(storageList.GoodsId);
            //    goodsMain.GoodsFlag = Enums.Achive_STATUS.StockOut.ToString();
            //    _goodsMainRepository.Update(goodsMain);
            //}

            //step4 创建历史记录
            StockTaskDto taskhis = new StockTaskDto()
            {
                StartCellCode = null,
                EndCellCode = null,
                TaskTypeCode = TaskType.SurplusIn,
                TaskStatus = TaskStatus.Complete,
                //ManageOperator = _currentUser.UserName,
                //CreationTime = DateTime.Now.ToString(),//增加创建时间
                //ManageBeginTime = DateTime.Now.ToString(),
                //ManageEndTime = DateTime.Now.ToString(),
                MaterialBoxBarcode = ArBoxRfid,
            };
            var entity = base.ObjectMapper.Map<StockTaskDto, StockTask>(taskhis);
            var stockhis = await _taskHisManager.CreateAsync(entity, null);
  

            await CurrentUnitOfWork.SaveChangesAsync();
            

        }

        [AllowAnonymous]
        public virtual async Task DeleteAsync(IdIntInput input)
        {
            await _checkManagement.DeleteByIdAsync(input.Id);
            //await _stockTaskRepository.DeleteAsync(input.Id);
        }
        public async Task UpdateRealAmountAsync(UpdateCheckDetailDto input)
        {
            await _checkManagement.UpdateRealAmountAsync(input.Id,input.RealAmount_1, _currentUser.UserName);
        }
    }
}
