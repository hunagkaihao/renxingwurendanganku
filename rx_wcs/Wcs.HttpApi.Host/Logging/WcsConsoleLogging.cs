using Serilog;
using Serilog.Core;
using Serilog.Events;
using Serilog.Sinks.SystemConsole.Themes;

namespace Wcs;

internal static class WcsConsoleLogging
{
    /// <summary>控制台和文本日志共用的消息布局。</summary>
    private const string OutputTemplate = "[{Timestamp:yyyy-MM-dd HH:mm:ss.fff} {Level:u3}] {SourceContext} {Message:lj}{NewLine}{Exception}";

    public static Logger CreateLogger()
    {
        return new LoggerConfiguration()
            // ILogger 的最低级别仍由 Logging:LogLevel 控制，这里不额外丢弃业务日志。
            .MinimumLevel.Verbose()
            .MinimumLevel.Override("Microsoft.EntityFrameworkCore", LogEventLevel.Warning)
            .MinimumLevel.Override("Microsoft.AspNetCore", LogEventLevel.Warning)
            .MinimumLevel.Override("Volo.Abp", LogEventLevel.Warning)
            .MinimumLevel.Override("System.Net.Http", LogEventLevel.Warning)
            // 启停信息由 Program 的生命周期回调用中文输出；保留该分类的警告和错误。
            .MinimumLevel.Override("Microsoft.Hosting.Lifetime", LogEventLevel.Warning)
            .Enrich.FromLogContext()
            .WriteTo.Console(
                theme: AnsiConsoleTheme.Code,
                outputTemplate: OutputTemplate)
            .WriteTo.Sink(new WcsDailyTextLog(OutputTemplate))
            .CreateLogger();
    }
}
