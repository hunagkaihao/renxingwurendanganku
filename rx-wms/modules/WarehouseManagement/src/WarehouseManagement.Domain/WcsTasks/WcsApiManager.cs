using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Reflection.Emit;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Lion.AbpPro.ConfigurationOptions;
using Lion.AbpPro.Extension.Customs.Http;
using Microsoft.Extensions.Options;
using Serilog;
using Volo.Abp;
using WarehouseManagement.Cells;
using WarehouseManagement.WcsTasks.Dto;
using WcsCheckCell = WarehouseManagement.WcsTasks.Dto.Cells;

namespace WarehouseManagement.WcsTasks
{
    public class WcsApiManager : WcsTaskDomainService
    {
        /// <summary>记录下发到 WCS 的作业指令。</summary>
        private static Serilog.ILogger JobLog => WarehouseJobLog.For<WcsApiManager>();

        private static readonly ConcurrentDictionary<string, DateTime> SimulationOrders = new();
        private readonly IHttpClientFactory _httpClientFactory;
        /// <summary>现场确认的 WMS 库位到物理地址及产品号的映射。</summary>
        private readonly Dictionary<string, (string Code, int ProductType)> _physicalStockCells = new(StringComparer.Ordinal);
        /// <summary>以规范化物理地址反查 WMS 库位，兼容带前导零的输入。</summary>
        private readonly Dictionary<string, string> _wmsStockCellCodes = new(StringComparer.Ordinal);
        public string WCSServer { get; set; }
        public bool WCSEnable { get; set; }
        public bool WCSSimulation { get; set; }

        /// <summary>查询 WMS 已配置的 WCS 调度状态，最多等待三秒。模拟模式不探测现场服务。</summary>
        public async Task<string> GetServiceStatusAsync()
        {
            if (WCSSimulation)
                return "Simulation";
            if (!WCSEnable)
                return "Disabled";
            if (!Uri.TryCreate($"{WCSServer?.TrimEnd('/')}/wcs/dispatch/core/wcsStatus", UriKind.Absolute, out var endpoint) ||
                (endpoint.Scheme != Uri.UriSchemeHttp && endpoint.Scheme != Uri.UriSchemeHttps))
                return "Unconfigured";

            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            using var client = _httpClientFactory.CreateClient("TTWCS");
            try
            {
                var state = (await client.GetStringAsync(endpoint, timeout.Token)).Trim();
                return state is "Running" or "Pause" or "Unknown" ? state : "Unavailable";
            }
            catch (HttpRequestException)
            {
                return "Unavailable";
            }
            catch (OperationCanceledException)
            {
                return "Unavailable";
            }
        }

        /// <summary>柜门反馈包含关门到位信号及可空的窗口有料信号。</summary>
        public sealed class DepositDoorState
        {
            public bool Success { get; set; }
            public string Message { get; set; }
            public bool? DoorState { get; set; }
            public bool? HasArchive { get; set; }
        }

        /// <summary>读取柜门传感器。新预约号仅用于 WCS 在 PLC 模拟中复位旧预约的柜门。</summary>
        public Task<DepositDoorState> ReadDepositDoorAsync(string doorCode, int? nextReservationId = null) =>
            _httpClientFactory.GetAsync<DepositDoorState>("TTWCS",
                $"{WCSServer}/wcs/dispatch/device/doorState?doorCode={Uri.EscapeDataString(doorCode)}&nextReservationId={nextReservationId}");

        /// <summary>读取取样柜门现场信号；信号缺失或通信失败时不将柜门视为可分配。</summary>
        public async Task<bool> IsStockOutDoorReadyAsync(string doorCode)
        {
            if (WCSSimulation)
                return true;
            if (!WCSEnable)
                return false;
            try
            {
                var state = await ReadDepositDoorAsync(doorCode);
                return state?.Success == true && state.DoorState == true && state.HasArchive == false;
            }
            catch (Exception ex)
            {
                JobLog.Warning(ex, "取样柜门状态读取失败 | 柜门={DoorCode}", doorCode);
                return false;
            }
        }

        /// <summary>请求 WCS 向指定柜门下发 DB500 开锁指令。</summary>
        public Task<DepositDoorState> OpenDepositDoorAsync(string doorCode, int reservationId) =>
            _httpClientFactory.PostAsync<object, DepositDoorState>("TTWCS",
                $"{WCSServer}/wcs/dispatch/device/openDoor?doorCode={Uri.EscapeDataString(doorCode)}&reservationId={reservationId}", new object());

