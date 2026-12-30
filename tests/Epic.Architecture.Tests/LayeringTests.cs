using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Xml.Linq;
using Epic.Testing;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Epic.Architecture.Tests;

/// <summary>
/// Protects dependency direction without freezing file names or implementation text.
/// </summary>
[Property("Requirement", "project-boundaries")]
public sealed class LayeringTests
{
    private static string Sut => RepositoryPaths.Root;

    private static readonly HashSet<string> s_testAssemblies = TestAssemblyNames();

    // The library of typed requests. A feature states its request types with it, and it depends on nothing itself.
    private const string RequestLibrary = "Epic.Requests";

    // Azure DevOps has two connector projects. The first holds the pull request, comment and work item services
    // on the Azure DevOps SDK. The second holds the plain REST send and has no SDK, so the hosted readers can use
    // it alone.
    private const string AdoSdkConnector = "Epic.Connectors.Ado";
    private const string AdoRestConnector = "Epic.Connectors.Ado.Rest";
    private const string HostedReaders = "Epic.Workspace.Data.Providers";

    /// <summary>
    /// Keeps aggregate rules independent of application, adapter and transport code.
    /// </summary>
    [Test]
    public async Task DomainProjects_DoNotDependOnOtherProjectsOrPackages()
    {
        // Arrange

        // Act
        string[] projects = SourceProjects()
            .Where(project => project.EndsWith(".Domain", StringComparison.Ordinal))
            .ToArray();

        // Assert
        await Assert.That(projects).IsNotEmpty();
        foreach (string project in projects)
        {
            await Assert.That(ProjectDependencies(project)).IsEmpty();
            await Assert.That(Dependencies(project, "PackageReference")).IsEmpty();
        }
    }

    /// <summary>
    /// Keeps the library of typed requests below every feature, every module and the MCP SDK: it references no
    /// project and no package, so a feature that states its request types brings nothing else in.
    /// </summary>
    [Test]
    public async Task RequestLibrary_DoesNotDependOnOtherProjectsOrPackages()
    {
        // Arrange

        // Act
        IEnumerable<string> projects = ProjectDependencies(RequestLibrary);
        IEnumerable<string> packages = Dependencies(RequestLibrary, "PackageReference");

        // Assert
        await Assert.That(projects).IsEmpty();
        await Assert.That(packages).IsEmpty();
    }

    /// <summary>
    /// Keeps feature workflows behind their own domain and published boundaries. A feature may also use the library
    /// of typed requests, which <see cref="RequestLibrary_DoesNotDependOnOtherProjectsOrPackages"/> holds to no dependency.
    /// </summary>
    [Test]
    [Arguments("Epic.Workspace")]
    [Arguments("Epic.Reviews")]
    [Arguments("Epic.Index")]
    [Arguments("Epic.Backlog")]
    [Arguments("Epic.Designer")]
    [EpicRequirement("backlog-boundaries")]
    public async Task FeatureProjects_DoNotDependOnAdaptersOrOtherFeatureImplementations(string project)
    {
        // Arrange

        // Act
        IEnumerable<string> dependencies = ProjectDependencies(project);

        // Assert
        foreach (var dependency in dependencies)
        {
            await Assert.That(dependency.EndsWith(".Contracts", StringComparison.Ordinal)
                || dependency == project + ".Domain" || dependency == RequestLibrary).IsTrue().Because($"{project} depends on implementation {dependency} instead of its domain or a published boundary.");
        }
    }

    /// <summary>
    /// Prevents catalog consumers from loading Workspace's private aggregate or storage model.
    /// </summary>
    [Test]
    [Arguments("Epic.Reviews")]
    [Arguments("Epic.Index")]
    [Arguments("Epic.Reviews.Data.Sql")]
    [Arguments("Epic.Index.Data.Sql")]
    [Arguments("Epic.Designer")]
    [Arguments("Epic.Designer.Data.EntityFramework")]
    [Arguments("Epic.Designer.Data.Sql")]
    [Arguments("Epic.Modules.Designer")]
    [Arguments("Epic.Modules.Designer.Composition")]
    [Arguments("Epic.Backlog")]
    [Arguments("Epic.Backlog.Data.Sql")]
    [Arguments("Epic.Modules.Backlog")]
    [EpicRequirement("backlog-boundaries")]
    public async Task CatalogConsumers_DoNotReferenceWorkspaceImplementationProjects(string project)
    {
        // Arrange

        // Act
        IEnumerable<string> actual = ProjectDependencies(project);

        // Assert
        await Assert.That(actual).DoesNotContain(dependency =>
            dependency.StartsWith("Epic.Workspace", StringComparison.Ordinal)
            && dependency != "Epic.Workspace.Contracts");
    }

    /// <summary>
    /// Lets consumers share contracts without inheriting implementation dependencies.
    /// </summary>
    [Test]
    public async Task SharedContracts_DoNotPullInDomainModelsAdaptersOrProtocols()
    {
        // Arrange

        // Act
        string[] projects = SourceProjects()
            .Where(project => project.EndsWith(".Contracts", StringComparison.Ordinal))
            .ToArray();

        // Assert
        await Assert.That(projects).IsNotEmpty();
        foreach (string project in projects)
        {
            foreach (var dependency in ProjectDependencies(project))
            {
                await Assert.That(dependency).EndsWith(".Contracts", StringComparison.Ordinal);
            }
            await Assert.That(Dependencies(project, "PackageReference")).IsEmpty();
        }
    }

    /// <summary>
    /// Keeps concrete selection in the outer composition root.
    /// </summary>
    /// <remarks>
    /// <c>Epic.Infra.Hosted</c> is named beside the contracts: the host reads the two settings of connected mode once
    /// at start, validates the address with that project and hands the result to the modules. It registers nothing of it.
    /// <c>Epic.Infra.Sqlite</c> is named for the same reason: the host reads the database path once at start, resolves
    /// it with that project and hands the result to the modules. It opens no database and registers no storage.
    /// </remarks>
    [Test]
    public async Task Host_ReferencesModuleEntryPointsRatherThanTheirAdapters()
    {
        // Arrange

        // Act
        IEnumerable<string> dependencies = ProjectDependencies("Epic.Mcp.Host");

        // Assert
        foreach (var dependency in dependencies)
        {
            await Assert.That(dependency.StartsWith("Epic.Modules.", StringComparison.Ordinal)
                || dependency.EndsWith(".Contracts", StringComparison.Ordinal)
                || dependency is "Epic.Mcp" or "Epic.Mcp.Hosting" or "Epic.Configuration" or "Epic.Infra.Hosted" or "Epic.Infra.Sqlite").IsTrue().Because($"The host references adapter {dependency} instead of composing its module.");
        }
    }

