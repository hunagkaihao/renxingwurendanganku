using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Lion.AbpPro.ConfigurationOptions;
using Microsoft.Extensions.Options;
using Volo.Abp;
using Volo.Abp.Settings;
using Lion.AbpPro.Settings.Dtos;
using Lion.AbpPro.Settings;
using WarehouseManagement.WcsTasks;

namespace WarehouseManagement.Cells
{
    public class CellManager : CellDomainService
    {
        private readonly ICellRepository _cellRepository;
        private readonly ISettingAppService _settingDefinitionManager;
        /// <summary>读取 WCS 的物理库位顺序。</summary>
        private readonly WcsApiManager _wcsApiManager;
        //private readonly IDistributedCache<Cell> _cache;//设置缓存

        //    public CellManager(
        //ICellRepository CellRepository,
        //IDistributedCache<CellDto> cache)
        //    {
        //        _CellRepository = CellRepository;
        //        _cache = cache;
        //    }
        public bool ZBigToSmall { get; set; }
        public bool YBigToSmall { get; set; }
        public bool XBigToSmall { get; set; }
        //public bool WCSEnable { get; set; }
        public CellManager(
            ICellRepository cellRepository , IOptionsSnapshot<AllocationRulesOptions> options , ISettingAppService settingDefinitionManager,
            WcsApiManager wcsApiManager)
        {
            _cellRepository = cellRepository;
            ZBigToSmall = options.Value.ZBigToSmall;
            YBigToSmall = options.Value.YBigToSmall;
            XBigToSmall = options.Value.XBigToSmall;
            _settingDefinitionManager = settingDefinitionManager;
            _wcsApiManager = wcsApiManager;
        }

        /// <summary>
        /// 创建字典类型
        /// </summary>
        /// <param name="code"></param>
        /// <param name="displayText"></param>
        /// <param name="description"></param>
        public async Task<Cell> CreateAsync(string cellCode, string cellType, string cellName, int warehouseId = 1, string cellModel = null)
        {
            string legacyCode = GetLegacyCodeForNewCell(cellCode, cellType);
            if (await FindStockCellByCodeAsync(cellCode) != null)
            {
                throw new UserFriendlyException(message: "库位编码已存在");
            }
            var entity = new Cell(legacyCode ?? cellCode, cellType, cellName, warehouseId);
            if (legacyCode != null)
                entity.Update(cellCode, cellType, cellName, warehouseId);
            if (!string.IsNullOrWhiteSpace(cellModel))
            {
                entity.CellModel = cellModel;
            }
            return await _cellRepository.InsertAsync(entity);
        }
        /// <summary>
        /// 自定义创建
        /// </summary>
        /// <returns></returns>
        public async Task<Cell> CustomCreateAsync(string cellCode, string cellType, string cellName, string cellGroup
            , int cell_x, int cell_y, int cell_z, string cellStorageType, string deviceCode, string customCode, string cellModel, int warehouseId = 0)
        {
            string legacyCode = GetLegacyCodeForNewCell(cellCode, cellType);
            if (await FindStockCellByCodeAsync(cellCode) != null)
            {
                throw new UserFriendlyException(message: "库位编码已存在");
            }
        var entity = new Cell(cellCode, cellType, cellName, cellGroup, cell_x,
            cell_y, cell_z, cellStorageType, deviceCode, customCode, cellModel, warehouseId);
            if (legacyCode != null)
                entity.Update(legacyCode, cellType, cellName, warehouseId);
            if (cellType == nameof(CellType.Cell) && Cell.TryNormalizePhysicalCellCode(cellCode, out var normalized))
            {
                entity.Update(normalized, cellType, cellName, warehouseId);
                entity.CellGroup = cellGroup;
            }
            return await _cellRepository.InsertAsync(entity);
        }

