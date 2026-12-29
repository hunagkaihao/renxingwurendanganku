using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.VisualBasic;
using Volo.Abp;
using Volo.Abp.Application.Dtos;
using Volo.Abp.Domain.Entities;
using WarehouseManagement.MaterialBoxs.Dto;
using WarehouseManagement.MaterialBoxs.Aggregates;

namespace WarehouseManagement.MaterialBoxs
{
    public class MaterialBoxManager : MaterialBoxDomainService
    {

        private readonly IMaterialBoxRepository _materialBoxRepository;

        public MaterialBoxManager(IMaterialBoxRepository materialBoxRepository            )
        {

            _materialBoxRepository = materialBoxRepository;
        }


        public async Task DeleteAsync(int boxId)
        {
            var entity = await _materialBoxRepository.FindByIdAsync(boxId);
            if (entity == null)
                throw new UserFriendlyException(message: "档案盒不存在");
            await _materialBoxRepository.DeleteAsync(entity);
        }
        public async Task<MaterialBox> UpdateAsync(int boxId, string cellCode, string cellType)
        {
            var entity = await _materialBoxRepository.FindByIdAsync(boxId);
            if (entity == null)
                throw new UserFriendlyException(message: "档案盒不存在"); 
            entity.Update(cellCode, cellType);
            return await _materialBoxRepository.UpdateAsync(entity);
        }

        public async Task<bool> IsExistCode(string boxName)
        {
            var box = await _materialBoxRepository.FindByBoxNameAsync(boxName);
            if (box != null)
                return true;
            return false;
        }

        public async Task<MaterialBox> GetArchiveBoxById(int id)
        {
            return await _materialBoxRepository.FindByIdAsync(id);
        }

        /// <summary>
        /// 入库建任务前保存实物聚合，使用既有并发戳阻止同一条码的并发预约；不修改原物料属性。
        /// 必须与后续活动任务检查和任务创建处于同一工作单元。
        /// </summary>
        /// <param name="materialBox">已建档的实物记录，保留数据库读取时的并发戳。</param>
        /// <returns>保存后的实物记录。</returns>
        public async Task<MaterialBox> PrepareStockInAsync(MaterialBox materialBox)
        {
            return await _materialBoxRepository.UpdateAsync(materialBox, true);
        }

        public async Task<List<MaterialBox>> GetAll()
        {
            return await _materialBoxRepository.GetListAsync();
        }

        public async Task<MaterialBox> GetArchiveBoxByBoxName(string boxName)
        {
            return await _materialBoxRepository.FindByBoxNameAsync(boxName);
        }

        public async Task<MaterialBox> GetArchiveBoxByBarcode(int cellId)
        {
            return await _materialBoxRepository.FindByCellIdAsync(cellId);
        }

        public async Task<MaterialBox> GetMaterialBoxByRfidCode(string rfidCode)
        {
            return await _materialBoxRepository.FindByRfidCodeAsync(rfidCode);
        }

        /// <summary>按实物条码识别唯一在库容器；若指定起点，还须与容器的库位主键一致。</summary>
        /// <param name="barcode">完整实物条码。</param>
        /// <param name="expectedCellId">已解析的出库起点主键。按条码单独取样时可为空。</param>
        /// <returns>与出库起点一致的在库容器。</returns>
        public async Task<MaterialBox> GetStockOutBoxAsync(string barcode, int? expectedCellId = null)
        {
            var boxes = await _materialBoxRepository.GetListAsync(box => box.MaterialBoxBarcode == barcode);
            if (boxes.Count == 0)
                throw new UserFriendlyException("物料容器不存在，请核对实物条码");

            var inStock = boxes.Where(box => box.CellId > 0).ToList();
            if (inStock.Count > 1)
                throw new UserFriendlyException("同一实物条码关联了多个在库容器，请核对 WMS 库存");

            var current = inStock.SingleOrDefault();
            if (current == null || (expectedCellId.HasValue && current.CellId != expectedCellId.Value))
                throw new UserFriendlyException("实物条码与容器库位记录不一致，请核对 WMS 库存");

            return current;
        }

        public async Task<MaterialBox> GetArchiveBoxByCellId(int cellId)
        {
            return await _materialBoxRepository.FindByCellIdAsync(cellId);
        }

        /// <summary>一次读取盘点范围内的物料容器，沿用单库位查询按登记时间选取记录的规则。</summary>
        public async Task<Dictionary<int, MaterialBox>> GetInventoryBoxesByCellAsync(int[] cellIds)
        {
            // 显式选择 LINQ 集合重载，避免新版编译器绑定到 EF Core 6 无法处理的 Span 重载。
            var boxes = await _materialBoxRepository.GetListAsync(box => Enumerable.Contains(cellIds, box.CellId), includeDetails: false);
            return boxes.OrderBy(box => box.CreationTime).ThenBy(box => box.Id).GroupBy(box => box.CellId)
                .ToDictionary(group => group.Key, group => group.First());
        }
        //标签是否被绑定
        public async Task<bool> CheckUsedBoxRfid(string rfidCode)
        {
            var achiveBoxobj = await _materialBoxRepository.GetListAsync(x => x.MaterialBoxBarcode == rfidCode);
            if (achiveBoxobj.FirstOrDefault() != null)
            {
                return true;
            }
            return false;
        }
        //更新档案盒所在库位
        public async Task<MaterialBox> UpdateStockCellAsync(string archiveBoxcode, int cellId)
        {
            var entity = await _materialBoxRepository.FindByMaterialBoxcodeAsync(archiveBoxcode);
            if (entity == null)
                throw new UserFriendlyException(message: "档案盒不存在");
            entity.SetCell(cellId);
            return await _materialBoxRepository.UpdateAsync(entity);
        }
        /// <summary>将容器标记为出库；普通取样传入起点以保持下发与回写指向同一在库记录。</summary>
        /// <param name="archiveBoxcode">完整实物条码。</param>
        /// <param name="isBorrowStockOut">是否记录为借用出库。</param>
        /// <param name="expectedCellId">普通取样任务的出库起点主键，其余调用可省略。</param>
        /// <returns>已更新出库状态的物料容器。</returns>
        public async Task<MaterialBox> UpdateStockOutCellAsync(string archiveBoxcode, bool isBorrowStockOut = false, int? expectedCellId = null)
        {
            var entity = expectedCellId.HasValue
                ? await GetStockOutBoxAsync(archiveBoxcode, expectedCellId)
                : await _materialBoxRepository.FindByMaterialBoxcodeAsync(archiveBoxcode);
            if (entity == null)
                throw new UserFriendlyException(message: "档案盒不存在");
            entity.SetStockOut(isBorrowStockOut);
            return await _materialBoxRepository.UpdateAsync(entity);
        }
    }
}
