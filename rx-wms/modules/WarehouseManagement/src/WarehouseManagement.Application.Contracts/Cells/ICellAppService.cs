using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using Volo.Abp.Application.Services;
using Volo.Abp.Application.Dtos;
using Lion.AbpPro.Extension.Customs.Dtos;
using WarehouseManagement.Cells.Dto;

namespace WarehouseManagement.Cells
{
    public interface ICellAppService : IApplicationService
    {
        /// <summary>
        /// 新增库位
        /// </summary>
        /// <param name="input"></param>
        /// <returns></returns>
        Task<CellDto> CreateAsync(CreateCellDto input);
        /// <summary>
        /// 批量创建库位
        /// </summary>
        /// <param name="input"></param>
        /// <returns></returns>
        Task InitCreateCell(CellInitDto input);
        /// <summary>
        /// 自定义创建CELL
        /// </summary>
        /// <param name="input"></param>
        /// <returns></returns>
        Task<CellDto> CustomCreateAsync(CustomCreateCellDto input);
        /// <summary>
        /// 创建工作站
        /// </summary>
        /// <param name="input"></param>
        /// <returns></returns>
        Task<CellDto> CreateStationAsync(CreateStationDto input);
        /// <summary>
        /// 根据库位编码获取库位
        /// </summary>
        /// <param name="input"></param>
        /// <returns></returns>
        Task<CellDto> GetByCodeAsync(CreateCellDto input);
        /// <summary>
        /// 分页查询库位
        /// </summary>
        /// <param name="input"></param>
        /// <returns></returns>
        Task<PagedResultDto<CellDto>> GetPagingListAsync(PagingCellListInput input);
        /// <summary>
        /// 第三方分页查询库位库存。
        /// </summary>
        /// <param name="input">分页参数及可选库位关键字</param>
        /// <returns>有货库位、实物条码及基础物料编码；无法关联基础物料时编码为空</returns>
        Task<PagedResultDto<CellDto>> GetInventoryPagingListAsync(PagingInventoryCellInput input);
        /// <summary>
        /// 通过排获取库位清单
        /// </summary>
        /// <param name="input"></param>
        /// <returns></returns>
        Task<ListResultDto<CellDto>> GetCellListByZAsync(PagingCellListInput input);
        /// <summary>
        /// 更新库位
        /// </summary>
        /// <param name="input"></param>
        /// <returns></returns>
        Task<CellDto> UpdateAsync(UpdateCellDto input);
        /// <summary>
        /// 将已录入的物料绑定到空库位。
        /// </summary>
        Task<CellDto> BindMaterialAsync(BindMaterialToCellDto input);
        /// <summary>
        /// 删除库位
        /// </summary>
        Task DeleteAsync(IdIntInput input);
        /// <summary>
        /// 获取所有库位清单
        /// </summary>
        /// <returns></returns>
        Task<ListResultDto<CellDto>> AllListAsync();
        /// <summary>
        /// 设置库位使能
        /// </summary>
        /// <param name="input"></param>
        /// <returns></returns>
        Task SetCellEnable(UpdateCellDto input);
        /// <summary>
        /// 设置库位失能
        /// </summary>
        /// <param name="input"></param>
        /// <returns></returns>
        Task SetCellDisable(UpdateCellDto input);
    }
}
