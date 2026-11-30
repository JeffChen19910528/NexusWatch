using System.Formats.Tar;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace NexusWatch.Launcher.Tests;

/// <summary>A throw-away folder.</summary>
public sealed class Scratch : IDisposable
{
    public string Path { get; } = Directory.CreateTempSubdirectory("nw-launcher-").FullName;
    public string File(string name) => System.IO.Path.Combine(Path, name);
    public void Dispose() => Directory.Delete(Path, recursive: true);
}

public class CommandLineTests
{
    private static string? NoEnvironment(string _) => null;

    [Fact]
    public void Starting_and_opening_the_browser_is_the_default()
    {
        var arguments = LauncherArguments.Parse([], NoEnvironment);
        Assert.Equal(Command.Start, arguments.Command);
        Assert.True(arguments.OpenBrowser);
        Assert.True(arguments.RunAgent);
        Assert.False(LauncherArguments.Parse(["--no-agent"], NoEnvironment).RunAgent);
        Assert.Null(arguments.Port);
        Assert.True(Path.IsPathFullyQualified(arguments.DataDirectory));
    }

    [Fact]
    public void The_data_folder_option_wins_over_the_environment()
    {
        Func<string, string?> environment = name => name == "NEXUSWATCH_HOME" ? "from-environment" : null;
        Assert.Equal(Path.GetFullPath("from-environment"), LauncherArguments.Parse(["status"], environment).DataDirectory);
        Assert.Equal(Path.GetFullPath("chosen"), LauncherArguments.Parse(["--data-dir", "chosen"], environment).DataDirectory);
    }

    [Theory]
    [InlineData("--port", "0")]
    [InlineData("--port", "70000")]
    [InlineData("--port", "web")]
    [InlineData("--port")]
    [InlineData("--data-dir")]
    [InlineData("restart")]
    public void Invalid_arguments_are_refused(params string[] args) =>
        Assert.Throws<LauncherException>(() => LauncherArguments.Parse(args, NoEnvironment));

    [Theory]
    [InlineData("zh_TW.UTF-8", true)]
    [InlineData("en_US.UTF-8", false)]
    [InlineData("C", false)]
    public void The_message_language_can_be_chosen(string locale, bool chinese) =>
        Assert.Equal(chinese, Text.Detect(name => name == "NEXUSWATCH_LANG" ? locale : null));
}

public class AdministratorTests
{
    [Theory]
    [InlineData("Abcdefgh1234", true)]
    [InlineData("Abcdefg1234", false)]      // eleven characters
    [InlineData("abcdefgh1234", false)]     // no upper case
    [InlineData("ABCDEFGH1234", false)]     // no lower case
    [InlineData("Abcdefghijkl", false)]     // no digit
    [InlineData("Aa1Aa1Aa1Aa1", false)]     // too few different characters
    public void The_password_policy_matches_the_server(string password, bool accepted) =>
        Assert.Equal(accepted, Administrator.IsAcceptable(password));

    [Theory]
    [InlineData("admin@nexuswatch.local", true)]
    [InlineData("a.b+c@corp.example", true)]
    [InlineData("admin", false)]
    [InlineData("@corp.example", false)]
    [InlineData("a@b@c", false)]
    [InlineData("a b@corp.example", false)]
    public void Addresses_are_checked(string address, bool accepted) => Assert.Equal(accepted, Administrator.IsEmail(address));

    [Fact]
    public void Generated_passwords_satisfy_the_policy_and_differ()
    {
        var passwords = Enumerable.Range(0, 200).Select(_ => Administrator.GeneratePassword()).ToList();
        Assert.All(passwords, p => Assert.True(Administrator.IsAcceptable(p), p));
        Assert.Equal(passwords.Count, passwords.Distinct().Count());
    }

    [Fact]
    public void Unattended_credentials_are_all_or_nothing()
    {
        Assert.Null(Administrator.FromEnvironment(_ => null));
        Assert.Throws<LauncherException>(() => Administrator.FromEnvironment(n => n.EndsWith("EMAIL") ? "a@b.example" : null));
        var given = Administrator.FromEnvironment(n => n.EndsWith("EMAIL") ? "a@b.example" : "Abcdefgh1234");
        Assert.Equal(new AdministratorCredentials("a@b.example", "Abcdefgh1234", false), given);
    }
}

