using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NexusWatch.Agent.Core;
using NexusWatch.Contracts;

namespace NexusWatch.Agent.Tests;

public sealed class TempDirectory : IDisposable
{
    public string Path { get; } = Directory.CreateTempSubdirectory("nexuswatch-test-").FullName;
    public string File(string name) => System.IO.Path.Combine(Path, name);
    public void Dispose() => Directory.Delete(Path, recursive: true);
}

public class BufferTests
{
    private static MetricBatchRequest Batch(int id) => new([MetricSampleDto.Of(M.CpuUsage, id, DateTimeOffset.UtcNow)]);

    [Fact]
    public void Batches_are_delivered_oldest_first_and_survive_a_restart()
    {
        using var dir = new TempDirectory();
        var first = new DiskBuffer(dir.Path, 10, 1_000_000);
        first.Enqueue(Batch(1));
        first.Enqueue(Batch(2));

        var restarted = new DiskBuffer(dir.Path, 10, 1_000_000);
        Assert.Equal(2, restarted.Count);
        var next = restarted.Peek()!.Value;
        Assert.Equal(1, next.Batch.Samples[0].Value);
        restarted.Remove(next.Id);
        Assert.Equal(2, restarted.Peek()!.Value.Batch.Samples[0].Value);
    }

    [Fact]
    public void The_buffer_is_bounded_and_counts_what_it_drops()
    {
        using var dir = new TempDirectory();
        var buffer = new DiskBuffer(dir.Path, 3, 1_000_000);
        for (var i = 1; i <= 10; i++) buffer.Enqueue(Batch(i));
        Assert.Equal(3, buffer.Count);
        Assert.Equal(7, buffer.Dropped);
        Assert.Equal(8, buffer.Peek()!.Value.Batch.Samples[0].Value);
        Assert.Equal(3, Directory.GetFiles(dir.Path).Length);
    }

    [Fact]
    public void The_byte_limit_is_enforced()
    {
        using var dir = new TempDirectory();
        var buffer = new DiskBuffer(dir.Path, 1000, 64 * 1024);
        var big = new MetricBatchRequest(Enumerable.Range(0, 200).Select(i => MetricSampleDto.Of(M.CpuUsage, i, DateTimeOffset.UtcNow)).ToList());
        for (var i = 0; i < 20; i++) buffer.Enqueue(big);
        Assert.True(Directory.GetFiles(dir.Path).Sum(f => new FileInfo(f).Length) <= 64 * 1024);
        Assert.True(buffer.Dropped > 0);
    }

    [Fact]
    public void A_corrupt_file_is_skipped_rather_than_blocking_the_queue()
    {
        using var dir = new TempDirectory();
        File.WriteAllText(dir.File("00000000000000000001-000000.json"), "{ truncated");
        var buffer = new DiskBuffer(dir.Path, 10, 1_000_000);
        buffer.Enqueue(Batch(5));
        Assert.Equal(5, buffer.Peek()!.Value.Batch.Samples[0].Value);
        Assert.Equal(1, buffer.Dropped);
    }

    [Fact]
    public void Backoff_grows_exponentially_up_to_the_cap_and_resets()
    {
        var backoff = new ExponentialBackoff(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(60), () => 0.5);
        var delays = Enumerable.Range(0, 8).Select(_ => backoff.Next().TotalSeconds).ToArray();
        Assert.Equal([2, 4, 8, 16, 32, 60, 60, 60], delays);
        backoff.Reset();
        Assert.Equal(2, backoff.Next().TotalSeconds);
    }

    private sealed class ScriptedPublisher(params PublishOutcome[] outcomes) : IMetricPublisher
    {
        private readonly Queue<PublishOutcome> _outcomes = new(outcomes);
        public List<double> Attempted { get; } = [];
        public Task<PublishOutcome> PublishAsync(MetricBatchRequest batch, CancellationToken ct)
        {
            Attempted.Add(batch.Samples[0].Value);
            return Task.FromResult(_outcomes.Dequeue());
        }
    }

    private sealed class MemoryStore : ICredentialStore
    {
        public AgentIdentity? Identity = new(Guid.NewGuid(), Guid.NewGuid(), "secret");
        public AgentIdentity? Load() => Identity;
        public void Save(AgentIdentity identity) => Identity = identity;
    }

    [Fact]
    public async Task Data_is_kept_during_an_outage_and_delivered_in_order_after_reconnecting()
    {
        using var dir = new TempDirectory();
        var buffer = new DiskBuffer(dir.Path, 10, 1_000_000);
        buffer.Enqueue(Batch(1));
        buffer.Enqueue(Batch(2));
        var publisher = new ScriptedPublisher(PublishOutcome.Retry, PublishOutcome.Retry, PublishOutcome.Unauthorized,
            PublishOutcome.Delivered, PublishOutcome.Delivered);
        var delivery = new DeliveryService(buffer, publisher, new AgentSession(new MemoryStore()), NullLogger<DeliveryService>.Instance);

        var first = await delivery.DeliverNextAsync(default);
        var second = await delivery.DeliverNextAsync(default);
        await delivery.DeliverNextAsync(default);
        Assert.Equal(2, buffer.Count);
        Assert.True(second > first);

        await delivery.DeliverNextAsync(default);
        await delivery.DeliverNextAsync(default);
        Assert.Equal(0, buffer.Count);
        Assert.Equal([1, 1, 1, 1, 2], publisher.Attempted);
    }

