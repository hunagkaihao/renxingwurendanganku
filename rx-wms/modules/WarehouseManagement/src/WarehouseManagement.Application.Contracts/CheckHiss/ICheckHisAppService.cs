using System.Threading.Tasks;
using Lion.AbpPro.Extension.Customs.Dtos;
using Volo.Abp.Application.Dtos;
using Volo.Abp.Application.Services;
using WarehouseManagement.CheckHiss.Dto;

namespace WarehouseManagement.CheckHiss
{
    public interface ICheckHisAppService : IApplicationService
    {
        /// <summary>
        /// 获取盘点历史清单
        /// </summary>
        /// <param name="input"></param>
        /// <returns></returns>
        Task<PagedResultDto<CheckHisDto>> GetPagingListAsync(PagingCheckHisDto input);
        /// <summary>
        /// 获取盘点历史清单具体细节
        /// </summary>
        /// <param name="input"></param>
        /// <returns></returns>
        Task<PagedResultDto<CheckDetailHisDto>>GetPagingDetailListAsync(PagingCheckDetailHisDto input);

    }
}