    /// <summary>
    /// Keeps the composition code that hosts share free of modules, adapters and settings, so any host can take it.
    /// </summary>
    [Test]
    [EpicRequirement("project-boundaries")]
    public async Task HostingLibrary_DependsOnlyOnTheMcpContracts()
    {
        // Arrange

        // Act
        IEnumerable<string> dependencies = ProjectDependencies("Epic.Mcp.Hosting");

        // Assert
        await Assert.That(dependencies).IsEquivalentTo(["Epic.Mcp"]);
    }

    /// <summary>
    /// Keeps composition a concern of hosts: a module is composed and never composes.
    /// </summary>
    [Test]
    [EpicRequirement("project-boundaries")]
    public async Task OnlyHosts_DependOnTheHostingLibrary()
    {
        // Arrange

        // Act
        string[] consumers = SourceProjects()
            .Where(project => ProjectDependencies(project).Contains("Epic.Mcp.Hosting"))
            .Order(StringComparer.Ordinal)
            .ToArray();

        // Assert
        await Assert.That(consumers).IsEquivalentTo(["Epic.Mcp.Host"]);
    }

    /// <summary>
    /// Keeps infrastructure reusable without bringing in the executable or deployment model.
    /// </summary>
    [Test]
    public async Task Adapters_DoNotDependOnTheHostModuleEntrypointsOrDeployment()
    {
        // Arrange

        // Act
        string[] projects = SourceProjects()
            .Where(project => project.Contains(".Data.", StringComparison.Ordinal)
                || project.StartsWith("Epic.Infra.", StringComparison.Ordinal)
                || project.StartsWith("Epic.Connectors.", StringComparison.Ordinal))
            .ToArray();

        // Assert
        await Assert.That(projects).IsNotEmpty();
        foreach (string project in projects)
        {
            await Assert.That(ProjectDependencies(project)).DoesNotContain(dependency =>
                dependency.StartsWith("Epic.Modules.", StringComparison.Ordinal)
                || dependency is "Epic.Mcp.Host" or "Epic.Database.Migrations");
        }
    }

    /// <summary>
    /// Stops SQL adapters from constructing another module's persistence implementation.
    /// </summary>
    [Test]
    [Arguments("Epic.Index.Data.Sql")]
    [Arguments("Epic.Reviews.Data.Sql")]
    [Arguments("Epic.Workspace.Data.Sql")]
    [Arguments("Epic.Designer.Data.Sql")]
    [Arguments("Epic.Backlog.Data.Sql")]
    [EpicRequirement("backlog-boundaries")]
    public async Task SqlAdapters_DoNotReferenceAnotherOwnersSqlProject(string project)
    {
        // Arrange

        // Act
        IEnumerable<string> actual = ProjectDependencies(project);

        // Assert
        await Assert.That(actual).DoesNotContain(dependency =>
            dependency.Contains(".Data.Sql", StringComparison.Ordinal) && dependency != project);
    }

    /// <summary>
    /// Keeps provider access with Workspace, which owns the provider connections. Designer reads hosted
    /// repositories and work items through Workspace contracts only.
    /// </summary>
    [Test]
    [Arguments("Epic.Designer")]
    [Arguments("Epic.Designer.Data.EntityFramework")]
    [Arguments("Epic.Designer.Data.Sql")]
    [Arguments("Epic.Modules.Designer")]
    [Arguments("Epic.Modules.Designer.Composition")]
    public async Task Designer_LeavesProviderAccessToWorkspace(string project)
    {
        // Arrange

        // Act
        IEnumerable<string> actual = ProjectDependencies(project);

        // Assert
        await Assert.That(actual).DoesNotContain(dependency =>
            dependency.StartsWith("Epic.Connectors.", StringComparison.Ordinal) || dependency.EndsWith(".Data.Providers", StringComparison.Ordinal));
    }

