using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using NexusWatch.Contracts;

namespace NexusWatch.Agent.Core;

/// <summary>
/// Bounded on-disk FIFO of unsent batches. It survives restarts; when full, the oldest data is dropped and counted.
/// </summary>
public sealed class DiskBuffer
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly string _directory;
    private readonly int _maxBatches;
    private readonly long _maxBytes;
    private readonly ILogger? _logger;
    private readonly Lock _gate = new();
    private readonly LinkedList<(string Path, long Size)> _files = new();
    private long _bytes;
    private long _sequence;

    public long Dropped { get; private set; }

    public DiskBuffer(string directory, int maxBatches, long maxBytes, ILogger? logger = null)
    {
        _directory = directory;
        _maxBatches = Math.Max(1, maxBatches);
        _maxBytes = Math.Max(64 * 1024, maxBytes);
        _logger = logger;
        Directory.CreateDirectory(directory);
        foreach (var leftover in Directory.GetFiles(directory, "*.tmp")) File.Delete(leftover);
        foreach (var path in Directory.GetFiles(directory, "*.json").Order(StringComparer.Ordinal))
        {
            var size = new FileInfo(path).Length;
            _files.AddLast((path, size));
            _bytes += size;
        }
        Trim();
    }

    public int Count { get { lock (_gate) return _files.Count; } }

    public void Enqueue(MetricBatchRequest batch)
    {
        var data = JsonSerializer.SerializeToUtf8Bytes(batch, Json);
        lock (_gate)
        {
            var name = string.Create(CultureInfo.InvariantCulture, $"{DateTime.UtcNow.Ticks:D20}-{_sequence++:D6}.json");
            var path = Path.Combine(_directory, name);
            AtomicFile.Write(path, data);
            _files.AddLast((path, data.Length));
            _bytes += data.Length;
            Trim();
        }
    }

    /// <returns>The oldest readable batch, or null when empty. Corrupt files are discarded and counted.</returns>
    public (string Id, MetricBatchRequest Batch)? Peek()
    {
        lock (_gate)
        {
            while (_files.First is { } first)
            {
                try
                {
                    var batch = JsonSerializer.Deserialize<MetricBatchRequest>(File.ReadAllBytes(first.Value.Path), Json);
                    if (batch?.Samples is not null) return (first.Value.Path, batch);
                }
                catch (Exception ex) when (ex is JsonException or IOException)
                {
                    _logger?.LogWarning(ex, "Discarding unreadable buffered batch {File}", first.Value.Path);
                }
                Dropped++;
                RemoveNode(first);
            }
            return null;
        }
    }

    public void Remove(string id)
    {
        lock (_gate)
        {
            for (var node = _files.First; node is not null; node = node.Next)
            {
                if (node.Value.Path != id) continue;
                RemoveNode(node);
                return;
            }
        }
    }

    private void RemoveNode(LinkedListNode<(string Path, long Size)> node)
    {
        _bytes -= node.Value.Size;
        _files.Remove(node);
        File.Delete(node.Value.Path);
    }

    private void Trim()
    {
        var dropped = 0;
        while (_files.Count > 1 && (_files.Count > _maxBatches || _bytes > _maxBytes))
        {
            RemoveNode(_files.First!);
            dropped++;
        }
        if (dropped == 0) return;
        Dropped += dropped;
        _logger?.LogWarning("Offline buffer is full: dropped {Count} oldest batch(es)", dropped);
    }
}

public sealed class ExponentialBackoff(TimeSpan initial, TimeSpan maximum, Func<double>? random = null)
{
    private int _failures;
    public int Failures => _failures;

    public TimeSpan Next()
    {
        var seconds = Math.Min(maximum.TotalSeconds, initial.TotalSeconds * Math.Pow(2, Math.Min(_failures, 30)));
        _failures++;
        // ±20 % jitter keeps a fleet from reconnecting in lock-step after a server outage.
        var jitter = 0.8 + 0.4 * (random?.Invoke() ?? Random.Shared.NextDouble());
        return TimeSpan.FromSeconds(Math.Min(maximum.TotalSeconds, seconds * jitter));
    }

    public void Reset() => _failures = 0;
}
