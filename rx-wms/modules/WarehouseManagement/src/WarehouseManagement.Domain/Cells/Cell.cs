using Serilog;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Volo.Abp;
using Volo.Abp.Domain.Entities.Auditing;
using Volo.Abp.MultiTenancy;
using Volo.Abp.Validation;

namespace WarehouseManagement.Cells
{
    public class Cell : FullAuditedAggregateRoot<int>, IMultiTenant
    {
        private Cell()
        {
            //SetIntProperties();

        }
        public Cell(string cellCode, string cellType, string cellName, int warehouseId = 0)
        {
            SetIntProperties();
            SetProperties(cellCode, cellType,cellName, warehouseId); 

        }
        public Cell(string cellCode, string cellType, string cellName, string cellGroup
     , int cell_x, int cell_y, int cell_z, string cellStorageType, string deviceCode
     , string customCode, string cellModel, int warehouseId = 0)
        {
            SetIntProperties();
            CellCode = cellCode;
            CellType = Enum.Parse<CellType>(cellType);
            CellName = cellName;
            CellGroup = cellGroup;
            Cell_x = cell_x;
            Cell_y = cell_y;
            Cell_z = cell_z;
            CellStorageType = cellStorageType;
            DeviceCode = deviceCode;
            CustomCode = customCode;
            CellModel = cellModel;
        }
        public void Update(string cellCode, string cellType, string cellName,int warehouseId = 0)
        {
            SetProperties(cellCode, cellType, cellName, warehouseId);
        }
        public void Update(string cellName, string cellCode, string cellType)
        {
            CellName = cellName;
            CellCode = cellCode;
            CellType = Enum.Parse<CellType>(cellType);
        }
        public void SetProperties(string cellCode, string cellType, string cellName, int warehouseId = 0)
        {
            CellCode = cellCode;
            CellType = Enum.Parse<CellType>(cellType); 
            WarehouseId= warehouseId;
            // 柜门使用设备/柜门编码，不参与货架“排-列-层”坐标解析。
            if (CellType == CellType.Station)
            {
                if (string.IsNullOrWhiteSpace(cellCode))
                {
                    throw new UserFriendlyException("柜门库位编码不能为空");
                }

                CellGroup = CellCode;
                CellName = cellName;
                DeviceCode = CellCode;
                return;
            }

            if (CellType == CellType.Cell || CellType == CellType.CTUCell || CellType == CellType.WallCell)
            {
                if (CellType == CellType.Cell && TryParsePhysicalCellCode(cellCode, out var coordinates))
                {
                    // 已迁移记录保留历史坐标；新记录同步填充兼容字段，完整地址以 CellCode 为准。
                    if (Cell_x == 0 && Cell_y == 0 && Cell_z == 0)
                    {
                        Cell_x = coordinates[0];
                        Cell_y = coordinates[3];
                        Cell_z = coordinates[2];
                    }
                    CellCode = FormatPhysicalCellCode(coordinates);
                    CellName = CellCode;
                    return;
                }

                var cellXYZ =cellCode.Split('-');
                if (cellXYZ.Length == 3)
                {
                    try
                    {
                    Cell_x = Convert.ToInt32(cellXYZ[0]);
                    Cell_y = Convert.ToInt32(cellXYZ[1]);
                    Cell_z = Convert.ToInt32(cellXYZ[2]);
                    }
                    catch (Exception)
                    {

                        throw new UserFriendlyException("库位录入数据不符合规范，包含非数字");
                    }

                    CellGroup = CellCode;
                    CellName = cellName;
                }
                else
                {
                    throw new UserFriendlyException("库位录入数据不符合规范，格式为：00-00-00");
                }

            }
            else
            {
                throw new UserFriendlyException("库位类型错误");
            }

        }
        /// <summary>
        /// 设置初始属性
        /// </summary>
        public void SetIntProperties()
        {
            //WarehouseId = 1;
            //CellType = "Cell";
            CellInout = "InOut";
            CellModel = "Inch3";
            //CellStatus = "Nohave";
            //RunStatus = "Enable";
            CellForkType = "Normal";
            ShelfType = "Single";
            CellStorageType = "SinglePallet";
            LaneWay = "1";
            CellGroup = CellCode;
            DeviceCode = "18001";
            SetCellStatus("Nohave");
            SetRunStatus("Enable");
        }