    [Fact]
    public async Task A_permanently_rejected_batch_does_not_block_later_ones()
    {
        using var dir = new TempDirectory();
        var buffer = new DiskBuffer(dir.Path, 10, 1_000_000);
        buffer.Enqueue(Batch(1));
        buffer.Enqueue(Batch(2));
        var publisher = new ScriptedPublisher(PublishOutcome.Discard, PublishOutcome.Delivered);
        var delivery = new DeliveryService(buffer, publisher, new AgentSession(new MemoryStore()), NullLogger<DeliveryService>.Instance);
        await delivery.DeliverNextAsync(default);
        await delivery.DeliverNextAsync(default);
        Assert.Equal(0, buffer.Count);
    }

    private sealed class XorProtector : ICredentialProtector
    {
        public byte[] Protect(byte[] data) => data.Select(b => (byte)(b ^ 0x5A)).ToArray();
        public byte[] Unprotect(byte[] data) => Protect(data);
    }

    [Fact]
    public void The_credential_is_stored_through_the_protector()
    {
        using var dir = new TempDirectory();
        var store = new FileCredentialStore(dir.Path, new XorProtector());
        Assert.Null(store.Load());
        var identity = new AgentIdentity(Guid.NewGuid(), Guid.NewGuid(), "top-secret-value");
        store.Save(identity);
        Assert.Equal(identity, store.Load());
        Assert.DoesNotContain("top-secret-value", File.ReadAllText(dir.File("identity.dat")));
        if (!OperatingSystem.IsWindows())
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(dir.File("identity.dat")));
    }

    [Theory]
    [InlineData("https://monitor.corp.example", false, true)]
    [InlineData("http://localhost:5180", false, true)]
    [InlineData("http://monitor.corp.example", false, false)]
    [InlineData("http://monitor.corp.example", true, true)]
    [InlineData("ftp://monitor", false, false)]
    public void Plain_http_to_a_remote_server_is_refused(string url, bool allow, bool valid)
    {
        var options = new AgentOptions { ServerUrl = url, AllowInsecureHttp = allow };
        if (valid) Assert.NotNull(options.ValidateServerUrl());
        else Assert.Throws<InvalidOperationException>(() => options.ValidateServerUrl());
    }
}

public class CollectionRunnerTests
{
    private sealed class Stub(string name, Func<CancellationToken, Task<CollectionResult>> run) : ICollector
    {
        public string Name => name;
        public Task<CollectionResult> CollectAsync(CollectionContext context, CancellationToken ct) => run(ct);
    }

    private static CollectionRunner Runner(AgentState state, IOptions<AgentOptions> options, params ICollector[] collectors) =>
        new(collectors, state, options, TimeProvider.System, NullLogger<CollectionRunner>.Instance);

    [Fact]
    public async Task One_failing_collector_is_reported_and_does_not_stop_the_others()
    {
        var options = Options.Create(new AgentOptions { CollectorTimeoutSeconds = 1 });
        var state = new AgentState(options);
        var runner = Runner(state, options,
            new Stub("good", _ => { var r = new CollectionResult(); r.Add(M.CpuUsage, 5, DateTimeOffset.UtcNow); return Task.FromResult(r); }),
            new Stub("throws", _ => throw new InvalidOperationException("boom")),
            new Stub("denied", _ => throw new UnauthorizedAccessException("no access")),
            new Stub("hangs", async _ => { await Task.Delay(TimeSpan.FromSeconds(30), CancellationToken.None); return new CollectionResult(); }));

        var batches = await runner.CollectAsync(default);

        Assert.Single(batches.SelectMany(b => b.Samples));
        Assert.Equal(CollectorState.Ok, state.Collectors["good"].State);
        Assert.Equal((CollectorState.Error, "boom"), (state.Collectors["throws"].State, state.Collectors["throws"].Message));
        Assert.Equal(CollectorState.PermissionDenied, state.Collectors["denied"].State);
        Assert.Contains("Timed out", state.Collectors["hangs"].Message);
        Assert.Null(state.Collectors["throws"].LastSuccess);

        await runner.CollectAsync(default);
        Assert.Contains("still hanging", state.Collectors["hangs"].Message);
    }

