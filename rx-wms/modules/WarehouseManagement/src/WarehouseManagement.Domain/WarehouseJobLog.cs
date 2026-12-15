using Serilog;

namespace WarehouseManagement
{
    /// <summary>标记需要保存到 WMS 作业日志文件的关键业务事件。</summary>
    public static class WarehouseJobLog
    {
        /// <summary>文件日志用此属性识别作业事件。</summary>
        public const string PropertyName = "WarehouseJob";

        /// <summary>使用当前 Serilog 日志实例，并附带业务来源。</summary>
        public static ILogger For<T>() => Log.ForContext<T>().ForContext(PropertyName, true);
    }
}
