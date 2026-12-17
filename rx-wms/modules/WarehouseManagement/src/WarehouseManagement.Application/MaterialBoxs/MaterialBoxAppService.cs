using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Volo.Abp;
using Volo.Abp.Application.Dtos;
using WarehouseManagement.Material;
using WarehouseManagement.Cells;
using WarehouseManagement.MaterialBoxs.Aggregates;
using WarehouseManagement.MaterialBoxs.Dto;
using WarehouseManagement.RfidCodes;

namespace WarehouseManagement.MaterialBoxs
{
    public class MaterialBoxAppService : WarehouseManagementAppService, IMaterialBoxAppService
    {
        private readonly MaterialBoxManager _materialBoxManager;
        private readonly IMaterialBoxRepository _materialBoxRepository;
        /// <summary>
        /// 基础物料仓储，用于分页展示实物对应的物料编码。
        /// </summary>
        private readonly IMaterialRepository _materialRepository;
        private readonly ICellRepository _cellRepository;
        private readonly RfidCodeManager _rfidManager;
        private readonly MaterialManager _materialManager;
        private readonly MaterialBoxDetailManager _materialBoxDetailManager;

        public MaterialBoxAppService(MaterialBoxManager materialBoxManager
            , IMaterialBoxRepository materialBoxRepository    
            , RfidCodeManager rfidManager
            , MaterialManager materialManager
            , MaterialBoxDetailManager materialBoxDetailManager
            , ICellRepository cellRepository
            , IMaterialRepository materialRepository
        )
        {
            _materialBoxManager = materialBoxManager;
            _materialBoxRepository = materialBoxRepository;
            _rfidManager = rfidManager;
            _materialManager = materialManager;
            _materialBoxDetailManager = materialBoxDetailManager;
            _cellRepository = cellRepository;
            _materialRepository = materialRepository;
        }

        public async Task<MaterialBoxDto> CreateAsync(CreateMaterialBoxDto createMaterialBox)
        {
            //检查标签是否存在
            if (!createMaterialBox.MaterialBoxRfid.IsNullOrEmpty() && !await _rfidManager.CheckExistRfidCode(createMaterialBox.MaterialBoxRfid, 2))
            {
                throw new UserFriendlyException("数据库中不存在标签" + createMaterialBox.MaterialBoxRfid);
            }
            //检查标签是否绑定
            if (!createMaterialBox.MaterialBoxRfid.IsNullOrEmpty() && await _materialBoxManager.CheckUsedBoxRfid(createMaterialBox.MaterialBoxRfid))
            {
                throw new UserFriendlyException(createMaterialBox.MaterialBoxRfid + "标签已被绑定");
            }
            //检查物料号不能为空
            if (createMaterialBox.StockBarcode.IsNullOrEmpty())
            {
                throw new UserFriendlyException("物料号不能为空");
            }
            //检查物料容器里类型不能为空
            if (createMaterialBox.CellModel.IsNullOrEmpty())
            {
                throw new UserFriendlyException("物料容器类型不能为空");
            }
            var entity = base.ObjectMapper.Map<CreateMaterialBoxDto, MaterialBox>(createMaterialBox);
            
            var archivebox = await _materialBoxRepository.InsertAsync(entity);
            return base.ObjectMapper.Map<MaterialBox, MaterialBoxDto>(archivebox);
        }