public class ServerConfigurationTests
{
    private static readonly DataLayout Layout = new(Path.Combine(Path.GetTempPath(), "nw-config"));

    private static ServerConfiguration Load(Dictionary<string, string>? process = null, params string[] file)
    {
        using var scratch = new Scratch();
        File.WriteAllLines(scratch.File("server.env"), file);
        return ServerConfiguration.Load(scratch.File("server.env"), process ?? []);
    }

    [Fact]
    public void By_default_the_server_listens_on_loopback_only()
    {
        var environment = Load().Build(Layout, 5180, "Host=127.0.0.1", null);
        Assert.Equal("http://127.0.0.1:5180", environment["ASPNETCORE_URLS"]);
        Assert.Equal("false", environment["Security__RequireHttps"]);
        Assert.Equal("Production", environment["ASPNETCORE_ENVIRONMENT"]);
        Assert.Equal(Layout.Keys, environment["DataProtection__KeyDirectory"]);
        Assert.Equal("Host=127.0.0.1", environment[ServerConfiguration.ConnectionKey]);
        Assert.False(environment.ContainsKey("Bootstrap__AdminPassword"));
    }

    [Theory]
    [InlineData("http://0.0.0.0:80")]
    [InlineData("http://192.168.1.10:5180")]
    [InlineData("http://+:5180")]
    [InlineData("http://127.0.0.1:5180;http://monitor.corp.example:80")]
    [InlineData("https://0.0.0.0:443")]
    public void Opening_the_server_to_the_network_never_turns_off_the_https_requirement(string urls)
    {
        var environment = Load(file: [$"ASPNETCORE_URLS={urls}"]).Build(Layout, 5180, null, null);
        Assert.False(environment.ContainsKey("Security__RequireHttps"));
    }

    [Fact]
    public void Process_variables_override_the_file_and_the_file_overrides_defaults()
    {
        var configuration = Load(new() { ["Smtp__Host"] = "from-process" },
            "# comment", "", "Smtp__Host=from-file", "Smtp__Port = \"2525\"", "ASPNETCORE_ENVIRONMENT=Staging", "not a setting");
        var environment = configuration.Build(Layout, 5180, null, null);
        Assert.Equal("from-process", environment["Smtp__Host"]);
        Assert.Equal("2525", environment["Smtp__Port"]);
        Assert.Equal("Staging", environment["ASPNETCORE_ENVIRONMENT"]);
        Assert.False(environment.ContainsKey("not a setting"));
    }

    [Fact]
    public void A_supplied_connection_string_means_an_external_database()
    {
        Assert.False(Load().UsesExternalDatabase);
        var external = Load(file: ["ConnectionStrings__Database=Host=db.internal;Password=a=b"]);
        Assert.True(external.UsesExternalDatabase);
        Assert.Equal("Host=db.internal;Password=a=b", external.Build(Layout, 5180, null, null)[ServerConfiguration.ConnectionKey]);
    }

    [Fact]
    public void Administrator_variables_reach_the_server_only_as_bootstrap_settings()
    {
        var process = new Dictionary<string, string> { ["NEXUSWATCH_ADMIN_EMAIL"] = "a@b.example", ["NEXUSWATCH_ADMIN_PASSWORD"] = "Abcdefgh1234" };
        var without = Load(process).Build(Layout, 5180, null, null);
        Assert.DoesNotContain(without, v => v.Value == "Abcdefgh1234");

        var with = Load(process).Build(Layout, 5180, null, new("a@b.example", "Abcdefgh1234", false));
        Assert.Equal("Abcdefgh1234", with["Bootstrap__AdminPassword"]);
        Assert.False(with.ContainsKey("NEXUSWATCH_ADMIN_PASSWORD"));
    }

    [Theory]
    [InlineData("http://127.0.0.1:5180", "http://127.0.0.1:5180")]
    [InlineData("https://0.0.0.0:443", "https://localhost")]
    [InlineData("http://+:8080;https://+:8443", "http://localhost:8080")]
    [InlineData("http://[::]:5180", "http://localhost:5180")]
    public void The_address_to_open_is_derived_from_the_listening_address(string urls, string expected) =>
        Assert.Equal(expected, ServerConfiguration.BrowseUrl(urls));
}

