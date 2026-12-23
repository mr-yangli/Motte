using System.Xml.Linq;
using Xunit;

namespace Motte.Core.Tests;

/// <summary>
/// Pins the release metadata to a single source of truth. Every one of these failures looks harmless in a
/// diff and shows up on the gallery instead: a package version that has no CHANGELOG section, or a release
/// notes field that was copy-pasted from the previous version and now describes the wrong build.
/// </summary>
public sealed class MotteReleaseConsistencyTests
{
    private static readonly DirectoryInfo RepoRoot = FindRepoRoot();

    [Fact]
    public void ChangelogTopSectionMatchesTheDeclaredVersion()
    {
        var version = PropsVersion();
        var changelog = Path.Combine(RepoRoot.FullName, "CHANGELOG.md");
        Assert.True(File.Exists(changelog), $"{changelog} is missing; the gallery reads its release notes from it.");

        var top = File.ReadAllLines(changelog)
            .Select(static line => line.StartsWith("## ", StringComparison.Ordinal) ? line[3..].Trim() : null)
            .FirstOrDefault(static name => name is not null);

        Assert.NotNull(top);
        Assert.True(
            string.Equals(top, version, StringComparison.Ordinal),
            $"Directory.Build.props declares {version} but the newest CHANGELOG section is '{top}'; a release "
            + "without its own section ships notes describing the previous one.");
    }

    [Fact]
    public void ReleaseNotesReferenceTheVersionPropertyInsteadOfALiteral()
    {
        var notes = PropsValue("PackageReleaseNotes");
        Assert.False(string.IsNullOrWhiteSpace(notes), "Packages would ship without a Release Notes column.");
        Assert.Contains("$(Version)", notes, StringComparison.Ordinal);
    }

    [Fact]
    public void OnlyTheRootPropsDeclaresTheVersion()
    {
        foreach (var project in Directory.GetFiles(Path.Combine(RepoRoot.FullName, "src"), "*.csproj", SearchOption.AllDirectories))
        {
            var text = File.ReadAllText(project);
            Assert.False(
                text.Contains("<Version>", StringComparison.Ordinal),
                $"{Path.GetFileName(project)} sets its own <Version>; the family ships one version and the root"
                + " props is the only place it belongs.");
        }
    }

    [Fact]
    public void OnlyTheSampleAndTheAnalyzerStayOutOfThePublishedSet()
    {
        // 1.0.0 shipped 27 packages from 29 projects, and the two that did not ship are deliberate: the sample is
        // a host, and the generator is an analyzer payload. If either flips to packable, the gallery gains a
        // package nobody documented; if a third project goes unpublishable, the announced count rots silently.
        var unshipped = PackableProjects().Where(static project => !project.IsPackable)
            .Select(static project => project.Name)
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(new[] { "Motte.DynamicProxy.Generators", "Motte.Generators", "Motte.Sample" }, unshipped);
    }

    [Fact]
    public void APublishedPackageStillCarriesTheGenerator()
    {
        // Endpoint and mapping generation is compile-time, so a consumer that installs nothing but packages must
        // still receive the analyzer. A ProjectReference to Motte.Generators does not flow on its own: the
        // carrying project has to pack the dll into analyzers/dotnet/cs, which is what the release gate reads.
        var carriers = PackableProjects()
            .Where(static project => project.IsPackable
                && project.ReferencesGenerators
                && project.Text.Contains("analyzers/dotnet/cs", StringComparison.Ordinal))
            .Select(static project => project.Name)
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.False(carriers.Length == 0, "No packable project packs Motte.Generators into analyzers/dotnet/cs;"
            + " every consumer would silently stop generating endpoints (verified by MOTTEAPI001 in a scratch app).");
        Assert.Contains("Motte.AspNetCore.HttpApi.Abstractions", carriers);
        Assert.Contains("Motte.DynamicProxy", carriers);
    }

    [Fact]
    public void EveryEntityProjectReferencesTheQuickSqlGenerator()
    {
        // QuickSql 12 dropped reflection metadata; an entity project without the generator compiles fine and
        // then fails on first ORM use with "实体 ... 不在生成事实册里". Keep the reference in every project
        // that declares [Table] entities.
        var src = Path.Combine(RepoRoot.FullName, "src");
        var missing = new List<string>();
        foreach (var project in Directory.GetFiles(src, "*.csproj", SearchOption.AllDirectories))
        {
            var directory = Path.GetDirectoryName(project)!;
            var declaresEntities = Directory.GetFiles(directory, "*.cs", SearchOption.AllDirectories)
                .Where(static path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                    && !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
                .Any(static path => File.ReadAllText(path).Contains("[Table(", StringComparison.Ordinal));
            if (declaresEntities && !File.ReadAllText(project).Contains("QuickSql.Generators", StringComparison.Ordinal))
            {
                missing.Add(Path.GetFileName(project));
            }
        }

        Assert.True(
            missing.Count == 0,
            $"Projects declaring [Table] entities must reference QuickSql.Generators: {string.Join(", ", missing)}");
    }

    private sealed record SrcProject(string Name, bool IsPackable, bool ReferencesGenerators, string Text);

    private static IReadOnlyList<SrcProject> PackableProjects()
    {
        var roots = new[]
        {
            Path.Combine(RepoRoot.FullName, "src"),
            Path.Combine(RepoRoot.FullName, "samples"),
        };
        return roots
            .SelectMany(root => Directory.GetFiles(root, "*.csproj", SearchOption.AllDirectories))
            .Select(path =>
            {
                var text = File.ReadAllText(path);
                return new SrcProject(
                    Path.GetFileNameWithoutExtension(path),
                    !text.Contains("<IsPackable>false", StringComparison.OrdinalIgnoreCase),
                    text.Contains("Motte.Generators.csproj", StringComparison.Ordinal)
                        || text.Contains("Motte.DynamicProxy.Generators.csproj", StringComparison.Ordinal),
                    text);
            })
            .OrderBy(static project => project.Name, StringComparer.Ordinal)
            .ToArray();
    }

    private static string PropsVersion() => PropsValue("Version");

    private static string PropsValue(string name)
    {
        var path = Path.Combine(RepoRoot.FullName, "Directory.Build.props");
        foreach (var element in XDocument.Load(path).Descendants("PropertyGroup").SelectMany(static g => g.Elements()))
        {
            if (string.Equals(element.Name.LocalName, name, StringComparison.Ordinal))
            {
                return element.Value.Trim();
            }
        }

        throw new InvalidOperationException($"Directory.Build.props has no <{name}>.");
    }

    private static DirectoryInfo FindRepoRoot()
    {
        // Anchoring on the props file would stop at tests/Directory.Build.props, which imports the root one.
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Motte.slnx")))
        {
            dir = dir.Parent;
        }

        return dir ?? throw new InvalidOperationException(
            $"No Motte.slnx above {AppContext.BaseDirectory}; release metadata cannot be checked.");
    }
}