    [Fact]
    public async Task Large_collections_are_split_to_the_protocol_limit()
    {
        var options = Options.Create(new AgentOptions());
        var runner = Runner(new AgentState(options), options, new Stub("many", _ =>
        {
            var r = new CollectionResult();
            for (var i = 0; i < ProtocolLimits.MaxSamplesPerBatch + 10; i++) r.Add(M.CpuUsage, 1, DateTimeOffset.UtcNow, ("i", i.ToString()));
            return Task.FromResult(r);
        }));
        var batches = await runner.CollectAsync(default);
        Assert.Equal(2, batches.Count);
        Assert.NotNull(batches[0].Inventory);
        Assert.Null(batches[1].Inventory);
    }

    [Fact]
    public void Non_finite_values_are_never_emitted()
    {
        var result = new CollectionResult();
        result.Add(M.CpuUsage, double.NaN, DateTimeOffset.UtcNow);
        result.Add(M.CpuUsage, double.PositiveInfinity, DateTimeOffset.UtcNow);
        Assert.Empty(result.Samples);
    }

    [Fact]
    public void Rates_need_two_readings_and_ignore_counter_resets()
    {
        var rates = new RateTracker();
        var t = DateTimeOffset.UnixEpoch;
        Assert.Null(rates.Rate("a", 1000, t));
        Assert.Equal(100, rates.Rate("a", 2000, t.AddSeconds(10)));
        Assert.Null(rates.Rate("a", 5, t.AddSeconds(20)));
    }
}

public class IisLogTests
{
    private const string Header = "#Software: Microsoft Internet Information Services 10.0\n#Fields: date time cs-method cs-uri-stem sc-status time-taken\n";

    private static (IisLogCollector, string) Create(TempDirectory dir)
    {
        var site = Directory.CreateDirectory(dir.File("logs/W3SVC1")).FullName;
        var options = Options.Create(new AgentOptions
        {
            StateDirectory = dir.File("state"),
            Iis = new AgentOptions.IisOptions { LogDirectories = [dir.File("logs")] },
        });
        return (new IisLogCollector(options, TimeProvider.System), Path.Combine(site, "u_ex260601.log"));
    }

    private static double? Value(CollectionResult r, string metric) => r.Samples.SingleOrDefault(s => s.Metric == metric)?.Value;
    private static Task<CollectionResult> Run(IisLogCollector c) => c.CollectAsync(new CollectionContext(new AgentPolicy(30, null, [])), default);

    [Fact]
    public async Task Only_appended_complete_lines_are_counted_exactly_once()
    {
        using var dir = new TempDirectory();
        var (collector, log) = Create(dir);
        File.WriteAllText(log, Header + "2026-06-01 10:00:00 GET /old 500 10\n");
        Assert.Empty((await Run(collector)).Samples); // existing history is not imported

        File.AppendAllText(log, "2026-06-01 10:01:00 GET /a 200 10\n2026-06-01 10:01:01 GET /b 302 20\n"
                                + "2026-06-01 10:01:02 GET /c 404 30\n2026-06-01 10:01:03 GET /d 503 400\n2026-06-01 10:01:04 GET /partial 2");
        var result = await Run(collector);
        Assert.Equal(4, Value(result, M.IisLogRequests));
        Assert.Equal(1, Value(result, M.IisLog2xx));
        Assert.Equal(1, Value(result, M.IisLog3xx));
        Assert.Equal(1, Value(result, M.IisLog4xx));
        Assert.Equal(1, Value(result, M.IisLog5xx));
        Assert.Equal(115, Value(result, M.IisLogResponseAvg));
        Assert.Equal(400, Value(result, M.IisLogResponseP95));

        File.AppendAllText(log, "00 50\n"); // completes the partial line
        var next = await Run(collector);
        Assert.Equal(1, Value(next, M.IisLogRequests));
        Assert.Equal(0, Value(next, M.IisLog5xx));
    }

    [Fact]
    public async Task Offsets_survive_a_restart()
    {
        using var dir = new TempDirectory();
        var (collector, log) = Create(dir);
        File.WriteAllText(log, Header);
        await Run(collector);
        File.AppendAllText(log, "2026-06-01 10:01:00 GET /a 200 10\n");
        await Run(collector);
        File.AppendAllText(log, "2026-06-01 10:02:00 GET /a 500 10\n");
        var (restarted, _) = Create(dir);
        var result = await Run(restarted);
        Assert.Equal(1, Value(result, M.IisLogRequests));
        Assert.Equal(1, Value(result, M.IisLog5xx));
    }

    [Fact]
    public async Task Missing_configuration_and_folders_are_explained()
    {
        var off = new IisLogCollector(Options.Create(new AgentOptions()), TimeProvider.System);
        Assert.Equal(CollectorState.NotConfigured, (await Run(off)).State);

        using var dir = new TempDirectory();
        var missing = new IisLogCollector(Options.Create(new AgentOptions
        {
            StateDirectory = dir.Path, Iis = new AgentOptions.IisOptions { LogDirectories = [dir.File("nope")] },
        }), TimeProvider.System);
        var result = await Run(missing);
        Assert.Equal(CollectorState.NotConfigured, result.State);
        Assert.Contains("does not exist", result.Message);
    }
}
