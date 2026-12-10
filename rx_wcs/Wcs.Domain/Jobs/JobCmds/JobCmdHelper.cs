using System;
using Wcs.Caches;
using Wcs.Caches.Models;
using Wcs.Cells;
using Wcs.Cells.Models;
using Wcs.ConfigTool;
using Wcs.DahSpecss;
using Wcs.DahSpecss.Models;
using Wcs.Jobs.Models;
using Wcs.Mjj;
using Wcs.Nodes;
using Wcs.Nodes.Models;
using Wcs.Orders;
using Wcs.Orders.Models;
using Wcs.PlcTool;
using Wcs.Tasks;
using Wcs.Tasks.Models;
using Microsoft.Extensions.Options;
using Volo.Abp.DependencyInjection;

namespace Wcs.Jobs.JobCmds;

public class JobCmdHelper : ISingletonDependency
{
    private readonly IOptions<ConfigOptions> _options;
    private readonly OrderManager _orderManager;
    private readonly TaskManager _taskManager;
    private readonly ICellRepository _cellRepository;
    private readonly IDahSpecsRepository _dahSpecsRepository;
    private readonly CacheManager _cacheManager;
    private readonly NodeManager _nodeManager;
    private readonly MjjManager _mjjManager;

    public JobCmdHelper(
        IOptions<ConfigOptions> options,
        OrderManager orderManager,
        TaskManager taskManager,
        ICellRepository cellRepository,
        IDahSpecsRepository dahSpecsRepository,
        CacheManager cacheManager,
        NodeManager nodeManager,
        MjjManager mjjManager)
    {
        _options = options;
        _orderManager = orderManager;
        _taskManager = taskManager;
        _cellRepository = cellRepository;
        _dahSpecsRepository = dahSpecsRepository;
        _cacheManager = cacheManager;
        _nodeManager = nodeManager;
        _mjjManager = mjjManager;
    }

    /// <summary>
    /// 获取入库任务目标库位的电气定义的排列层及取档口
    /// </summary>
    /// <param name="taskId"></param>
    /// <param name="column">PLC 密集架物理列号。</param>
    /// <param name="face">PLC 面号，1 为左、2 为右。</param>
    /// <param name="layer"></param>
    /// <param name="sectNo"></param>
    /// <param name="colNoInSect"></param>
    /// <param name="doorNo"></param>
    /// <param name="failedReason"></param>
    /// <returns></returns>
    public bool GetPlcCellXYZOfStockInTask(
        int taskId,
        out ushort column,
        out ushort face,
        out ushort layer,
        out ushort sectNo,
        out ushort colNoInSect,
        out int cellSpecsValue,
        out ushort doorNo,
        out string failedReason)
    {
        column = 0;
        face = 0;
        layer = 0;
        sectNo = 0;
        colNoInSect = 0;
        cellSpecsValue = 0;
        doorNo = 0;
        failedReason = string.Empty;

        try
        {
            DispatchTask task = _taskManager.GetDispatchTaskByTaskIdAsync(taskId).Result;
            if (task == null)
            {
                failedReason = $"根据调度任务Id({taskId})查询调度任务信息失败";
                return false;
            }

            string startNodeCode = task.StartNode;  //入库任务，起始设备不是库位
            string endNodeCode = task.EndNode;      //入库任务，终止设备为库位

            if (!CanUseDoorInCurrentPlcMode(startNodeCode, out failedReason))
                return false;

            if (!ushort.TryParse(startNodeCode, out doorNo))
            {
                failedReason = $"入库任务的起始设备非库位，设备码可以转换成整型，但该任务起始设备为{startNodeCode}，无法转换成整型";
                return false;
            }

            string[] sections = endNodeCode.Split("-");
            if (sections.Length != 3)
            {
                failedReason = $"入库任务的终止设备为库位，设备码格式应为zz-xx-yy，但该任务终止设备为{endNodeCode}，格式错误";
                return false;
            }

            if (!ushort.TryParse(sections[0], out ushort r))
            {
                failedReason = $"入库任务目标库位为{endNodeCode}，参数排{sections[0]}无法转换成整数";
                return false;
            }

            if (!ushort.TryParse(sections[1], out ushort c))
            {
                failedReason = $"入库任务目标库位为{endNodeCode}，参数列{sections[1]}无法转换成整数";
                return false;
            }

            if (!ushort.TryParse(sections[2], out ushort l))
            {
                failedReason = $"入库任务目标库位为{endNodeCode}，参数层{sections[2]}无法转换成整数";
                return false;
            }

            DispatchCell cell = _cellRepository.FindByWmsCellXYZAsync(r, c, l).Result;
            if (cell == null)
            {
                failedReason = $"入库任务{taskId}的目标库位为{endNodeCode}，但此库位未定义";
                return false;
            }

            DahSpecs specs = _dahSpecsRepository.FindBySpecsCodeAsync(cell.CellSpecs).Result;
            if (specs == null)
            {
                failedReason = $"入库任务{taskId}的目标库位的规格{cell.CellSpecs}不存在";
                return false;
            }

            if (!TryGetPlcRackPosition(cell.Row, out column, out face, out failedReason))
                return false;
            layer = (ushort)cell.LayerForPlc;
            sectNo = (ushort)cell.SectNoForPlc;
            colNoInSect = (ushort)cell.ColNoInSectForPlc;
            cellSpecsValue = GetOrderProductNumber(task, column, face);

            return true;
        }
        catch (Exception ex)
        {
            failedReason = $"查询入库任务的PLC目标库位失败：{ex.Message}";
            return false;
        }
    }

