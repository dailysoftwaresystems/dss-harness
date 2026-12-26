using System.Reflection;
using DssHarness.Core.Codebase.Languages;
using DssHarness.Core.Hosts;
using DssHarness.Core.Processes;
using DssHarness.Core.Projects;
using NSubstitute;
using Xunit.Sdk;
using Xunit.v3;

namespace DssHarness.Tests;

/// <summary>
/// A repository whose build runs the oldest SDK C# is bound with (<see cref="CSharpCompilers.OldestSdk"/>) has it bound by that SDK's compiler as any other's: the oldest of it this machine holds loads as
/// the tool loads one and lacks nothing the part names, and the rows of the binder hold through it, run by this suite's own code loaded beside it. A row here for each class of them.
/// </summary>
public sealed class OldestCompilerTests
{
    /// <summary>The oldest SDK of that release this machine holds; the row is skipped where it holds none.</summary>
    private static async Task<DotnetSdk> SdkAsync()
    {
        var machine = new HarnessFactory().ProcessRunner;
        Assert.SkipUnless(machine.Locate(CSharpProjects.Dotnet).Present, "The build tool is not on this machine.");
        var listed = await machine.RunAsync(new ProcessRequest { FileName = CSharpProjects.Dotnet, Arguments = ["--list-sdks"] }, TestContext.Current.CancellationToken);
        var oldest = HostProbes.ReadSdks(listed.StandardOutput).Where(sdk => sdk.Major == CSharpCompilers.OldestSdk).MinBy(sdk => Version.Parse(sdk.Version.Split('-')[0]));
        Assert.SkipWhen(oldest is null, $"This machine holds no SDK of .NET {CSharpCompilers.OldestSdk}.");
        return new DotnetSdk(oldest!.Version, Path.Combine(oldest.Location, oldest.Version));
    }

    /// <summary>The compiler loads as an SDK's does and binds: the part names nothing it lacks.</summary>
    [Fact]
    public async Task TheCompiler_LacksNothingThePartNames()
        => Assert.Null(new CSharpCompilers(Substitute.For<IProcessRunner>(), CSharpTrees.Files, TestHost.System).Of(await SdkAsync()).Unbound);

    /// <summary>The rows of <see cref="CSharpResolverTests"/> hold through the compiler.</summary>
    [Theory]
    [MemberData(nameof(RowsOf), typeof(CSharpResolverTests))]
    public Task Resolver_HoldsThroughIt(string row) => HoldsAsync(typeof(CSharpResolverTests), row);

    /// <summary>The rows of <see cref="CSharpBoundClosureTests"/> hold through the compiler.</summary>
    [Theory]
    [MemberData(nameof(RowsOf), typeof(CSharpBoundClosureTests))]
    public Task BoundClosure_HoldsThroughIt(string row) => HoldsAsync(typeof(CSharpBoundClosureTests), row);

    /// <summary>The rows of <see cref="CSharpGeneratedWalkTests"/> hold through the compiler.</summary>
    [Theory]
    [MemberData(nameof(RowsOf), typeof(CSharpGeneratedWalkTests))]
    public Task GeneratedWalk_HoldsThroughIt(string row) => HoldsAsync(typeof(CSharpGeneratedWalkTests), row);

    /// <summary>The rows of <see cref="CSharpMarksTests"/> hold through the compiler.</summary>
    [Theory]
    [MemberData(nameof(RowsOf), typeof(CSharpMarksTests))]
    public Task Marks_HoldsThroughIt(string row) => HoldsAsync(typeof(CSharpMarksTests), row);

    /// <summary>The rows of <see cref="CSharpExtractorTests"/> hold through the compiler.</summary>
    [Theory]
    [MemberData(nameof(RowsOf), typeof(CSharpExtractorTests))]
    public Task Extractor_HoldsThroughIt(string row) => HoldsAsync(typeof(CSharpExtractorTests), row);

    /// <summary>The rows of <see cref="CSharpFindersTests"/> hold through the compiler.</summary>
    [Theory]
    [MemberData(nameof(RowsOf), typeof(CSharpFindersTests))]
    public Task Finders_HoldsThroughIt(string row) => HoldsAsync(typeof(CSharpFindersTests), row);

    /// <summary>The rows of <see cref="CSharpOwnCodeTests"/> hold through the compiler.</summary>
    [Theory]
    [MemberData(nameof(RowsOf), typeof(CSharpOwnCodeTests))]
    public Task OwnCode_HoldsThroughIt(string row) => HoldsAsync(typeof(CSharpOwnCodeTests), row);

    /// <summary>The rows of <see cref="CSharpNamedTests"/> hold through the compiler.</summary>
    [Theory]
    [MemberData(nameof(RowsOf), typeof(CSharpNamedTests))]
    public Task Named_HoldsThroughIt(string row) => HoldsAsync(typeof(CSharpNamedTests), row);

    /// <summary>The rows of <see cref="CSharpRazorTests"/> hold through the compiler.</summary>
    [Theory]
    [MemberData(nameof(RowsOf), typeof(CSharpRazorTests))]
    public Task Razor_HoldsThroughIt(string row) => HoldsAsync(typeof(CSharpRazorTests), row);

