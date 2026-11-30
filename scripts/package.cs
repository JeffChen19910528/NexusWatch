#:property PublishAot=false
// Builds the standalone one-click program for one or more platforms into publish/release.
//
//   dotnet run scripts/package.cs                         this computer's platform
//   dotnet run scripts/package.cs -- win-x64 linux-x64    chosen platforms
//   dotnet run scripts/package.cs -- all                  every platform
//   options: --skip-web  reuse the existing web/dist
//
// Needs the .NET SDK, Node.js (unless --skip-web), "tar" (Windows and macOS have it) or "xz" (Linux), and network
// access the first time to download PostgreSQL. Downloads are cached in publish/.cache.

using System.Diagnostics;
using System.Formats.Tar;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

const string Version = "1.0.0";

// PostgreSQL binaries as repackaged by the zonky embedded-postgres-binaries project, taken from Maven Central.
// To upgrade: change the version and replace each hash with the one Maven Central publishes (<jar url>.sha256).
const string PostgresVersion = "17.11.0";
var platforms = new Dictionary<string, (string Artifact, string Sha256)>
{
    ["win-x64"] = ("windows-amd64", "98040fae18dd9633ff95932125b0cecf0a45a1a9312e216e2a33ad03a31d4251"),
    ["linux-x64"] = ("linux-amd64", "0dd7b72b6f335b8ecfb355fa24c5781e8a93edd09880bb77eb52ebbf29b3e96d"),
    ["linux-arm64"] = ("linux-arm64v8", "8b042e0ea418b1927d95399207950da0734d27fe01e29503ade3bdc464ad4c2b"),
    ["osx-arm64"] = ("darwin-arm64v8", "a1c2786acb0c398f9b2d76806fc52f5dc8b222cbc8e9383a9b9702084daaf3a5"),
    ["osx-x64"] = ("darwin-amd64", "d464ff178e9860ba204662ac23fa547504b7fd392392ff2fb92e3fd73b5bdb64"),
};

var root = Path.GetFullPath(Path.Combine(ScriptDirectory(), ".."));
var output = Path.Combine(root, "publish");
var cache = Path.Combine(output, ".cache");
var release = Path.Combine(output, "release");

var skipWeb = args.Contains("--skip-web");
var requested = args.Where(a => a != "--skip-web").ToList();
if (requested.Contains("all")) requested = [.. platforms.Keys];
if (requested.Count == 0) requested = [CurrentPlatform()];
if (requested.FirstOrDefault(r => !platforms.ContainsKey(r)) is { } unknown)
{
    Console.Error.WriteLine($"Unknown platform '{unknown}'. Choose from: all, {string.Join(", ", platforms.Keys)}");
    return 1;
}

var web = Path.Combine(root, "web");
if (!skipWeb)
{
    Npm("ci", "--no-audit", "--no-fund");
    Npm("run", "build");
}
if (!File.Exists(Path.Combine(web, "dist", "index.html")))
    throw new InvalidOperationException("web/dist is missing. Run without --skip-web.");