        /// <summary>按实体柜门号请求手动开锁，无需创建留样预约或出库订单。</summary>
        public Task<DepositDoorState> OpenCabinetDoorManuallyAsync(string doorCode) =>
            _httpClientFactory.PostAsync<object, DepositDoorState>("TTWCS",
                $"{WCSServer}/wcs/dispatch/device/openDoor?doorCode={Uri.EscapeDataString(doorCode)}", new object());

        /// <summary>手动确认时读取预约门信号，由 WCS 在 PLC 模拟中先关闭该预约的柜门。</summary>
        public Task<DepositDoorState> ConfirmDepositDoorAsync(string doorCode, int reservationId) =>
            _httpClientFactory.PostAsync<object, DepositDoorState>("TTWCS",
                $"{WCSServer}/wcs/dispatch/device/confirmDepositDoor?doorCode={Uri.EscapeDataString(doorCode)}&reservationId={reservationId}", new object());

        public WcsApiManager(IHttpClientFactory httpClientFactory, IOptionsSnapshot<WCSOptions> wCSOptions)
        {
            _httpClientFactory = httpClientFactory;
            WCSServer = wCSOptions.Value.Server;
            WCSEnable = wCSOptions.Value.Enable;
            WCSSimulation = wCSOptions.Value.WCSSimulation;

            foreach (var mapping in wCSOptions.Value.PhysicalStockCellCodes)
            {
                if (!TryParsePhysicalStockCell(mapping.Value, out var physical))
                    throw new UserFriendlyException($"WMS 库位 {mapping.Key} 的 WCS 物理码必须为列-面-层-节-位");
                if (!_wmsStockCellCodes.TryAdd(physical.Code, mapping.Key))
                    throw new UserFriendlyException($"WCS 物理库位 {physical.Code} 对应多个 WMS 库位");

                _physicalStockCells.Add(mapping.Key, physical);
            }
        }

        /// <summary>将配置内的物理库位码映射为 WMS 库位码；其他编码按原值查询。</summary>
        public string ResolveWmsStockCellCode(string code)
        {
            return TryParsePhysicalStockCell(code, out var physical) && _wmsStockCellCodes.TryGetValue(physical.Code, out var wmsCode)
                ? wmsCode : code;
        }

        /// <summary>WCS 出入库接受五段码，历史库位可通过配置映射到物理地址。</summary>
        public (string Code, int? ProductType) ResolveWcsStockCell(string code)
        {
            if (TryParsePhysicalStockCell(code, out var physical) || _physicalStockCells.TryGetValue(code, out physical))
                return (physical.Code, physical.ProductType);

            return (code, null);
        }

        /// <summary>对实际下发的货架地址要求五段码，旧库存编码须先配置物理映射。</summary>
        public (string Code, int? ProductType) ResolveWcsStockCellForDispatch(string code)
        {
            var resolved = ResolveWcsStockCell(code);
            if (!resolved.ProductType.HasValue)
                throw new UserFriendlyException($"旧库位 {code} 缺少列-面-层-节-位映射，无法下发给 WCS");
            return resolved;
        }

        /// <summary>校验并规范化五段物理码，产品号按 WCS 的物理列和面分区规则计算。</summary>
        private static bool TryParsePhysicalStockCell(string code, out (string Code, int ProductType) physical)
        {
            physical = default;
            if (!Cell.TryParsePhysicalCellCode(code, out var parts))
                return false;

            var column = parts[0];
            var face = parts[1];
            int productType = column <= 2 ? 1 : column < 13 || (column == 13 && face == 1) ? 2 : 3;
            physical = (FormattableString.Invariant($"{column}-{face}-{parts[2]}-{parts[3]}-{parts[4]}"), productType);
            return true;
        }

        /// <summary>从 WCS 读取指定仓库和物料规格的物理库位顺序，供 WMS 筛选空闲库位。</summary>
        public async Task<string[]> GetRackStorageOrderAsync(int warehouseId, string cellModel)
        {
            return await _httpClientFactory.GetAsync<string[]>("TTWCS",
                $"{WCSServer}/wcs/dispatch/rackStorageOrder?warehouseId={warehouseId}&cellModel={Uri.EscapeDataString(cellModel)}")
                ?? throw new UserFriendlyException("WCS 未返回货架库位顺序");
        }

