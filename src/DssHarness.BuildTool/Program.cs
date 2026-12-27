using System.Globalization;
using System.Reflection;

namespace DssHarness.BuildTool;

/// <summary>
/// Answers what MSBuild makes of a project, question after question until its input ends: each a JSON-RPC message under a
/// length header, as a language server takes one, answered in the order asked. Its one argument is the folder of the SDK
/// whose MSBuild answers.
/// </summary>
public static class Program
{
    /// <summary>Runs until the input ends.</summary>
    /// <param name="args">The SDK's folder.</param>
    public static int Main(string[] args)
    {
        if (args is not [var sdk])
        {
            Console.Error.WriteLine("error: it takes one argument: the folder of the SDK whose MSBuild answers");
            return 2;
        }

        // Before any type of MSBuild's is met: each assembly it names, and each of the SDK's a task names, is the SDK's own.
        AppDomain.CurrentDomain.AssemblyResolve += (_, asked)
            => Path.Combine(sdk, new AssemblyName(asked.Name).Name + ".dll") is var file && File.Exists(file) ? Assembly.LoadFrom(file) : null;

        Speak();

        var (input, output) = OwnStreams.Take();
        new Conversation(sdk, input, output).Run();
        return 0;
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
