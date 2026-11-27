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
    private readonly ICellRepository _cellRepository;
    private readonly CheckMsgQHelper _checkMsgQHelper;
    private readonly OrderManager _orderManager;
    private readonly NotifierManager _notifierManager;


    public ChkBgJob(
        PlcHelper plcHelper,
        ICellRepository cellRepository,
        CheckMsgQHelper checkMsgQHelper,
        OrderManager orderManager,
        NotifierManager notifierManager,
        ILogger<ChkBgJob> logger)
    {
        _plcHelper = plcHelper;
        _cellRepository = cellRepository;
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

                ProcessScan(msg);

                _checkMsgQHelper.DequeueMessage();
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
                var cell = _cellRepository.FindByPlcCellXYZAsync(
                    message.PlcRow, message.PlcLayer, snapshot.Section, snapshot.Column).GetAwaiter().GetResult();
                if (cell == null)
                {
                    message.Error = $"??? PLC ???? {message.PlcRow}?{message.PlcLayer}?{snapshot.Section}?{snapshot.Column}?";
                    _logger.Error($"????{message.OrderCode}?{message.Error}");
                    return;
                }

                string actualPlateCode = snapshot.Barcode == 0 ? "empty" : snapshot.Barcode.ToString();
                if (!_orderManager.UpdatePlateCodeOfChkOrderRsltAsync(message.OrderCode, cell.CellCode, actualPlateCode)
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
                _logger.Info($"??PLC??????????????{message.OrderCode}????");
                return;
            }
        }
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }
}