        /// <summary>
        /// 设置运行状态
        /// </summary>
        /// <param name="runStatus"></param>
        public void SetRunStatus(string runStatus)
        {
            RunStatus = Enum.Parse<CellRunStatus>(runStatus);
            Log.Debug($"Cell:{CellCode} RunStatus is set {runStatus} Method:{System.Reflection.MethodBase.GetCurrentMethod().Name}");
        }
        public void SetCellStatus(string cellStatus)
        {
            CellStatus = Enum.Parse<CellStatus>(cellStatus);
            Log.Debug($"Cell:{CellCode} CellStatus is set {cellStatus} Method:{System.Reflection.MethodBase.GetCurrentMethod().Name}");
            //Log.Warning($"库位:{CellCode}的库位状态设置为{cellStatus}。方法名：{System.Reflection.MethodBase.GetCurrentMethod().Name}");
        }
        public void EnsureCanStockIn()
        {
            if (!string.IsNullOrWhiteSpace(MaterialCode))
            {
                throw new UserFriendlyException("该库位已有物料，无法入库");
            }
        }
        public void EnsureCanStockIn(string materialCode)
        {
            if (!string.IsNullOrWhiteSpace(MaterialCode) &&
                !string.Equals(MaterialCode, materialCode?.Trim(), StringComparison.Ordinal))
            {
                throw new UserFriendlyException("该库位已有其他物料，无法入库");
            }
        }
        public void EnsureCanStockOut()
        {
            if (string.IsNullOrWhiteSpace(MaterialCode))
            {
                throw new UserFriendlyException("该库位无物料，无法出库");
            }
        }
        public int WarehouseId { get; set; }
        public int? AreaId { get; set; }
        public int? LogicId { get; set; }
        public string CellName { get; set; }
        /// <summary>货架物理库位码为列-面-层-节-位，兼容原三段库位码和柜门码。</summary>
        public string CellCode { get; set; }

        /// <summary>将合法的五段物理码统一为无前导零的地址，便于精确查询。</summary>
        internal static bool TryNormalizePhysicalCellCode(string code, out string normalized)
        {
            normalized = null;
            if (!TryParsePhysicalCellCode(code, out var coordinates))
                return false;

            normalized = FormatPhysicalCellCode(coordinates);
            return true;
        }

        /// <summary>将物理坐标按列-面-层-节-位拼接为标准地址。</summary>
        private static string FormatPhysicalCellCode(ushort[] coordinates) =>
            FormattableString.Invariant($"{coordinates[0]}-{coordinates[1]}-{coordinates[2]}-{coordinates[3]}-{coordinates[4]}");

        /// <summary>读取五段物理坐标；列在 1～255，面为 1 或 2，其余段为正的 UInt16。</summary>
        public static bool TryParsePhysicalCellCode(string code, out ushort[] coordinates)
        {
            coordinates = null;
            if (string.IsNullOrEmpty(code) || code.Length > 50)
                return false;

            var segments = code.Split('-');
            if (segments.Length != 5)
                return false;

            var parts = new ushort[5];
            for (int i = 0; i < parts.Length; i++)
            {
                if (!ushort.TryParse(segments[i], NumberStyles.None, CultureInfo.InvariantCulture, out parts[i]) || parts[i] == 0)
                    return false;
            }

            if (parts[0] > byte.MaxValue || parts[1] is not (1 or 2))
                return false;

            coordinates = parts;
            return true;
        }
        public CellType CellType { get; set; }
        public string DeviceCode { get; set; }
        public int Cell_z { get; set; }
        public int Cell_x { get; set; }
        public int Cell_y { get; set; }
        /// <summary>
        /// CTU库一般为InOut  入库分拨墙设置为In  出库分拨墙设置为Out
        /// </summary>
        public string CellInout { get; set; }
        /// <summary>
        /// 
        /// </summary>
        public string CellModel { get; set; }
        /// <summary>
        /// 当前存放物料码；空值表示无货。
        /// </summary>
        public string MaterialCode { get; set; }
        public CellStatus CellStatus { get; private set; }
        public CellRunStatus RunStatus { get; private set; }
        public string CellForkType { get; set; }
        public string CellLogicalName { get; set; }
        public string LaneWay { get; set; }
        public string CellGroup { get; set; }
        public string CellFlag { get; set; }
        public string ShelfType { get; set; }
        public string ShelfNeighbour { get; set; }
        /// <summary>
        /// 对应料箱容器类型 CtnrCode
        /// </summary>
        public string CellStorageType { get; set; }
        public int CellWidth { get; set; }
        public int CellHeight { get; set; }
        public string LockCellId { get; set; }
        public string BelongArea { get; set; }
        public Guid? TenantId { get; set; }
        /// <summary>
        /// 客户自定义编码
        /// </summary>
        public string CustomCode { get; set; }
        /// <summary>
        /// 分拨墙控制器IP
        /// </summary>
        public string ControllerIP { get; set; }
        /// <summary>
        /// 分拨墙控制器端口
        /// </summary>
        public string ChannelPort { get; set; }
        /// <summary>
        /// 标签灯位置ID
        /// </summary>
        public int LightPosition { get; set; }
        /// <summary>
        /// 是否需要出库确认当位CellInout出库位，OutConfirm为1  出库需要确认
        /// </summary>
        public int OutConfirm { get; set; }
    }
}
