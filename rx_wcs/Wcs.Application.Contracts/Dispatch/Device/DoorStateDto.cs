namespace Wcs.Dispatch.Device
{
    public class DoorStateDto
    {
        public bool success { get; set; }

        public string message { get; set; }

        /// <summary>
        /// 取档口状态：true：闭合，false：打开
        /// </summary>
        public bool doorState { get; set; }

        /// <summary>窗口物料检测。读不到有效传感器值时为 null。</summary>
        public bool? hasArchive { get; set; }
    }
}
