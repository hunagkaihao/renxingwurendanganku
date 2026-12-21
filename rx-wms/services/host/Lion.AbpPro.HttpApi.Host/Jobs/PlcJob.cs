using System;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Hosting;
using Serilog;
using StackExchange.Redis;
using WarehouseManagement.Checks;
using WarehouseManagement.Plans;
using WarehouseManagement.StockTasks;
using WarehouseManagement.WcsTasks;
using WarehouseManagement.WcsTasks.Dto;

namespace Lion.AbpPro.Jobs
{
    /// <summary>
    /// 后台定时任务Demo
    /// </summary>
    public class ScheduledDemoJob : IHostedService, IDisposable
    {
        private readonly Timer mTimer;
        private const int mDelayTime = 3000;
        private readonly StockTaskManager _stockTaskManager;
        private readonly WcsApiManager _wcsApiManager;
        private readonly CheckAppService _checkAppService;
        private readonly CheckManager _checkManager;
        private readonly PlanManager _planManager;

        public ScheduledDemoJob(StockTaskManager stockTaskManager,WcsApiManager wcsApiManager, CheckAppService checkAppService, CheckManager checkManager, PlanManager planManager)
        {
            mTimer = new Timer(DoWork, null, Timeout.Infinite, Timeout.Infinite);
            _stockTaskManager = stockTaskManager;
            _wcsApiManager = wcsApiManager;
            _checkAppService = checkAppService;
            _checkManager = checkManager;
            _planManager = planManager;
        }

        public void Dispose()
        {
            mTimer.Dispose();
        }

        public Task StartAsync(CancellationToken cancellationToken)
        {
            mTimer.Change(mDelayTime, Timeout.Infinite);
            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken cancellationToken)
        {
            mTimer.Change(Timeout.Infinite, Timeout.Infinite);
            return Task.CompletedTask;
        }

