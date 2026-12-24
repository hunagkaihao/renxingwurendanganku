using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Volo.Abp.Application.Dtos;
using Volo.Abp.Application.Services;
using WarehouseManagement.Faces.Dto;

namespace WarehouseManagement.Faces
{
    public interface IFaceAppService : IApplicationService
    {
        /// <summary>
        /// 添加人脸信息
        /// </summary>
        /// <param name="faces"></param>
        /// <returns></returns>
        Task<FaceDto> FaceAddAsync(AddFaceDto faces);
        /// <summary>
        /// 删除人脸信息
        /// </summary>
        /// <param name="userid"></param>
        /// <returns></returns>
        Task<FaceDto> FaceDeleteAsync(string  userid);
        /// <summary>
        /// 获取照片
        /// </summary>
        /// <param name="userid"></param>
        /// <returns></returns>
        Task<GetFaceDto> GetFaceByUserIdAsync(string userid);
    }
}