    /// <summary>
    /// 获取移库任务起始库位的电气定义的排列层及取档口
    /// </summary>
    /// <param name="taskId"></param>
    /// <param name="column">PLC 密集架物理列号。</param>
    /// <param name="face">PLC 面号，1 为左、2 为右。</param>
    /// <param name="layer"></param>
    /// <param name="sectNo"></param>
    /// <param name="colNoInSect"></param>
    /// <param name="doorNo"></param>
    /// <param name="failedReason"></param>
    /// <returns></returns>
    public bool GetSrcPlcCellXYZOfMoveTask(
        int taskId,
        out ushort column,
        out ushort face,
        out ushort layer,
        out ushort sectNo,
        out ushort colNoInSect,
        out int cellSpecsValue,
        out string failedReason)
    {
        column = 0;
        face = 0;
        layer = 0;
        sectNo = 0;
        colNoInSect = 0;
        cellSpecsValue = 0;
        failedReason = string.Empty;

        try
        {
            DispatchTask task = _taskManager.GetDispatchTaskByTaskIdAsync(taskId).Result;
            if (task == null)
            {
                failedReason = $"根据调度任务Id({taskId})查询调度任务信息失败";
                return false;
            }

            string startNodeCode = task.StartNode;  //移库任务，起始设备是库位
            string endNodeCode = task.EndNode;      //移库任务，终止设备是库位

            string[] sections = startNodeCode.Split("-");
            if (sections.Length != 3)
            {
                failedReason = $"移库任务的起始设备为库位，设备码格式应为zz-xx-yy，但该任务起始设备为{startNodeCode}，格式错误";
                return false;
            }

            if (!ushort.TryParse(sections[0], out ushort r))
            {
                failedReason = $"移库任务起始库位为{startNodeCode}，参数排{sections[0]}无法转换成整数";
                return false;
            }

            if (!ushort.TryParse(sections[1], out ushort c))
            {
                failedReason = $"移库任务起始库位为{startNodeCode}，参数列{sections[1]}无法转换成整数";
                return false;
            }

            if (!ushort.TryParse(sections[2], out ushort l))
            {
                failedReason = $"移库任务起始库位为{startNodeCode}，参数层{sections[2]}无法转换成整数";
                return false;
            }

            DispatchCell cell = _cellRepository.FindByWmsCellXYZAsync(r, c, l).Result;
            if (cell == null)
            {
                failedReason = $"移库任务{taskId}的起始库位为{startNodeCode}，但此库位未定义";
                return false;
            }

            DahSpecs specs = _dahSpecsRepository.FindBySpecsCodeAsync(cell.CellSpecs).Result;
            if (specs == null)
            {
                failedReason = $"移库任务{taskId}的起始库位的规格{cell.CellSpecs}不存在";
                return false;
            }

            if (!TryGetPlcRackPosition(cell.Row, out column, out face, out failedReason))
                return false;
            layer = (ushort)cell.LayerForPlc;
            sectNo = (ushort)cell.SectNoForPlc;
            colNoInSect = (ushort)cell.ColNoInSectForPlc;
            cellSpecsValue = GetOrderProductNumber(task, column, face);

            return true;
        }
        catch (Exception ex)
        {
            failedReason = $"查询移库任务的起始PLC库位失败：{ex.Message}";
            return false;
        }
    }

