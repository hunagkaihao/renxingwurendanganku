using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using WarehouseManagement.Faces.Dto;
using WarehouseManagement.Fingers.Dto;

namespace WarehouseManagement.Fingers
{
    public interface IVeinAppService 
    {
        /// <summary>
        /// 添加指静脉
        /// </summary>
        /// <param name="veins"></param>
        /// <returns></returns>
        Task<VeinDto> VeinAddAsync(AddVeinDto veins);
        /// <summary>
        /// 删除指静脉
        /// </summary>
        /// <param name="fingerId"></param>
        /// <returns></returns>
        Task<VeinDto> VeinDeleteAsync(string fingerId);
        /// <summary>
        /// 根据id获取指静脉
        /// </summary>
        /// <param name="userId"></param>
        /// <returns></returns>
        Task<List<AddVeinDto>> GetVeinListByUserIdAsync(string userId);
    }
}