        /// <summary>按五个物理坐标上限导入 WCS 已登记库位，规格沿用 WCS 的膜料、粒料分区。</summary>
        public async Task InitializePhysicalRackAsync(ushort column, ushort face, ushort layer, ushort section, ushort position)
        {
            if (column is 0 or > byte.MaxValue || face is not (1 or 2) || layer == 0 || section == 0 || position == 0)
                throw new UserFriendlyException("请填写有效的列、面、层、节、位上限");

            const int warehouseId = 1;
            var film = await _wcsApiManager.GetRackStorageOrderAsync(warehouseId, "ML");
            var pellets = await _wcsApiManager.GetRackStorageOrderAsync(warehouseId, "LL");
            var locations = film.Select(code => (Code: code, Model: "ML"))
                .Concat(pellets.Select(code => (Code: code, Model: "LL"))).Where(location =>
                    Cell.TryParsePhysicalCellCode(location.Code, out var parts) &&
                    parts[0] <= column && parts[1] <= face && parts[2] <= layer &&
                    parts[3] <= section && parts[4] <= position).ToList();
            if (locations.Count == 0 || locations.Select(location => location.Code).Distinct().Count() != locations.Count)
                throw new UserFriendlyException("初始化范围没有 WCS 库位或存在重复的物理库位");

            foreach (var location in locations)
                await CreateAsync(location.Code, nameof(CellType.Cell), location.Code, warehouseId, location.Model);
        }

        public async Task DeleteAsync(int cellId)
        {
            var entity = await _cellRepository.FindByIdAsync(cellId);
            if (entity == null)
                throw new UserFriendlyException(message: "物品不存在");
            await _cellRepository.DeleteAsync(entity);
        }
        /// <summary>更新库位资料。升级到五段码时，保留同一库位的原坐标和记录 ID。</summary>
        public async Task<Cell> UpdateAsync(int id, string cellName, string cellCode, string cellType, string cellModel = null)
        {
            var entity = await _cellRepository.FindByIdAsync(id);
            if (entity == null)
                throw new UserFriendlyException(message: "物品不存在");
            if (cellType == nameof(CellType.Cell) && Cell.TryNormalizePhysicalCellCode(cellCode, out var physicalCode) &&
                entity.CellCode != physicalCode)
            {
                if (entity.CellType != CellType.Cell ||
                    _wcsApiManager.ResolveWcsStockCell(entity.CellCode).Code != physicalCode)
                    throw new UserFriendlyException("五段库位码必须映射到当前库位");

                var existing = await FindStockCellByCodeAsync(physicalCode);
                if (existing != null && existing.Id != entity.Id)
                    throw new UserFriendlyException("库位编码已存在");
            }
            entity.Update(cellCode, cellType, cellName, entity.WarehouseId);
            if (!string.IsNullOrWhiteSpace(cellModel))
            {
                entity.CellModel = cellModel;
            }
            return await _cellRepository.UpdateAsync(entity);
        }

        /// <summary>
        /// 通过code获取对象
        /// </summary>
        /// <param name="cellCode"></param>
        /// <returns></returns>
        public async Task<Cell> GetByCodeAsync(string cellCode,bool checkEnable=false)
        {
            
            var cellEntity = await FindStockCellByCodeAsync(cellCode);
            if (checkEnable)
            {
                if (cellEntity == null)
                {
                    return null; 
                }
                if (cellEntity.RunStatus != CellRunStatus.Enable || cellEntity.CellStatus != CellStatus.Nohave)
                {
                    return null;
                }
            }
            return cellEntity;
        }

        /// <summary>按实际库位码查找，兼容五段地址与 WCS 三段地址之间的映射。</summary>
        public async Task<Cell> FindStockCellByCodeAsync(string code)
        {
            if (Cell.TryNormalizePhysicalCellCode(code, out var physicalCode))
            {
                var cell = await _cellRepository.FindByCodeAsync(physicalCode);
                if (cell != null)
                    return cell;

                var legacyCode = _wcsApiManager.ResolveWmsStockCellCode(physicalCode);
                return legacyCode == physicalCode ? null : await _cellRepository.FindByCodeAsync(legacyCode);
            }

            var original = await _cellRepository.FindByCodeAsync(code);
            if (original != null || string.IsNullOrEmpty(code))
                return original;

            var mappedCode = _wcsApiManager.ResolveWcsStockCell(code).Code;
            return mappedCode == code ? null : await _cellRepository.FindByCodeAsync(mappedCode);
        }