        /// <summary>
        /// 按 WCS 的出入库报文提交已解析的起止节点和产品号。
        /// </summary>
        /// <returns></returns>
        public async Task<ResultWcsTaskDto> StockOrderCreate(StockOrderCreateDto order)
        {
            if (WCSSimulation)
            {
                SimulationOrders[order.OrderCode] = DateTime.Now;
                JobLog.Information("WCS 模拟下发出入库指令 | 任务={OrderCode} 条码={Barcode} 起点={StartNode} 终点={EndNode} 类型={TaskType} 产品号={ProductType} 优先级={Priority}",
                    order.OrderCode, order.PlateCode, order.StartNode, order.EndNode, order.TaskType, order.ProductType, order.Priority);

                return new ResultWcsTaskDto(true, "WCS 虚拟创建任务");
            }
            if (!WCSEnable)
            {
                Log.Information("WCS服务配置为不可用");
                return null;
            }

            JobLog.Information("WCS 下发出入库指令 | 任务={OrderCode} 条码={Barcode} 起点={StartNode} 终点={EndNode} 类型={TaskType} 产品号={ProductType} 优先级={Priority}",
                order.OrderCode, order.PlateCode, order.StartNode, order.EndNode, order.TaskType, order.ProductType, order.Priority);
            var response =await _httpClientFactory.PostAsync<StockOrderCreateDto, ResultWcsTaskDto>("TTWCS",
                    $"{WCSServer}/wcs/dispatch/order/stockOrderCreate", order);

            return response;
        }

        /// <summary>
        /// 创建盘点订单
        /// </summary>
        /// <returns></returns>
        public async Task<ResultWcsTaskDto> CheckOrderCreate(CheckOrderCreateDto checkOrderCreate)
        {
            if (checkOrderCreate?.Orders == null || checkOrderCreate.Orders.Count == 0)
                return new ResultWcsTaskDto(false, "盘点计划没有可下发的扫描段");

            string queryCode = string.IsNullOrWhiteSpace(checkOrderCreate.QueryCode)
                ? $"CHECK-{DateTime.Now:yyyyMMddHHmmssfff}"
                : checkOrderCreate.QueryCode;

            if (WCSSimulation)
            {
                foreach (OrderDto segment in checkOrderCreate.Orders.OrderBy(x => x.Sequence))
                {
                    JobLog.Information(
                        "WCS虚拟下发盘点扫描段成功：QueryCode={QueryCode}, OrderCode={OrderCode}, Start={Start}, End={End}, Sequence={Sequence}",
                        queryCode,
                        segment.OrderCode,
                        string.IsNullOrWhiteSpace(segment.StartCellCode) ? segment.CellCode : segment.StartCellCode,
                        string.IsNullOrWhiteSpace(segment.EndCellCode) ? segment.CellCode : segment.EndCellCode,
                        segment.Sequence);
                }

                return new ResultWcsTaskDto(true, "WCS虚拟盘点任务下发成功")
                {
                    QueryCode = queryCode
                };
            }

            if (!WCSEnable)
            {
                Log.Information("WCS服务配置为不可用");
                return null;
            }

            ResultWcsTaskDto lastResponse = null;
            foreach (OrderDto segment in checkOrderCreate.Orders.OrderBy(x => x.Sequence))
            {
                // 兼容旧的单库位请求：未提供起终点时，将 CellCode 同时作为起点和终点。
                string startCellCode = string.IsNullOrWhiteSpace(segment.StartCellCode)
                    ? segment.CellCode
                    : segment.StartCellCode;
                string endCellCode = string.IsNullOrWhiteSpace(segment.EndCellCode)
                    ? startCellCode
                    : segment.EndCellCode;

                WcsCheckOrderRequestDto request = new()
                {
                    OrderCode = segment.OrderCode,
                    QueryCode = queryCode,
                    StartCellCode = ResolveWcsStockCellForDispatch(startCellCode).Code,
                    EndCellCode = ResolveWcsStockCellForDispatch(endCellCode).Code,
                    Priority = checkOrderCreate.Priority,
                    ReturnHomeAfterScan = segment.ReturnHomeAfterScan
                };

                JobLog.Information(
                    "向WCS下发盘点扫描段：QueryCode={QueryCode}, OrderCode={OrderCode}, Start={Start}, End={End}, Sequence={Sequence}",
                    queryCode, segment.OrderCode, request.StartCellCode, request.EndCellCode, segment.Sequence);

                lastResponse = await _httpClientFactory.PostAsync<WcsCheckOrderRequestDto, ResultWcsTaskDto>(
                    "TTWCS",
                    $"{WCSServer}/wcs/dispatch/order/checkOrderCreate",
                    request);

                if (lastResponse == null || !lastResponse.Success)
                {
                    JobLog.Warning("WCS 未接受盘点扫描段 | 查询码={QueryCode} 订单={OrderCode} 回执={WcsMessage}",
                        queryCode, segment.OrderCode, lastResponse?.Message);
                    return lastResponse ?? new ResultWcsTaskDto(false, $"盘点扫描段{segment.OrderCode}下发失败");
                }
            }

            // 所有扫描段使用同一个查询码，WMS 后续只需按该查询码获取整批实际扫描结果。
            lastResponse.QueryCode = queryCode;
            return lastResponse;
        }

