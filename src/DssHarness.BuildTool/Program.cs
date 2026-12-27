using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace DssHarness.BuildTool;

/// <summary>
/// Answers what MSBuild makes of a project, question after question until its input ends: each a JSON-RPC message under a
/// length header, as a language server takes one, answered in the order asked. Its one argument is the folder of the SDK
/// whose MSBuild answers, after <see cref="Own"/> where every question is asked from the folder it was started in, as a run of its own; or it is given <see cref="Compiler"/> and a compiler's assembly, which it then runs over each command
/// line asked, as a start of that compiler would (<see cref="CompilerCalls"/>).
/// </summary>
public static class Program
{
    /// <summary>What it is told by, before the compiler's assembly, that it runs that.</summary>
    private const string Compiler = "compiler";

    /// <summary>What it is told by, before the SDK's folder, that every question is asked from the folder it was started in.</summary>
    private const string Own = "own";

    /// <summary>Runs until the input ends.</summary>
    /// <param name="args">The SDK's folder; or <see cref="Compiler"/> and the compiler's assembly.</param>
    public static int Main(string[] args)
    {
        if (args is [Compiler, var compiler])
        {
            // The runtime was told of no assembly beside this one: what this program needs of its own folder is found for its own
            // assemblies alone, so a generator is never handed one.
            var own = Path.GetDirectoryName(typeof(Program).Assembly.Location)!;
            AppDomain.CurrentDomain.AssemblyResolve += (_, asked)
                => asked.RequestingAssembly is { IsDynamic: false, Location: { Length: > 0 } by } && Path.GetDirectoryName(by) == own
                    && Path.Combine(own, new AssemblyName(asked.Name).Name + ".dll") is var file && File.Exists(file) ? Assembly.LoadFrom(file) : null;
            Compile(compiler);
            return 0;
        }

        var alone = args is [Own, _];

        if ((alone ? args[1..] : args) is not [var sdk])
        {
            Console.Error.WriteLine("error: it takes one argument: the folder of the SDK whose MSBuild answers, after 'own' where each question is asked from the folder it was started in");
            return 2;
        }

        // Before any type of MSBuild's is met: each assembly it names, and each of the SDK's a task names, is the SDK's own.
        AppDomain.CurrentDomain.AssemblyResolve += (_, asked)
            => Path.Combine(sdk, new AssemblyName(asked.Name).Name + ".dll") is var file && File.Exists(file) ? Assembly.LoadFrom(file) : null;

        Speak();
        Build(sdk, alone);
        return 0;
    }

    /// <summary>Answers what MSBuild makes of projects. Apart, so nothing it names is looked for before <see cref="Main"/> said where.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Build(string sdk, bool alone)
    {
        var (input, output) = OwnStreams.Take();
        new Conversation(new MSBuildCalls(sdk, alone).Answer, input, output).Run();
    }

    /// <summary>Runs the compiler over each command line asked. Apart as <see cref="Build"/> is.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Compile(string compiler)
    {
        var (input, output) = OwnStreams.Take();
        new Conversation(new CompilerCalls(compiler).Answer, input, output).Run();
    }

    /// <summary>
    /// Takes the language the machine asks of .NET's commands, as <c>dotnet</c> does before it starts MSBuild: the one <c>DOTNET_CLI_UI_LANGUAGE</c> names, else <c>VSLANG</c> numbers, spoken here and handed on in each of
    /// the three variables that is not set. MSBuild takes the last, <c>PreferredUILang</c>, for the property a project's compiler is told the language of its words by.
    /// </summary>
    private static void Speak()
    {
        const string Named = "DOTNET_CLI_UI_LANGUAGE", Numbered = "VSLANG", Preferred = "PreferredUILang";

        if (Language() is not { } language)
        {
            return;
        }

        CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.CurrentUICulture = language;

        foreach (var (name, value) in new[] { (Named, language.Name), (Numbered, language.LCID.ToString(CultureInfo.InvariantCulture)), (Preferred, language.Name) })
        {
            if (Environment.GetEnvironmentVariable(name) is null)
            {
                Environment.SetEnvironmentVariable(name, value);
            }
        }

        static CultureInfo? Language()
        {
            try
            {
                if (Environment.GetEnvironmentVariable(Named) is { } named)
                {
                    return new CultureInfo(named);
                }
            }
            catch (CultureNotFoundException)
            {
                // No language: the number is asked, as dotnet asks it.
            }

            try
            {
                return int.TryParse(Environment.GetEnvironmentVariable(Numbered), out var number) ? new CultureInfo(number) : null;
            }
            catch (Exception ex) when (ex is ArgumentOutOfRangeException or CultureNotFoundException)
            {
                return null;
            }
        }
    }
}