        /// <summary>已有旧码映射时沿用其历史坐标；新五段库位可直接建档。</summary>
        private string GetLegacyCodeForNewCell(string code, string cellType)
        {
            if (cellType != nameof(CellType.Cell))
                return null;
            if (!Cell.TryNormalizePhysicalCellCode(code, out var physicalCode))
                throw new UserFriendlyException("新货架库位编码须为列-面-层-节-位");

            var legacyCode = _wcsApiManager.ResolveWmsStockCellCode(physicalCode);
            return legacyCode != physicalCode ? legacyCode : null;
        }

        public async Task<Cell> GetByIdAsync(int cellId, bool checkEnable = false)
        {

            var cellEntity = await _cellRepository.FindByIdAsync(cellId);
            if (checkEnable)
            {
                if (cellEntity == null)
                {
                    return null;
                }
                if (cellEntity.RunStatus != CellRunStatus.Enable || cellEntity.CellStatus != CellStatus.Nohave)
                {
                    return null;
                }
            }
            return cellEntity;
        }

        
        

        public async Task<Cell> UpdateShelfAsync(string cellCode)
        {
            var cell= await _cellRepository.FindByCodeAsync(cellCode);
            if (cell == null)
                throw new UserFriendlyException(message: "库位不存在");
            cell.SetRunStatus(CellRunStatus.Enable.ToString());
            cell.SetCellStatus(CellStatus.Have.ToString());
            return await _cellRepository.UpdateAsync(cell);
        }

        public async Task SetAsSelectedAsync(string cellCode)
        {
            var cell = await _cellRepository.FindByCodeAsync(cellCode);
            if (cell == null)
                throw new UserFriendlyException(message: "库位不存在");
            cell.SetRunStatus(CellRunStatus.Selected.ToString());
            await _cellRepository.UpdateAsync(cell);
            //Log.Warning($"库位:{cellCode}的状态设置为Selected。方法名：{System.Reflection.MethodBase.GetCurrentMethod().Name}");
        }
        public async Task SetAsEnableAsync(string cellCode)
        {
            var cell = await _cellRepository.FindByCodeAsync(cellCode);
            if (cell == null)
                throw new UserFriendlyException(message: "库位不存在");
            cell.SetRunStatus(CellRunStatus.Enable.ToString());
            await _cellRepository.UpdateAsync(cell);
            //Log.Warning($"库位:{cellCode}的状态设置为Enable。方法名：{System.Reflection.MethodBase.GetCurrentMethod().Name}");
        }

        public async Task SetSelectedAsync(int cellId)
        {
            var cell = await _cellRepository.FindByIdAsync(cellId);
            if (cell == null)
                throw new UserFriendlyException(message: "库位不存在");
            cell.SetRunStatus(CellRunStatus.Selected.ToString());
            await _cellRepository.UpdateAsync(cell);
            //Log.Warning($"库位:{cell.CellCode}的状态设置为Selected。方法名：{System.Reflection.MethodBase.GetCurrentMethod().Name}");
        }

