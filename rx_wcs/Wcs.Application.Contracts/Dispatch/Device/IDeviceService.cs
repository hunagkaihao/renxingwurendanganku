using Wcs.Dispatch.Device;
using System.Threading.Tasks;
using Volo.Abp.Application.Services;

namespace Wcs.Dispatch;

public interface IDeviceService : IApplicationService
{
    public Task<DeviceConnStatesDto> GetDeviceConnStateAsync();

    /// <summary>通过 DB500 下发手动柜门开锁命令。</summary>
    public Task<ResponseDto> OpenDoorAsync(string doorCode, int? reservationId = null);

    public Task<DoorStateDto> GetDoorStateAsync(string doorCode);
}