    /// <summary>
    /// 获取移库任务终止库位的电气定义的排列层及取档口
    /// </summary>
    /// <param name="taskId"></param>
    /// <param name="column">PLC 密集架物理列号。</param>
    /// <param name="face">PLC 面号，1 为左、2 为右。</param>
    /// <param name="layer"></param>
    /// <param name="sectNo"></param>
    /// <param name="colNoInSect"></param>
    /// <param name="doorNo"></param>
    /// <param name="failedReason"></param>
    /// <returns></returns>
    public bool GetTgtPlcCellXYZOfMoveTask(
        int taskId,
        out ushort column,
        out ushort face,
        out ushort layer,
        out ushort sectNo,
        out ushort colNoInSect,
        out int cellSpecsValue,
        out string failedReason)
    {
        column = 0;
        face = 0;
        layer = 0;
        sectNo = 0;
        colNoInSect = 0;
        cellSpecsValue = 0;
        failedReason = string.Empty;

        try
        {
            DispatchTask task = _taskManager.GetDispatchTaskByTaskIdAsync(taskId).Result;
            if (task == null)
            {
                failedReason = $"根据调度任务Id({taskId})查询调度任务信息失败";
                return false;
            }

            string startNodeCode = task.StartNode;  //移库任务，起始设备是库位
            string endNodeCode = task.EndNode;      //移库任务，终止设备是库位

            string[] sections = endNodeCode.Split("-");
            if (sections.Length != 3)
            {
                failedReason = $"移库任务的终止设备为库位，设备码格式应为zz-xx-yy，但该任务终止设备为{endNodeCode}，格式错误";
                return false;
            }

            if (!ushort.TryParse(sections[0], out ushort r))
            {
                failedReason = $"移库任务终止库位为{endNodeCode}，参数排{sections[0]}无法转换成整数";
                return false;
            }

            if (!ushort.TryParse(sections[1], out ushort c))
            {
                failedReason = $"移库任务终止库位为{endNodeCode}，参数列{sections[1]}无法转换成整数";
                return false;
            }

            if (!ushort.TryParse(sections[2], out ushort l))
            {
                failedReason = $"移库任务终止库位为{endNodeCode}，参数层{sections[2]}无法转换成整数";
                return false;
            }

            DispatchCell cell = _cellRepository.FindByWmsCellXYZAsync(r, c, l).Result;
            if (cell == null)
            {
                failedReason = $"移库任务{taskId}的终止库位为{endNodeCode}，但此库位未定义";
                return false;
            }

            DahSpecs specs = _dahSpecsRepository.FindBySpecsCodeAsync(cell.CellSpecs).Result;
            if (specs == null)
            {
                failedReason = $"移库任务{taskId}的终止库位的规格{cell.CellSpecs}不存在";
                return false;
            }

            if (!TryGetPlcRackPosition(cell.Row, out column, out face, out failedReason))
                return false;
            layer = (ushort)cell.LayerForPlc;
            sectNo = (ushort)cell.SectNoForPlc;
            colNoInSect = (ushort)cell.ColNoInSectForPlc;
            cellSpecsValue = GetOrderProductNumber(task, column, face);

            return true;
        }
        catch (Exception ex)
        {
            failedReason = $"查询移库任务的终止PLC库位失败：{ex.Message}";
            return false;
        }
    }

