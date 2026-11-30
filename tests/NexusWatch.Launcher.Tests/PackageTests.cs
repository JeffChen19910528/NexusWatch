using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit.Abstractions;

namespace NexusWatch.Launcher.Tests;

/// <summary>
/// Runs only when NEXUSWATCH_PACKAGE names a packaged program built by scripts/package.cs.
/// </summary>
public sealed class PackageFactAttribute : FactAttribute
{
    public const string Variable = "NEXUSWATCH_PACKAGE";

    public PackageFactAttribute()
    {
        // Skipped only when unset: a wrong path must fail, not look like a pass.
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable(Variable)))
            Skip = $"Set {Variable} to the full path of a packaged program to run the end-to-end test.";
    }
}

/// <summary>The real program, with the real server and database, in a folder whose name is not English.</summary>
public sealed class PackageTests(ITestOutputHelper output) : IDisposable
{
    private const string Email = "package-test@nexuswatch.local";
    private readonly string _password = Administrator.GeneratePassword();
    private readonly string _home = Path.Combine(Directory.CreateTempSubdirectory("nw-package-").FullName, "資料 夾");
    private readonly List<Process> _started = [];
    private static readonly string Program = Environment.GetEnvironmentVariable(PackageFactAttribute.Variable) ?? "";

    [PackageFact]
    public async Task First_start_restart_and_crash_recovery()
    {
        Assert.True(File.Exists(Program), $"{PackageFactAttribute.Variable} must be the full path of a packaged program: {Program}");
        Assert.Equal(3, (await RunAsync("status")).ExitCode);

        // First start: creates the database and the administrator.
        var first = Start(withAdministrator: true);
        var url = await WaitForUrlAsync(first);
        Assert.StartsWith("http://127.0.0.1:", url);
        using (var client = await SignInAsync(url))
        {
            using var page = await client.GetAsync("/");
            Assert.Contains("<title>NexusWatch</title>", await page.Content.ReadAsStringAsync());
            await PostAsync(client, "/api/v1/groups", new { name = "kept-across-restarts" });
            if (HasAgent) await WaitForThisComputerAsync(client, DateTimeOffset.MinValue);
        }
        if (HasAgent)
        {
            Assert.True(File.Exists(Path.Combine(_home, "agent", "identity.dat")));
            Assert.False(File.Exists(Path.Combine(_home, "agent", "enroll.token")), "The used enrollment token was left behind.");
        }

        // A second launch reports the running instance instead of starting another.
        var again = await RunAsync("start", "--no-browser");
        Assert.Equal(0, again.ExitCode);
        Assert.Contains(url, again.Output);
        Assert.Contains(url, (await RunAsync("status")).Output);
        Assert.False(Contains(_home, _password), "The administrator password was written to disk.");

        await StopAndWaitAsync(first);

        // Second start: no administrator is needed and the data is still there.
        var restarted = DateTimeOffset.UtcNow;
        var second = Start(withAdministrator: false);
        url = await WaitForUrlAsync(second);
        // The same agent carries on; it is not enrolled a second time.
        if (HasAgent) using (var client = await SignInAsync(url)) await WaitForThisComputerAsync(client, restarted);
        using (var client = await SignInAsync(url)) Assert.Contains("kept-across-restarts", await client.GetStringAsync("/api/v1/groups"));

        // The launcher is killed. The next start must clear what it left behind.
        second.Process.Kill(entireProcessTree: false);
        // Not WaitForExitAsync: that also waits for the output pipes, which the orphaned server and database hold open.
        Assert.True(second.Process.WaitForExit(30_000));
        var third = Start(withAdministrator: false);
        url = await WaitForUrlAsync(third);
        using (var client = await SignInAsync(url)) Assert.Contains("kept-across-restarts", await client.GetStringAsync("/api/v1/groups"));
        if (HasAgent) using (var client = await SignInAsync(url)) await WaitForThisComputerAsync(client, DateTimeOffset.UtcNow);
        await StopAndWaitAsync(third);
        Assert.Empty(ProcessesInside(Path.Combine(_home, "app")));

        Assert.Equal(3, (await RunAsync("status")).ExitCode);
        await Assert.ThrowsAsync<HttpRequestException>(() => new HttpClient().GetAsync(url + "/health/live"));
        // A clean database shutdown removes its process id file.
        Assert.False(File.Exists(Path.Combine(_home, "db", "postmaster.pid")));
    }

    private static bool HasAgent => !OperatingSystem.IsMacOS();

    /// <summary>Exactly one device and one agent, online, with metrics newer than <paramref name="since"/>.</summary>
    private async Task WaitForThisComputerAsync(HttpClient client, DateTimeOffset since)
    {
        var watch = Stopwatch.StartNew();
        var last = "";
        while (watch.Elapsed < TimeSpan.FromMinutes(3))
        {
            last = await client.GetStringAsync("/api/v1/devices");
            var devices = JsonDocument.Parse(last).RootElement;
            if (devices.GetProperty("total").GetInt32() == 1)
            {
                var item = devices.GetProperty("items")[0];
                if (item.GetProperty("device").GetProperty("status").GetString() == "Online"
                    && item.GetProperty("memoryPercent").ValueKind == JsonValueKind.Number
                    && item.GetProperty("metricsAt").GetDateTimeOffset() > since)
                {
                    var agents = JsonDocument.Parse(await client.GetStringAsync("/api/v1/agents")).RootElement;
                    Assert.Equal(1, agents.GetProperty("total").GetInt32());
                    output.WriteLine($"this computer reported after {watch.Elapsed.TotalSeconds:0.0}s");
                    return;
                }
            }
            await Task.Delay(1000);
        }
        throw new Xunit.Sdk.XunitException("The built-in agent did not report this computer: " + last);
    }

