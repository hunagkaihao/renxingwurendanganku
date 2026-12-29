using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Lion.AbpPro.Extension.Customs.Dtos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Volo.Abp;
using Volo.Abp.Authorization;
using Volo.Abp.Data;
using Volo.Abp.MultiTenancy;
using Volo.Abp.SettingManagement;
using Volo.Abp.Settings;
using Volo.Abp.Uow;
using WarehouseManagement.Cells;
using WarehouseManagement.Checks.Aggregates;
using WarehouseManagement.Checks.Dto;
using WarehouseManagement.Settings;
using WarehouseManagement.StockTasks;
using WarehouseManagement.StockTasks.Aggregates;
using WarehouseManagement.WcsTasks;
using WarehouseManagement.WcsTasks.Dto;
using Check = WarehouseManagement.Checks.Aggregates.Check;
using TaskStatus = WarehouseManagement.StockTasks.TaskStatus;

namespace WarehouseManagement.Checks;

public partial class CheckAppService : IInventoryRuleAppService
{
    /// <summary>将盘点关键操作和状态变更写入 WMS 作业日志。</summary>
    private static Serilog.ILogger InventoryJobLog => WarehouseJobLog.For<CheckAppService>();

    /// <summary>持久化的盘库规则，关停代次用于阻止快速重新开启后续跑旧任务。</summary>
    private sealed class InventoryRule : InventoryRuleDto
    {
        /// <summary>每次由开启切换为关闭时更新。</summary>
        public string StopGeneration { get; set; } = "initial";

        /// <summary>日期、时间或盘点列改变时递增。零代表升级前的规则和月度计划编号。</summary>
        public long ScheduleRevision { get; set; }
    }

    /// <summary>读取已保存的规则与可选物理列，仅供管理员使用。</summary>
    public virtual async Task<InventoryRuleViewDto> GetInventoryRuleAsync()
    {
        EnsureInventoryRuleAdmin();
        using var host = CurrentTenant.Change(null);
        var rule = await ReadInventoryRuleAsync();
        return await BuildRuleViewAsync(rule);
    }

    /// <summary>保存全库规则，关闭时记录停止代次并保留已下发的当前库位。</summary>
    [UnitOfWork(IsDisabled = true)]
    public virtual async Task<InventoryRuleViewDto> SaveInventoryRuleAsync(InventoryRuleDto input)
    {
        EnsureInventoryRuleAdmin();
        using var host = CurrentTenant.Change(null);
        using var gate = AcquireInventoryLock();
        using var uow = UnitOfWorkManager.Begin(requiresNew: true, isTransactional: true);
        var rule = await ReadInventoryRuleAsync();
        var available = await GetAvailableColumnsAsync();
        var columns = input.Columns.Distinct().OrderBy(column => column).ToArray();
        // 保留已存但刚从仓库资料移除的选项，便于管理员先关闭总开关再修正规则。
        if (columns.Except(available).Except(rule.Columns).Any())
            throw new UserFriendlyException("请选择仓库中存在的物理列");

        if (rule.Enabled && !input.Enabled)
            rule.StopGeneration = Guid.NewGuid().ToString("N");
        if (rule.DayOfMonth != input.DayOfMonth || rule.TimeOfDay != input.TimeOfDay ||
            !columns.SequenceEqual(rule.Columns.Distinct().OrderBy(column => column)))
            rule.ScheduleRevision = checked(rule.ScheduleRevision + 1);
        rule.Enabled = input.Enabled;
        rule.DayOfMonth = input.DayOfMonth;
        rule.TimeOfDay = input.TimeOfDay;
        rule.Columns = columns;
        await LazyServiceProvider.LazyGetRequiredService<ISettingManager>()
            .SetGlobalAsync(WarehouseManagementSettings.InventoryRule, JsonSerializer.Serialize(rule));
        await uow.CompleteAsync();
        InventoryJobLog.Information("盘点规则已保存 | 操作人={UserName} 开启={Enabled} 每月日期={DayOfMonth} 时间={TimeOfDay} 列={Columns} 规则版本={Revision}",
            _currentUser?.UserName, rule.Enabled, rule.DayOfMonth, rule.TimeOfDay, columns.Length == 0 ? "全部" : string.Join(",", columns),
            rule.ScheduleRevision);
        return new InventoryRuleViewDto
        {
            Enabled = rule.Enabled, DayOfMonth = rule.DayOfMonth, TimeOfDay = rule.TimeOfDay,
            Columns = rule.Columns, AvailableColumns = available
        };
    }