Directory.CreateDirectory(cache);
Directory.CreateDirectory(release);
foreach (var rid in requested.Distinct())
{
    Console.WriteLine($"\n=== {rid} ===");
    var staging = Path.Combine(output, "standalone", rid);
    if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true);
    var payload = Directory.CreateDirectory(Path.Combine(staging, "payload")).FullName;

    var server = Path.Combine(staging, "server");
    Publish("src/NexusWatch.Server", rid, server);
    CopyDirectory(Path.Combine(web, "dist"), Path.Combine(server, "wwwroot"));
    File.Delete(Path.Combine(server, "appsettings.Development.json"));
    var serverZip = Path.Combine(payload, "server.zip");
    ZipFile.CreateFromDirectory(server, serverZip, CompressionLevel.SmallestSize, includeBaseDirectory: false);

    // The agent that monitors the computer running the program. There is none for macOS.
    var agentProject = rid.StartsWith("win", StringComparison.Ordinal) ? "src/NexusWatch.Agent.Windows"
        : rid.StartsWith("linux", StringComparison.Ordinal) ? "src/NexusWatch.Agent.Linux" : null;
    var agentZip = Path.Combine(payload, "agent.zip");
    if (agentProject is not null)
    {
        var agent = Path.Combine(staging, "agent");
        // EnableWindowsTargeting lets the Windows agent be built on Linux and macOS.
        Publish(agentProject, rid, agent, "-p:EnableWindowsTargeting=true");
        ZipFile.CreateFromDirectory(agent, agentZip, CompressionLevel.SmallestSize, includeBaseDirectory: false);
    }

    var postgres = Path.Combine(payload, "postgres.tar.gz");
    await RepackPostgresAsync(rid, postgres, staging);
    // The id names the extraction folder, so any change in content is unpacked again.
    var agentHash = File.Exists(agentZip) ? Hash(agentZip)[..8] : "";
    File.WriteAllText(Path.Combine(payload, "payload.id"),
        $"{Version.Replace(".", "")}x{Hash(serverZip)[..12]}{Hash(postgres)[..8]}{agentHash}");

    var launcher = Path.Combine(staging, "launcher");
    Publish("src/NexusWatch.Launcher", rid, launcher,
        "-p:PublishSingleFile=true", "-p:PublishTrimmed=true", $"-p:PayloadDirectory={payload}");

    var name = $"NexusWatch-{Version}-{rid}";
    if (rid.StartsWith("win", StringComparison.Ordinal))
        File.Copy(Path.Combine(launcher, "NexusWatch.exe"), Path.Combine(release, name + ".exe"), overwrite: true);
    else
        WriteUnixArchive(Path.Combine(release, name + ".tar.gz"), name, Path.Combine(launcher, "NexusWatch"), rid);
}

var artifacts = Directory.GetFiles(release).Where(f => Path.GetFileName(f) != "SHA256SUMS.txt").Order(StringComparer.Ordinal).ToList();
File.WriteAllText(Path.Combine(release, "SHA256SUMS.txt"),
    string.Concat(artifacts.Select(f => $"{Hash(f)}  {Path.GetFileName(f)}\n")));
Console.WriteLine($"\nPackages in {release}:");
foreach (var file in artifacts) Console.WriteLine($"  {Path.GetFileName(file)}  {new FileInfo(file).Length / 1048576.0:0.0} MB");
return 0;

void Publish(string project, string rid, string target, params string[] extra) =>
    Run("dotnet", root, ["publish", Path.Combine(root, project), "-c", "Release", "-r", rid, "--self-contained", "true",
        "-o", target, "--nologo", "-v", "quiet", "-p:DebugType=None", "-p:DebugSymbols=false", $"-p:Version={Version}", .. extra]);

void Npm(params string[] arguments)
{
    if (OperatingSystem.IsWindows()) Run("cmd.exe", web, ["/c", "npm", .. arguments]);
    else Run("npm", web, arguments);
}

static void Run(string executable, string directory, IEnumerable<string> arguments, string? standardOutputFile = null)
{
    var start = new ProcessStartInfo(executable) { WorkingDirectory = directory, RedirectStandardOutput = standardOutputFile is not null };
    foreach (var argument in arguments) start.ArgumentList.Add(argument);
    using var process = Process.Start(start)!;
    if (standardOutputFile is not null)
    {
        using var file = File.Create(standardOutputFile);
        process.StandardOutput.BaseStream.CopyTo(file);
    }
    process.WaitForExit();
    if (process.ExitCode != 0) throw new InvalidOperationException($"{executable} {string.Join(' ', start.ArgumentList)} failed ({process.ExitCode}).");
}