        /// <summary>为已结束的盘点订单下发或查询回零，直到 WCS 确认回零正常完成。</summary>
        /// <param name="scanOrderCode">需要回零的单库位盘点订单号。</param>
        /// <param name="retryInterrupted">操作员是否要求重试被取消或强制结束的回零。</param>
        public async Task<bool> EnsureInventoryHomeAsync(string scanOrderCode, bool retryInterrupted = false)
        {
            if (WCSSimulation)
                return true;
            if (!WCSEnable)
                return false;

            var result = await _httpClientFactory.PostAsync<object, ResultStatesDto>(
                "TTWCS", $"{WCSServer}/wcs/dispatch/order/inventoryHome", new { scanOrderCode, retryInterrupted });
            if (result?.Status != WcsTaskStatus.Completed || string.IsNullOrEmpty(result.OrderCode))
                return false;

            string orderCode = "HOME-" + scanOrderCode;
            string retryPrefix = orderCode + "-R";
            return result.OrderCode == orderCode ||
                result.OrderCode.StartsWith(retryPrefix, StringComparison.Ordinal) &&
                int.TryParse(result.OrderCode.Substring(retryPrefix.Length), out var previousId) && previousId > 0;
        }

        /// <summary>
        /// 查询盘点结果
        /// </summary>
        /// <returns></returns>
        public async Task<ResultCheckDto> CheckOrderResult(CheckOrderResultDto checkOrderCreate)
        {
            if (!WCSEnable)
            {
                Log.Information("WCS服务配置为不可用");
                return null;
            }

            if (WCSSimulation)
            {
                if (checkOrderCreate == null || string.IsNullOrWhiteSpace(checkOrderCreate.OrderCode) ||
                    string.IsNullOrWhiteSpace(checkOrderCreate.CellCode))
                {
                    Log.Information("WCS模拟查询盘点结果但未传入对应库存信息：QueryCode={QueryCode}, OrderCode={OrderCode}, CellCode={CellCode}",
                        checkOrderCreate?.QueryCode, checkOrderCreate?.OrderCode, checkOrderCreate?.CellCode);
                    return new ResultCheckDto { Cells = new List<WcsCheckCell>() };
                }

                Log.Information("WCS模拟查询盘点结果：QueryCode={QueryCode}, OrderCode={OrderCode}, CellCode={CellCode}",
                    checkOrderCreate.QueryCode, checkOrderCreate.OrderCode, checkOrderCreate.CellCode);

                string plateCode = checkOrderCreate.SimulationExpectedPlateCode?.Trim() ?? string.Empty;
                bool isEmpty = string.IsNullOrEmpty(plateCode);

                return new ResultCheckDto
                {
                    Cells = new List<WcsCheckCell>
                    {
                        new WcsCheckCell
                        {
                            OrderCode = checkOrderCreate.OrderCode,
                            CellCode = checkOrderCreate.CellCode,
                            Status = isEmpty ? WcsCheckCellStatus.Empty : WcsCheckCellStatus.Scanned,
                            PlateCode = isEmpty ? "empty" : plateCode
                        }
                    }
                };
            }

            Log.Information("WCS查询盘点结果");
            var response =
                await _httpClientFactory.GetAsync<ResultCheckDto>("TTWCS",
                    $"{WCSServer}/wcs/dispatch/order/checkOrderResultsGetByQueryCode?queryCode={Uri.EscapeDataString(checkOrderCreate.QueryCode)}");

            return response;
        }