        /// <summary>在盘点入队事务中批量标记已核对可用的库位为选定，保留库存状态。</summary>
        public async Task SetInventoryCellsSelectedAsync(List<Cell> cells)
        {
            foreach (var cell in cells)
                cell.SetRunStatus(CellRunStatus.Selected.ToString());

            await _cellRepository.UpdateManyAsync(cells);
        }
        public async Task SetAsEnableAsync(int cellId)
        {
            var cell = await _cellRepository.FindByIdAsync(cellId);
            if (cell == null)
                throw new UserFriendlyException(message: "库位不存在");
            cell.SetRunStatus(CellRunStatus.Enable.ToString());
            await _cellRepository.UpdateAsync(cell);
            //Log.Warning($"库位:{cell.CellCode}的状态设置为Enable。方法名：{System.Reflection.MethodBase.GetCurrentMethod().Name}");
        }
        public async Task SetDisableAsync(string cellCode)
        {
            var cell = await _cellRepository.FindByCodeAsync(cellCode);
            if (cell == null)
                throw new UserFriendlyException(message: "库位不存在");
            cell.SetRunStatus(CellRunStatus.Disable.ToString());
            await _cellRepository.UpdateAsync(cell);
            //Log.Warning($"库位:{cell.CellCode}的状态设置为Selected。方法名：{System.Reflection.MethodBase.GetCurrentMethod().Name}");
        }
        /// <summary>
        /// 入库库位设置
        /// </summary>
        /// <param name="cellName"></param>
        /// <returns></returns>
        /// <exception cref="UserFriendlyException"></exception>
        public async Task<Cell> SetAsStockInAsync(string cellName)
        {
            var cell = await _cellRepository.FindByCodeAsync(cellName);
            if (cell == null)
                throw new UserFriendlyException(message: "库位不存在");
            cell.SetRunStatus(CellRunStatus.Enable.ToString());
            cell.SetCellStatus(CellStatus.Have.ToString());
            return await _cellRepository.UpdateAsync(cell);
        }
        public async Task<Cell> SetAsStockInAsync(int cellId)
        {
            var cell = await _cellRepository.FindByIdAsync(cellId);
            if (cell == null)
                throw new UserFriendlyException(message: "库位不存在");
            cell.SetRunStatus(CellRunStatus.Enable.ToString());
            cell.SetCellStatus(CellStatus.Have.ToString());
            return await _cellRepository.UpdateAsync(cell);
        }
        /// <summary>
        /// 出库库位设置
        /// </summary>
        /// <param name="cellName"></param>
        /// <returns></returns>
        /// <exception cref="UserFriendlyException"></exception>
        ///
        public async Task<Cell> SetAsStockOutAsync(string cellName)
        {
            var cell = await _cellRepository.FindByCodeAsync(cellName);
            if (cell == null)
                throw new UserFriendlyException(message: "库位不存在");
            cell.SetRunStatus(CellRunStatus.Enable.ToString());
            cell.SetCellStatus(CellStatus.Nohave.ToString());
            return await _cellRepository.UpdateAsync(cell);
        }
        public async Task<Cell> SetAsStockOutAsync(int cellId)
        {
            var cell = await _cellRepository.FindByIdAsync(cellId);
            if (cell == null)
                throw new UserFriendlyException(message: "库位不存在");
            cell.SetRunStatus(CellRunStatus.Enable.ToString());
            cell.SetCellStatus(CellStatus.Nohave.ToString());
            return await _cellRepository.UpdateAsync(cell);
        }

        public async Task<Cell> SetMaterialCodeAsync(int cellId, string materialCode)
        {
            var cell = await _cellRepository.FindByIdAsync(cellId);
            if (cell == null)
                throw new UserFriendlyException(message: "库位不存在");

            cell.MaterialCode = materialCode;
            return await _cellRepository.UpdateAsync(cell);
        }