async Task RepackPostgresAsync(string rid, string target, string staging)
{
    var (artifact, expected) = platforms[rid];
    var jarName = $"embedded-postgres-binaries-{artifact}-{PostgresVersion}.jar";
    var jar = Path.Combine(cache, jarName);
    if (!File.Exists(jar) || Hash(jar) != expected)
    {
        var url = $"https://repo1.maven.org/maven2/io/zonky/test/postgres/embedded-postgres-binaries-{artifact}/{PostgresVersion}/{jarName}";
        Console.WriteLine($"Downloading {url}");
        using var client = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("nexuswatch-package");
        await File.WriteAllBytesAsync(jar + ".part", await client.GetByteArrayAsync(url));
        File.Move(jar + ".part", jar, overwrite: true);
    }
    var actual = Hash(jar);
    if (actual != expected)
        throw new InvalidOperationException($"{jarName} has SHA-256 {actual}, expected {expected}. Nothing was packaged from it.");

    var xz = Path.Combine(staging, "postgres.txz");
    using (var zip = ZipFile.OpenRead(jar))
        zip.Entries.Single(e => e.FullName.EndsWith(".txz", StringComparison.Ordinal)).ExtractToFile(xz);

    // .NET cannot read xz. Convert to a plain tar without unpacking to disk, which keeps symlinks and permissions.
    var tar = Path.Combine(staging, "postgres.tar");
    if (OperatingSystem.IsWindows())
        Run(Path.Combine(Environment.SystemDirectory, "tar.exe"), staging, ["-cf", Path.GetFileName(tar), $"@{Path.GetFileName(xz)}"]);
    else if (OperatingSystem.IsMacOS())
        Run("/usr/bin/tar", staging, ["-cf", tar, $"@{xz}"]);
    else
        Run("xz", staging, ["-dc", xz], standardOutputFile: tar);

    using (var source = File.OpenRead(tar))
    using (var reader = new TarReader(source))
    using (var gzip = new GZipStream(File.Create(target), CompressionLevel.SmallestSize))
    using (var writer = new TarWriter(gzip, TarEntryFormat.Pax))
        while (reader.GetNextEntry() is { } entry)
        {
            var file = Path.GetFileName(entry.Name.TrimEnd('/'));
            // GUI libraries and a test plug-in in the Windows archive that the database does not use.
            if (file.StartsWith("wx", StringComparison.OrdinalIgnoreCase) && file.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)) continue;
            if (file.Equals("testplug.dll", StringComparison.OrdinalIgnoreCase)) continue;
            writer.WriteEntry(entry);
        }
    File.Delete(tar);
    File.Delete(xz);
}

static void WriteUnixArchive(string archive, string folder, string executable, string rid)
{
    // Written here, not with a system tool, so the program stays executable even when packaged on Windows.
    const UnixFileMode Plain = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead;
    const UnixFileMode Executable = Plain | UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute;
    using var gzip = new GZipStream(File.Create(archive), CompressionLevel.Optimal);
    using var writer = new TarWriter(gzip, TarEntryFormat.Pax);
    using (var data = File.OpenRead(executable))
        writer.WriteEntry(new PaxTarEntry(TarEntryType.RegularFile, $"{folder}/nexuswatch") { DataStream = data, Mode = Executable });

    var mac = rid.StartsWith("osx", StringComparison.Ordinal);
    var notes = $"""
        NexusWatch {Version} ({rid})

        Run:   ./nexuswatch            (as a normal user, not root)
        Stop:  Ctrl+C, or ./nexuswatch stop
        Help:  ./nexuswatch --help
        {(mac ? "\nmacOS: the program is not notarized. If it is blocked, run: xattr -d com.apple.quarantine nexuswatch\n"
              : "\nLinux: needs glibc, ICU (libicu) and OpenSSL (libssl3 or openssl-libs).\n")}
        Includes PostgreSQL {PostgresVersion} (PostgreSQL License), as packaged by
        https://github.com/zonkyio/embedded-postgres-binaries (Apache License 2.0).

        """.ReplaceLineEndings("\n");
    using var text = new MemoryStream(Encoding.UTF8.GetBytes(notes));
    writer.WriteEntry(new PaxTarEntry(TarEntryType.RegularFile, $"{folder}/README.txt") { DataStream = text, Mode = Plain });
}

static void CopyDirectory(string from, string to)
{
    foreach (var file in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
    {
        var destination = Path.Combine(to, Path.GetRelativePath(from, file));
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        File.Copy(file, destination, overwrite: true);
    }
}

static string Hash(string file)
{
    using var stream = File.OpenRead(file);
    return Convert.ToHexStringLower(SHA256.HashData(stream));
}

static string CurrentPlatform()
{
    var os = OperatingSystem.IsWindows() ? "win" : OperatingSystem.IsMacOS() ? "osx" : "linux";
    return $"{os}-{(RuntimeInformation.OSArchitecture == Architecture.Arm64 ? "arm64" : "x64")}";
}

static string ScriptDirectory([CallerFilePath] string path = "") => Path.GetDirectoryName(path)!;
