using System.Text;
using System.Threading.Channels;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging.Console;

namespace LandBase.Hosting;

/// <summary>
/// ADR-107: hosting on a Windows Server without containers (API in IIS, Worker as a Windows Service). Linked into LandBase.Api and
/// LandBase.Worker as source (no new assembly). Everything is opt-in through configuration, so containers, development and tests are unchanged:
/// - <c>Hosting:SecretsFile</c> – absolute path of a JSON file with the secrets (connection string, signing / PII keys, provider keys). The file
///   lives outside the release folder and is readable only by Administrators, SYSTEM and the one Windows identity that runs the component
///   (deploy/windows-iis/set-secrets.ps1 writes it and sets the ACL). Keys are flat ("Database:ConnectionString") or nested JSON. A configured
///   file that is missing or unreadable stops start-up: running without the secrets would only fail later and less clearly;
/// - <c>Logging:File:Path</c> – folder for JSON-lines log files (the same JSON as <c>Logging__Console__FormatterName=json</c> in Docker),
///   one file per day and component, rolled over at <c>Logging:File:MaxFileSizeMB</c> (50) and pruned to <c>Logging:File:RetainedFileCount</c>
///   (60) files. Filtering uses the usual <c>Logging:File:LogLevel</c> section (provider alias "File"). Writing happens on a background
///   queue; when the disk is full or the queue overflows, lines are dropped – logging never stops the application.
/// </summary>
internal static class OnPremHosting
{
    public const string SecretsFileKey = "Hosting:SecretsFile";

    public static void AddSecretsFile(ConfigurationManager configuration)
    {
        var path = configuration[SecretsFileKey];
        if (string.IsNullOrWhiteSpace(path)) return;
        if (!Path.IsPathRooted(path))
            throw new InvalidOperationException($"{SecretsFileKey} must be an absolute path (deploy/windows-iis/set-secrets.ps1).");
        if (!File.Exists(path))
            throw new InvalidOperationException(
                $"{SecretsFileKey} '{path}' does not exist or this account cannot read it. Run deploy/windows-iis/set-secrets.ps1 (it sets the file ACL).");
        configuration.AddJsonFile(path, optional: false, reloadOnChange: false);
    }

    public static void AddJsonFileLogging(ILoggingBuilder logging, IConfiguration configuration, string defaultPrefix)
    {
        var section = configuration.GetSection("Logging:File");
        var folder = section["Path"];
        if (string.IsNullOrWhiteSpace(folder)) return;
        var prefix = section["FilePrefix"] is { Length: > 0 } p ? p : defaultPrefix;
        var maxBytes = Math.Clamp(section.GetValue("MaxFileSizeMB", 50), 1, 1024) * 1024L * 1024L;
        var retained = Math.Clamp(section.GetValue("RetainedFileCount", 60), 2, 10_000);
        logging.AddConsole();   // registers the built-in formatters (idempotent); the file provider reuses the JSON one
        logging.Services.AddSingleton<ILoggerProvider>(sp => new JsonFileLoggerProvider(
            new RollingFileWriter(folder, prefix, maxBytes, retained, () => DateTime.Now),
            sp.GetServices<ConsoleFormatter>().First(f => f.Name == ConsoleFormatterNames.Json)));
    }
}

[ProviderAlias("File")]
internal sealed class JsonFileLoggerProvider(RollingFileWriter writer, ConsoleFormatter formatter) : ILoggerProvider, ISupportExternalScope
{
    [ThreadStatic] private static StringWriter? _buffer;
    private IExternalScopeProvider? _scopes;

    public ILogger CreateLogger(string categoryName) => new JsonFileLogger(categoryName, this);
    public void SetScopeProvider(IExternalScopeProvider scopeProvider) => _scopes = scopeProvider;
    public void Dispose() => writer.Dispose();

    internal void Write<TState>(in LogEntry<TState> entry)
    {
        var buffer = _buffer ??= new StringWriter();
        buffer.GetStringBuilder().Clear();
        formatter.Write(entry, _scopes, buffer);
        if (buffer.GetStringBuilder().Length > 0) writer.Enqueue(buffer.ToString());
    }