        /// <summary>
        /// 根据区域码获取库位清单
        /// </summary>
        /// <param name="areaCode"></param>
        /// <returns></returns>
        /// <exception cref="UserFriendlyException"></exception>
        public async Task<List<int>> GetCellidsByAreaCode(string areaCode)
        {
            // 区域码与库位编码统一为 x-y-z（排-列-层），不补位。
            List<int> iLists = null;
            if (areaCode == "0-0-0")
            {
                //iLists = _cellRepository.GetAll().Where(x => x.CellType == "Cell").Select(x => x.Id).ToList();
                List<Cell> cellsAll = await _cellRepository.GetListAsync(x => x.CellType == CellType.Cell);
                iLists = new List<int>();
                for (int ii = 0; ii < cellsAll.Max(x => x.Cell_z); ii++)
                {
                    for (int i = 1; i < cellsAll.Max(x => x.Cell_y) + 1; i++)
                    {
                        if (Convert.ToBoolean(i % 2))
                        {
                            iLists.AddRange(cellsAll.Where(x => x.Cell_y == i & x.Cell_z == ii).OrderBy(y => y.Cell_x).Select(x => x.Id).ToList());
                        }
                        else
                        {
                            iLists.AddRange(cellsAll.Where(x => x.Cell_y == i & x.Cell_z == ii).OrderByDescending(y => y.Cell_x).Select(x => x.Id).ToList());
                        }
                    }
                }
                return iLists;
            }
            try
            {
                string[] areaCodes = areaCode.Split('-');
                if (areaCodes.Length != 3 ||
                    !int.TryParse(areaCodes[0], out var row) ||
                    !int.TryParse(areaCodes[1], out var column) ||
                    !int.TryParse(areaCodes[2], out var layer))
                {
                    throw new UserFriendlyException("区域编码格式错误");
                }

                // 批量计划页面按“排-列-层”传参；库位编码与实体字段对应为
                // Cell_x=排、Cell_y=列、Cell_z=层。排为 0 表示全部排，
                // 例如 0-2-1 表示第 2 列、第 1 层的全部库位。
                if (row == 0)
                {
                    var cells = await _cellRepository.GetListAsync(cell =>
                        cell.CellType == CellType.Cell &&
                        (column == 0 || cell.Cell_y == column) &&
                        (layer == 0 || cell.Cell_z == layer));

                    return cells
                        .OrderBy(cell => cell.Cell_x)
                        .ThenBy(cell => cell.Cell_y)
                        .ThenBy(cell => cell.Cell_z)
                        .Select(cell => cell.Id)
                        .ToList();
                }

                if (areaCodes[0] != "0")
                {
                    if (areaCodes[2] != "0")
                    {
                        if (areaCodes[1] == "0")
                        {
                            iLists = (await _cellRepository.GetListAsync(x => x.CellType == CellType.Cell & x.Cell_x == Convert.ToInt32(areaCodes[0]) & x.Cell_z == Convert.ToInt32(areaCodes[2]))).OrderBy(y => y.Cell_y).Select(x => x.Id).ToList();
                        }
                        else
                        {
                            iLists = (await _cellRepository.GetListAsync(x => x.CellType == CellType.Cell & x.Cell_x == Convert.ToInt32(areaCodes[0]) & x.Cell_y == Convert.ToInt32(areaCodes[1]) & x.Cell_z == Convert.ToInt32(areaCodes[2]))).Select(x => x.Id).ToList();
                        }
                    }
                    else
                    {
                        if (areaCodes[1] != "0")
                        {
                            iLists = (await _cellRepository.GetListAsync(x => x.CellType == CellType.Cell & x.Cell_x == Convert.ToInt32(areaCodes[0]) & x.Cell_y == Convert.ToInt32(areaCodes[1]))).OrderBy(y => y.Cell_z).Select(x => x.Id).ToList();
                        }
                        else
                        {
                            List<Cell> cells = await _cellRepository.GetListAsync(x => x.CellType == CellType.Cell & x.Cell_x == Convert.ToInt32(areaCodes[0]));
                            iLists = new List<int>();
                            for (int i = 1; i < cells.Max(x => x.Cell_z) + 1; i++)
                            {
                                if (Convert.ToBoolean(i % 2))
                                {
                                    iLists.AddRange(cells.Where(x => x.Cell_z == i).OrderBy(y => y.Cell_y).Select(x => x.Id).ToList());
                                }
                                else
                                {
                                    iLists.AddRange(cells.Where(x => x.Cell_z == i).OrderByDescending(y => y.Cell_y).Select(x => x.Id).ToList());
                                }
                            }
                            //iLists = _cellRepository.GetAll().Where(x => x.CellType == "Cell" & x.Cell_z == Convert.ToInt32(areaCodes[0])).Select(x => x.Id).ToList();
                            //增加排序进行S扫描
                        }
                    }

                }
                return iLists;
            }
            catch (Exception)
            {

                throw new UserFriendlyException("操作失败", "区域编码错误");
            }

        }