        private async void DoWork(object? obj)
        {
            //Do something
            //空请求体 ky
            while (true)
            {
                try
                {
                    await Task.Delay(2000);
                    try
                    {
                        await _checkAppService.ProcessInventoryAsync();
                    }
                    catch (Exception ex)
                    {
                        Log.Error(ex, "逐库位盘点轮询失败");
                    }
                    var stocks = await _stockTaskManager.GetNoCompleteAsync();
                    // 已整段下发的历史计划继续使用原查询方式收取结果。
                    var check = (await _checkManager.GetExcetingCheck())
                        .Where(plan => plan.StopGeneration == null).ToList();
                    var plans = await _planManager.GetExcetingPlan();

                    if (plans.Count > 0)
                    {
                        CheckOrderResultDto checkOrderResultDto = new();
                        checkOrderResultDto.QueryCode = plans[0].HdDefineStr1;

                        if (_wcsApiManager.WCSSimulation)
                        {
                            var planStocks = stocks
                                .Where(f => f.TaskTypeCode == TaskType.HPBatchStockIn)
                                .ToList();

                            foreach (var stock in planStocks)
                            {
                                if (string.IsNullOrWhiteSpace(stock.EndCellCode))
                                    continue;

                                CheckOrderResultDto simulationRequest = new()
                                {
                                    QueryCode = checkOrderResultDto.QueryCode,
                                    OrderCode = stock.Id.ToString(),
                                    CellCode = stock.EndCellCode
                                };

                                var simulationRes = await _wcsApiManager.CheckOrderResult(simulationRequest);
                                if (simulationRes == null || simulationRes.Cells == null)
                                    continue;

                                for (var i = 0; i < simulationRes.Cells.Count; i++)
                                {
                                    if (simulationRes.Cells[i].PlateCode == "waiting")
                                        continue;

                                    await _stockTaskManager.PlanResults(stock.Id, simulationRes.Cells[i].PlateCode);
                                }
                            }
                        }
                        else
                        {
                            var res = await _wcsApiManager.CheckOrderResult(checkOrderResultDto);
                            if (res != null)
                            {
                                for (var i = 0; i < res.Cells.Count; i++)
                                {
                                    if (res.Cells[i].PlateCode == "waiting")
                                        continue;
                                    //处理盘点结果
                                    //await _stockTaskManager.CheckResults(Convert.ToInt32(res.Cells[i].OrderCode), res.Cells[i].PlateCode);
                                    var stock = stocks.Find(f => f.Id == Convert.ToInt32(res.Cells[i].OrderCode));
                                    if (stock != null)
                                    {
                                        //档案入库
                                        await _stockTaskManager.PlanResults(Convert.ToInt32(res.Cells[i].OrderCode), res.Cells[i].PlateCode);
                                    }
                                }
                            }
                        }
                        //计划任务完成
                        var s = stocks.Find(f => f.TaskTypeCode == TaskType.HPBatchStockIn);
                        if (s == null)
                        {
                            await _planManager.SetAsCompletedAsync(plans[0].Id);
                        }
                    }

                        if (check.Count != 0)
                        {
                        CheckOrderResultDto checkOrderResultDto = new();
                        checkOrderResultDto.QueryCode = check[0].BatchNo;
                        var targetChecks = stocks
                            .Where(f => f.TaskTypeCode == TaskType.HpAnnualCheck &&
                                        f.PlanId == check[0].Id)
                            .ToList();

                        if (_wcsApiManager.WCSSimulation)
                        {
                            foreach (var stock in targetChecks)
                            {
                                if (string.IsNullOrWhiteSpace(stock.EndCellCode))
                                    continue;

                                CheckOrderResultDto simulationRequest = new()
                                {
                                    QueryCode = checkOrderResultDto.QueryCode,
                                    OrderCode = stock.Id.ToString(),
                                    CellCode = stock.EndCellCode,
                                    // 虚拟 WCS 按盘点任务冻结时的账面条码回传，默认形成盘点一致结果。
                                    SimulationExpectedPlateCode = stock.MaterialBoxBarcode
                                };

                                var simulationRes = await _wcsApiManager.CheckOrderResult(simulationRequest);
                                if (simulationRes == null || simulationRes.Cells == null)
                                    continue;

                                for (var i = 0; i < simulationRes.Cells.Count; i++)
                                {
                                    try
                                    {
                                        Cells actualResult = simulationRes.Cells[i];

                                        if (!string.Equals(stock.EndCellCode, actualResult.CellCode, StringComparison.Ordinal))
                                            continue;

                                        var comparison = CheckAppService.CompareCheckResult(stock.MaterialBoxBarcode, actualResult);
                                        if (!comparison.CanComplete)
                                            continue;

                                        await _checkAppService.CompleteCheckCellAsync(
                                            stock.Id,
                                            comparison.Flag,
                                            comparison.Remark,
                                            actualResult.Status == WcsCheckCellStatus.Scanned
                                                ? actualResult.PlateCode
                                                : string.Empty);
                                    }
                                    catch (Exception ex)
                                    {
                                        Cells failedResult = simulationRes.Cells[i];
                                        Log.Error(ex,
                                            "处理WCS盘点结果失败：CheckId={CheckId}, QueryCode={QueryCode}, OrderCode={OrderCode}, CellCode={CellCode}",
                                            check[0].Id,
                                            checkOrderResultDto.QueryCode,
                                            failedResult?.OrderCode,
                                            failedResult?.CellCode);
                                    }
                                }
                            }

                            // 兼容先前已结束全部子任务、但主计划尚未收口的盘点计划；
                            // 对仍有活动明细的计划不会产生任何状态变更。
                            foreach (var executingCheck in check)
                            {
                                await _checkAppService.CompleteCheckIfNoActiveDetailsAsync(executingCheck.Id);
                            }
                        }
                        else
                        {
                            var res = await _wcsApiManager.CheckOrderResult(checkOrderResultDto);
                            if (res != null)
                            {
                                for (var i = 0; i < res.Cells.Count; i++)
                                {
                                    try
                                    {
                                        Cells actualResult = res.Cells[i];

                                        // WCS 的扫描段 OrderCode 不再等于单个 StockTask.Id，
                                        // 因此使用“当前盘点计划 + 实际库位码”定位 WMS 冻结的单库位快照任务。
                                        // PlanId 条件用于隔离不同批次，避免历史未清理任务中存在相同库位码时串单。
                                        var stock = stocks.Find(f =>
                                            f.TaskTypeCode == TaskType.HpAnnualCheck &&
                                            f.PlanId == check[0].Id &&
                                            string.Equals(_wcsApiManager.ResolveWcsStockCell(f.EndCellCode).Code,
                                                _wcsApiManager.ResolveWcsStockCell(actualResult.CellCode).Code, StringComparison.Ordinal));
                                        if (stock == null)
                                        {
                                            // 查询接口会重复返回本批次已经完成的库位或历史任务记录。
                                            // 视为幂等重复/过期结果，直接跳过即可。
                                            continue;
                                        }

                                        var comparison = CheckAppService.CompareCheckResult(stock.MaterialBoxBarcode, actualResult);
                                        if (!comparison.CanComplete)
                                            continue;

                                        // WMS 在一个工作单元内完成历史落地、库位解锁和任务结束；
                                        // 盘点结果不会在此直接修改物料容器正式库位或库存。
                                        await _checkAppService.CompleteCheckCellAsync(
                                            stock.Id,
                                            comparison.Flag,
                                            comparison.Remark,
                                            actualResult.Status == WcsCheckCellStatus.Scanned
                                                ? actualResult.PlateCode
                                                : string.Empty);
                                    }
                                    catch (Exception ex)
                                    {
                                        // 单个异常库位不能阻断同一批次其他库位的盘点结果落地。
                                        Cells failedResult = res.Cells[i];
                                        Log.Error(ex,
                                            "处理WCS盘点结果失败：CheckId={CheckId}, QueryCode={QueryCode}, OrderCode={OrderCode}, CellCode={CellCode}",
                                            check[0].Id,
                                            checkOrderResultDto.QueryCode,
                                            failedResult?.OrderCode,
                                            failedResult?.CellCode);
                                    }
                                }
                            }
                        }
                    }

                    if (stocks.Count != 0)
                    {
                        var states = await _wcsApiManager.States();
                        if (states == null)
                        {
                            Log.Warning($"WCS 状态为 [{states}]");
                            continue;
                        }

                        if (states.orderStates.Count != 0)
                        {
                            for (int i = 0; i < stocks.Count; i++)
                            {
                                if (stocks[i].TaskTypeCode == TaskType.HpAnnualCheck || stocks[i].TaskTypeCode == TaskType.HPBatchStockIn)
                                {
                                    //CheckOrderResultDto checkOrderResultDto = new();
                                    //checkOrderResultDto.QueryCode = stocks[i].ManageRemark;
                                    //var res = await _wcsApiManager.CheckOrderResult(checkOrderResultDto);
                                    //获取执行中的盘点任务
                                    //if (res != null)
                                    //{
                                    //    if (res.Cells[0].PlateCode == "waiting")
                                    //        return;
                                    //    //处理盘点结果
                                    //    await _stockTaskManager.CheckResults(Convert.ToInt32(res.Cells[0].OrderCode), res.Cells[0].PlateCode);
                                    //    var flag = 1;
                                    //    if (res.Cells[0].PlateCode == "empty" && stocks[i].ArchiveBoxRfid == "")
                                    //    {
                                    //        flag = 2;
                                    //    }
                                    //    else if (res.Cells[0].PlateCode == "empty" && stocks[i].ArchiveBoxRfid != "")
                                    //    {
                                    //        flag = 3;
                                    //    }
                                    //    else if (res.Cells[0].PlateCode != "empty" && stocks[i].ArchiveBoxRfid == "")
                                    //    {
                                    //        flag = 4;
                                    //    }
                                    //    else if (res.Cells[0].PlateCode != "empty" && stocks[i].ArchiveBoxRfid != "")
                                    //    {
                                    //        flag = 2;
                                    //    }
                                    //    //盘点任务完成
                                    //    await _checkAppService.CompleteOne(stocks[i].Id, stocks[i].ArchiveBoxRfid, flag, res.Cells[0].PlateCode);
                                    //}
                                }
                                else
                                {
                                    var state = states.orderStates.Find(f => f.OrderCode == Convert.ToString(stocks[i].Id));
                                    if (state != null)
                                    {
                                        await _stockTaskManager.UpdateStatusAsync(stocks[i].Id, state.Status);

                                    }
                                }
                            }
                        }
                    }


                    //mTimer.Change(mDelayTime, Timeout.Infinite);
                }
                catch (Exception ex)
                {
                    Log.Debug(ex.ToString());
                }
        }
            
        }
    }
}