    /// <summary>使用与一体机会话一致的 ABP 角色声明保护规则查询和保存。</summary>
    private void EnsureInventoryRuleAdmin()
    {
        if (!_currentUser.IsAuthenticated || !_currentUser.IsInRole("admin"))
            throw new AbpAuthorizationException("请使用管理员账号登录后设置盘库规则。");
    }

    /// <summary>将手工盘点计划加入逐库位队列。仅在总开关开启且仓库没有执行任务时受理。</summary>
    [AllowAnonymous]
    [UnitOfWork(IsDisabled = true)]
    public virtual async Task<CheckExecuteResultDto> SetAsExecutingAsync(IdIntInput input)
    {
        using var gate = AcquireInventoryLock();
        using var uow = UnitOfWorkManager.Begin(requiresNew: true, isTransactional: true);
        var rule = await ReadInventoryRuleAsync();
        if (!rule.Enabled)
            throw new UserFriendlyException("盘点总开关已关闭");
        if (!_wcsApiManager.WCSSimulation && !_wcsApiManager.WCSEnable)
            throw new UserFriendlyException("WCS 未启用，暂不能执行盘点");
        using (LazyServiceProvider.LazyGetRequiredService<IDataFilter>().Disable<IMultiTenant>())
        {
            if (await _stockTaskManager.ExistInOutManage() || (await _checkManagement.GetExcetingCheck()).Count != 0)
                throw new UserFriendlyException("仓库存在活动任务，暂不能执行盘点");
        }

        var check = await _checkRepository.FindByIdAsync(input.Id);
        if (check == null || check.CheckStatus != CheckStatus.Waiting)
            throw new UserFriendlyException("只有等待执行的盘点计划可以下达");

        var area = check.CheckType switch
        {
            CheckType.AnnualCheck => "0-0-0-0-0",
            CheckType.AreaCodeAuto => check.AreaCode,
            _ => throw new UserFriendlyException($"盘点类型 {check.CheckType} 暂未实现自动下发")
        };
        check.HomeAtPlanEnd = true;
        int queued = await QueueInventoryAsync(check, await _cellManager.GetCellsByAreaCode(area), rule.StopGeneration);
        await uow.CompleteAsync();
        InventoryJobLog.Information("手动盘点计划已下达 | 操作人={UserName} 计划={CheckCode} 计划ID={CheckId} 区域={AreaCode} 库位数={CellCount}",
            _currentUser?.UserName, check.CheckCode, check.Id, area, queued);
        return new CheckExecuteResultDto
        {
            Success = true,
            Message = "盘点计划已加入逐库位队列",
            CheckId = check.Id,
            CheckCode = check.CheckCode,
            BatchNo = check.BatchNo
        };
    }