        public async Task<List<int>> OrderCellidsByIds(List<int> ids)
        {
            if (ids == null || ids.Count == 0)
            {
                return new List<int>();
            }

            List<int> iLists = (await _cellRepository.GetListAsync(x => ids.Contains(x.Id) && x.CellType == CellType.Cell)).OrderBy(o => o.Cell_z).ThenBy(o => o.Cell_y).ThenBy(o => o.Cell_x).Select(x => x.Id).ToList();
            return iLists;
        }
        /// <summary>
        /// 根据区域码获取库位清单
        /// </summary>
        /// <param name="areaCode"></param>
        /// <returns></returns>
        /// <exception cref="UserFriendlyException"></exception>
        public async Task<List<Cell>> GetCellsByAreaCode(string areaCode)
        {
            var parts = areaCode?.Split('-');
            if (parts?.Length == 5)
                return await GetCellsByPhysicalAreaAsync(parts);

            // 兼容历史盘点计划的排-列-层区域码。
            List<Cell> iLists = null;
            if (areaCode == "0-0-0")
            {
                // 0-0-0 表示全库盘点。这里只返回稳定的物理顺序，
                // 真正的蛇形路线和连续扫描段由 CheckAppService 统一规划，
                // 避免“查询库位”和“决定设备执行路线”两个职责混在一起。
                List<Cell> cellsAll = await _cellRepository.GetListAsync(x => x.CellType == CellType.Cell);
                return cellsAll
                    .OrderBy(x => x.Cell_z)
                    .ThenBy(x => x.Cell_y)
                    .ThenBy(x => x.Cell_x)
                    .ToList();
            }
            try
            {
                string[] areaCodes = areaCode.Split('-');
                if (areaCodes.Length != 3 ||
                    !int.TryParse(areaCodes[0], out var row) ||
                    !int.TryParse(areaCodes[1], out var column) ||
                    !int.TryParse(areaCodes[2], out var layer))
                {
                    throw new UserFriendlyException("区域编码格式错误");
                }

                // 排为 0 表示全部排。与批量出库的区域规则保持一致，
                // 例如 0-1-1 应匹配第 1 列、第 1 层的所有排。
                if (row == 0)
                {
                    var cells = await _cellRepository.GetListAsync(cell =>
                        cell.CellType == CellType.Cell &&
                        (column == 0 || cell.Cell_y == column) &&
                        (layer == 0 || cell.Cell_z == layer));

                    return cells
                        .OrderBy(cell => cell.Cell_x)
                        .ThenBy(cell => cell.Cell_y)
                        .ThenBy(cell => cell.Cell_z)
                        .ToList();
                }

                if (areaCodes[0] != "0")
                {
                    if (areaCodes[2] != "0")
                    {
                        if (areaCodes[1] == "0")
                        {
                            // 指定排和层、列通配：例如 01-000-01。
                            iLists = (await _cellRepository.GetListAsync(x => x.CellType == CellType.Cell & x.Cell_x == Convert.ToInt32(areaCodes[0]) & x.Cell_z == Convert.ToInt32(areaCodes[2]))).OrderBy(y => y.Cell_y).ToList();
                        }
                        else
                        {
                            iLists = (await _cellRepository.GetListAsync(x => x.CellType == CellType.Cell & x.Cell_x == Convert.ToInt32(areaCodes[0]) & x.Cell_y == Convert.ToInt32(areaCodes[1]) & x.Cell_z == Convert.ToInt32(areaCodes[2]))).ToList();
                        }
                    }
                    else
                    {
                        if (areaCodes[1] != "0")
                        {
                            // 指定排和列、层通配：例如 01-002-00。
                            iLists = (await _cellRepository.GetListAsync(x => x.CellType == CellType.Cell & x.Cell_x == Convert.ToInt32(areaCodes[0]) & x.Cell_y == Convert.ToInt32(areaCodes[1]))).OrderBy(y => y.Cell_z).ToList();
                        }
                        else
                        {
                            List<Cell> cells = await _cellRepository.GetListAsync(x => x.CellType == CellType.Cell & x.Cell_x == Convert.ToInt32(areaCodes[0]));
                            iLists = new List<Cell>();
                            for (int i = 1; i < cells.Max(x => x.Cell_z) + 1; i++)
                            {
                                iLists.AddRange(cells.Where(x => x.Cell_z == i).OrderBy(y => y.Cell_y).ToList());
                            }
                            //iLists = _cellRepository.GetAll().Where(x => x.CellType == "Cell" & x.Cell_z == Convert.ToInt32(areaCodes[0])).Select(x => x.Id).ToList();
                            //增加排序进行S扫描
                        }
                    }

                }
                return iLists;
            }
            catch (Exception)
            {

                throw new UserFriendlyException("操作失败", "区域编码错误");
            }

        }