public class LocalAgentTests
{
    private static readonly DataLayout Layout = new(Path.Combine(Path.GetTempPath(), "nw-agent"));

    [Fact]
    public void The_agent_gets_its_own_settings_but_no_server_secrets()
    {
        var server = new Dictionary<string, string>
        {
            ["PATH"] = "kept", ["Agent__Iis__LogDirectories__0"] = "logs", ["Agent__StateDirectory"] = "elsewhere",
            ["Agent__EnrollmentToken"] = "left-in-the-shell", ["ConnectionStrings__Database"] = "Password=db-secret",
            ["Bootstrap__AdminPassword"] = "admin-secret", ["Smtp__Password"] = "smtp-secret",
            ["ASPNETCORE_Kestrel__Certificates__Default__Password"] = "certificate-secret",
            ["DataProtection__KeyDirectory"] = "keys", ["Security__RequireHttps"] = "false",
        };

        var agent = LocalAgent.BuildEnvironment(server, Layout, "http://127.0.0.1:5180");

        Assert.Equal("kept", agent["PATH"]);
        Assert.Equal("logs", agent["Agent__Iis__LogDirectories__0"]);
        Assert.Equal("http://127.0.0.1:5180", agent["Agent__ServerUrl"]);
        Assert.Equal(Layout.Agent, agent["Agent__StateDirectory"]);
        Assert.Equal(Layout.AgentTokenFile, agent["Agent__EnrollmentTokenFile"]);
        Assert.StartsWith(Layout.Agent, agent["NEXUSWATCH_AGENT_CONFIG"]);
        Assert.False(agent.ContainsKey("Agent__EnrollmentToken"));
        Assert.DoesNotContain(agent.Values, v => v.Contains("secret"));
        Assert.DoesNotContain(agent.Keys, k => k.StartsWith("DataProtection__") || k.StartsWith("Security__"));
    }

    [Fact]
    public void The_server_address_for_the_agent_can_be_set()
    {
        var chosen = new Dictionary<string, string> { ["Agent__ServerUrl"] = "https://monitor.corp.example:8443" };
        Assert.Equal("https://monitor.corp.example:8443",
            LocalAgent.BuildEnvironment(chosen, Layout, "https://localhost:8443")["Agent__ServerUrl"]);
    }

    [Theory]
    [InlineData("http://127.0.0.1:5180", "http://127.0.0.1:5180")]
    [InlineData("https://0.0.0.0:8443;http://127.0.0.1:5180", "http://127.0.0.1:5180")]
    [InlineData("https://0.0.0.0:8443", "https://localhost:8443")]
    public void The_agent_prefers_plain_http_on_this_computer(string urls, string expected) =>
        Assert.Equal(expected, LocalAgent.ServerAddress(urls));

    [Fact]
    public void A_running_state_without_an_agent_from_an_older_version_is_still_readable()
    {
        using var scratch = new Scratch();
        File.WriteAllText(scratch.File("run.json"), """{ "Url": "http://127.0.0.1:5180", "ServerProcessId": 7 }""");
        Assert.Equal(new RunState("http://127.0.0.1:5180", 7), RunState.Read(scratch.File("run.json")));
    }
}