    /// <summary>
    /// 获取出库任务目标库位的电气定义的排列层以及取档口
    /// </summary>
    /// <param name="taskId"></param>
    /// <param name="column">PLC 密集架物理列号。</param>
    /// <param name="face">PLC 面号，1 为左、2 为右。</param>
    /// <param name="layer"></param>
    /// <param name="sectNo"></param>
    /// <param name="colNoInSect"></param>
    /// <param name="doorNo"></param>
    /// <param name="failedReason"></param>
    /// <returns></returns>
    public bool GetPlcCellXYZOfStockOutTask(
        int taskId,
        out ushort column,
        out ushort face,
        out ushort layer,
        out ushort sectNo,
        out ushort colNoInSect,
        out int cellSpecsValue,
        out ushort doorNo,
        out string failedReason)
    {
        column = 0;
        face = 0;
        layer = 0;
        sectNo = 0;
        colNoInSect = 0;
        cellSpecsValue = 0;
        doorNo = 0;
        failedReason = string.Empty;

        try
        {
            DispatchTask task = _taskManager.GetDispatchTaskByTaskIdAsync(taskId).Result;
            if (task == null)
            {
                failedReason = $"根据调度任务Id({taskId})查询调度任务信息失败";
                return false;
            }

            string startNodeCode = task.StartNode;  //出库任务，起始设备为库位
            string endNodeCode = task.EndNode;      //出库任务，终止设备不是库位

            if (!CanUseDoorInCurrentPlcMode(endNodeCode, out failedReason))
                return false;

            if (!ushort.TryParse(endNodeCode, out doorNo))
            {
                failedReason = $"出库任务的终止设备非库位，设备码可以转换成整型，但该任务终止设备为{endNodeCode}，无法转换成整型";
                return false;
            }

            string[] sections = startNodeCode.Split("-");
            if (sections.Length != 3)
            {
                failedReason = $"出库任务的起始设备为库位，设备码格式应为zz-xx-yy，但该任务起始设备为{startNodeCode}，格式错误";
                return false;
            }

            if (!ushort.TryParse(sections[0], out ushort r))
            {
                failedReason = $"出库任务起始库位为{startNodeCode}，参数排{sections[0]}无法转换成整数";
                return false;
            }

            if (!ushort.TryParse(sections[1], out ushort c))
            {
                failedReason = $"出库任务起始库位为{startNodeCode}，参数列{sections[1]}无法转换成整数";
                return false;
            }

            if (!ushort.TryParse(sections[2], out ushort l))
            {
                failedReason = $"出库任务起始库位为{startNodeCode}，参数层{sections[2]}无法转换成整数";
                return false;
            }

            DispatchCell cell = _cellRepository.FindByWmsCellXYZAsync(r, c, l).Result;
            if (cell == null)
            {
                failedReason = $"出库任务{taskId}的起始库位为{startNodeCode}，但此库位未定义";
                return false;
            }

            DahSpecs specs = _dahSpecsRepository.FindBySpecsCodeAsync(cell.CellSpecs).Result;
            if (specs == null)
            {
                failedReason = $"出库任务{taskId}的起始库位的规格{cell.CellSpecs}不存在";
                return false;
            }

            if (!TryGetPlcRackPosition(cell.Row, out column, out face, out failedReason))
                return false;
            layer = (ushort)cell.LayerForPlc;
            sectNo = (ushort)cell.SectNoForPlc;
            colNoInSect = (ushort)cell.ColNoInSectForPlc;
            cellSpecsValue = GetOrderProductNumber(task, column, face);

            return true;
        }
        catch (Exception ex)
        {
            failedReason = $"查询出库任务的PLC目标库位信息失败：{ex.Message}";
            return false;
        }
    }