        /// <summary>按列、面、层、节、位查找盘点库位；每个维度的 0 代表不限。</summary>
        private async Task<List<Cell>> GetCellsByPhysicalAreaAsync(string[] parts)
        {
            var area = new ushort[5];
            for (int i = 0; i < area.Length; i++)
            {
                if (!ushort.TryParse(parts[i], System.Globalization.NumberStyles.None,
                    System.Globalization.CultureInfo.InvariantCulture, out area[i]))
                    throw new UserFriendlyException("盘点区域格式为列-面-层-节-位，0 表示全部");
            }
            if (area[0] > byte.MaxValue || area[1] > 2)
                throw new UserFriendlyException("盘点区域列号应为 0～255，面号应为 0～2");

            var cells = await _cellRepository.GetListAsync(cell => cell.CellType == CellType.Cell);
            if (area.All(value => value == 0))
                return cells;

            return cells.Where(cell =>
                Cell.TryParsePhysicalCellCode(_wcsApiManager.ResolveWcsStockCell(cell.CellCode).Code, out var coordinates) &&
                !area.Where((value, index) => value != 0 && value != coordinates[index]).Any()).ToList();
        }

        public async Task<Cell> GetByNameAsync(string cellName, bool checkEnable = false)
        {

            var cellEntity = await _cellRepository.FindByNameAsync(cellName);
            if (checkEnable)
            {
                if (cellEntity == null)
                {
                    return null;
                }
                if (cellEntity.RunStatus != CellRunStatus.Enable || cellEntity.CellStatus != CellStatus.Nohave)
                {
                    return null;
                }
            }
            return cellEntity;
        }
        public async Task<List<Cell>> GetByCellTypeAsync(CellType cellType)
        {

            var cellEntity = await _cellRepository.GetListAsync(x => x.CellType == cellType);

            return cellEntity;
        }



        public async Task<bool> IsExistCode(string cellCode)
        {
            var cell = await _cellRepository.FindByCodeAsync(cellCode);
            if (cell != null)
                return true;
            return false;
        }
        /// <summary>
        /// 自动分配出入柜口
        /// </summary>
        /// <param name="warehouseId">仓库id</param>
        /// <param name="cellModel">规格</param>
        /// <returns></returns>
        /// <param name="forStockOut">是否按出库要求确认现场关门到位且窗口无料。</param>
        public async Task<Cell> GetEmptyStation(int warehouseId, string cellModel, bool forStockOut = false)
        {
            //获取可用的空库位  符合料箱类型
            var cellList = await _cellRepository.GetListAsync(f => f.WarehouseId == warehouseId & 
                                                                   f.CellStatus == CellStatus.Nohave &
                                                                   f.RunStatus == CellRunStatus.Enable & 
                                                                   f.CellModel == cellModel & 
                                                                   f.CellType == CellType.Station);
            // 保留现有分配优先级，只在 WCS 已定义的实体门中选择。
            var ordered = cellList.Where(s => WcsDoorLayout.Contains(s.CellCode))
                .OrderBy(s => s.Cell_y).ThenBy(s => s.Cell_x).ThenBy(s => s.CellCode, StringComparer.Ordinal);
            foreach (var station in ordered)
            {
                if (!forStockOut || await IsStockOutStationReadyAsync(station))
                    return station;
            }
            return null;
        }

        /// <summary>按当前库存状态和 WCS 现场信号判断实体柜门能否接收出库样品。</summary>
        public async Task<bool> IsStockOutStationReadyAsync(Cell station)
        {
            if (station.CellType != CellType.Station || station.RunStatus != CellRunStatus.Enable ||
                station.CellStatus != CellStatus.Nohave || !string.IsNullOrWhiteSpace(station.MaterialCode) ||
                !WcsDoorLayout.Contains(station.CellCode))
                return false;

            return await _wcsApiManager.IsStockOutDoorReadyAsync(station.CellCode);
        }

