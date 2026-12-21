using System;
using WarehouseManagement.WcsTasks;
using WcsCheckCell = WarehouseManagement.WcsTasks.Dto.Cells;

namespace WarehouseManagement.Checks
{
    public partial class CheckAppService
    {
        /// <summary>
        /// 将 WCS 现场扫描事实与 WMS 下发时冻结的账面条码做精确比较。
        /// Flag 沿用现有盘点历史逻辑：2=一致、3=盘亏、4=盘盈、5=错位、6=扫描异常。
        /// WCS 只提供实际扫描事实，盘盈盘亏等业务结论必须由 WMS 在这里生成。
        /// </summary>
        public static (bool CanComplete, int Flag, string Remark) CompareCheckResult(
            string expectedPlateCode,
            WcsCheckCell actualResult)
        {
            string expected = expectedPlateCode?.Trim() ?? string.Empty;
            string actual = actualResult.PlateCode?.Trim() ?? string.Empty;

            switch (actualResult.Status)
            {
                case WcsCheckCellStatus.Unknown:
                case WcsCheckCellStatus.Waiting:
                case WcsCheckCellStatus.Scanning:
                    // Unknown 可能来自旧版响应、字段缺失或短暂序列化异常，不能第一次出现就结束盘点。
                    // 与 Waiting、Scanning 一样保留执行明细，等待下一轮查询或超时告警处理。
                    return (false, 0, $"等待现场扫描形成最终结果，当前状态：{actualResult.Status}");

                case WcsCheckCellStatus.Empty:
                    return string.IsNullOrEmpty(expected)
                        ? (true, 2, "盘点一致：账面为空，现场扫描也为空")
                        : (true, 3, $"盘亏：账面物料容器为{expected}，现场扫描为空");

                case WcsCheckCellStatus.Scanned:
                    if (string.IsNullOrEmpty(actual))
                        return (true, 6, "扫描异常：WCS标记扫描成功但未返回实际条码");

                    if (string.IsNullOrEmpty(expected))
                        return (true, 4, $"盘盈：账面为空，现场扫描到物料容器{actual}");

                    if (string.Equals(expected, actual, StringComparison.Ordinal))
                        return (true, 2, $"盘点一致：账面与现场均为物料容器{actual}");

                    return (true, 5, $"错位：账面物料容器为{expected}，现场扫描为{actual}");

                case WcsCheckCellStatus.ScanError:
                    return (true, 6, "扫码异常：二维码未能识别");

                case WcsCheckCellStatus.DeviceError:
                    return (true, 6, "设备异常：机械定位、通讯或扫码设备执行失败");

                default:
                    return (true, 6, $"扫描异常：无法识别的现场状态{actualResult.Status}");
            }
        }

    }
}
