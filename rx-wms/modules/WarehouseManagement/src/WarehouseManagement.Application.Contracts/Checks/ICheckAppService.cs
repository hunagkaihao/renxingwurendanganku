using System.Threading.Tasks;
using Lion.AbpPro.Extension.Customs.Dtos;
using Volo.Abp.Application.Dtos;
using Volo.Abp.Application.Services;
using WarehouseManagement.Checks.Dto;

namespace WarehouseManagement.Checks
{
    public interface ICheckAppService : IApplicationService
    {
        /// <summary>
        /// 树脂留样间创建区域盘点计划
        /// </summary>
        /// <param name="input"></param>
        /// <returns></returns>
        Task<CheckDto> CreateCheckByAreaAsync(CreateCheckDto input);
        /// <summary>
        /// 将计划设置为执行
        /// </summary>
        /// <param name="input">待执行的盘点计划 ID。</param>
        /// <returns>排队结果及盘点计划标识。</returns>
        Task<CheckExecuteResultDto> SetAsExecutingAsync(IdIntInput input);
        /// <summary>
        /// 获取盘点清单
        /// </summary>
        /// <param name="input"></param>
        /// <returns></returns>
        Task<PagedResultDto<CheckDto>> GetPagingListAsync(PagingCheckListInput input);
        /// <summary>
        /// 获取盘点清单细节
        /// </summary>
        /// <param name="input"></param>
        /// <returns></returns>
        Task<PagedResultDto<CheckDetailDto>> GetPagingDetailListAsync(PagingCheckDetailInput input);
        /// <summary>
        /// 删除盘点计划
        /// </summary>
        /// <param name="input"></param>
        /// <returns></returns>
        Task DeleteAsync(IdIntInput input);
        /// <summary>
        /// 更新实盘数量
        /// </summary>
        /// <param name=""></param>
        /// <returns></returns>
        Task UpdateRealAmountAsync(UpdateCheckDetailDto input);
        /// <summary>
        /// 账实一致确认
        /// </summary>
        /// <param name="input"></param>
        /// <returns></returns>
        Task<bool> InventoryConfirm(IdIntInput input);
        /// <summary>
        /// 盘盈确认
        /// </summary>
        /// <param name="input"></param>
        /// <returns></returns>
        Task<bool> InventorySurplusConfirm(IdIntInput input);
        /// <summary>
        /// 盘亏
        /// </summary>
        /// <param name="input"></param>
        /// <returns></returns>
        Task<bool> InventoryLossConfirm(IdIntInput input);
        /// <summary>
        /// 盘盈入库
        /// </summary>
        /// <param name="ArBoxRfid"></param>
        /// <param name="cellName"></param>
        /// <returns></returns>
        Task CreateSurplusIn(string ArBoxRfid, string cellName);
        /// <summary>
        /// 盘亏出库
        /// </summary>
        /// <param name="ArBoxRfid"></param>
        /// <param name="cellName"></param>
        /// <returns></returns>
        Task CreateLossOut(string ArBoxRfid, string cellName);
        /// <summary>
        /// 盘点完成
        /// </summary>
        /// <param name="checkCode"></param>
        /// <returns></returns>
        Task<bool> CheckComplete(string checkCode);
    }
}
