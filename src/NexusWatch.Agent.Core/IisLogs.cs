using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using NexusWatch.Contracts;

namespace NexusWatch.Agent.Core;

public sealed class IisLogSummary
{
    public int Requests, Status2xx, Status3xx, Status4xx, Status5xx;
    public List<double> TimeTaken { get; } = [];
}

/// <summary>Parser for the IIS W3C extended log format. The #Fields directive defines the column layout.</summary>
public sealed class W3CLogParser
{
    private int _status = -1;
    private int _timeTaken = -1;
    public string? Fields { get; private set; }

    public void UseFields(string directive)
    {
        Fields = directive;
        var names = directive["#Fields:".Length..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        _status = Array.IndexOf(names, "sc-status");
        _timeTaken = Array.IndexOf(names, "time-taken");
    }

    public void Process(string line, IisLogSummary summary)
    {
        if (line.Length == 0) return;
        if (line[0] == '#')
        {
            if (line.StartsWith("#Fields:", StringComparison.Ordinal)) UseFields(line);
            return;
        }
        if (_status < 0) return;
        var columns = line.Split(' ');
        if (_status >= columns.Length || !int.TryParse(columns[_status], CultureInfo.InvariantCulture, out var status)) return;
        summary.Requests++;
        switch (status / 100)
        {
            case 2: summary.Status2xx++; break;
            case 3: summary.Status3xx++; break;
            case 4: summary.Status4xx++; break;
            case 5: summary.Status5xx++; break;
        }
        if (_timeTaken >= 0 && _timeTaken < columns.Length
            && double.TryParse(columns[_timeTaken], CultureInfo.InvariantCulture, out var ms))
            summary.TimeTaken.Add(ms);
    }
}

/// <summary>
/// Reads only what was appended since the last run. Existing history is skipped on first start.
/// Offsets are persisted so restarts neither lose nor double count lines.
/// </summary>
public sealed class IisLogCollector(IOptions<AgentOptions> options, TimeProvider clock) : IIISMetricsCollector
{
    private const long MaxBytesPerFile = 16 * 1024 * 1024;
    private sealed record FileCursor(long Offset, string? Fields);
    private Dictionary<string, FileCursor>? _cursors;

    public string Name => "iis-logs";

    private string StatePath => Path.Combine(options.Value.StateDirectory, "iis-log-offsets.json");

    public Task<CollectionResult> CollectAsync(CollectionContext context, CancellationToken ct)
    {
        var roots = options.Value.Iis.LogDirectories;
        if (!options.Value.Iis.Enabled || roots.Count == 0)
            return Task.FromResult(CollectionResult.Failed(CollectorState.NotConfigured,
                "IIS log analysis is off. Set Agent:Iis:LogDirectories and grant the agent account read access."));

        var firstRun = false;
        if (_cursors is null)
        {
            firstRun = !File.Exists(StatePath);
            _cursors = firstRun ? [] : JsonSerializer.Deserialize<Dictionary<string, FileCursor>>(File.ReadAllText(StatePath)) ?? [];
        }

        var result = new CollectionResult();
        var sites = new Dictionary<string, IisLogSummary>(StringComparer.OrdinalIgnoreCase);
        var seen = new HashSet<string>();
        var problems = new List<(CollectorState State, string Message)>();

        foreach (var root in roots)
        {
            List<string> files;
            try
            {
                // EnumerateFiles throws on access denial instead of reporting an empty, misleading folder.
                files = Directory.EnumerateFiles(root, "*.log", new EnumerationOptions
                    { RecurseSubdirectories = true, MaxRecursionDepth = 1, IgnoreInaccessible = false }).ToList();
            }
            catch (UnauthorizedAccessException)
            {
                problems.Add((CollectorState.PermissionDenied, $"Access to {root} is denied for the agent account."));
                continue;
            }
            catch (DirectoryNotFoundException)
            {
                problems.Add((CollectorState.NotConfigured, $"Log directory {root} does not exist."));
                continue;
            }

            foreach (var file in files)
            {
                ct.ThrowIfCancellationRequested();
                seen.Add(file);
                var site = new DirectoryInfo(Path.GetDirectoryName(file)!).Name;
                if (!sites.TryGetValue(site, out var summary)) sites[site] = summary = new IisLogSummary();
                try { Read(file, summary, firstRun); }
                catch (UnauthorizedAccessException)
                {
                    problems.Add((CollectorState.PermissionDenied, $"Access to {file} is denied for the agent account."));
                }
                catch (IOException ex) { problems.Add((CollectorState.Error, ex.Message)); }
            }
        }

        if (seen.Count == 0 && problems.Count > 0)
            return Task.FromResult(CollectionResult.Failed(problems[0].State, problems[0].Message));

        foreach (var gone in _cursors.Keys.Where(k => !seen.Contains(k) && !File.Exists(k)).ToList()) _cursors.Remove(gone);
        Directory.CreateDirectory(options.Value.StateDirectory);
        AtomicFile.Write(StatePath, JsonSerializer.SerializeToUtf8Bytes(_cursors));

        var at = clock.GetUtcNow();
        if (!firstRun)
        {
            foreach (var (site, s) in sites)
            {
                var dim = ("site", site);
                result.Add(M.IisLogRequests, s.Requests, at, dim);
                result.Add(M.IisLog2xx, s.Status2xx, at, dim);
                result.Add(M.IisLog3xx, s.Status3xx, at, dim);
                result.Add(M.IisLog4xx, s.Status4xx, at, dim);
                result.Add(M.IisLog5xx, s.Status5xx, at, dim);
                if (s.TimeTaken.Count == 0) continue;
                s.TimeTaken.Sort();
                result.Add(M.IisLogResponseAvg, s.TimeTaken.Average(), at, dim);
                result.Add(M.IisLogResponseP95, s.TimeTaken[(int)Math.Ceiling(s.TimeTaken.Count * 0.95) - 1], at, dim);
            }
        }
        foreach (var problem in problems) result.Missing(M.IisLogRequests, problem.State, problem.Message);
        return Task.FromResult(result);
    }

    private void Read(string path, IisLogSummary summary, bool skipExisting)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var parser = new W3CLogParser();
        if (!_cursors!.TryGetValue(path, out var cursor))
        {
            if (skipExisting)
            {
                // Remember the latest column layout so appended lines can be parsed.
                using var reader = new StreamReader(stream, Encoding.UTF8, true, 4096, leaveOpen: true);
                string? fields = null;
                for (var i = 0; i < 20000 && reader.ReadLine() is { } line; i++)
                    if (line.StartsWith("#Fields:", StringComparison.Ordinal)) fields = line;
                _cursors[path] = new FileCursor(stream.Length, fields);
                return;
            }
            cursor = new FileCursor(0, null);
        }
        if (cursor.Offset > stream.Length) cursor = new FileCursor(0, null); // truncated or replaced
        if (cursor.Fields is not null) parser.UseFields(cursor.Fields);

        var length = (int)Math.Min(stream.Length - cursor.Offset, MaxBytesPerFile);
        var buffer = new byte[length];
        stream.Position = cursor.Offset;
        stream.ReadExactly(buffer);
        // Only complete lines are consumed; a partially written line is read next time.
        var end = Array.LastIndexOf(buffer, (byte)'\n') + 1;
        if (end > 0)
            foreach (var line in Encoding.UTF8.GetString(buffer, 0, end).Split('\n'))
                parser.Process(line.TrimEnd('\r'), summary);
        _cursors[path] = new FileCursor(cursor.Offset + end, parser.Fields);
    }
}