public class DataTests
{
    [Fact]
    public void Settings_keep_the_generated_database_password()
    {
        using var scratch = new Scratch();
        var first = LauncherSettings.Load(scratch.File("settings.json"));
        Assert.True(first.DatabasePassword.Length >= 32);
        first.ServerPort = 6000;
        first.Save(scratch.File("settings.json"));

        var second = LauncherSettings.Load(scratch.File("settings.json"));
        Assert.Equal((first.DatabasePassword, 6000), (second.DatabasePassword, second.ServerPort));
        if (!OperatingSystem.IsWindows())
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(scratch.File("settings.json")));
    }

    [Fact]
    public void Damaged_settings_are_reported_and_never_replaced()
    {
        using var scratch = new Scratch();
        File.WriteAllText(scratch.File("settings.json"), "{ broken");
        Assert.Throws<LauncherException>(() => LauncherSettings.Load(scratch.File("settings.json")));
        Assert.Equal("{ broken", File.ReadAllText(scratch.File("settings.json")));
    }

    [Fact]
    public void Only_one_instance_can_hold_a_data_folder()
    {
        using var scratch = new Scratch();
        var first = InstanceLock.TryAcquire(scratch.File("lock"));
        Assert.NotNull(first);
        Assert.Null(InstanceLock.TryAcquire(scratch.File("lock")));
        first.Dispose();
        using var again = InstanceLock.TryAcquire(scratch.File("lock"));
        Assert.NotNull(again);
    }

    [Fact]
    public void A_listening_port_is_not_free()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        Assert.False(Ports.IsFree(((IPEndPoint)listener.LocalEndpoint).Port));
    }

    [Fact]
    public void The_next_free_port_skips_busy_and_reserved_ones()
    {
        Assert.Equal(103, Ports.FindFree(100, port => port is not 100 and not 101, 102));
        Assert.Throws<LauncherException>(() => Ports.FindFree(100, _ => false));
    }

    [Fact]
    public void Database_settings_are_included_once_and_rewritten_on_each_start()
    {
        using var scratch = new Scratch();
        var layout = new DataLayout(scratch.Path);
        Directory.CreateDirectory(layout.Database);
        var main = Path.Combine(layout.Database, "postgresql.conf");
        File.WriteAllText(main, "max_connections = 100\n");
        var database = new BundledDatabase(new ProgramFiles("server", "bin", "agent"), layout);

        database.Configure(6001);
        database.Configure(6002);

        Assert.Single(File.ReadAllLines(main), line => line == "include = 'nexuswatch.conf'");
        var own = File.ReadAllText(Path.Combine(layout.Database, "nexuswatch.conf"));
        Assert.Contains("port = 6002", own);
        Assert.Contains("listen_addresses = '127.0.0.1'", own);
    }

    [Fact]
    public async Task A_folder_with_unknown_content_is_left_alone()
    {
        using var scratch = new Scratch();
        var layout = new DataLayout(scratch.Path);
        Directory.CreateDirectory(layout.Database);
        File.WriteAllText(Path.Combine(layout.Database, "keep.txt"), "mine");

        await Assert.ThrowsAsync<LauncherException>(() =>
            new BundledDatabase(new ProgramFiles("server", "bin", "agent"), layout).InitializeAsync("x", CancellationToken.None));

        Assert.Equal("mine", File.ReadAllText(Path.Combine(layout.Database, "keep.txt")));
    }

    [Fact]
    public void A_leftover_process_is_only_recognised_inside_the_program_folder()
    {
        var app = Path.Combine(Path.GetTempPath(), "nw", "app");
        Assert.True(ChildProcess.IsInside(Path.Combine(app, "id", "server", "x"), app));
        Assert.False(ChildProcess.IsInside(Path.Combine(app + "-other", "x"), app));
        Assert.False(ChildProcess.IsInside(Path.Combine(app, "..", "x"), app));
        Assert.False(ChildProcess.KillLeftover(Environment.ProcessId, app));
    }
}

public class PayloadTests
{
    private static Func<string, Stream?> FakePayload(string id, bool withAgent = false)
    {
        var zip = new MemoryStream();
        using (var archive = new ZipArchive(zip, ZipArchiveMode.Create, leaveOpen: true))
        using (var entry = new StreamWriter(archive.CreateEntry("wwwroot/index.html").Open()))
            entry.Write(id);
        var tar = new MemoryStream();
        using (var gzip = new GZipStream(tar, CompressionMode.Compress, leaveOpen: true))
        using (var writer = new TarWriter(gzip, TarEntryFormat.Pax, leaveOpen: true))
            writer.WriteEntry(new PaxTarEntry(TarEntryType.RegularFile, "share/postgres.bki") { DataStream = new MemoryStream([1]) });
        var parts = new Dictionary<string, byte[]>
        {
            ["payload.id"] = Encoding.UTF8.GetBytes(id), ["payload.server.zip"] = zip.ToArray(), ["payload.postgres.tar.gz"] = tar.ToArray(),
        };
        if (withAgent)
        {
            var agent = new MemoryStream();
            using (var archive = new ZipArchive(agent, ZipArchiveMode.Create, leaveOpen: true))
                foreach (var name in new[] { "NexusWatch.Agent.Windows.exe", "NexusWatch.Agent.Linux" })
                    archive.CreateEntry(name);
            parts["payload.agent.zip"] = agent.ToArray();
        }
        return name => parts.TryGetValue(name, out var bytes) ? new MemoryStream(bytes) : null;
    }