        /// <summary>
        /// 自动分配密集架库位
        /// </summary>
        /// <param name="warehouseId">仓库id</param>
        /// <param name="cellModel">库位规格</param>
        /// <param name="forStorage">作为入库目标时，膜料和粒料按 WCS 物理顺序分配。</param>
        /// <returns>首个可用库位；无可用库位时为空。</returns>
        public async Task<Cell> GetEmptyCell(int warehouseId, string cellModel, bool forStorage = false)
        {
            // 获取可用的空库位  符合料箱类型
            var cellList = await _cellRepository.GetListAsync(
                    f => f.WarehouseId == warehouseId & 
                             f.CellStatus == CellStatus.Nohave & 
                             f.RunStatus == CellRunStatus.Enable & 
                             f.CellModel == cellModel & 
                             f.CellType == CellType.Cell);
            if (cellList == null)
            {
                throw new UserFriendlyException("无可用库位");
            }

            if (forStorage && UsesRackStorageOrder(cellModel))
            {
                var candidates = cellList.Where(cell => string.IsNullOrWhiteSpace(cell.MaterialCode))
                    .ToDictionary(cell => _wcsApiManager.ResolveWcsStockCell(cell.CellCode).Code, StringComparer.Ordinal);
                if (candidates.Count == 0)
                    return null;

                var orderedCodes = await _wcsApiManager.GetRackStorageOrderAsync(warehouseId, cellModel);
                return orderedCodes.Select(code => candidates.GetValueOrDefault(_wcsApiManager.ResolveWcsStockCell(code).Code))
                    .FirstOrDefault(cell => cell != null);
            }

            // 其他分配场景继续使用可配置的排、列、层方向。
            ZBigToSmall = Convert.ToBoolean(await _settingDefinitionManager.GetSetting("ZBigToSmall"));
            XBigToSmall = Convert.ToBoolean(await _settingDefinitionManager.GetSetting("XBigToSmall"));
            YBigToSmall = Convert.ToBoolean(await _settingDefinitionManager.GetSetting("YBigToSmall"));

            //按配置规则执行
            if(ZBigToSmall)
            {
                if (YBigToSmall)
                {
                    if (XBigToSmall)
                    {
                        return cellList.OrderByDescending(s => s.Cell_z)
                                       .ThenByDescending(s => s.Cell_y)
                                       .ThenByDescending(s => s.Cell_x)
                                       .FirstOrDefault();
                    }
                    return cellList.OrderByDescending(s => s.Cell_z)
                                   .ThenByDescending(s => s.Cell_y)
                                   .ThenBy(s => s.Cell_x)
                                   .FirstOrDefault();
                }
                else
                {
                    if (XBigToSmall)
                    {
                        return cellList.OrderByDescending(s => s.Cell_z)
                                       .ThenBy(s => s.Cell_y)
                                       .ThenByDescending(s => s.Cell_x)
                                       .FirstOrDefault();
                    }
                    return cellList.OrderByDescending(s => s.Cell_z)
                                   .ThenBy(s => s.Cell_y)
                                   .ThenBy(s => s.Cell_x)
                                   .FirstOrDefault();
                }
            }
            else
            {
                if (YBigToSmall)
                {
                    if (XBigToSmall)
                    {
                        return cellList.OrderBy(s => s.Cell_z)
                                       .ThenByDescending(s => s.Cell_y)
                                       .ThenByDescending(s => s.Cell_x)
                                       .FirstOrDefault();
                    }
                    return cellList.OrderBy(s => s.Cell_z)
                                   .ThenByDescending(s => s.Cell_y)
                                   .ThenBy(s => s.Cell_x)
                                   .FirstOrDefault();
                }
                else
                {
                    if (XBigToSmall)
                    {
                        return cellList.OrderBy(s => s.Cell_z)
                                       .ThenBy(s => s.Cell_y)
                                       .ThenByDescending(s => s.Cell_x)
                                       .FirstOrDefault();
                    }
                    return cellList.OrderBy(s => s.Cell_z)
                                   .ThenBy(s => s.Cell_y)
                                   .ThenBy(s => s.Cell_x)
                                   .FirstOrDefault();
                }
            }
        }

        /// <summary>判断入库物料规格是否使用现场密集架的物理存放顺序。</summary>
        public static bool UsesRackStorageOrder(string cellModel) => cellModel is "ML" or "LL";
        
    }
}