    private static List<string> ProcessesInside(string folder)
    {
        var found = new List<string>();
        foreach (var process in System.Diagnostics.Process.GetProcesses())
            using (process)
            {
                try
                {
                    if (process.MainModule?.FileName is { } path && ChildProcess.IsInside(path, folder)) found.Add(path);
                }
                catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { }
            }
        return found;
    }

    private sealed record Running(Process Process, List<string> Lines);

    private ProcessStartInfo Info(bool withAdministrator, params string[] arguments)
    {
        var info = new ProcessStartInfo(Program)
        {
            UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8, StandardErrorEncoding = System.Text.Encoding.UTF8,
        };
        foreach (var argument in arguments) info.ArgumentList.Add(argument);
        foreach (var key in info.Environment.Keys.Where(k => k.StartsWith("NEXUSWATCH_") || k.StartsWith("ASPNETCORE_")
                     || k.StartsWith("ConnectionStrings__") || k.StartsWith("Agent__")).ToList())
            info.Environment.Remove(key);
        info.Environment["NEXUSWATCH_HOME"] = _home;
        info.Environment["NEXUSWATCH_LANG"] = "en";
        if (withAdministrator)
        {
            info.Environment["NEXUSWATCH_ADMIN_EMAIL"] = Email;
            info.Environment["NEXUSWATCH_ADMIN_PASSWORD"] = _password;
        }
        return info;
    }

    private Running Start(bool withAdministrator)
    {
        var running = new Running(new Process { StartInfo = Info(withAdministrator, "--no-browser") }, []);
        void Collect(string? line)
        {
            if (line is not null) lock (running.Lines) running.Lines.Add(line);
        }
        running.Process.OutputDataReceived += (_, e) => Collect(e.Data);
        running.Process.ErrorDataReceived += (_, e) => Collect(e.Data);
        running.Process.Start();
        running.Process.StandardInput.Close();
        running.Process.BeginOutputReadLine();
        running.Process.BeginErrorReadLine();
        _started.Add(running.Process);
        return running;
    }

    private static string Text(Running running)
    {
        lock (running.Lines) return string.Join('\n', running.Lines);
    }

    private async Task<string> WaitForUrlAsync(Running running)
    {
        const string marker = "NexusWatch is running: ";
        var watch = Stopwatch.StartNew();
        while (watch.Elapsed < TimeSpan.FromMinutes(5))
        {
            var line = Text(running).Split('\n').FirstOrDefault(l => l.StartsWith(marker));
            if (line is not null)
            {
                output.WriteLine($"ready after {watch.Elapsed.TotalSeconds:0.0}s: {line}");
                return line[marker.Length..].Trim();
            }
            if (running.Process.HasExited) break;
            await Task.Delay(300);
        }
        throw new Xunit.Sdk.XunitException("The program did not become ready:\n" + Text(running));
    }

    private async Task<(int ExitCode, string Output)> RunAsync(params string[] arguments)
    {
        using var process = Process.Start(Info(withAdministrator: false, arguments))!;
        process.StandardInput.Close();
        using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        var text = await process.StandardOutput.ReadToEndAsync(limit.Token) + await process.StandardError.ReadToEndAsync(limit.Token);
        await process.WaitForExitAsync(limit.Token);
        return (process.ExitCode, text);
    }

    private async Task StopAndWaitAsync(Running running)
    {
        var stop = await RunAsync("stop");
        Assert.True(stop.ExitCode == 0, stop.Output);
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        await running.Process.WaitForExitAsync(limit.Token);
        Assert.True(running.Process.ExitCode == 0, Text(running));
    }

    private async Task<HttpClient> SignInAsync(string url)
    {
        var client = new HttpClient(new HttpClientHandler { UseProxy = false, CookieContainer = new CookieContainer() })
        {
            BaseAddress = new Uri(url),
        };
        await PostAsync(client, "/api/v1/auth/login", new { email = Email, password = _password });
        return client;
    }

    private static async Task PostAsync(HttpClient client, string path, object body)
    {
        var token = (await client.GetFromJsonAsync<JsonElement>("/api/v1/auth/csrf")).GetProperty("token").GetString();
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body) };
        request.Headers.Add("X-CSRF-TOKEN", token);
        using var response = await client.SendAsync(request);
        Assert.True(response.IsSuccessStatusCode, $"{path}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
    }

    private static bool Contains(string folder, string secret)
    {
        var needle = System.Text.Encoding.UTF8.GetBytes(secret);
        return Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
            .Where(f => Path.GetFileName(f) != "launcher.lock")
            .Any(f =>
            {
                using var stream = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                var bytes = new byte[stream.Length];
                stream.ReadExactly(bytes, 0, bytes.Length);
                return bytes.AsSpan().IndexOf(needle) >= 0;
            });
    }

    public void Dispose()
    {
        foreach (var process in _started)
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
            process.Dispose();
        }
        // Stops a database that a failed run may have left behind, then removes the folder.
        try { RunAsync("stop").GetAwaiter().GetResult(); }
        catch (Exception e) { output.WriteLine(e.Message); }
        try { Directory.Delete(Path.GetDirectoryName(_home)!, recursive: true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { output.WriteLine(e.Message); }
    }
}