    /// <summary>
    /// 获取盘点任务的PLC定义的排列层
    /// </summary>
    /// <param name="taskId"></param>
    /// <param name="startColumn">盘点起点的 PLC 密集架物理列号。</param>
    /// <param name="startFace">盘点起点的面号，1 为左、2 为右。</param>
    /// <param name="startRow">起点 PLC 排号，用于反查 DB501 盘点反馈。</param>
    /// <param name="col"></param>
    /// <param name="startLayer"></param>
    /// <param name="failedReason"></param>
    /// <returns></returns>
    public bool GetPlcCellXYZOfCheckTask(
        int taskId,
        out ushort startColumn,
        out ushort startFace,
        out ushort startRow,
        out ushort startLayer,
        out ushort startSectNo,
        out ushort startColNoInSect,
        out int startCellSpecsVal,
        out ushort endRow,
        out ushort endLayer,
        out ushort endSectNo,
        out ushort endColNoInSect,
        out int endCellSpecsVal,
        out string failedReason)
    {
        startColumn = 0;
        startFace = 0;
        startRow = 0;
        startLayer = 0;
        startSectNo = 0;
        startColNoInSect = 0;
        startCellSpecsVal = 0;
        endRow = 0;
        endLayer = 0;
        endSectNo = 0;
        endColNoInSect = 0;
        endCellSpecsVal = 0;
        failedReason = string.Empty;

        try
        {
            DispatchTask task = _taskManager.GetDispatchTaskByTaskIdAsync(taskId).Result;
            if (task == null)
            {
                failedReason = $"根据调度任务Id({taskId})查询调度任务信息失败";
                return false;
            }

            string startNodeCode = task.StartNode;  //盘点任务，起始设备为库位
            string endNodeCode = task.EndNode;      //盘点任务，终止设备为库位

            string[] sections = startNodeCode.Split("-");
            if (sections.Length != 3)
            {
                failedReason = $"盘点任务的起点设备为库位，设备码格式应为zz-xx-yy，但该任务起点设备为{startNodeCode}，格式错误";
                return false;
            }

            if (!ushort.TryParse(sections[0], out ushort sr))
            {
                failedReason = $"盘点任务起点库位为{startNodeCode}，参数排{sections[0]}无法转换成整数";
                return false;
            }

            if (!ushort.TryParse(sections[1], out ushort sc))
            {
                failedReason = $"盘点任务起点库位为{startNodeCode}，参数列{sections[1]}无法转换成整数";
                return false;
            }

            if (!ushort.TryParse(sections[2], out ushort sl))
            {
                failedReason = $"盘点任务起点库位为{startNodeCode}，参数层{sections[2]}无法转换成整数";
                return false;
            }

            DispatchCell cell = _cellRepository.FindByWmsCellXYZAsync(sr, sc, sl).Result;
            if (cell == null)
            {
                failedReason = $"盘点任务{taskId}的起点库位为{startNodeCode}，但此库位未定义";
                return false;
            }

            DahSpecs specs = _dahSpecsRepository.FindBySpecsCodeAsync(cell.CellSpecs).Result;
            if (specs == null)
            {
                failedReason = $"盘点任务{taskId}的起点库位的规格{cell.CellSpecs}不存在";
                return false;
            }

            if (!TryGetPlcRackPosition(cell.Row, out startColumn, out startFace, out failedReason))
                return false;

            startRow = (ushort)cell.RowForPlc;
            startLayer = (ushort)cell.LayerForPlc;
            startSectNo = (ushort)cell.SectNoForPlc;
            startColNoInSect = (ushort)cell.ColNoInSectForPlc;
            startCellSpecsVal = Db500GantryCommand.ProductNumberForRack(startColumn, startFace);

            sections = endNodeCode.Split("-");
            if (sections.Length != 3)
            {
                failedReason = $"盘点任务的终点设备为库位，设备码格式应为zz-xx-yy，但该任务终点设备为{endNodeCode}，格式错误";
                return false;
            }

            if (!ushort.TryParse(sections[0], out ushort er))
            {
                failedReason = $"盘点任务终点库位为{endNodeCode}，参数排{sections[0]}无法转换成整数";
                return false;
            }

            if (!ushort.TryParse(sections[1], out ushort ec))
            {
                failedReason = $"盘点任务终点库位为{endNodeCode}，参数列{sections[1]}无法转换成整数";
                return false;
            }

            if (!ushort.TryParse(sections[2], out ushort el))
            {
                failedReason = $"盘点任务终点库位为{endNodeCode}，参数层{sections[2]}无法转换成整数";
                return false;
            }

            cell = _cellRepository.FindByWmsCellXYZAsync(er, ec, el).Result;
            if (cell == null)
            {
                failedReason = $"盘点任务{taskId}的终点库位为{endNodeCode}，但此库位未定义";
                return false;
            }

            specs = _dahSpecsRepository.FindBySpecsCodeAsync(cell.CellSpecs).Result;
            if (specs == null)
            {
                failedReason = $"盘点任务{taskId}的终点库位的规格{cell.CellSpecs}不存在";
                return false;
            }

            endRow = (ushort)cell.RowForPlc;
            endLayer = (ushort)cell.LayerForPlc;
            endSectNo = (ushort)cell.SectNoForPlc;
            endColNoInSect = (ushort)cell.ColNoInSectForPlc;
            // DB500 未提供终点面号，DB501 盘点反馈按同一排、层反查库位。
            if (sr != er || sl != el || startRow != endRow || startLayer != endLayer)
            {
                failedReason = "盘点起点和终点必须在同一面、同一层";
                return false;
            }

            endCellSpecsVal = startCellSpecsVal;
            return true;
        }
        catch (Exception ex)
        {
            failedReason = $"查询盘点任务的PLC起止库位失败：{ex.Message}";
            return false;
        }
    }