        /// <summary>
        /// 查询单个订单的执行状态
        /// </summary>
        /// <returns></returns>
        public async Task<ResultStatesDto> State(StockOrderCreateDto stockOrderCreate)
        {
            if (!WCSEnable)
            {
                Log.Information("WCS服务配置为不可用");
                return null;
            }

            Log.Information("WCS查询单个订单的执行状态");
            var response =
                await _httpClientFactory.GetAsync<ResultStatesDto>("TTWCS",
                    $"{WCSServer}/wcs/dispatch/order/state?orderCode={Uri.EscapeDataString(stockOrderCreate.OrderCode)}");

            return response;
        }

        /// <summary>
        /// 查询所有订单的执行状态
        /// </summary>
        /// <returns></returns>
        public async Task<ListResultSstatesDto> States()
        {
            if (WCSSimulation)
            {
                Log.Information("WCS 模拟查询状态");
                var simulationResponse = new ListResultSstatesDto
                {
                    orderStates = SimulationOrders
                        .Select(order => new ResultStatesDto
                        {
                            OrderCode = order.Key,
                            Status = WcsTaskStatus.Completed,
                            ExecState = "已完成",
                            HappenTime = order.Value.ToString("yyyy-MM-dd HH:mm:ss")
                        })
                        .ToList()
                };
                return simulationResponse;
            }

            if (!WCSEnable)
            {
                Log.Information("WCS服务配置为不可用");
                return null;
            }

            Log.Information("WCS查询所有订单的执行状态");
            var response =
                await _httpClientFactory.GetAsync<ListResultSstatesDto>("TTWCS",
                    $"{WCSServer}/wcs/dispatch/order/states");

            return response;
        }

        /// <summary>
        /// 无人库暂停执行所有订单，若当前设备正在进行动作，则该动作会继续执行，直到完成，但下一步动作不会启动。在暂停期间，请勿改变设备状态，否则恢复执行后会出现难以预料的问题
        /// </summary>
        /// <returns></returns>
        public async Task<ResultWcsTaskDto> Pause()
        {
            if (!WCSEnable)
            {
                Log.Information("WCS服务配置为不可用");
                return null;
            }

            Log.Information("WCS暂停执行");
            var stockOrderCreate = new StockOrderCreateDto();
            var response =
                await _httpClientFactory.PostAsync<StockOrderCreateDto, ResultWcsTaskDto>("TTWCS",
                    $"{WCSServer}/wcs/dispatch/core/pause", null);

            return response;
        }

        /// <summary>
        /// 无人库从暂停状态恢复
        /// </summary>
        /// <returns></returns>
        public async Task<ResultWcsTaskDto> Restart()
        {
            if (!WCSEnable)
            {
                Log.Information("WCS服务配置为不可用");
                return null;
            }

            Log.Information("WCS恢复执行");
            var stockOrderCreate = new StockOrderCreateDto();
            var response =
                await _httpClientFactory.PostAsync<StockOrderCreateDto, ResultWcsTaskDto>("TTWCS",
                    $"{WCSServer}/wcs/dispatch/core/restart", null);

            return response;
        }

        /// <summary>
        /// 将指定的订单强制结束。在强制结束前，需要先暂停无人库
        /// </summary>
        /// <returns></returns>
        public async Task<ResultWcsTaskDto> ForceDone(int taskId)
        {
            if (!WCSEnable)
            {
                Log.Information("WCS服务配置为不可用");
                return null;
            }

            JobLog.Information("请求 WCS 强制结束订单 | 订单={OrderCode}", taskId);
            OrderCodeDto orderCode = new OrderCodeDto();
            orderCode.OrderCode = taskId.ToString();
            var response =
                await _httpClientFactory.PostAsync<OrderCodeDto, ResultWcsTaskDto>("TTWCS",
                    $"{WCSServer}/wcs/dispatch/order/forceDone", orderCode);

            return response;
        }

        /// <summary>
        /// 取消指定的订单，仅限于尚未执行的订单
        /// </summary>
        /// <returns></returns>
        public async Task<ResultWcsTaskDto> CancelOrder(int taskId)
        {
            if (!WCSEnable)
            {
                Log.Information("WCS服务配置为不可用");
                return null;
            }

            JobLog.Information("请求 WCS 取消订单 | 订单={OrderCode}", taskId);
            OrderCodeDto orderCode = new OrderCodeDto();
            orderCode.OrderCode = taskId.ToString();
            var response =
                await _httpClientFactory.PostAsync<OrderCodeDto, ResultWcsTaskDto>("TTWCS",
                    $"{WCSServer}/wcs/dispatch/order/cancelOrder", orderCode);

            return response;
        }

