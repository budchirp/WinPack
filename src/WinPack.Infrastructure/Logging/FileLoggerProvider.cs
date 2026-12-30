using System.Diagnostics;
using System.Globalization;
using System.Text;
using Microsoft.Extensions.Logging;

namespace WinPack.Infrastructure.Logging;

public sealed class FileLoggerProvider : ILoggerProvider
{
    private const long DefaultMaxFileSizeBytes = 5 * 1024 * 1024;

    private readonly string _logFilePath;
    private readonly LogLevel _minimumLevel;
    private readonly long _maxFileSizeBytes;
    private readonly object _synchronizationLock = new();

    private StreamWriter? _writer;
    private bool _disabled;
    private bool _disposed;

    public FileLoggerProvider(
        string logFilePath,
        LogLevel minimumLevel = LogLevel.Information,
        long maxFileSizeBytes = DefaultMaxFileSizeBytes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(logFilePath);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxFileSizeBytes);

        _logFilePath = logFilePath;
        _minimumLevel = minimumLevel;
        _maxFileSizeBytes = maxFileSizeBytes;
    }

    public ILogger CreateLogger(string categoryName) => new FileLogger(this, categoryName);

    public void Dispose()
    {
        lock (_synchronizationLock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _writer?.Dispose();
            _writer = null;
        }
    }

    private void WriteEntry(string categoryName, LogLevel logLevel, EventId eventId, string message, Exception? exception)
    {
        var timestamp = DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss.fff zzz", CultureInfo.InvariantCulture);
        var builder = new StringBuilder()
            .Append(timestamp).Append(" [").Append(logLevel).Append("] ")
            .Append(categoryName);

        if (eventId.Id != 0)
        {
            builder.Append('(').Append(eventId.Id.ToString(CultureInfo.InvariantCulture)).Append(')');
        }

        builder.Append(": ").Append(message);

        if (exception is not null)
        {
            builder.AppendLine().Append(exception);
        }

        var line = builder.ToString();

        lock (_synchronizationLock)
        {
            if (_disposed || _disabled)
            {
                return;
            }

            try
            {
                _writer ??= OpenWriter();
                _writer.WriteLine(line);
            }
            catch (Exception loggingException) when (loggingException is IOException or UnauthorizedAccessException or NotSupportedException)
            {
                _disabled = true;
                _writer?.Dispose();
                _writer = null;
                Debug.WriteLine($"WinPack file logging was disabled: {loggingException.Message}");
            }
        }
    }

    private StreamWriter OpenWriter()
    {
        var directory = Path.GetDirectoryName(_logFilePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var fileInfo = new FileInfo(_logFilePath);
        if (fileInfo.Exists && fileInfo.Length >= _maxFileSizeBytes)
        {
            var previousPath = Path.ChangeExtension(_logFilePath, ".previous.log");
            File.Move(_logFilePath, previousPath, overwrite: true);
        }

        var stream = new FileStream(_logFilePath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
        return new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)) { AutoFlush = true };
    }

    private sealed class FileLogger : ILogger
    {
        private readonly FileLoggerProvider _provider;
        private readonly string _categoryName;

        public FileLogger(FileLoggerProvider provider, string categoryName)
        {
            _provider = provider;
            _categoryName = categoryName;
        }

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) =>
            logLevel != LogLevel.None && logLevel >= _provider._minimumLevel;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel))
            {
                return;
            }

            ArgumentNullException.ThrowIfNull(formatter);
            _provider.WriteEntry(_categoryName, logLevel, eventId, formatter(state, exception), exception);
        }
    }
}