    /// <summary>
    /// 获取被指定调度任务占用的缓存位
    /// </summary>
    /// <param name="job">调度任务Job</param>
    /// <param name="cachePos"></param>
    /// <param name="failedReason"></param>
    /// <returns></returns>
    public bool GetCacheOccupiedByJob(DispatchJob job, out byte cachePos, out string failedReason)
    {
        cachePos = 255;
        failedReason = string.Empty;

        DispatchOrder order = _orderManager.GetDispatchOrderByOrderCodeAsync(job.OrderCode).GetAwaiter().GetResult();
        if (order == null)
        {
            failedReason = $"根据订单号{job.OrderCode}，查询不到对应的订单信息";
            return false;
        }

        if (string.IsNullOrEmpty(order.PlateSpecs))
        {
            failedReason = $"根据订单号{job.OrderCode}查询到的订单没有携带档案盒规格信息";
            return false;
        }

        DispatchCache cache;
        bool r = _cacheManager.GetCacheByTaskId(job.TaskId, out cache);
        if (!r)
        {
            failedReason = $"根据调度任务Id:{job.TaskId}，查询缓存位失败";
            return false;
        }

        if (cache == null)
        {
            //failedReason = $"根据调度任务Id:{job.TaskId}，查询不到占用的缓存位";
            //return false;
            cachePos = 0;  //存在不分配缓存位的情况，表示不经过缓存位，直接进行出入库或移库
            return true; 
        }

        if (cache.Specs != order.PlateSpecs)
        {
            failedReason = $"被调度任务Id:{job.TaskId}占用的{cache.CachePos}号缓存位规格为{cache.Specs}，与对应订单要求的规格{order.PlateSpecs}不一致";
            return false;
        }

        cachePos = cache.CachePos;
        return true;
    }