        public async Task DeleteAsync(CreateMaterialBoxDto input)
        {
            await _materialBoxManager.DeleteAsync(input.Id);
        }
        public async Task<MaterialBoxDto> UpdateAsync(CreateMaterialBoxDto input)
        {
            /*//检查标签是否存在
            if (!input.MaterialBoxRfid.IsNullOrEmpty() && !await _rfidManager.CheckExistRfidCode(input.MaterialBoxRfid, 2))
            {
                throw new UserFriendlyException("数据库中不存在标签" + input.MaterialBoxRfid);
            }*/
            //检查标签是否绑定
            //if (!input.MaterialBoxRfid.IsNullOrEmpty() && await _archiveBoxManager.CheckUsedBoxRfid(input.MaterialBoxRfid))
            //{
            //    throw new UserFriendlyException(input.MaterialBoxRfid + "标签已被绑定");
            //}
            //检查物料码不能为空
            if (input.StockBarcode.IsNullOrEmpty())
            {
                throw new UserFriendlyException("物料码不能为空");
            }
            //检查物料容器类型不能为空
            if (input.CellModel.IsNullOrEmpty())
            {
                throw new UserFriendlyException("物料类型不能为空");
            }
            var entity = await _materialBoxRepository.FindByIdAsync(input.Id);
            if (entity == null)
                throw new UserFriendlyException(message: "物料不存在");
            var originalMaterialCode = entity.MaterialBoxBarcode;
            input.StockBarcode = input.StockBarcode.Trim();
            entity = base.ObjectMapper.Map<CreateMaterialBoxDto, MaterialBox>(input,entity);

            var archivebox = await _materialBoxRepository.UpdateAsync(entity);

            // 库位保存了一份在库物料码，编辑物料码时需要保持两处数据一致。
            if (entity.CellId > 0 && !string.Equals(originalMaterialCode, entity.MaterialBoxBarcode, StringComparison.Ordinal))
            {
                var cell = await _cellRepository.FindByIdAsync(entity.CellId);
                if (cell != null && string.Equals(cell.MaterialCode, originalMaterialCode, StringComparison.Ordinal))
                {
                    cell.MaterialCode = entity.MaterialBoxBarcode;
                    await _cellRepository.UpdateAsync(cell);
                }
            }

            return base.ObjectMapper.Map<MaterialBox, MaterialBoxDto>(archivebox);
        }
        
