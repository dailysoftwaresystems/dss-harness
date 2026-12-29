/// <summary>
/// What a CLI a test starts runs before its own first line, where the test names this assembly in <c>DOTNET_STARTUP_HOOKS</c>: as it
/// ends, it writes the names of the assemblies it loaded. The runtime finds it by this name, in no namespace.
/// </summary>
internal static class StartupHook
{
    /// <summary>Names the file the names are written to, one a line.</summary>
    public const string Variable = "DSSHARNESS_TESTS_LOADED";

    /// <summary>What the runtime calls.</summary>
    public static void Initialize()
    {
        // Taken away, so no program the CLI starts writes over it.
        var file = Environment.GetEnvironmentVariable(Variable);

        Environment.SetEnvironmentVariable(Variable, null);
        Environment.SetEnvironmentVariable("DOTNET_STARTUP_HOOKS", null);

        if (file is not null)
        {
            AppDomain.CurrentDomain.ProcessExit += (_, _) => File.WriteAllLines(file, AppDomain.CurrentDomain.GetAssemblies().Select(assembly => assembly.GetName().Name!));
        }
    }
}