    /// <summary>
    /// Keeps the Designer module free of every database: the process that composes it supplies the storage, and
    /// nothing the module can reach opens the SQLite database.
    /// </summary>
    [Test]
    [EpicRequirement("project-boundaries")]
    public async Task DesignerModule_ReachesNoSqliteStorage()
    {
        // Arrange

        // Act
        string[] projects = [.. Reachable("Epic.Modules.Designer").Order(StringComparer.Ordinal)];
        string[] packages = [.. projects.Append("Epic.Modules.Designer").SelectMany(project => Dependencies(project, "PackageReference")).Distinct()];

        // Assert
        await Assert.That(projects).DoesNotContain(project => project.Contains(".Data.Sql", StringComparison.Ordinal)
            || project is "Epic.Infra.Sqlite" or "Epic.Database.Migrations");
        await Assert.That(packages).DoesNotContain(package => package.Contains("Sqlite", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Keeps what a host composes to store and serve Designer evidence free of provider access: nothing that the module,
    /// its API or the shared storage library can reach reads Git, opens SQLite or calls a provider.
    /// </summary>
    /// <param name="project">A project that a host composes.</param>
    [Test]
    [EpicRequirement("project-boundaries")]
    [Arguments("Epic.Modules.Designer")]
    [Arguments("Epic.Modules.Designer.Api")]
    [Arguments("Epic.Designer.Data.EntityFramework")]
    public async Task DesignerOfAHost_ReachesNoGitSqliteOrProviderClient(string project)
    {
        // Arrange

        // Act
        string[] projects = [.. Reachable(project).Order(StringComparer.Ordinal)];
        string[] packages = [.. projects.Append(project).SelectMany(reached => Dependencies(reached, "PackageReference")).Distinct()];

        // Assert
        await Assert.That(projects).IsNotEmpty();
        await Assert.That(projects).DoesNotContain(reached => reached.StartsWith("Epic.Connectors.", StringComparison.Ordinal)
            || reached.EndsWith(".Data.Providers", StringComparison.Ordinal) || reached.Contains(".Data.Sql", StringComparison.Ordinal)
            || reached.Contains("Git", StringComparison.Ordinal) || reached is "Epic.Providers.Http" or "Epic.Infra.Sqlite" or "Epic.Database.Migrations");
        await Assert.That(packages).DoesNotContain(package => package.Contains("Sqlite", StringComparison.OrdinalIgnoreCase)
            || package.Contains("LibGit2", StringComparison.OrdinalIgnoreCase) || package.Contains("Octokit", StringComparison.OrdinalIgnoreCase)
            || package.Contains("TeamFoundation", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Keeps the SQLite storage of Designer in the composition project, which composes the module for a PC, with the
    /// remote services and the host connection of a PC that is connected to a host.
    /// </summary>
    [Test]
    [EpicRequirement("project-boundaries")]
    public async Task DesignerComposition_ComposesTheModuleOnItsSqliteStorage()
    {
        // Arrange

        // Act
        string[] actual = [.. ProjectDependencies("Epic.Modules.Designer.Composition").Order(StringComparer.Ordinal)];

        // Assert
        await Assert.That(actual).IsEquivalentTo(["Epic.Designer.Data.Remote", "Epic.Designer.Data.Sql", "Epic.Infra.Hosted", "Epic.Infra.Sqlite",
            "Epic.Modules.Designer"], CollectionOrdering.Matching);
    }

    /// <summary>
    /// Keeps the Workspace provider adapters behind the published Workspace boundary, wired by the Workspace module.
    /// </summary>
    [Test]
    public async Task WorkspaceProviderAdapters_DependOnContractsAndConnectorsOnly()
    {

        // Act
        // Arrange
        // Assert
        foreach (var dependency in ProjectDependencies("Epic.Workspace.Data.Providers"))
        {
            await Assert.That(dependency is "Epic.Workspace.Contracts" or "Epic.Providers.Http" || dependency.StartsWith("Epic.Connectors.", StringComparison.Ordinal)).IsTrue().Because($"Epic.Workspace.Data.Providers depends on {dependency}.");
        }
        await Assert.That(Dependencies("Epic.Workspace.Data.Providers", "PackageReference")).IsEmpty();
        await Assert.That(ProjectDependencies("Epic.Modules.Workspace")).Contains("Epic.Workspace.Data.Providers");
    }

    /// <summary>
    /// Keeps the plain REST send of Azure DevOps on the provider pipeline and the Workspace contracts alone, so a
    /// host that composes it brings in nothing else.
    /// </summary>
    [Test]
    [Property("Requirement", "provider-access-ownership")]
    public async Task AdoRestConnector_DependsOnTheProviderPipelineAndTheContractsOnly()
    {
        // Arrange

        // Act
        string[] projects = [.. ProjectDependencies(AdoRestConnector).Order(StringComparer.Ordinal)];
        string[] packages = [.. Dependencies(AdoRestConnector, "PackageReference")];

        // Assert
        await Assert.That(projects).IsEquivalentTo(["Epic.Providers.Http", "Epic.Workspace.Contracts"], CollectionOrdering.Matching);
        await Assert.That(packages).IsEmpty();
    }

    /// <summary>
    /// Keeps the Azure DevOps SDK out of what a host composes to read hosted repositories: neither the project of
    /// the plain REST send nor the hosted readers reference a package of the SDK, themselves or through a project
    /// they reach, and neither reaches the connector that holds the SDK.
    /// </summary>
    /// <param name="project">A project that a host without the SDK composes.</param>
    [Test]
    [Property("Requirement", "provider-access-ownership")]
    [Arguments(AdoRestConnector)]
    [Arguments(HostedReaders)]
    public async Task HostedReaders_ReachNoAzureDevOpsSdkPackage(string project)
    {
        // Arrange

        // Act
        string[] projects = [.. Reachable(project).Append(project).Order(StringComparer.Ordinal)];
        string[] packages = [.. projects.SelectMany(reached => Dependencies(reached, "PackageReference")).Distinct()];

        // Assert
        await Assert.That(projects).Contains("Epic.Providers.Http");
        await Assert.That(projects).DoesNotContain(AdoSdkConnector);
        await Assert.That(packages).DoesNotContain(package => IsAdoSdkName(package));
    }

    /// <summary>
    /// Keeps the compiled hosted readers free of the SDK: no assembly that they reference, directly or through
    /// another assembly of this repository, is an assembly of the SDK or the connector that holds it.
    /// </summary>
    /// <param name="assemblyName">An assembly that a host without the SDK loads.</param>
    [Test]
    [Property("Requirement", "provider-access-ownership")]
    [Arguments(AdoRestConnector)]
    [Arguments(HostedReaders)]
    public async Task HostedReaders_CompileAgainstNoAzureDevOpsSdkAssembly(string assemblyName)
    {
        // Arrange

        // Act
        string[] references = [.. CompiledReferences(assemblyName).Order(StringComparer.Ordinal)];

        // Assert
        await Assert.That(references).Contains("Epic.Providers.Http");
        await Assert.That(references).DoesNotContain(AdoSdkConnector);
        await Assert.That(references).DoesNotContain(reference => IsAdoSdkName(reference));
    }

    /// <summary>
    /// Keeps the SDK out of what is published with the hosted readers. The build writes, next to these tests, the
    /// file that lists what every library needs at run time. From the project of the plain REST send and from the
    /// hosted readers, that list reaches no package of the SDK, no assembly of it and not the connector that holds
    /// it.
    /// </summary>
    /// <param name="project">A project that a host without the SDK publishes.</param>
    [Test]
    [Property("Requirement", "provider-access-ownership")]
    [Arguments(AdoRestConnector)]
    [Arguments(HostedReaders)]
    public async Task HostedReaders_PublishNoAzureDevOpsSdkAssembly(string project)
    {
        // Arrange

        // Act
        (string[] libraries, string[] assemblies) = PublishedWith(project);

        // Assert
        await Assert.That(assemblies).Contains("Epic.Providers.Http.dll");
        await Assert.That(libraries).DoesNotContain(AdoSdkConnector);
        await Assert.That(libraries).DoesNotContain(library => IsAdoSdkName(library));
        await Assert.That(assemblies).DoesNotContain(assembly => IsAdoSdkName(assembly));
    }

    /// <summary>
    /// Proves that the three checks above see the SDK where it is: each finds it from the connector that holds it.
    /// </summary>
    [Test]
    [Property("Requirement", "provider-access-ownership")]
    public async Task SdkChecks_FindTheSdkOfTheSdkConnector()
    {
        // Arrange

        // Act
        string[] packages = [.. Dependencies(AdoSdkConnector, "PackageReference").Where(IsAdoSdkName)];
        string[] references = [.. CompiledReferences(AdoSdkConnector)];
        (string[] libraries, string[] assemblies) = PublishedWith(AdoSdkConnector);

        // Assert
        await Assert.That(packages).IsEquivalentTo(["Microsoft.TeamFoundationServer.Client"]);
        await Assert.That(references).Contains("Microsoft.VisualStudio.Services.WebApi");
        await Assert.That(libraries).Contains("Microsoft.TeamFoundationServer.Client");
        await Assert.That(assemblies).Contains("Microsoft.TeamFoundation.SourceControl.WebApi.dll");
        await Assert.That(assemblies).Contains("Microsoft.VisualStudio.Services.WebApi.dll");
    }

    // The packages and the assemblies of the Azure DevOps SDK share these two beginnings.
    private static bool IsAdoSdkName(string name) =>
        name.StartsWith("Microsoft.TeamFoundation", StringComparison.Ordinal)
        || name.StartsWith("Microsoft.VisualStudio.Services", StringComparison.Ordinal);

    // Every assembly that a compiled assembly references, directly or through another assembly of this repository.
    private static HashSet<string> CompiledReferences(string assemblyName)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Stack<string>([assemblyName]);
        while (pending.TryPop(out string? next))
        {
            foreach (AssemblyName reference in System.Reflection.Assembly.Load(next).GetReferencedAssemblies())
            {
                if (seen.Add(reference.Name!) && reference.Name!.StartsWith("Epic.", StringComparison.Ordinal))
                {
                    pending.Push(reference.Name);
                }
            }
        }

        return seen;
    }

    // What a publish copies for a project: the project itself, every project and package it needs at run time, and
    // the assemblies they carry. The build resolves this for every library, transitive packages included, and
    // writes it to the dependency file of these tests.
    private static (string[] Libraries, string[] Assemblies) PublishedWith(string project)
    {
        string path = Path.Combine(AppContext.BaseDirectory, typeof(LayeringTests).Assembly.GetName().Name + ".deps.json");
        using var document = JsonDocument.Parse(File.ReadAllBytes(path));
        var libraries = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (JsonProperty library in document.RootElement.GetProperty("targets").EnumerateObject().Single().Value.EnumerateObject())
        {
            libraries.Add(library.Name[..library.Name.IndexOf('/', StringComparison.Ordinal)], library.Value);
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var assemblies = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Stack<string>([project]);
        while (pending.TryPop(out string? next))
        {
            if (!seen.Add(next))
            {
                continue;
            }

            JsonElement library = libraries[next];
            if (library.TryGetProperty("runtime", out JsonElement runtime))
            {
                assemblies.UnionWith(runtime.EnumerateObject().Select(asset => Path.GetFileName(asset.Name)));
            }

            if (library.TryGetProperty("dependencies", out JsonElement dependencies))
            {
                foreach (JsonProperty dependency in dependencies.EnumerateObject())
                {
                    pending.Push(dependency.Name);
                }
            }
        }

        return ([.. seen.Order(StringComparer.Ordinal)], [.. assemblies.Order(StringComparer.Ordinal)]);
    }

    /// <summary>
    /// Includes every production project so new assemblies cannot silently opt out of encapsulation checks.
    /// </summary>
    public static IEnumerable<string> ProductionAssemblies() =>
        SourceProjects().Order(StringComparer.Ordinal);

    /// <summary>
    /// Keeps connector construction inside the Workspace composition and its provider adapters.
    /// </summary>
    /// <remarks>
    /// One reference between connectors is part of the design and is not counted: the SDK connector of Azure
    /// DevOps builds its transport on the project that holds the plain REST send.
    /// </remarks>
    [Test]
    [Property("Requirement", "provider-access-ownership")]
    public async Task ConnectorReferences_BelongToWorkspaceProviderAccess()
    {
        string[] allowed = ["Epic.Modules.Workspace", "Epic.Workspace.Data.Providers"];
        IEnumerable<string> direct = SourceProjects().Where(project => ProjectDependencies(project)
            .Any(dependency => IsConnector(dependency) && !IsRestPartOfTheSdkConnector(project, dependency)));
        await Assert.That(direct).IsEquivalentTo(allowed);

        IEnumerable<string> compiled = SourceProjects().Where(project => System.Reflection.Assembly.Load(project).GetReferencedAssemblies()
            .Any(reference => IsConnector(reference.Name!) && !IsRestPartOfTheSdkConnector(project, reference.Name!)));
        await Assert.That(compiled).IsEquivalentTo(allowed);
    }

    private static bool IsConnector(string name) => name.StartsWith("Epic.Connectors.", StringComparison.Ordinal);

    private static bool IsRestPartOfTheSdkConnector(string project, string dependency) =>
        project == AdoSdkConnector && dependency == AdoRestConnector;

    [Test]
    [Property("Requirement", "provider-access-ownership")]
    public async Task WorkspaceContracts_ExcludeHttpTypes()
    {
        var contracts = System.Reflection.Assembly.Load("Epic.Workspace.Contracts");
        await Assert.That(contracts.GetReferencedAssemblies()).DoesNotContain(reference =>
            reference.Name is "System.Net.Http" or "Epic.Providers.Http");
    }

    /// <summary>
    /// Keeps provider settings in the credential source and lets startup diagnostics redact token values.
    /// </summary>
    [Test]
    [Property("Requirement", "provider-credential-grants")]
    public async Task ProviderEnvironmentVariables_BelongToProviderCredentials()
    {
        string[] names = ["EPIC_GITHUB_TOKEN", "EPIC_ADO_PAT", "EPIC_PROVIDER_CREDENTIAL_SCOPES"];
        string credentialSource = Path.Combine("Epic.Workspace.Data.Providers", "ProviderCredentials.cs");
        string startupRedaction = Path.Combine("Epic.Mcp.Host", "StartupFailure.cs");
        foreach (string name in names)
        {
            IEnumerable<string> matches = ProviderSourceFiles()
                .Where(file => File.ReadAllText(file).Contains(name, StringComparison.Ordinal))
                .Select(file => Path.GetRelativePath(Path.Combine(Sut, "src"), file));
            string[] expected = name is "EPIC_GITHUB_TOKEN" or "EPIC_ADO_PAT" ? [credentialSource, startupRedaction] : [credentialSource];
            await Assert.That(matches).IsEquivalentTo(expected).Because(name);
        }
    }

    /// <summary>
    /// Keeps the database path a setting that a program reads once at its entry point and hands to what it composes.
    /// A module or an adapter that read it from the process, or fell back to the user's default database, would
    /// make every other host set a process variable to be safe.
    /// </summary>
    [Test]
    public async Task DatabasePath_IsChosenByEntryPointsOnly()
    {
        // Arrange
        string host = Path.Combine("Epic.Mcp.Host", "LocalDatabase.cs");
        string designTime = Path.Combine("Epic.Database.Migrations", "EpicDbContextFactory.cs");
        string maintenance = Path.Combine("Epic.Database.Migrations", "Program.cs");
        string policy = Path.Combine("Epic.Infra.Sqlite", "EpicDatabase.cs");

        // Act
        string[] readers = [.. SourceFilesThatContain("EPIC_DATABASE", "EpicDatabase.PathVariable")];
        string[] defaults = [.. SourceFilesThatContain("EpicDatabase.ResolvePath(")];

        // Assert
        await Assert.That(readers).IsEquivalentTo([host, designTime, policy]);
        await Assert.That(defaults).IsEquivalentTo([host, designTime, maintenance]);
    }

    // The source files, relative to the source folder, that hold at least one of the texts.
    private static IEnumerable<string> SourceFilesThatContain(params string[] texts) =>
        ProviderSourceFiles()
            .Where(file => File.ReadAllText(file) is string source && texts.Any(text => source.Contains(text, StringComparison.Ordinal)))
            .Select(file => Path.GetRelativePath(Path.Combine(Sut, "src"), file));

    /// <summary>
    /// Lets a credential source of any host create a credential through the named factories, and leaves every
    /// value derived from its token to provider access code. The token goes in and no public member gives it
    /// back, so a grant stays a decision of the credential source and never a label that a caller reads a
    /// token under.
    /// </summary>
    [Test]
    [Property("Requirement", "provider-credential-grants")]
    public async Task ProviderCredential_IsCreatedAndInspectedByProviderAccessOnly()
    {
        Type credential = System.Reflection.Assembly.Load("Epic.Workspace.Contracts")
            .GetType("Epic.Workspace.Contracts.ProviderCredential", throwOnError: true)!;
        MethodInfo[] declared = credential.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);

        await Assert.That(credential.GetConstructors()).IsEmpty();
        await Assert.That(credential.GetProperties().Select(property => property.Name))
            .IsEquivalentTo(new[] { "Provider", "Grant", "Kind", "IsAnonymous", "MissingVariable" }, CollectionOrdering.Any);
        await Assert.That(declared.Where(method => method.IsStatic).Select(method => method.Name))
            .IsEquivalentTo(new[] { "PersonalToken", "Installation", "Anonymous" }, CollectionOrdering.Any);
        await Assert.That(declared.Where(method => method.IsStatic)).All(method => method.ReturnType == credential);
        await Assert.That(declared.Where(method => !method.IsStatic && !method.IsSpecialName).Select(method => method.Name))
            .IsEquivalentTo(new[] { "ToString" }, CollectionOrdering.Any);
        await Assert.That(credential.GetFields()).IsEmpty();
    }

    /// <summary>
    /// Keeps the words a host is asked with those of Epic. A request that named an installation or a pipeline
    /// product would bind every host to the provider that has one.
    /// </summary>
    [Test]
    [Property("Requirement", "provider-credential-grants")]
    public async Task ProviderCredentialRequests_NameNoProviderConcept()
    {
        var contracts = System.Reflection.Assembly.Load("Epic.Workspace.Contracts");
        string[] types = ["ProviderAccessKind", "ProviderCredentialRequest", "ProviderOriginCredentialRequest"];
        string[] providerWords = ["Installation", "Action", "GitHub", "Azure", "Ado"];

        foreach (string name in types)
        {
            Type type = contracts.GetType("Epic.Workspace.Contracts." + name, throwOnError: true)!;
            IEnumerable<string> members = type.GetMembers(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
                .Select(member => member.Name);

            await Assert.That(members.Where(member => providerWords.Any(word => member.Contains(word, StringComparison.OrdinalIgnoreCase))))
                .IsEmpty().Because(name);
        }
    }

    /// <summary>
    /// Keeps hosted reads and GitHub review calls on the requests that say what a call does and for which
    /// repository. A call that took the grant of the host directly would pass by a host that issues a
    /// credential per connection.
    /// </summary>
    [Test]
    [Property("Requirement", "provider-credential-grants")]
    public async Task HostedReadsAndGitHubReviewCalls_AskTheCredentialSourceWithARequest()
    {
        string source = Path.Combine(Sut, "src");
        string credentialSource = Path.Combine(source, "Epic.Workspace.Data.Providers", "ProviderCredentials.cs");
        IEnumerable<string> files = ProviderSourceFiles().Where(file => file != credentialSource
            && (file.StartsWith(Path.Combine(source, "Epic.Workspace.Data.Providers") + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                || file.StartsWith(Path.Combine(source, "Epic.Connectors.GitHub") + Path.DirectorySeparatorChar, StringComparison.Ordinal)));

        string[] direct = [.. files.Where(file => CSharpSyntaxTree.ParseText(File.ReadAllText(file)).GetRoot()
            .DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Any(invocation => invocation.Expression is MemberAccessExpressionSyntax { Name.Identifier.ValueText: "ForHost" or "ForConnection" }))
            .Select(file => Path.GetRelativePath(source, file))];

        await Assert.That(files).IsNotEmpty();
        await Assert.That(direct).IsEmpty();
    }

    /// <summary>
    /// Prevents another unmanaged client, primary handler or Azure DevOps SDK connection from bypassing the
    /// provider pipeline.
    /// </summary>
    /// <remarks>
    /// Besides the two provider transports, one more factory is named: the transport to the configured host in
    /// <c>Epic.Infra.Hosted</c>. A host is not a provider, so its client has rules of its own: it follows no redirect
    /// and sends the access token of the signed-in person to the configured address only.
    /// </remarks>
    [Test]
    [Property("Requirement", "provider-access-ownership")]
    public async Task HttpClientAndPrimaryHandlers_BelongToProviderTransportFactories()
    {
        IEnumerable<SyntaxTree> trees = ProviderSourceFiles().Select(file =>
            CSharpSyntaxTree.ParseText(File.ReadAllText(file), path: Path.GetRelativePath(Sut, file)));
        await Assert.That(UnmanagedClients(trees)).IsEmpty();
    }

    [Test]
    [Arguments("class Reader { HttpClient Client { get; } = new(); }")]
    [Arguments("class Reader { System.Net.Http.HttpClient Client { get; } = new(); }")]
    [Arguments("class Reader { object Open() => new global::System.Net.Http.HttpClient(); }")]
    [Arguments("using Client = System.Net.Http.HttpClient; class Reader { Client Open() => new Client(); }")]
    public async Task HttpClientGuard_DetectsQualifiedAndInferredTypes(string source) =>
        await Assert.That(UnmanagedClients([CSharpSyntaxTree.ParseText(source)])).HasSingleItem();

    /// <summary>
    /// Proves that the guard sees a second Azure DevOps stack built the way the SDK documents it: a connection
    /// or a client from an address and credentials, with a handler of its own.
    /// </summary>
    [Test]
    [Arguments("using Microsoft.VisualStudio.Services.WebApi; class Reader { object Open(System.Uri address) => new VssConnection(address, null); }")]
    [Arguments("using Microsoft.VisualStudio.Services.WebApi; class Reader { VssConnection Open(System.Uri address) { VssConnection connection = new(address, null); return connection; } }")]
    [Arguments("using Microsoft.VisualStudio.Services.Common; class Reader { object Open() => new VssHttpMessageHandler(null, null); }")]
    [Arguments("using Microsoft.TeamFoundation.SourceControl.WebApi; class Reader { object Open(System.Uri address) => new GitHttpClient(address, null); }")]
    [Arguments("using Microsoft.TeamFoundation.WorkItemTracking.WebApi; class Reader { object Open(System.Uri address) => new WorkItemTrackingHttpClient(address, null); }")]
    public async Task SdkGuard_DetectsAConnectionOrClientBuiltOutsideTheTransport(string source) =>
        await Assert.That(UnmanagedClients([CSharpSyntaxTree.ParseText(source)])).HasSingleItem();

    private static IEnumerable<string> UnmanagedClients(IEnumerable<SyntaxTree> trees)
    {
        var compilation = CSharpCompilation.Create("ProviderOwnershipGuard",
            trees.Append(CSharpSyntaxTree.ParseText("global using System.Net.Http;")),
            SdkAssemblies().Prepend(typeof(HttpClient).Assembly.Location).Prepend(typeof(object).Assembly.Location)
                .Select(path => MetadataReference.CreateFromFile(path)));
        foreach (SyntaxTree tree in compilation.SyntaxTrees)
        {
            SemanticModel model = compilation.GetSemanticModel(tree);
            foreach (BaseObjectCreationExpressionSyntax creation in tree.GetRoot().DescendantNodes().OfType<BaseObjectCreationExpressionSyntax>())
            {
                if (IsUnowned(tree, creation, model.GetTypeInfo(creation).Type as INamedTypeSymbol))
                {
                    yield return $"{tree.FilePath}:{creation.GetLocation().GetLineSpan().StartLinePosition.Line + 1}";
                }
            }
        }
    }

    // The SDK spreads its clients over one assembly per service area. A client whose assembly is missing here
    // would stay an unresolved name without a base type, so every SDK assembly next to the tests is referenced.
    private static IEnumerable<string> SdkAssemblies() =>
        Directory.EnumerateFiles(AppContext.BaseDirectory, "Microsoft.*.dll").Where(path =>
            Path.GetFileName(path).StartsWith("Microsoft.VisualStudio.Services.", StringComparison.Ordinal)
            || Path.GetFileName(path).StartsWith("Microsoft.TeamFoundation.", StringComparison.Ordinal));

    private static bool IsUnowned(SyntaxTree tree, BaseObjectCreationExpressionSyntax creation, INamedTypeSymbol? type) =>
        IsUnmanagedHttpType(type) && !IsPrimaryHandlerFactory(tree, creation)
        || IsAdoSdkType(type) && !IsSdkConnectionFactory(tree, creation);

    private static bool IsUnmanagedHttpType(INamedTypeSymbol? type)
    {
        for (; type is not null; type = type.BaseType)
        {
            if (type.ToDisplayString() is "System.Net.Http.HttpClient" or "System.Net.Http.HttpClientHandler"
                or "System.Net.Http.SocketsHttpHandler")
            {
                return true;
            }
        }
        return false;
    }

    private static bool IsPrimaryHandlerFactory(SyntaxTree tree, BaseObjectCreationExpressionSyntax creation) =>
        tree.FilePath.Replace(Path.DirectorySeparatorChar, '/') is "src/Epic.Connectors.Ado.Rest/Transport/AdoRestTransport.cs"
            or "src/Epic.Connectors.GitHub/Transport/GitHubTransport.cs" or "src/Epic.Infra.Hosted/Http/HostTransport.cs"
        && creation.FirstAncestorOrSelf<MethodDeclarationSyntax>()?.Identifier.ValueText == "CreatePrimaryHandler";

    // An SDK connection, its handler and every SDK client send requests. Built from an address and credentials
    // they bring a handler, a retry loop and a credential of their own, which is a second path to Azure DevOps.
    private static bool IsAdoSdkType(INamedTypeSymbol? type)
    {
        for (; type is not null; type = type.BaseType)
        {
            if (type.ToDisplayString() is "Microsoft.VisualStudio.Services.WebApi.VssConnection"
                or "Microsoft.VisualStudio.Services.Common.VssHttpMessageHandler"
                or "Microsoft.VisualStudio.Services.WebApi.VssHttpClientBase")
            {
                return true;
            }
        }
        return false;
    }

    private static bool IsSdkConnectionFactory(SyntaxTree tree, BaseObjectCreationExpressionSyntax creation) =>
        tree.FilePath.Replace(Path.DirectorySeparatorChar, '/') is "src/Epic.Connectors.Ado/Transport/AdoTransport.cs"
        && creation.FirstAncestorOrSelf<MethodDeclarationSyntax>()?.Identifier.ValueText == "CreateConnection";

    private static IEnumerable<string> ProviderSourceFiles() =>
        Directory.EnumerateFiles(Path.Combine(Sut, "src"), "*.cs", SearchOption.AllDirectories)
            .Where(file => !file.Split(Path.DirectorySeparatorChar).Any(part => part is "bin" or "obj" or "node_modules"));

    /// <summary>
    /// Allows tests and the provider credential transport boundary to access internals. Within that boundary the
    /// plain REST transport of Azure DevOps shows its internals to the SDK connector that is built on it.
    /// </summary>
    /// <param name="assemblyName">A production assembly built from the current source project inventory.</param>
    /// <remarks>Reads compiled metadata, including attributes generated by project configuration. It does not depend on AssemblyInfo file names.</remarks>
    [Test]
    [Property("Requirement", "assembly-boundaries")]
    [MethodDataSource(nameof(ProductionAssemblies))]
    public async Task Assembly_ProductionFriendAccessIsLimitedToTestsAndProviderCredentials(string assemblyName)
    {
        // Arrange

        // Act
        var assembly = System.Reflection.Assembly.Load(assemblyName);

        // Assert
        foreach (InternalsVisibleToAttribute friend in assembly.GetCustomAttributes<InternalsVisibleToAttribute>())
        {
            await Assert.That(IsTestFriend(friend) || IsProviderCredentialFriend(assemblyName, friend)).IsTrue().Because($"{assemblyName} grants friend access to non-test assembly {friend.AssemblyName}.");
        }
    }

    /// <summary>
    /// Keeps every storage row inside the assembly that maps it, so no other assembly couples to the columns of a
    /// table. An adapter publishes operations, as the ledger of requests does, and not its rows.
    /// </summary>
    /// <param name="assemblyName">A production assembly built from the current source project inventory.</param>
    [Test]
    [Property("Requirement", "assembly-boundaries")]
    [MethodDataSource(nameof(ProductionAssemblies))]
    public async Task Assembly_PublishesNoStorageRow(string assemblyName)
    {
        // Arrange

        // Act
        string[] rows = [.. System.Reflection.Assembly.Load(assemblyName).GetExportedTypes()
            .Where(type => type.Name.EndsWith("Row", StringComparison.Ordinal))
            .Select(type => type.FullName!)];

        // Assert
        await Assert.That(rows).IsEmpty();
    }

    [Test]
    [Arguments("Epic.ContractTests", true)]
    [Arguments("Epic.Reviews.Tests", true)]
    [Arguments("Epic.Database.Migrations", false)]
    [Arguments("Epic.CompositionHost", false)]
    [Arguments("Unknown.Tests", false)]
    public async Task FriendAccess_RequiresAnActualTestProject(string assemblyName, bool isTestProject)
    {
        // Arrange

        // Act
        var actual = IsTestFriend(new InternalsVisibleToAttribute(assemblyName));

        // Assert
        await Assert.That(actual).IsEqualTo(isTestProject);
    }

    // The contracts show the secret of a credential to the projects that send it. The plain REST transport of
    // Azure DevOps shows its pipeline and its admission of an organization address to the SDK connector that is
    // built on it, and to no other production project.
    private static bool IsProviderCredentialFriend(string assembly, InternalsVisibleToAttribute friend) =>
        new AssemblyName(friend.AssemblyName).Name is { } name
        && (assembly == "Epic.Workspace.Contracts" && name is AdoSdkConnector or AdoRestConnector or "Epic.Connectors.GitHub" or HostedReaders
            || assembly == AdoRestConnector && name == AdoSdkConnector);

    private static bool IsTestFriend(InternalsVisibleToAttribute friend) =>
        new AssemblyName(friend.AssemblyName).Name is { } name && s_testAssemblies.Contains(name);

    private static HashSet<string> TestAssemblyNames()
    {
        var names = Directory.EnumerateFiles(Path.Combine(Sut, "tests"), "*.csproj", SearchOption.AllDirectories)
            .Where(IsDeclaredTestProject)
            .Select(path => Path.GetFileNameWithoutExtension(path))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        // Projects in this repository use their project file name as the assembly name.
        names.ExceptWith(SourceProjects());
        return names;
    }

    private static bool IsDeclaredTestProject(string path)
    {
        XElement[] properties = XDocument.Load(path).Root!.Elements("PropertyGroup").Elements("IsTestProject").ToArray();
        return properties is [var property]
            && property.Parent!.Attribute("Condition") is null
            && property.Attribute("Condition") is null
            && string.Equals(property.Value.Trim(), "true", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Keeps the connection to a host free of every module, so each module that is connected later uses the same one,
    /// and keeps its sign-in free of an identity library: the one package is the data protection of the Windows
    /// account, which encrypts the kept sign-in.
    /// </summary>
    [Test]
    [EpicRequirement("REQ-C13")]
    public async Task HostConnection_DependsOnNoOtherProjectAndOnOnePackage()
    {
        // Arrange

        // Act
        string[] dependencies = [.. ProjectDependencies("Epic.Infra.Hosted"), .. Dependencies("Epic.Infra.Hosted", "PackageReference")];

        // Assert
        await Assert.That(dependencies).IsEquivalentTo(["System.Security.Cryptography.ProtectedData"]);
    }

    /// <summary>
    /// Keeps the remote Index adapter on the application interfaces and the host connection, and away from local
    /// storage: nothing it can reach opens the local database.
    /// </summary>
    [Test]
    [EpicRequirement("REQ-C13")]
    public async Task RemoteIndexAdapter_ReachesNoLocalStorage()
    {
        // Arrange

        // Act
        string[] projects = [.. Reachable("Epic.Index.Data.Remote").Order(StringComparer.Ordinal)];
        string[] packages = [.. projects.Append("Epic.Index.Data.Remote").SelectMany(project => Dependencies(project, "PackageReference")).Distinct()];

        // Assert
        await Assert.That(ProjectDependencies("Epic.Index.Data.Remote")).IsEquivalentTo(["Epic.Index", "Epic.Index.Domain", "Epic.Infra.Hosted"]);
        await Assert.That(projects).DoesNotContain(project => project.Contains(".Data.Sql", StringComparison.Ordinal)
            || project is "Epic.Infra.Sqlite" or "Epic.Database.Migrations");
        await Assert.That(packages).DoesNotContain(package => package.Contains("EntityFrameworkCore", StringComparison.OrdinalIgnoreCase)
            || package.Contains("Sqlite", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Keeps the remote Designer adapter on the application interfaces and the host connection, and away from local
    /// storage: nothing it can reach opens the local database.
    /// </summary>
    [Test]
    [EpicRequirement("REQ-C13")]
    public async Task RemoteDesignerAdapter_ReachesNoLocalStorage()
    {
        // Arrange

        // Act
        string[] projects = [.. Reachable("Epic.Designer.Data.Remote").Order(StringComparer.Ordinal)];
        string[] packages = [.. projects.Append("Epic.Designer.Data.Remote").SelectMany(project => Dependencies(project, "PackageReference")).Distinct()];

        // Assert
        await Assert.That(ProjectDependencies("Epic.Designer.Data.Remote")).IsEquivalentTo(["Epic.Designer", "Epic.Infra.Hosted"]);
        await Assert.That(projects).DoesNotContain(project => project.Contains(".Data.", StringComparison.Ordinal)
            || project is "Epic.Infra.Sqlite" or "Epic.Database.Migrations");
        await Assert.That(packages).DoesNotContain(package => package.Contains("EntityFrameworkCore", StringComparison.OrdinalIgnoreCase)
            || package.Contains("Sqlite", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Keeps the Designer API on the application and its contracts: it reaches no module, no storage and no MCP SDK, so
    /// a host composes those.
    /// </summary>
    [Test]
    [EpicRequirement("REQ-C13")]
    public async Task DesignerApi_ReachesNoModuleStorageOrMcp()
    {
        // Arrange

        // Act
        string[] projects = [.. Reachable("Epic.Modules.Designer.Api").Order(StringComparer.Ordinal)];
        string[] packages = [.. projects.Append("Epic.Modules.Designer.Api").SelectMany(project => Dependencies(project, "PackageReference")).Distinct()];

        // Assert
        await Assert.That(projects).DoesNotContain(project => project.StartsWith("Epic.Modules.", StringComparison.Ordinal)
            || project.Contains(".Data.", StringComparison.Ordinal) || project is "Epic.Infra.Sqlite" or "Epic.Database.Migrations" or "Epic.Mcp");
        await Assert.That(packages).DoesNotContain(package => package.StartsWith("ModelContextProtocol", StringComparison.OrdinalIgnoreCase)
            || package.Contains("EntityFrameworkCore", StringComparison.OrdinalIgnoreCase) || package.Contains("Sqlite", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Keeps the Index application and its domain unaware of how a host is reached: they name operations, and an
    /// adapter decides whether one is a query on SQLite or a request over HTTP.
    /// </summary>
    /// <param name="assemblyName">An assembly of the Index application.</param>
    [Test]
    [EpicRequirement("REQ-C13")]
    [Arguments("Epic.Index")]
    [Arguments("Epic.Index.Domain")]
    public async Task IndexApplication_HasNoHttpDependency(string assemblyName)
    {
        // Arrange

        // Act
        string[] references = [.. System.Reflection.Assembly.Load(assemblyName).GetReferencedAssemblies().Select(reference => reference.Name!)];

        // Assert
        await Assert.That(references).DoesNotContain(reference =>
            reference is "System.Net.Http" or "Epic.Providers.Http" or "Epic.Infra.Hosted" or "Epic.Index.Data.Remote");
        await Assert.That(Reachable(assemblyName)).DoesNotContain(project => project is "Epic.Infra.Hosted" or "Epic.Index.Data.Remote");
    }

    // Every project that a project references, directly or through another project.
    private static HashSet<string> Reachable(string project)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Stack<string>(ProjectDependencies(project));
        while (pending.TryPop(out string? next))
        {
            if (seen.Add(next))
            {
                foreach (string dependency in ProjectDependencies(next))
                {
                    pending.Push(dependency);
                }
            }
        }

        return seen;
    }

    private static IEnumerable<string> SourceProjects() =>
        Directory.EnumerateFiles(Path.Combine(Sut, "src"), "*.csproj", SearchOption.AllDirectories)
            .Select(path => Path.GetFileNameWithoutExtension(path));

    private static IEnumerable<string> ProjectDependencies(string project) =>
        Dependencies(project, "ProjectReference").Select(path => Path.GetFileNameWithoutExtension(path.Replace('\\', '/')));

    private static IEnumerable<string> Dependencies(string project, string referenceKind) =>
        XDocument.Load(Path.Combine(Sut, "src", project, project + ".csproj"))
            .Descendants(referenceKind)
            .Select(reference => (string)reference.Attribute("Include")!);
}
