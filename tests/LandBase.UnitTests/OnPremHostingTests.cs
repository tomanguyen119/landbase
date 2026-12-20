using LandBase.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace LandBase.UnitTests;

/// <summary>ADR-107: secrets file and rotating JSON log files used by the API (IIS) and the Worker (Windows Service).</summary>
public sealed class OnPremHostingTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "lc-onprem-" + Guid.NewGuid().ToString("N"));

    public OnPremHostingTests() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    [Fact]
    public void Without_settings_nothing_changes()
    {
        var config = new ConfigurationManager();
        config.AddInMemoryCollection(new Dictionary<string, string?> { ["Database:ConnectionString"] = "env" });
        OnPremHosting.AddSecretsFile(config);
        Assert.Equal("env", config["Database:ConnectionString"]);

        var services = new ServiceCollection();
        services.AddLogging(b => OnPremHosting.AddJsonFileLogging(b, config, "api"));
        Assert.DoesNotContain(services, d => d.ImplementationFactory is not null && d.ServiceType == typeof(ILoggerProvider));
    }

    [Fact]
    public void Secrets_file_with_flat_colon_keys_overrides_environment_values()
    {
        // set-secrets.ps1 writes flat keys ("Pii:Keys:k1"); the JSON provider must read them as the nested configuration paths.
        var file = Path.Combine(_dir, "api.json");
        File.WriteAllText(file, """{ "Database:ConnectionString": "from-file", "Pii:Keys:k1": "a2V5", "Pii": { "ActiveKeyId": "k1" } }""");
        var config = new ConfigurationManager();
        config.AddInMemoryCollection(new Dictionary<string, string?> { ["Database:ConnectionString"] = "env", [OnPremHosting.SecretsFileKey] = file });
        OnPremHosting.AddSecretsFile(config);
        Assert.Equal("from-file", config["Database:ConnectionString"]);
        Assert.Equal("a2V5", config.GetSection("Pii:Keys").GetChildren().Single(c => c.Key == "k1").Value);
        Assert.Equal("k1", config["Pii:ActiveKeyId"]);
    }

    [Theory]
    [InlineData("relative\\api.json")]
    [InlineData("__missing__")]
    public void A_configured_secrets_file_that_cannot_be_read_stops_start_up(string path)
    {
        var config = new ConfigurationManager();
        var value = path == "__missing__" ? Path.Combine(_dir, "nope.json") : path;
        config.AddInMemoryCollection(new Dictionary<string, string?> { [OnPremHosting.SecretsFileKey] = value });
        var e = Assert.Throws<InvalidOperationException>(() => OnPremHosting.AddSecretsFile(config));
        Assert.Contains(OnPremHosting.SecretsFileKey, e.Message);
    }

    [Fact]
    public void File_names_sort_in_time_order()
    {
        var names = new[]
        {
            RollingFileWriter.FileName("api", new DateTime(2026, 12, 19), 1),
            RollingFileWriter.FileName("api", new DateTime(2026, 12, 18), 0),
            RollingFileWriter.FileName("api", new DateTime(2026, 12, 19), 0),
        };
        Assert.Equal(["api-20261218-000.log", "api-20261219-000.log", "api-20261219-001.log"], names.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Rolls_over_by_size_and_by_day_and_keeps_only_the_newest_files()
    {
        var now = new DateTime(2026, 12, 19, 10, 0, 0);
        using var w = new RollingFileWriter(_dir, "worker", maxBytes: 100, retainedFiles: 3, () => now, background: false);
        var line = new string('x', 59) + "\n";   // 60 bytes: one line per file
        w.Append(line); w.Append(line); w.Append(line);
        now = now.AddDays(1);
        w.Append(line);
        w.Flush();
        var files = Directory.GetFiles(_dir).Select(Path.GetFileName).Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(["worker-20261219-001.log", "worker-20261219-002.log", "worker-20261220-000.log"], files);
        Assert.All(files, f => Assert.Equal(60, new FileInfo(Path.Combine(_dir, f!)).Length));
    }

    [Fact]
    public void After_a_restart_the_newest_file_of_the_day_is_continued_while_it_has_room()
    {
        var now = new DateTime(2026, 12, 19, 10, 0, 0);
        using (var first = new RollingFileWriter(_dir, "api", 1000, 10, () => now, background: false)) first.Append("{\"a\":1}\n");
        using var second = new RollingFileWriter(_dir, "api", 1000, 10, () => now, background: false);
        second.Append("{\"a\":2}\n");
        second.Flush();
        Assert.Equal("api-20261219-000.log", Path.GetFileName(second.CurrentPath));
        second.Dispose();
        Assert.Equal(["{\"a\":1}", "{\"a\":2}"], File.ReadAllLines(Path.Combine(_dir, "api-20261219-000.log")));
    }

    [Fact]
    public void Writes_the_same_json_lines_as_the_console_formatter_with_scopes()
    {
        var config = new ConfigurationManager();
        config.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Logging:File:Path"] = _dir,
            ["Logging:Console:FormatterOptions:IncludeScopes"] = "true",
        });
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(config);
        services.AddLogging(b => { b.AddConfiguration(config.GetSection("Logging")); OnPremHosting.AddJsonFileLogging(b, config, "api"); });
        using (var sp = services.BuildServiceProvider())
        {
            var log = sp.GetRequiredService<ILoggerFactory>().CreateLogger("LandBase.Test");
            using (log.BeginScope("CorrelationId:{CorrelationId}", "abc12345"))
                log.LogWarning("Readiness check {Check} failed", "database");
        }   // disposing the provider drains the queue
        var file = Directory.GetFiles(_dir, "api-*.log").Single();
        var json = System.Text.Json.JsonDocument.Parse(File.ReadAllLines(file).Single()).RootElement;
        Assert.Equal("Warning", json.GetProperty("LogLevel").GetString());
        Assert.Equal("LandBase.Test", json.GetProperty("Category").GetString());
        Assert.Equal("Readiness check database failed", json.GetProperty("Message").GetString());
        Assert.Contains("abc12345", json.GetProperty("Scopes").ToString());
    }
}
