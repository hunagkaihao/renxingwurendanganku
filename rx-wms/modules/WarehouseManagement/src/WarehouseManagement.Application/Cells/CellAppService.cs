using WarehouseManagement.Cells.Dto;
using WarehouseManagement.Permissions;
using Lion.AbpPro.Extension.Customs.Dtos;
using Microsoft.AspNetCore.Authorization;
using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using Volo.Abp;
using Volo.Abp.Application.Dtos;
using Volo.Abp.Domain.Repositories;
using WarehouseManagement.Cells;
using System.Net.Http;
using Lion.AbpPro.Extension.Customs.Http;
using WarehouseManagement.MaterialBoxs;
using WarehouseManagement.Material;
using System.Linq;

namespace WarehouseManagement.Cells
{
    /*[Authorize(WarehouseManagementPermissions.CellManagement.Default)]*/
    public class CellAppService : WarehouseManagementAppService,
         ICellAppService //implement the ICellAppService
    {
        //private readonly IRepository<Cell, Guid> _cellRepository;
        /// <summary>
        ///  注意 为了快速直接注入仓库层 规范上是不允许的
        ///  这里注入仓储也只是为了查询分页
        ///  如果是其他的操作全部通过对应manger进行操作
        /// </summary>
        private readonly ICellRepository _cellRepository;
        private readonly CellManager _cellManagement;
        private readonly IMaterialBoxRepository _materialBoxRepository;
        private readonly MaterialBoxManager _materialBoxManager;
        /// <summary>
        /// 基础物料仓储，用于库存查询区分基础编码与实物条码。
        /// </summary>
        private readonly IMaterialRepository _materialRepository;
        //private readonly IHttpClientFactory _httpClientFactory;
        public CellAppService(ICellRepository cellRepository,
            CellManager cellManagement,
            IMaterialBoxRepository materialBoxRepository,
            MaterialBoxManager materialBoxManager,
            IMaterialRepository materialRepository)
        {
            _cellRepository = cellRepository;
            _cellManagement = cellManagement;
            _materialBoxRepository = materialBoxRepository;
            _materialBoxManager = materialBoxManager;
            _materialRepository = materialRepository;
            //_cellManager = cellManager;
            //GetPolicyName = CellStorePermissions.Cells.Default;
            //GetListPolicyName = CellStorePermissions.Cells.Default;
            //CreatePolicyName = CellStorePermissions.Cells.Create;
            //UpdatePolicyName = CellStorePermissions.Cells.Edit;
            //DeletePolicyName = CellStorePermissions.Cells.Delete;
            //_httpClientFactory = httpClientFactory;
        }
        [Authorize(WarehouseManagementPermissions.CellManagement.Create)]
        public async Task<CellDto> CreateAsync(CreateCellDto input)
        {
            var cell = await _cellManagement.CreateAsync(input.CellCode, input.CellType, input.CellName, input.WarehouseId,
                input.CellModel);
            return  base.ObjectMapper.Map<Cell, CellDto>(cell);
        }

        public async Task InitCreateCell(CellInitDto input)
        {
            List<Cell> cells = await _cellRepository.GetListAsync(f => f.CellType == CellType.Cell);
            if (cells.Count != 0)
            {
                throw new UserFriendlyException("已有库位信息，无法进行库位未初始化。");
            }
            for (int x = 1; x <= input.Cell_x; x++)
            {
                for (int y = 1; y <= input.Cell_y; y++)
                {
                    for (int z = 1; z <= input.Cell_z; z++)
                    {
                        CreateCellDto cell = new CreateCellDto();
                        cell.CellType = "Cell";

                        // WMS 与 WCS 统一使用“排D2-列D3-层D2”的库位码协议。
                        // 坐标字段含义为 x=排、y=列、z=层，例如第1排、第1列、第1层生成 01-001-01。
                        // 列号必须补齐三位，否则 WCS 按自身标准生成盘点结果时会返回 01-001-01，
                        // 而 WMS 若保存成 01-01-01，将无法按 CellCode 匹配出入库库位和盘点冻结快照。
                        cell.CellCode = x.ToString().PadLeft(2, '0') + '-' +
                                        y.ToString().PadLeft(3, '0') + '-' +
                                        z.ToString().PadLeft(2, '0');
                        cell.CellName = cell.CellCode;
                        cell.WarehouseId = 1;
                        await _cellManagement.CreateAsync(cell.CellCode, cell.CellType, cell.CellName, cell.WarehouseId);
                    }

                }
            }
 
        }

        [AllowAnonymous]
        public async Task<CellDto> CustomCreateAsync(CustomCreateCellDto input)
        {
            //var cellEntity = base.ObjectMapper.Map<CreateCellDto, Cell>(input);
            //var cell=  await _cellRepository.InsertAsync(cellEntity);
        var cell = await _cellManagement.CustomCreateAsync(input.CellCode, input.CellType, input.CellName
            , input.CellGroup, input.Cell_x, input.Cell_y, input.Cell_z, input.CellStorageType, input.DeviceCode
                , input.CustomCode, input.CellModel, input.WarehouseId);
            return base.ObjectMapper.Map<Cell, CellDto>(cell);
        }
        [Authorize(WarehouseManagementPermissions.CellManagement.Create)]
        public async Task<CellDto> CreateStationAsync(CreateStationDto input)
        {
            //var cellEntity = base.ObjectMapper.Map<CreateCellDto, Cell>(input);
            //var cell=  await _cellRepository.InsertAsync(cellEntity);
            var cell = await _cellManagement.CreateAsync(input.CellCode, input.CellType, input.CellName,input.WarehouseId);
            return base.ObjectMapper.Map<Cell, CellDto>(cell);
        }        
        [Authorize(WarehouseManagementPermissions.CellManagement.Create)]
        public async Task<CellDto> GetByCodeAsync(CreateCellDto input)
        {
            //var cellEntity = base.ObjectMapper.Map<CreateCellDto, Cell>(input);
            //var cell=  await _cellRepository.InsertAsync(cellEntity);
            var cell = await _cellManagement.GetByCodeAsync(input.CellCode,true);
            if (cell == null)
            {
                throw new UserFriendlyException(message: "库位不存在或不可用");
            }
            return base.ObjectMapper.Map<Cell, CellDto>(cell);
        }
        public async Task<PagedResultDto<CellDto>> GetPagingListAsync(PagingCellListInput input)
        {

            // 通过access token 获取用户信息
            //Dictionary<string, string> headers = new Dictionary<string, string>
            //    { { "Authorization", $"Bearer {accessToken}" } };
            //var response =
            //    await _httpClientFactory.PostAsync<PagingCellListInput, PagedResultDto<CellDto>>("agv", "http://localhost:44315/Cells/stationpage", new PagingCellListInput() { PageIndex=1,PageSize=10});


            var result = new PagedResultDto<CellDto>();
            var totalCount = await _cellRepository.GetPagingCountAsync(input.Filter, input.MaterialCode, input.WarehouseId, input.CellType);
            result.TotalCount = totalCount;
            if (totalCount <= 0) return result;

            var entities = await _cellRepository.GetPagingListAsync(input.Filter, input.MaterialCode, input.WarehouseId, input.CellType, input.PageSize,
                input.SkipCount, false);
            result.Items = ObjectMapper.Map<List<Cell>, List<CellDto>>(entities);

            return result;
        }

        public async Task<PagedResultDto<CellDto>> GetInventoryPagingListAsync(PagingInventoryCellInput input)
        {
            var result = new PagedResultDto<CellDto>();
            var totalCount = await _cellRepository.GetPagingCountAsync(
                filter: input.Filter,
                onlyHasMaterial: true);
            result.TotalCount = totalCount;
            if (totalCount <= 0)
            {
                return result;
            }

            var entities = await _cellRepository.GetPagingListAsync(
                filter: input.Filter,
                maxResultCount: input.PageSize,
                skipCount: input.SkipCount,
                onlyHasMaterial: true);
            result.Items = ObjectMapper.Map<List<Cell>, List<CellDto>>(entities);
            var barcodes = entities.Select(cell => cell.MaterialCode).Distinct().ToList();
            var materialBoxQueryable = await _materialBoxRepository.GetQueryableAsync();
            var materialQueryable = await _materialRepository.GetQueryableAsync();
            var materialCodes = await AsyncExecuter.ToListAsync(materialBoxQueryable
                .Where(box => barcodes.Contains(box.MaterialBoxBarcode))
                .OrderBy(box => box.Id)
                .Select(box => new
                {
                    Barcode = box.MaterialBoxBarcode,
                    Code = (from detail in box.Details
                            join material in materialQueryable on detail.MaterialId equals material.Id
                            where !detail.IsDeleted
                            orderby detail.Id
                            select material.MaterialCode).FirstOrDefault()
                }));
            var codeByBarcode = materialCodes.GroupBy(item => item.Barcode)
                .ToDictionary(group => group.Key, group => group.First().Code);
            // 仅兼容与基础编码完全一致的旧条码，不截取条码猜测物料编码。
            var legacyCodes = await AsyncExecuter.ToListAsync(materialQueryable
                .Where(material => barcodes.Contains(material.MaterialCode))
                .Select(material => material.MaterialCode));
            foreach (var item in result.Items)
            {
                // 库位的 MaterialCode 实际保存实物条码，库存接口分别返回两种标识。
                item.MaterialBarcode = item.MaterialCode;
                item.MaterialCode = codeByBarcode.TryGetValue(item.MaterialBarcode, out var code) && code != null
                    ? code
                    : legacyCodes.Contains(item.MaterialBarcode) ? item.MaterialBarcode : null;
            }
            return result;
        }


        public async Task<ListResultDto<CellDto>> GetCellListByZAsync(PagingCellListInput input)
        {
            var result = new ListResultDto<CellDto>();
            var entities = await _cellRepository.GetCellListByZAsync(input.CellZ, false);
            result.Items = ObjectMapper.Map<List<Cell>, List<CellDto>>(entities);

            return result;
        }
        /// <summary>
        /// 更新用户
        /// </summary>
        /// <param name="input"></param>
        /// <returns></returns>
        [Authorize(WarehouseManagementPermissions.CellManagement.Update)]
    public virtual async Task<CellDto> UpdateAsync(UpdateCellDto input)
    {
        var cell = await _cellManagement.UpdateAsync(input.Id, input.CellName, input.CellCode, input.CellType, input.CellModel);
        return base.ObjectMapper.Map<Cell, CellDto>(cell);
    }

    [Authorize(WarehouseManagementPermissions.CellManagement.Update)]
    public async Task<CellDto> BindMaterialAsync(BindMaterialToCellDto input)
    {
        if (input == null || string.IsNullOrWhiteSpace(input.MaterialCode))
        {
            throw new UserFriendlyException("请输入物料码");
        }

        var cell = await _cellRepository.FindByIdAsync(input.CellId);
        if (cell == null)
        {
            throw new UserFriendlyException("库位不存在");
        }
        cell.EnsureCanStockIn();

        var materialCode = input.MaterialCode.Trim();
        var materialBox = await _materialBoxRepository.FindByMaterialBoxcodeAsync(materialCode);
        if (materialBox == null)
        {
            throw new UserFriendlyException("物料码未录入，无法绑定");
        }

        var occupiedCells = await _cellRepository.GetListAsync(x =>
            x.Id != cell.Id && x.MaterialCode == materialCode);
        if (occupiedCells.Count > 0 || (materialBox.CellId > 0 && materialBox.CellId != cell.Id))
        {
            throw new UserFriendlyException("该物料码已绑定到其他库位");
        }

        var updatedCell = await _cellManagement.SetMaterialCodeAsync(cell.Id, materialCode);
        updatedCell = await _cellManagement.SetAsStockInAsync(cell.Id);
        await _materialBoxManager.UpdateStockCellAsync(materialCode, cell.Id);

        return base.ObjectMapper.Map<Cell, CellDto>(updatedCell);
    }

    /// <summary>
        /// 删除用户
        /// </summary>
        [Authorize(WarehouseManagementPermissions.CellManagement.Delete)]
        public virtual async Task DeleteAsync(IdIntInput input)
        {
            await _cellManagement.DeleteAsync(input.Id);
            //await _cellRepository.DeleteAsync(input.Id);
        }

        /// <summary>
        /// 获取所有库位
        /// </summary>
        /// <returns></returns>
        public async Task<ListResultDto<CellDto>> AllListAsync()
        {
            List<Cell> source =
                await _cellRepository.GetListAsync()
                    .ConfigureAwait(continueOnCapturedContext: false);
            return new ListResultDto<CellDto>(
                base.ObjectMapper.Map<List<Cell>, List<CellDto>>(source));
        }

        public async Task SetCellEnable(UpdateCellDto input)
        {
            await _cellManagement.SetAsEnableAsync(input.CellCode);
        }

        public async Task SetCellDisable(UpdateCellDto input)
        {
            await _cellManagement.SetDisableAsync(input.CellCode);
        }

    }
}