    /// <summary>WMS 轮询入口。创建到期计划、收取当前位结果或下发下一位，每轮只推进一个阶段。</summary>
    [RemoteService(false)]
    [UnitOfWork(IsDisabled = true)]
    public virtual async Task ProcessInventoryAsync()
    {
        using var host = CurrentTenant.Change(null);
        using var gate = GetInventoryLock().TryAcquire(TimeSpan.FromMilliseconds(250));
        if (gate == null)
            return;

        var rule = await ReadInventoryRuleAsync();
        using var uow = UnitOfWorkManager.Begin(requiresNew: true, isTransactional: true);
        List<Check> executing;
        using (LazyServiceProvider.LazyGetRequiredService<IDataFilter>().Disable<IMultiTenant>())
            executing = await _checkManagement.GetExcetingCheck();
        var check = executing.FirstOrDefault(plan => plan.StopGeneration != null);
        if (check == null)
        {
            if (executing.Count == 0 && rule.Enabled && (_wcsApiManager.WCSSimulation || _wcsApiManager.WCSEnable))
                await ScheduleMonthlyInventoryAsync(rule, uow);
            await uow.CompleteAsync();
            return;
        }

        using var tenant = CurrentTenant.Change(check.TenantId);
        var stocks = (await _stockTaskManager.GetCheckList(check.Id))
            .OrderBy(stock => stock.Id).ToList();
        var current = stocks.FirstOrDefault(stock => stock.TaskStatus == TaskStatus.Executing);
        var pending = stocks.Where(stock => stock.TaskStatus == TaskStatus.WaitingExecute).ToList();
        bool stopping = check.CancellationRequested || !rule.Enabled || check.StopGeneration != rule.StopGeneration;
        if (current != null)
        {
            await ProcessCurrentInventoryCellAsync(check, current, pending, stopping, uow);
            return;
        }

        if (pending.Count == 0 || stopping)
        {
            if (stopping && check.LastUnhomedScanOrderCode != null)
            {
                if (!await _wcsApiManager.EnsureInventoryHomeAsync(check.LastUnhomedScanOrderCode))
                {
                    await uow.CompleteAsync();
                    return;
                }
                check.LastUnhomedScanOrderCode = null;
            }

            await FinishInventoryAsync(check, pending, uow);
            await uow.CompleteAsync();
            return;
        }

        if (!_wcsApiManager.WCSSimulation && !_wcsApiManager.WCSEnable)
        {
            await uow.CompleteAsync();
            return;
        }

        current = pending[0];
        current.TaskStatus = TaskStatus.Executing;
        current.TaskBeginTime = DateTime.Now.ToString();
        await _stockTaskManager.UpdateAsync(current);
        // 先持久化当前位。进程崩溃或通信超时时，下一轮仍可按固定编号查询同一个订单。
        await uow.CompleteAsync();
        await DispatchInventoryCellAsync(current, GetInventoryScanHomeFlag(check, current, pending.Skip(1)));
    }