    /// <summary>The rows that ask nothing of the compiler beside them: one each SDK of the machine binds by its own, and those that count the binder's work, which is the same through any.</summary>
    private static readonly IReadOnlySet<string> Elsewhere = new HashSet<string>(StringComparer.Ordinal)
    {
        nameof(CSharpRazorTests.TheNewestSdk10OfTheMachine_BindsTheRowsFiles_AsTheDoublesDoes),
        nameof(CSharpRazorTests.TheNewestSdk11OfTheMachine_BindsTheRowsFiles_AsTheDoublesDoes),
        nameof(CSharpRazorTests.BindingAPage_IsLinearInWhatItWrites),
        nameof(CSharpBoundClosureTests.ManyReferencesIntoManyGeneratedMembers_AreBoundInWorkLinearInThem),
        nameof(CSharpGeneratedWalkTests.ManyProjectsWhoseTypesBuildOnAGeneratedType_AreBoundAndStoredInWhatIsLinearInThem),
        nameof(CSharpGeneratedWalkTests.WhatIsStoredOfGeneratedMembers_GrowsWithWhatTheirCodeNames),
        nameof(CSharpExtractorTests.AChainOfAHundredThousandNames_IsReadWhole),
        nameof(CSharpExtractorTests.TheParser_EntersTheToolWithItsEnglishResourcesAlone),
        nameof(CSharpNamedTests.WhatABodyNames_IsToldAsABuildsOwnCompilerTellsIt_ByEachSdksCompiler),
    };

    /// <summary>The name of each row of <paramref name="type"/>, a class of the suite's, that asks something of the compiler.</summary>
    public static TheoryData<string> RowsOf(Type type)
        => [.. type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly).Where(method => method.GetCustomAttributes().OfType<IFactAttribute>().Any() && !Elsewhere.Contains(method.Name)).Select(method => method.Name)];

    private static async Task HoldsAsync(Type of, string row)
    {
        var sdk = await SdkAsync();
        var type = BesideCompiler.Of(CSharpCompilers.CompilerBelow(Path.Combine(sdk.Folder, CSharpCompilers.Targets)), of);
        var method = type.GetMethod(row)!;
        await using var held = new DisposalTracker();
        var failed = new List<string>();
        var ran = 0;

        var all = await GivenAsync(method, held);
        Assert.True(all.Count > 0, "the row is given nothing, so it would hold through nothing");

        foreach (var given in all)
        {
            var instance = Activator.CreateInstance(type);
            ran++;

            try
            {
                if (method.Invoke(instance, BindingFlags.DoNotWrapExceptions, null, given, null) is Task running)
                {
                    await running;
                }
            }
            catch (Exception ex) when (!ex.Message.StartsWith(DynamicSkipToken.Value, StringComparison.Ordinal))
            {
                failed.Add($"({string.Join(", ", given.Select(one => one?.ToString()))}): {ex.Message}\n{ex.StackTrace}");
            }
            catch (Exception)
            {
                // The row itself says it cannot run on this machine, or through this compiler.
                ran--;
            }
            finally
            {
                (instance as IDisposable)?.Dispose();
            }
        }

        Assert.SkipUnless(ran > 0, $"No run of the row can be asked through SDK {sdk.Version}'s compiler on this machine: each says so itself.");

        Assert.True(failed.Count == 0, string.Join("\n\n", failed));
    }

    /// <summary>What each run of <paramref name="method"/> is given: nothing, once, of a row of one.</summary>
    private static async Task<List<object?[]>> GivenAsync(MethodInfo method, DisposalTracker held)
    {
        var given = new List<object?[]>();
        var sources = method.GetCustomAttributes().OfType<IDataAttribute>().ToList();

        foreach (var source in sources)
        {
            // The runner says it of its own rows: with no type, a member's data is none, and the row would hold through nothing.
            if (source is MemberDataAttributeBase { MemberType: null } member)
            {
                member.MemberType = method.DeclaringType;
            }

            foreach (var row in await source.GetData(method, held))
            {
                given.Add(Taken(method.GetParameters(), row.GetData()));
            }
        }

        return sources.Count == 0 ? [[]] : given;
    }

    /// <summary><paramref name="values"/> as <paramref name="parameters"/> take them: each one left out by its default, and those past the last one's place in its array where it is a <c>params</c>.</summary>
    private static object?[] Taken(ParameterInfo[] parameters, object?[] values)
    {
        if (parameters is [.., var last] && last.IsDefined(typeof(ParamArrayAttribute)) && !(values.Length == parameters.Length && values[^1]?.GetType() == last.ParameterType))
        {
            var rest = values.Skip(parameters.Length - 1).ToArray();
            var many = Array.CreateInstance(last.ParameterType.GetElementType()!, rest.Length);
            rest.CopyTo(many, 0);
            values = [.. values.Take(parameters.Length - 1), many];
        }

        return [.. parameters.Select((parameter, at) => at < values.Length ? values[at] : parameter.DefaultValue)];
    }
}