    private sealed class JsonFileLogger(string category, JsonFileLoggerProvider provider) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;   // scopes come from the external scope provider
        public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (IsEnabled(logLevel)) provider.Write(new LogEntry<TState>(logLevel, category, eventId, state, exception, formatter));
        }
    }
}

/// <summary>
/// Appends lines to <c>{prefix}-{yyyyMMdd}-{nnn}.log</c> (local date; the names sort in time order). A new file starts on a new day or when the
/// current one would pass <c>maxBytes</c>; after each new file only the newest <c>retainedFiles</c> files of this prefix are kept.
/// </summary>
internal sealed class RollingFileWriter : IDisposable
{
    private readonly Channel<string> _queue = Channel.CreateBounded<string>(
        new BoundedChannelOptions(10_000) { FullMode = BoundedChannelFullMode.DropWrite, SingleReader = true });
    private readonly string _folder;
    private readonly string _prefix;
    private readonly long _maxBytes;
    private readonly int _retained;
    private readonly Func<DateTime> _clock;
    private readonly Task _pump;
    private StreamWriter? _current;
    private string _day = "";
    private long _size;

    public RollingFileWriter(string folder, string prefix, long maxBytes, int retainedFiles, Func<DateTime> clock, bool background = true)
    {
        _folder = folder;
        _prefix = prefix;
        _maxBytes = maxBytes;
        _retained = retainedFiles;
        _clock = clock;
        _pump = background ? Task.Run(PumpAsync) : Task.CompletedTask;
    }

    public string? CurrentPath { get; private set; }

    public static string FileName(string prefix, DateTime day, int index) => $"{prefix}-{day:yyyyMMdd}-{index:000}.log";

    public void Enqueue(string line) => _queue.Writer.TryWrite(line);

    private async Task PumpAsync()
    {
        while (await _queue.Reader.WaitToReadAsync().ConfigureAwait(false))
        {
            while (_queue.Reader.TryRead(out var line)) Append(line);
            try { _current?.Flush(); } catch (IOException) { Close(); }
        }
    }

    /// <summary>Writes one line now (the background pump calls this; tests call it directly).</summary>
    internal void Append(string line)
    {
        try
        {
            var bytes = Encoding.UTF8.GetByteCount(line);
            var now = _clock();
            var day = now.ToString("yyyyMMdd");
            if (_current is null || day != _day || (_size > 0 && _size + bytes > _maxBytes)) Roll(now, day, bytes);
            _current!.Write(line);
            _size += bytes;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Close();   // disk full, folder removed, ACL changed: drop the line, try a fresh file next time
        }
    }

    internal void Flush() => _current?.Flush();

    private void Roll(DateTime now, string day, int nextBytes)
    {
        var sameDay = day == _day && CurrentPath is not null;
        Close();
        Directory.CreateDirectory(_folder);
        var index = 0;
        if (sameDay) index = IndexOf(CurrentPath!) + 1;
        // After a restart: continue the newest file of the day while it has room.
        while (File.Exists(Path.Combine(_folder, FileName(_prefix, now, index))) &&
               new FileInfo(Path.Combine(_folder, FileName(_prefix, now, index))).Length + nextBytes > _maxBytes) index++;
        CurrentPath = Path.Combine(_folder, FileName(_prefix, now, index));
        var stream = new FileStream(CurrentPath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
        _current = new StreamWriter(stream, new UTF8Encoding(false));
        _size = stream.Length;
        _day = day;
        Prune();
    }

    private static int IndexOf(string path)
    {
        var name = Path.GetFileNameWithoutExtension(path);
        return int.TryParse(name[(name.LastIndexOf('-') + 1)..], out var i) ? i : 0;
    }

    private void Prune()
    {
        var files = Directory.GetFiles(_folder, $"{_prefix}-????????-???.log").Order(StringComparer.Ordinal).ToList();
        foreach (var old in files.Take(Math.Max(0, files.Count - _retained)))
        {
            try { File.Delete(old); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* in use: next time */ }
        }
    }

    private void Close()
    {
        try { _current?.Dispose(); } catch (IOException) { /* nothing more to do */ }
        _current = null;
    }

    public void Dispose()
    {
        _queue.Writer.TryComplete();
        try { _pump.Wait(TimeSpan.FromSeconds(3)); } catch (AggregateException) { /* shutting down */ }
        Close();
    }
}