    /// <summary>按单库位订单查询现场结果，只在确认结果后结束该库位。</summary>
    private async Task ProcessCurrentInventoryCellAsync(Check check, StockTask current,
        List<StockTask> pending, bool stopping, IUnitOfWork uow)
    {
        string orderCode = InventoryCellOrderCode(current.Id);
        bool? returnHomeAfterScan = GetInventoryScanHomeFlag(check, current, pending);
        WcsTaskStatus? cancellationStatus = check.CancellationRequested
            ? await GetInventoryOrderStatusAsync(current)
            : null;
        if (check.CancellationRequested && !IsInventoryOrderEnded(cancellationStatus))
        {
            await uow.CompleteAsync();
            return;
        }

        if (cancellationStatus is WcsTaskStatus.Canceled or WcsTaskStatus.ForceCompleted)
        {
            if (await _wcsApiManager.EnsureInventoryHomeAsync(orderCode))
                await FinishInventoryAsync(check, pending.Append(current).ToList(), uow);
            await uow.CompleteAsync();
            return;
        }

        var response = await _wcsApiManager.CheckOrderResult(new CheckOrderResultDto
        {
            QueryCode = orderCode,
            OrderCode = orderCode,
            CellCode = current.EndCellCode,
            SimulationExpectedPlateCode = current.MaterialBoxBarcode
        });
        var actual = response?.Cells?.FirstOrDefault(cell => cell.OrderCode == orderCode &&
            _wcsApiManager.ResolveWcsStockCell(cell.CellCode).Code ==
                _wcsApiManager.ResolveWcsStockCell(current.EndCellCode).Code);
        if (actual != null)
        {
            var result = CompareCheckResult(current.MaterialBoxBarcode, actual);
            if (result.CanComplete && (cancellationStatus == WcsTaskStatus.Completed || _wcsApiManager.WCSSimulation ||
                (await _wcsApiManager.State(new StockOrderCreateDto { OrderCode = orderCode }))?.Status ==
                    WcsTasks.WcsTaskStatus.Completed))
            {
                bool needsHome = returnHomeAfterScan == false;
                if (needsHome && stopping && !await _wcsApiManager.EnsureInventoryHomeAsync(orderCode))
                {
                    await uow.CompleteAsync();
                    return;
                }

                await CompleteCheckCellAsync(current.Id, result.Flag, result.Remark,
                    actual.Status == WcsTasks.WcsCheckCellStatus.Scanned ? actual.PlateCode : string.Empty);
                if (returnHomeAfterScan.HasValue)
                {
                    check.LastUnhomedScanOrderCode = needsHome && !stopping ? orderCode : null;
                    await _checkManagement.UpdateAsync(check, true);
                }

                await uow.CompleteAsync();
                InventoryJobLog.Information("盘点库位结果已归档 | 计划={CheckCode} 任务={TaskId} 订单={OrderCode} 库位={CellCode} 结果={Result} 说明={Remark}",
                    check.CheckCode, current.Id, orderCode, current.EndCellCode, actual.Status, result.Remark);
                return;
            }
        }

        // 正常结束的 WCS 订单也可能没有可归档的扫描结果。取消时仅释放库位，不登记盘点结论。
        if (cancellationStatus == WcsTaskStatus.Completed &&
            (returnHomeAfterScan != false || await _wcsApiManager.EnsureInventoryHomeAsync(orderCode)))
            await FinishInventoryAsync(check, pending.Append(current).ToList(), uow);

        await uow.CompleteAsync();

        if (actual == null && !stopping && string.IsNullOrEmpty(current.TaskRemark))
            await DispatchInventoryCellAsync(current, returnHomeAfterScan);
    }

    /// <summary>查询当前库位对应订单的状态，仅采信同一订单号的 WCS 回复。</summary>
    private async Task<WcsTaskStatus?> GetInventoryOrderStatusAsync(StockTask stock)
    {
        if (_wcsApiManager.WCSSimulation)
            return WcsTaskStatus.Completed;

        string orderCode = InventoryCellOrderCode(stock.Id);
        var state = await _wcsApiManager.State(new StockOrderCreateDto { OrderCode = orderCode });
        return state?.OrderCode == orderCode ? state.Status : null;
    }

    /// <summary>判断 WCS 是否已经将该盘点订单置为终态。</summary>
    private static bool IsInventoryOrderEnded(WcsTaskStatus? status) =>
        status is WcsTaskStatus.Completed or WcsTaskStatus.Canceled or WcsTaskStatus.ForceCompleted;

    /// <summary>手动计划最后一位回零；月度计划在第 13、25 列左面的最后一个计划库位回零。</summary>
    private bool? GetInventoryScanHomeFlag(Check check, StockTask current, IEnumerable<StockTask> pending)
    {
        if (check.HomeAtPlanEnd)
            return !pending.Any();

        if (!check.HomeAtMonthlyBoundaries)
            return null;

        var face = GetInventoryCellFace(current);
        return face is (13 or 25, 1) && !pending.Any(stock => GetInventoryCellFace(stock) == face);
    }

    /// <summary>取得盘点库位对应的物理列号和面号。</summary>
    private (ushort Column, ushort Face) GetInventoryCellFace(StockTask stock)
    {
        return Cell.TryParsePhysicalCellCode(_wcsApiManager.ResolveWcsStockCell(stock.EndCellCode).Code,
            out var coordinates) ? (coordinates[0], coordinates[1]) : default;
    }

