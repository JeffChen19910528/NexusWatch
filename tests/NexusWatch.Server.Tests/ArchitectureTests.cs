using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace NexusWatch.Server.Tests;

/// <summary>Keeps the dependency direction from eroding. These are source checks, so they need no server.</summary>
public class ArchitectureTests
{
    private static IEnumerable<(string Name, string Text)> Sources(string folder, [CallerFilePath] string here = "")
    {
        var root = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "NexusWatch.Server", folder));
        return Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
            .Select(f => (Path.GetFileName(f), File.ReadAllText(f)));
    }

    [Theory]
    [InlineData("Services")]
    [InlineData("Data")]
    [InlineData("Security")]
    public void Inner_layers_do_not_depend_on_the_api(string folder) =>
        Assert.Empty(Sources(folder).Where(s => s.Text.Contains("NexusWatch.Server.Api")).Select(s => s.Name));

    [Fact]
    public void Services_do_not_produce_http_results() =>
        Assert.Empty(Sources("Services").Where(s => Regex.IsMatch(s.Text, @"\b(IResult|Results\.)")).Select(s => s.Name));

    [Fact]
    public void An_api_file_does_not_call_another_resources_api_class()
    {
        var sources = Sources("Api").ToList();
        var classes = sources.Select(s => Path.GetFileNameWithoutExtension(s.Name)).Where(n => n.EndsWith("Api")).ToList();
        var references = from source in sources
                         from other in classes
                         where Path.GetFileNameWithoutExtension(source.Name) != other && Regex.IsMatch(source.Text, $@"\b{other}\.")
                         select $"{source.Name} -> {other}";
        Assert.Empty(references);
    }
}
