using System.Globalization;
using System.Text;

namespace ClientApi.Logging;

/// <summary>保留标准输出和错误输出，并将两者追加到按本地日期滚动的文本日志。</summary>
internal sealed class DailyConsoleLog : IDisposable
{
    /// <summary>含当天在内保留的本地日历天数。</summary>
    private const int RetentionDays = 30;
    /// <summary>控制台日志的专属文件名前缀，用于限定清理范围。</summary>
    private const string FilePrefix = "ClientApi_";
    private const string DateFormat = "yyyyMMdd";
    private readonly string _directory;
    private readonly TimeProvider _clock;
    private readonly TextWriter _stdout = Console.Out;
    private readonly TextWriter _stderr = Console.Error;
    private readonly object _gate = new();
    private readonly ITimer _timer;
    private DateOnly? _activeDate;
    /** 文件写入失败后短暂等待，避免磁盘故障时每条输出都重复报错。 */
    private DateTimeOffset _nextWriteAttempt;
    private StreamWriter? _file;
    private bool _disposed;

    /// <summary>启动日志记录。目录不可写时，错误会报告到原控制台。</summary>
    public DailyConsoleLog(string directory, TimeProvider? clock = null)
    {
        _directory = directory;
        _clock = clock ?? TimeProvider.System;
        Refresh();
        // 即使跨天后没有新输出，也会检查过期文件。
        _timer = _clock.CreateTimer(_ => Refresh(), null, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(1));
        Console.SetOut(new ConsoleAndFileWriter(_stdout, this));
        Console.SetError(new ConsoleAndFileWriter(_stderr, this));
    }

    /// <summary>检查是否跨天。调用方可通过同一把锁保护文件切换与写入。</summary>
    private void Refresh()
    {
        lock (_gate)
        {
            if (_disposed) return;
            var today = DateOnly.FromDateTime(_clock.GetLocalNow().DateTime);
            if (_activeDate == today) return;
            _activeDate = today;
            try
            {
                CloseFile();
                Directory.CreateDirectory(_directory);
                DeleteExpiredFiles(today);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                _stderr.WriteLine($"初始化控制台日志目录失败：{error.Message}");
            }
        }
    }

    /// <summary>仅删除早于保留范围且文件名日期有效的 ClientApi 控制台日志。</summary>
    private void DeleteExpiredFiles(DateOnly today)
    {
        var oldest = today.AddDays(1 - RetentionDays);
        foreach (var path in Directory.EnumerateFiles(_directory, FilePrefix + "*.log"))
        {
            var name = Path.GetFileNameWithoutExtension(path);
            if (!string.Equals(Path.GetExtension(path), ".log", StringComparison.OrdinalIgnoreCase) ||
                !DateOnly.TryParseExact(name.AsSpan(FilePrefix.Length), DateFormat, CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var date) || date >= oldest) continue;
            try { File.Delete(path); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                _stderr.WriteLine($"清理过期控制台日志失败：{error.Message}");
            }
        }
    }

    /// <summary>先写原输出，再将同一片段追加到当日文件；文件错误不影响控制台。</summary>
    private void Write(TextWriter output, ReadOnlySpan<char> value, bool newLine)
    {
        lock (_gate)
        {
            if (newLine) output.WriteLine(value);
            else output.Write(value);
            if (_disposed) return;
            Refresh();
            if (_clock.GetUtcNow() < _nextWriteAttempt) return;
            try
            {
                if (_file == null)
                {
                    Directory.CreateDirectory(_directory);
                    var date = _activeDate!.Value.ToString(DateFormat, CultureInfo.InvariantCulture);
                    _file = new StreamWriter(Path.Combine(_directory, FilePrefix + date + ".log"), append: true, Encoding.UTF8)
                        { AutoFlush = true };
                }
                if (newLine) _file.WriteLine(value);
                else _file.Write(value);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                CloseFile();
                _nextWriteAttempt = _clock.GetUtcNow().AddMinutes(1);
                _stderr.WriteLine($"写入控制台日志失败：{error.Message}");
            }
        }
    }

    /// <summary>释放当前日志，不因清理时的磁盘异常阻止服务退出。</summary>
    private void CloseFile()
    {
        var file = _file;
        _file = null;
        try { file?.Dispose(); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            _stderr.WriteLine($"关闭控制台日志失败：{error.Message}");
        }
    }

    /// <summary>恢复原控制台输出，并停止检查和关闭日志文件。</summary>
    public void Dispose()
    {
        _timer.Dispose();
        Console.SetOut(_stdout);
        Console.SetError(_stderr);
        lock (_gate)
        {
            _disposed = true;
            CloseFile();
        }
    }

    /// <summary>镜像一个控制台输出流，由共享日志负责串行写入。</summary>
    private sealed class ConsoleAndFileWriter(TextWriter output, DailyConsoleLog log) : TextWriter
    {
        public override Encoding Encoding => output.Encoding;
        public override void Flush() => output.Flush();
        public override void Write(char value) => log.Write(output, new ReadOnlySpan<char>(in value), false);
        public override void Write(string? value) => log.Write(output, value.AsSpan(), false);
        public override void Write(char[] buffer, int index, int count) => log.Write(output, buffer.AsSpan(index, count), false);
        public override void Write(ReadOnlySpan<char> buffer) => log.Write(output, buffer, false);
        public override void WriteLine() => log.Write(output, default, true);
        public override void WriteLine(string? value) => log.Write(output, value.AsSpan(), true);
        public override void WriteLine(ReadOnlySpan<char> buffer) => log.Write(output, buffer, true);
    }
}