    /// <summary>用相同起止坐标发送单库位指令，并记录 WCS 已受理的回执。</summary>
    private async Task DispatchInventoryCellAsync(StockTask stock, bool? returnHomeAfterScan)
    {
        string code = InventoryCellOrderCode(stock.Id);
        var response = await _wcsApiManager.CheckOrderCreate(new CheckOrderCreateDto
        {
            QueryCode = code,
            Priority = 1,
            Orders = new List<OrderDto>
            {
                new() { OrderCode = code, CellCode = stock.EndCellCode, ReturnHomeAfterScan = returnHomeAfterScan }
            }
        });
        using var uow = UnitOfWorkManager.Begin(requiresNew: true, isTransactional: true);
        var current = await _stockTaskManager.FindByIdAsync(stock.Id);
        if (response?.Success == true)
        {
            current.TaskRemark = code;
            await _stockTaskManager.UpdateAsync(current);
        }
        else
        {
            InventoryJobLog.Warning("WCS 未确认盘点库位 | 计划ID={CheckId} 任务={TaskId} 订单={OrderCode} 库位={CellCode} 原因={Reason}",
                stock.PlanId, stock.Id, code, stock.EndCellCode, response?.Message);
        }
        await uow.CompleteAsync();
        if (response?.Success == true)
            InventoryJobLog.Information("WCS 已受理盘点库位 | 计划ID={CheckId} 任务={TaskId} 订单={OrderCode} 库位={CellCode} 扫描后回零={ReturnHome}",
                stock.PlanId, stock.Id, code, stock.EndCellCode, returnHomeAfterScan);
    }

    /// <summary>每月每版规则只自动创建一次，历史版本的计划不阻塞新规则。</summary>
    private async Task ScheduleMonthlyInventoryAsync(InventoryRule rule, IUnitOfWork uow)
    {
        var now = new DateTimeOffset(Clock.Now).ToOffset(TimeSpan.FromHours(8));
        if (!IsInventoryDue(now, rule))
            return;

        var dataFilter = LazyServiceProvider.LazyGetRequiredService<IDataFilter>();
        using (dataFilter.Disable<IMultiTenant>())
        {
            if (await _stockTaskManager.ExistInOutManage())
                return;
        }

        string code = "MONTHLY-" + now.ToString("yyyyMM", CultureInfo.InvariantCulture);
        if (rule.ScheduleRevision > 0)
            code += "-R" + rule.ScheduleRevision.ToString(CultureInfo.InvariantCulture);
        using (dataFilter.Disable<ISoftDelete>())
        {
            if (await _checkRepository.FindByCheckCodeAsync(code, includeDetails: false) != null)
                return;
        }

        // 已持有共享调度锁。即使盘点轮询先拿到锁，也先为符合条件的超期出库建单。
        if (await LazyServiceProvider.LazyGetRequiredService<StockTaskAppService>()
                .TryDispatchExpiredStockOutUnderLockAsync())
            return;

        var cells = await _cellManager.GetCellsByAreaCode("0-0-0-0-0");
        if (rule.Columns.Length > 0)
            cells = cells.Where(cell => TryGetPhysicalCell(cell, out var coordinates) &&
                rule.Columns.Contains(coordinates[0])).ToList();
        if (cells.Count == 0)
            throw new UserFriendlyException("月度盘点范围内没有可执行的库位");

        var check = await _checkManagement.CreateByAreaCodeAsync(new Check(
            rule.Columns.Length == 0 ? "0-0-0-0-0" : string.Join(",", rule.Columns))
        {
            CheckCode = code,
            CheckType = CheckType.CircleCheck,
            HomeAtMonthlyBoundaries = true,
            AccuracyFlag = 1
        });
        int queued = await QueueInventoryAsync(check, cells, rule.StopGeneration);
        uow.OnCompleted(() =>
        {
            InventoryJobLog.Information("月度盘点计划已自动下达 | 计划={CheckCode} 计划ID={CheckId} 区域={AreaCode} 库位数={CellCount}",
                check.CheckCode, check.Id, check.AreaCode, queued);
            return Task.CompletedTask;
        });
    }

