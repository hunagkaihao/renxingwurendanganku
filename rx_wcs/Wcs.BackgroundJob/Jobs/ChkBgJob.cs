using Wcs.Cells;
using Wcs.ConfigTool;
using Wcs.Jobs.JobCmds;
using Wcs.LogTool;
using Wcs.Notifiers;
using Wcs.Orders;
using Wcs.PlcTool;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Wcs.Jobs.CheckBgJob;

/// <summary>
/// 盘点任务订单处理
/// </summary>
public class ChkBgJob : IHostedService, IDisposable
{
    private readonly ILogger<ChkBgJob> _logger;
    private readonly PlcHelper _plcHelper;
    private readonly StockCellResolver _stockCells;
    private readonly CheckMsgQHelper _checkMsgQHelper;
    private readonly OrderManager _orderManager;
    private readonly NotifierManager _notifierManager;


    public ChkBgJob(
        PlcHelper plcHelper,
        StockCellResolver stockCells,
        CheckMsgQHelper checkMsgQHelper,
        OrderManager orderManager,
        NotifierManager notifierManager,
        ILogger<ChkBgJob> logger)
    {
        _plcHelper = plcHelper;
        _stockCells = stockCells;
        _checkMsgQHelper = checkMsgQHelper;
        _orderManager = orderManager;
        _notifierManager = notifierManager;
        _logger = logger;
    }

    public void Dispose()
    {
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        Task.Run(() =>
        {
            while (true)
            {
                Thread.Sleep(Settings.Options.ChkTime);

                var msg = _checkMsgQHelper.GetMessage();
                if (msg == null)
                    continue;

                try
                {
                    ProcessScan(msg);
                }
                catch (Exception error)
                {
                    msg.Error = $"读取或保存盘点结果失败：{error.Message}";
                    _logger.LogError(error, "处理盘点订单 {OrderCode} 失败", msg.OrderCode);
                }
                finally
                {
                    _checkMsgQHelper.DequeueMessage();
                }
            }
        });
        return Task.CompletedTask;
    }

    /// <summary>???? DB501 ????????????????????????</summary>
    private void ProcessScan(CheckMessage message)
    {
        byte cellCounter = message.Baseline.CellCounter;
        while (true)
        {
            Thread.Sleep(Settings.Options.ChkTime);
            if (_notifierManager.IsNotifierValChanged(WcsConsts.StopCheckOrderNotifierName) == true)
            {
                _plcHelper.StopSimulatedCheck();
                message.Error = "盘点结果采集已停止";
                _logger.Info($"?????????????{message.OrderCode}????");
                return;
            }

            if (!PlcInventorySnapshot.TryParse(_plcHelper.ReadPlcTag("Plc1", PlcInventorySnapshot.TagName), out var snapshot))
                continue;

            int cellDelta = PlcInventorySnapshot.CounterDelta(cellCounter, snapshot.CellCounter);
            int taskDelta = PlcInventorySnapshot.CounterDelta(message.Baseline.TaskCounter, snapshot.TaskCounter);
            if (cellDelta > 1 || taskDelta > 1)
            {
                message.Error = $"PLC ???????????? {cellDelta}????? {taskDelta}?????????";
                _logger.Error($"????{message.OrderCode}?{message.Error}");
                return;
            }

            if (cellDelta == 1)
            {
                string physicalCode = FormattableString.Invariant(
                    $"{snapshot.Column}-{snapshot.Face}-{snapshot.Layer}-{snapshot.Section}-{snapshot.Position}");
                if (snapshot.Column != message.Rack.Column || snapshot.Face != message.Rack.Face ||
                    snapshot.Layer != message.Rack.Layer)
                {
                    message.Error = $"PLC 反馈库位 {physicalCode} 与盘点命令的列、面、层不一致";
                    _logger.Error($"盘点订单 {message.OrderCode}：{message.Error}");
                    return;
                }

                Wcs.Cells.Models.DispatchCell cell;
                try
                {
                    cell = _stockCells.FindAsync(physicalCode).GetAwaiter().GetResult();
                }
                catch (Exception error)
                {
                    message.Error = $"解析 PLC 反馈库位 {physicalCode} 失败：{error.Message}";
                    _logger.Error($"盘点订单 {message.OrderCode}：{message.Error}");
                    return;
                }
                if (cell == null || _stockCells.GetPhysicalCode(cell) != physicalCode)
                {
                    message.Error = $"PLC 反馈库位 {physicalCode} 与 WCS 库位资料不一致";
                    _logger.Error($"盘点订单 {message.OrderCode}：{message.Error}");
                    return;
                }

                string actualPlateCode = snapshot.Barcode == 0 ? "empty" : snapshot.Barcode.ToString();
                if (!_orderManager.UpdatePlateCodeOfChkOrderRsltAsync(message.OrderCode, cell, actualPlateCode)
                    .GetAwaiter().GetResult())
                {
                    _logger.Error($"????{message.OrderCode}????{cell.CellCode}???{actualPlateCode}??");
                    continue;
                }

                cellCounter = snapshot.CellCounter;
                _plcHelper.AcknowledgeSimulatedCheckCell();
                _logger.Info($"????{message.OrderCode}?????{cell.CellCode}?????{actualPlateCode}");
            }

            if (taskDelta == 1)
            {
                var results = _orderManager.GetCheckResultsByOrderAsync(message.OrderCode).GetAwaiter().GetResult();
                if (results.Count == 0 || results.Any(result => string.IsNullOrWhiteSpace(result.PlateCode) || result.PlateCode == "waiting"))
                {
                    message.Error = $"PLC 已反馈盘点结束，但仍有库位未保存扫描结果（库位计数 {message.Baseline.CellCounter}→{snapshot.CellCounter}，任务计数 {message.Baseline.TaskCounter}→{snapshot.TaskCounter}）";
                    _logger.LogError("盘点订单 {OrderCode}：{Reason}", message.OrderCode, message.Error);
                    return;
                }

                message.Completed = true;
                _logger.LogInformation("盘点订单 {OrderCode} 的 {Count} 条库位结果已保存，扫描完成", message.OrderCode, results.Count);
                return;
            }
        }
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }
}