    /// <summary>
    /// 获取指定设备节点的指令地址
    /// </summary>
    /// <param name="nodeCode"></param>
    /// <param name="plcName"></param>
    /// <param name="tagName"></param>
    /// <param name="failedReason"></param>
    /// <returns></returns>
    public bool GetPlcCmdTagAddrOfNode(string nodeCode, out string plcName, out string tagName, out string failedReason)
    {
        plcName = string.Empty;
        tagName = string.Empty;
        if (!CanUseDoorInCurrentPlcMode(nodeCode, out failedReason))
            return false;

        DispatchNode node = _nodeManager.GetNodeByNodeCodeAsync(nodeCode).Result;
        if (node == null)
        {
            failedReason = $"执行设备{nodeCode}不存在";
            return false;
        }

        string[] sects = node.CmdTagName.Split(".");
        if (sects.Length != 2 || sects[0] == "" || sects[1] == "")
        {
            failedReason = $"设备{node.NodeCode}的指令地址设置错误，应为\"plcName.tagName\"，但实际为{node.CmdTagName}";
            return false;
        }

        plcName = sects[0];
        tagName = sects[1];
        return true;
    }

    /// <summary>
    /// 获取指定设备节点的指令反馈地址
    /// </summary>
    /// <param name="nodeCode"></param>
    /// <param name="plcName"></param>
    /// <param name="tagName"></param>
    /// <param name="failedReason"></param>
    /// <returns></returns>
    public bool GetPlcResponseTagAddrOfNode(string nodeCode, out string plcName, out string tagName, out string failedReason)
    {
        plcName = string.Empty;
        tagName = string.Empty;
        if (!CanUseDoorInCurrentPlcMode(nodeCode, out failedReason))
            return false;

        DispatchNode node = _nodeManager.GetNodeByNodeCodeAsync(nodeCode).Result;
        if (node == null)
        {
            failedReason = $"执行设备{nodeCode}不存在";
            return false;
        }

        string[] sects = node.ResponseTagName.Split(".");
        if (sects.Length != 2 || sects[0] == "" || sects[1] == "")
        {
            failedReason = $"设备{node.NodeCode}的反馈地址设置错误，应为\"plcName.tagName\"，但实际为{node.ResponseTagName}";
            return false;
        }

        plcName = sects[0];
        tagName = sects[1];
        return true;
    }

    /// <summary>拦截切换到真机后仍留在队列中的本地膜料门任务。</summary>
    private bool CanUseDoorInCurrentPlcMode(string nodeCode, out string failedReason)
    {
        failedReason = string.Empty;
        if (_options.Value.PlcSimulation || !DoorConfiguration.IsSimulationOnly(nodeCode))
            return true;

        failedReason = $"柜门 {nodeCode} 仅用于本地 PLC 模拟";
        return false;
    }

    /// <summary>从持久化订单读取产品号。旧订单按当前库位规则推导，指定值与库区不符时报错。</summary>
    private int GetOrderProductNumber(DispatchTask task, ushort column, ushort face)
    {
        DispatchOrder order = _orderManager.GetDispatchOrderByOrderCodeAsync(task.OrderCode).GetAwaiter().GetResult()
            ?? throw new InvalidOperationException($"调度订单 {task.OrderCode} 不存在，无法确定 PLC 产品号");
        int expected = Db500GantryCommand.ProductNumberForRack(column, face);
        if (order.ProductType is int supplied && supplied != expected)
            throw new InvalidOperationException($"订单 {task.OrderCode} 的产品号 {supplied} 与第 {column} 列第 {face} 面的产品号 {expected} 不一致");

        return order.ProductType ?? expected;
    }

    /// <summary>按密集架配置把业务排号转换成 DB500 的物理列和左右面。</summary>
    private bool TryGetPlcRackPosition(int row, out ushort column, out ushort face, out string failedReason)
    {
        column = 0;
        face = 0;
        int rackColumn = _mjjManager.GetMjjColFromWmsCellRow(row);
        int rackFace = _mjjManager.GetMjjZYNoFromCellRow(row);
        if (rackColumn < 1 || rackColumn > byte.MaxValue || rackFace < 1 || rackFace > 2)
        {
            failedReason = $"库位排号{row}无法映射到有效的密集架列和面";
            return false;
        }

        if (!_mjjManager.IsMjjPosCanReach((byte)rackColumn, (byte)rackFace, out failedReason))
            return false;

        column = (ushort)rackColumn;
        face = (ushort)rackFace;
        return true;
    }
}
