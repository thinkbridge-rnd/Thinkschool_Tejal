using System.Xml.Linq;

namespace CrowdPulse.ArchitectureTests;

/// <summary>Reads the .csproj files, so a forbidden reference fails even before any code uses it.</summary>
public class ProjectReferenceTests
{
    private const string Prefix = "CrowdPulse.Modules.";
    private static readonly Dictionary<string, string[]> Projects = LoadProjects();

    [Fact]
    public void Modules_ReferenceOtherModules_OnlyThroughContracts() => AssertNone(
        from p in Projects
        where p.Key.StartsWith(Prefix)
        from r in p.Value
        where r.StartsWith(Prefix) && ModuleOf(r) != ModuleOf(p.Key) && !r.EndsWith(".Contracts")
        select $"{p.Key} -> {r}");

    [Fact]
    public void ContractsAndDomain_ReferenceOnlyBuildingBlocks() => AssertNone(
        from p in Projects
        where p.Key.EndsWith(".Contracts") || p.Key.EndsWith(".Domain")
        from r in p.Value
        where r != "CrowdPulse.BuildingBlocks"
        select $"{p.Key} -> {r}");

    [Fact]
    public void Application_DoesNotReferenceInfrastructure() => AssertNone(
        from p in Projects
        where p.Key.EndsWith(".Application")
        from r in p.Value
        where r.EndsWith(".Infrastructure")
        select $"{p.Key} -> {r}");

    [Fact]
    public void BuildingBlocks_ReferencesNothing() => Assert.Empty(Projects["CrowdPulse.BuildingBlocks"]);

    [Fact]
    public void SingleHost_ContainsEveryModule()
    {
        var modules = Projects.Keys.Where(p => p.StartsWith(Prefix)).Select(ModuleOf).Distinct().Order();
        var hosted = Projects["CrowdPulse.Api"].Select(ModuleOf).Distinct().Order();

        Assert.Equal(modules, hosted);
    }

    private static string ModuleOf(string project) => project[Prefix.Length..].Split('.')[0];

    private static void AssertNone(IEnumerable<string> violations) => Assert.Empty(violations);

    private static Dictionary<string, string[]> LoadProjects()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(root.FullName, "CrowdPulse.sln")))
        {
            root = root.Parent ?? throw new InvalidOperationException("CrowdPulse.sln was not found.");
        }

        return Directory.GetFiles(Path.Combine(root.FullName, "src"), "*.csproj", SearchOption.AllDirectories)
            .ToDictionary(
                path => Path.GetFileNameWithoutExtension(path),
                path => XDocument.Load(path).Descendants("ProjectReference")
                    .Select(r => r.Attribute("Include")!.Value.Replace('\\', '/').Split('/')[^1])
                    .Select(file => Path.GetFileNameWithoutExtension(file))
                    .ToArray());
    }
}