    [Fact]
    public void Files_are_unpacked_once_per_version_and_old_versions_removed()
    {
        using var scratch = new Scratch();
        var unpacked = 0;
        var first = Payload.Extract(scratch.Path, FakePayload("one"), () => unpacked++);
        Payload.Extract(scratch.Path, FakePayload("one"), () => unpacked++);
        Assert.Equal(1, unpacked);
        Assert.Equal("one", File.ReadAllText(Path.Combine(first.ServerDirectory, "wwwroot", "index.html")));
        Assert.EndsWith("share", first.PostgresShare);

        var second = Payload.Extract(scratch.Path, FakePayload("two"), () => unpacked++);
        Assert.Equal(2, unpacked);
        Assert.False(Directory.Exists(first.ServerDirectory));
        Assert.True(Directory.Exists(second.ServerDirectory));
    }

    [Fact]
    public void The_agent_is_unpacked_when_the_package_has_one()
    {
        using var scratch = new Scratch();
        Assert.Null(Payload.Extract(scratch.Path, FakePayload("none")).AgentExecutable);

        var executable = Payload.Extract(scratch.Path, FakePayload("with", withAgent: true)).AgentExecutable;

        // The fake package has no macOS program, like a real macOS package.
        Assert.Equal(OperatingSystem.IsMacOS(), executable is null);
        if (!OperatingSystem.IsWindows() && executable is not null)
            Assert.True(File.GetUnixFileMode(executable).HasFlag(UnixFileMode.UserExecute));
    }

    [Fact]
    public void An_interrupted_extraction_is_started_again()
    {
        using var scratch = new Scratch();
        Directory.CreateDirectory(Path.Combine(scratch.Path, "one.partial", "server"));
        File.WriteAllText(Path.Combine(scratch.Path, "one.partial", "server", "stale"), "half");

        var files = Payload.Extract(scratch.Path, FakePayload("one"));

        Assert.False(File.Exists(Path.Combine(files.ServerDirectory, "stale")));
        Assert.False(Directory.Exists(Path.Combine(scratch.Path, "one.partial")));
    }

    [Fact]
    public void A_build_without_program_files_says_how_to_package_it()
    {
        using var scratch = new Scratch();
        var error = Assert.Throws<LauncherException>(() => Payload.Extract(scratch.Path, _ => null));
        Assert.Contains("scripts/package.cs", error.Message);
    }

    [Fact]
    public void A_payload_id_cannot_point_outside_the_program_folder()
    {
        using var scratch = new Scratch();
        Assert.Throws<InvalidDataException>(() => Payload.Extract(scratch.Path, FakePayload("../x")));
    }
}

public class AsciiCopyTests
{
    [Fact]
    public void English_paths_are_used_directly()
    {
        Assert.Null(AsciiCopy.IfNeeded(Path.Combine("c", "share"), []));
    }

    [Fact]
    public void Other_paths_are_copied_to_an_english_folder_and_removed_afterwards()
    {
        using var scratch = new Scratch();
        var source = Path.Combine(scratch.Path, "使用者 資料", "share");
        Directory.CreateDirectory(Path.Combine(source, "timezone"));
        File.WriteAllText(Path.Combine(source, "postgres.bki"), "bki");
        File.WriteAllText(Path.Combine(source, "timezone", "UTC"), "utc");

        string copied;
        // A candidate that itself has a non-English path must be passed over.
        using (var copy = AsciiCopy.IfNeeded(source, [Path.Combine(scratch.Path, "暫存"), "", scratch.Path])!)
        {
            copied = copy.Directory;
            Assert.StartsWith(scratch.Path, copied);
            Assert.True(System.Text.Ascii.IsValid(copied));
            Assert.Equal("utc", File.ReadAllText(Path.Combine(copied, "timezone", "UTC")));
        }
        Assert.False(Directory.Exists(copied));
    }

    [Fact]
    public void Having_no_english_folder_is_reported()
    {
        Assert.Throws<LauncherException>(() => AsciiCopy.IfNeeded("資料", ["暫存"]));
    }
}