    /// <summary>北京时间到达当月计划日期和时刻后，当天可创建盘点计划。</summary>
    internal static bool IsInventoryDue(DateTimeOffset now, InventoryRuleDto rule)
    {
        int day = Math.Min(rule.DayOfMonth, DateTime.DaysInMonth(now.Year, now.Month));
        return now.Day == day &&
            now.TimeOfDay >= TimeSpan.ParseExact(rule.TimeOfDay, @"hh\:mm", CultureInfo.InvariantCulture);
    }

    /// <summary>建立待扫描明细并返回实际入队的库位数。</summary>
    private async Task<int> QueueInventoryAsync(Check check, IEnumerable<Cell> cells, string stopGeneration)
    {
        var ordered = cells.Where(cell => cell.RunStatus != CellRunStatus.Disable).Select(cell =>
        {
            string code = _wcsApiManager.ResolveWcsStockCellForDispatch(cell.CellCode).Code;
            Cell.TryParsePhysicalCellCode(code, out var position);
            return (Cell: cell, Code: code, Position: position);
        }).OrderBy(cell => cell.Position[0]).ThenBy(cell => cell.Position[1])
            .ThenBy(cell => cell.Position[2]).ThenBy(cell => cell.Position[3])
            .ThenBy(cell => cell.Position[4]).ToList();
        if (ordered.Count == 0)
            throw new UserFriendlyException("盘点范围内没有可执行的库位");
        if (ordered.Any(cell => cell.Cell.RunStatus != CellRunStatus.Enable))
            throw new UserFriendlyException("盘点范围内存在占用中的库位");
        if (ordered.Select(cell => cell.Code).Distinct(StringComparer.Ordinal).Count() != ordered.Count)
            throw new UserFriendlyException("盘点范围内存在重复物理库位，请核对库位资料");

        var plannedCells = ordered.Select(entry => entry.Cell).ToList();
        var boxes = await _materialBoxManager.GetInventoryBoxesByCellAsync(plannedCells.Select(cell => cell.Id).ToArray());
        var tasks = plannedCells.Select(cell => new StockTask(TaskType.HpAnnualCheck, check.Id, "Check",
            boxes.TryGetValue(cell.Id, out var box) ? box.MaterialBoxBarcode ?? string.Empty : string.Empty,
            cell.Id, cell.Id, cell.CellCode, cell.CellCode)).ToList();
        await _stockTaskManager.CreateQueuedCheckTasksAsync(tasks);
        if (tasks.Any(task => task.Id <= 0))
            throw new UserFriendlyException("盘点库位任务未取得编号，计划未能下达");

        var details = tasks.Select((task, index) => new CheckDetail(check.Id)
        {
            ManageId = task.Id,
            CellName = plannedCells[index].CellName,
            StockBarcode = string.IsNullOrEmpty(task.MaterialBoxBarcode) ? null : task.MaterialBoxBarcode,
            Account = string.IsNullOrEmpty(task.MaterialBoxBarcode) ? 0 : 1,
            BoxBarcode = string.Empty
        }).ToList();
        await _checkDetailRepository.InsertManyAsync(details);
        await _cellManager.SetInventoryCellsSelectedAsync(plannedCells);

        check.StopGeneration = stopGeneration;
        check.BatchNo = check.CheckCode;
        check.BeginTime = DateTime.Now.ToString();
        check.CheckStatus = CheckStatus.Executing;
        await _checkManagement.UpdateAsync(check, true);
        return ordered.Count;
    }