        /// <summary>
        /// 分页查询
        /// </summary>
        /// <param name="input"></param>
        /// <returns></returns>
        public async Task<PagedResultDto<MaterialBoxPageDto>> PageAsync(PagingMaterialBoxListInput input)
        {
            var queryable = await _materialBoxRepository.GetQueryableAsync();
            var filter = input.Filter.IsNullOrEmpty() ? "" : input.Filter.Trim();
            var query = queryable.Where(archiveBox =>
                archiveBox.CellId > 0 &&
                (archiveBox.MaterialBoxBarcode.Contains(filter) ||
                 archiveBox.MaterialBoxName.Contains(filter)));
            if (input.StartCreationTime.HasValue)
            {
                query = query.Where(archiveBox => archiveBox.CreationTime >= input.StartCreationTime.Value);
            }
            if (input.EndCreationTime.HasValue)
            {
                query = query.Where(archiveBox => archiveBox.CreationTime <= input.EndCreationTime.Value);
            }

            var pageSize = input.PageSize > 0 ? input.PageSize : 10;
            var pageIndex = input.PageIndex > 0 ? input.PageIndex : 1;
            var skipCount = (pageIndex - 1) * pageSize;
            var totalCount = await AsyncExecuter.CountAsync(query);
            var materialQueryable = await _materialRepository.GetQueryableAsync();
            var pageResults = await AsyncExecuter.ToListAsync(query
                .OrderByDescending(archiveBox => archiveBox.Id)
                .Skip(skipCount)
                .Take(pageSize)
                .Select(archiveBox => new
                {
                    Box = archiveBox,
                    // 通过实物明细关联基础物料，不能将实物条码直接显示为物料编码。
                    MaterialCode = (from detail in archiveBox.Details
                                    join material in materialQueryable on detail.MaterialId equals material.Id
                                    where !detail.IsDeleted
                                    orderby detail.Id
                                    select material.MaterialCode).FirstOrDefault()
                        // 旧数据仅在条码与已有基础物料编码完全相同时兼容读取。
                        ?? materialQueryable.Where(material => material.MaterialCode == archiveBox.MaterialBoxBarcode)
                            .Select(material => material.MaterialCode).FirstOrDefault()
                }));
            var items = pageResults.Select(item => item.Box).ToList();
            var materialCodeById = pageResults.ToDictionary(item => item.Box.Id, item => item.MaterialCode);
            var cellIds = items.Select(archiveBox => archiveBox.CellId).Distinct().ToList();
            var cells = cellIds.Count == 0
                ? new List<Cell>()
                : await _cellRepository.GetListAsync(cell => cellIds.Contains(cell.Id));
            var cellCodeById = cells.ToDictionary(cell => cell.Id, cell => cell.CellCode);
            var pageItems = items.Select(archiveBox => new MaterialBoxPageDto
            {
                Id = archiveBox.Id,
                MaterialBoxBarcode = archiveBox.MaterialBoxBarcode,
                MaterialCode = archiveBox.SmartLabMaterialCode ?? materialCodeById[archiveBox.Id],
                MaterialBoxName = archiveBox.MaterialBoxName,
                CellModel = archiveBox.CellModel,
                CellCode = cellCodeById.TryGetValue(archiveBox.CellId, out var cellCode) ? cellCode : null,
                MaterialUnit = archiveBox.MaterialUnit,
                RetentionPeriod = archiveBox.RetentionPeriod,
                MaterialPeople = archiveBox.MaterialPeople,
                MaterialInDate = archiveBox.MaterialInDate,
                MaterialOutTime = archiveBox.MaterialOutTime,
                CreationTime = archiveBox.CreationTime
            }).ToList();
            return new PagedResultDto<MaterialBoxPageDto>(totalCount, pageItems);
        }
        public async Task<PagedResultDto<MaterialBoxDetailDto>> DetailAsync(PagingMaterialBoxDetailInput input)
        {
            return await _materialBoxDetailManager.GetDetailAsync(input);
        }
        public async Task<MaterialBoxDto> BindRfid(CreateMaterialBoxDto input)
        {
            try
            {
                var entity =await _materialBoxRepository.FindByIdAsync(input.Id);
                //检查标签是否存在
                if (!input.MaterialBoxRfid.IsNullOrEmpty() && !await _rfidManager.CheckExistRfidCode(input.MaterialBoxRfid, 2))
                {
                    throw new UserFriendlyException("数据库中不存在标签" + input.MaterialBoxRfid);
                }
                //检测标签是否被绑定
                if (!input.MaterialBoxRfid.IsNullOrEmpty() && await _materialBoxManager.CheckUsedBoxRfid(input.MaterialBoxRfid))
                {
                    throw new UserFriendlyException( input.MaterialBoxRfid + "标签已被绑定");
                }
                entity.MaterialBoxBarcode = input.MaterialBoxRfid;
                var archivebox = await _materialBoxRepository.UpdateAsync(entity);

                return base.ObjectMapper.Map<MaterialBox, MaterialBoxDto>(archivebox);
            }
            catch (Exception ex)
            {
                throw new UserFriendlyException(ex.Message.ToString());
            }
        }

        public async Task<Boolean> BindArchive(string MaterialBoxRfid,string MaterialRfid)
        {
            var archiveBox = await _materialBoxManager.GetMaterialBoxByRfidCode(MaterialBoxRfid);
            if (archiveBox == null)
            {
                throw new UserFriendlyException(message: "档案盒不存在");
            }
            var Material = await _materialManager.GetArchiveByRfidCode(MaterialRfid);
            if (Material == null)
            {
                throw new UserFriendlyException("档案文件不存在");
            }
            //检查档案是否已绑定
            var detail = await _materialBoxDetailManager.GetDetailByArchiveId(Material.Id);
            if (detail != null)
            {
                throw new UserFriendlyException("档案文件已经绑定在档案盒" + detail.MaterialBoxId);
            }

            archiveBox.AddDetail(archiveBox.Id, Material.Id);
            await _materialBoxRepository.UpdateAsync(archiveBox);
            return true;

        }

    }
}