        /// <summary>
        /// 打开取柜门
        /// </summary>
        /// <returns></returns>
        public async Task<ResultWcsTaskDto> OpenDoor(OpenDoorDto openDoor)
        {
            if (WCSSimulation)
            {
                JobLog.Information("WCS 模拟打开取样柜门 | 订单={OrderCode}", openDoor?.OrderCode);
                return new ResultWcsTaskDto(true, "WCS 虚拟打开柜门");
            }

            if (!WCSEnable)
            {
                Log.Information("WCS服务配置为不可用");
                return null;
            }

            JobLog.Information("请求 WCS 打开取样柜门 | 订单={OrderCode}", openDoor?.OrderCode);
            var response =
                await _httpClientFactory.PostAsync<OpenDoorDto, ResultWcsTaskDto>("TTWCS",
                    $"{WCSServer}/wcs/dispatch/order/doorCanOpenByOrder", openDoor);

            JobLog.Information("WCS 取样开门回执 | 订单={OrderCode} 成功={Success} 回执={Response}",
                openDoor?.OrderCode, response?.Success, response?.Message);
            return response;
        }


        /// <summary>
        /// 打开取柜门
        /// </summary>
        /// <param name="openDoor"></param>
        /// <returns></returns>
        public async Task<OpenDoorForOrderDto> OpenDoorForOrder(OpenDoorDto orderCode)
        {
            if (WCSSimulation)
            {
                JobLog.Information("WCS 模拟打开取样柜门 | 订单={OrderCode}", orderCode?.OrderCode);
                return new OpenDoorForOrderDto
                {
                    success = true,
                    message = "WCS 虚拟开柜门"
                };
            }

            if (!WCSEnable)
            {
                Log.Information("WCS服务配置为不可用");
                return null;
            }

            JobLog.Information("请求 WCS 打开取样柜门 | 订单={OrderCode}", orderCode?.OrderCode);
            var response =
                await _httpClientFactory.PostAsync<OpenDoorDto, OpenDoorForOrderDto>("TTWCS",
                    $"{WCSServer}/wcs/dispatch/order/doorCanOpenByOrder", orderCode);

            JobLog.Information("WCS 取样开门回执 | 订单={OrderCode} 成功={Success} 回执={Response}",
                orderCode?.OrderCode, response?.success, response?.message);
            return response;
        }


        /// <summary>
        /// 龙门机械手回原点
        /// </summary>
        /// <returns></returns>
        public async Task<ResultWcsTaskDto> ArmHome()
        {
            if (!WCSEnable)
            {
                Log.Information("WCS服务配置为不可用");
                return null;
            }

            Log.Information("WCS龙门机械手回原点");
            var response =
                await _httpClientFactory.PostAsync<OpenDoorDto, ResultWcsTaskDto>("TTWCS",
                    $"{WCSServer}/wcs/dispatch/device/armHome", null);

            return response;
        }

        /// <summary>
        /// PLC、密集架控制器通讯状态查询
        /// </summary>
        /// <returns></returns>
        public async Task<ResultCommuStatesDto> CommuState()
        {
            if (!WCSEnable)
            {
                Log.Information("WCS服务配置为不可用");
                return null;
            }

            Log.Information("WCSPLC、密集架控制器通讯状态查询");
            var response =
                await _httpClientFactory.GetAsync<ResultCommuStatesDto>("TTWCS",
                    $"{WCSServer}/wcs/dispatch/device/commuState", null);

            return response;
        }

        /// <summary>
        /// PLC点位查询
        /// </summary>
        /// <returns></returns>
        public async Task<ResultPlcNodeDto> PlcNode(PlcNodeDto plcNode)
        {
            if (!WCSEnable)
            {
                Log.Information("WCS服务配置为不可用");
                return null;
            }

            Log.Information("WCSPLC点位查询");
            var response =
                await _httpClientFactory.GetAsync<ResultPlcNodeDto>("TTWCS",
                    $"{WCSServer}/wcs/dispatch/device/plcNode" + plcNode);

            return response;
        }
    }
}