    /// <summary>取消未扫描库位并释放其运行锁，主计划和历史记录标记为停止或完成。</summary>
    private async Task FinishInventoryAsync(Check check, List<StockTask> pending, IUnitOfWork uow)
    {
        foreach (var stock in pending)
            await _stockTaskManager.SetAsCancelAsync(stock.Id);
        if (pending.Count > 0)
            await _checkDetailRepository.DeleteAsync(detail => detail.CheckId == check.Id);

        var history = (await _checkHisManager.GetHisAsync(check.CheckCode)).FirstOrDefault();
        history ??= await _checkHisManager.GetHisByIdAsync(await CreateCheckHis(check));
        check.CheckStatus = check.CancellationRequested || pending.Count > 0 ? CheckStatus.Stopped : CheckStatus.Complete;
        check.FinishTime = DateTime.Now.ToString();
        check.IsDeleted = true;
        history.CheckStatus = check.CheckStatus.ToString();
        history.FinishTime = check.FinishTime;
        await _checkHisManager.UpdateAsync(history);
        await _checkManagement.UpdateAsync(check, true);
        uow.OnCompleted(() =>
        {
            InventoryJobLog.Information("盘点计划已结案 | 计划={CheckCode} 计划ID={CheckId} 状态={Status} 取消库位数={CanceledCellCount}",
                check.CheckCode, check.Id, check.CheckStatus, pending.Count);
            return Task.CompletedTask;
        });
    }

    /// <summary>读取全局规则。规则只在 WMS 保存，页面刷新或服务重启后继续生效。</summary>
    private async Task<InventoryRule> ReadInventoryRuleAsync()
    {
        // 开关参与跨实例下发决策，直接读取已提交值，避免使用另一实例的旧缓存。
        var setting = await LazyServiceProvider.LazyGetRequiredService<ISettingRepository>()
            .FindAsync(WarehouseManagementSettings.InventoryRule, GlobalSettingValueProvider.ProviderName, null);
        return JsonSerializer.Deserialize<InventoryRule>(setting?.Value ?? "{}");
    }

    /// <summary>返回当前规则与从 WMS 库位资料读取的可选列。</summary>
    private async Task<InventoryRuleViewDto> BuildRuleViewAsync(InventoryRule rule) => new()
    {
        Enabled = rule.Enabled, DayOfMonth = rule.DayOfMonth, TimeOfDay = rule.TimeOfDay,
        Columns = rule.Columns, AvailableColumns = await GetAvailableColumnsAsync()
    };

    /// <summary>解析当前和历史编码对应的物理坐标，用于列筛选。</summary>
    private bool TryGetPhysicalCell(Cell cell, out ushort[] coordinates) =>
        Cell.TryParsePhysicalCellCode(_wcsApiManager.ResolveWcsStockCell(cell.CellCode).Code, out coordinates);

    /// <summary>获取当前仓库实际存在的物理列。</summary>
    private async Task<int[]> GetAvailableColumnsAsync() =>
        (await _cellManager.GetCellsByAreaCode("0-0-0-0-0"))
            .Select(cell => TryGetPhysicalCell(cell, out var position) ? (int)position[0] : 0)
            .Where(column => column > 0).Distinct().OrderBy(column => column).ToArray();

    /// <summary>获取宿主提供的仓库盘点共享锁。</summary>
    private IInventoryDispatchLock GetInventoryLock() =>
        LazyServiceProvider.LazyGetRequiredService<IInventoryDispatchLock>();

    /// <summary>等待当前调度提交，再应用管理员操作。</summary>
    private IDisposable AcquireInventoryLock() => GetInventoryLock().TryAcquire(TimeSpan.FromSeconds(45))
        ?? throw new UserFriendlyException("盘点调度正在更新，请稍后重试");

    /// <summary>单库位稳定订单号，同时作为 WCS 查询码。</summary>
    private static string InventoryCellOrderCode(int stockId) => $"INV-{stockId}";
}
