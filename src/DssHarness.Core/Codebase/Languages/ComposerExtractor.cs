namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// A Composer package's <c>composer.json</c>: one <c>project</c> node over the whole file, named by the package's
/// <c>name</c> - its header the line that names it, its summary the first sentence of its <c>description</c> - with a
/// <c>projectReference</c> to each package it requires, by that package's name, which links where the repository holds a
/// package of that name - a <c>path</c> repository's - and a name with no <c>/</c>, PHP's platform's (<c>php</c>,
/// <c>ext-*</c>, <c>lib-*</c>, <c>composer-plugin-api</c>), none.
/// PHP names a class by its namespace, which the linker finds by scope, so the file declares no address root. What the
/// package is built and tested with are its imports (<see cref="ProjectFiles"/>): what Composer, PHP, PHPUnit and Pest
/// look for, what its scripts give them, and the files its autoload loads before any other code runs. The code its
/// autoload finds outside its directory is what it takes in. Where the file is no JSON object, the line it stops at is
/// marked dynamic.
/// </summary>
public sealed class ComposerExtractor : ICodeGraphExtractor
{
    /// <summary>The sections that name a package's dependencies.</summary>
    private static readonly string[] Sections = ["require", "require-dev"];

    /// <summary>The sections that say how a package's classes are loaded.</summary>
    private static readonly string[] Autoloads = ["autoload", "autoload-dev"];

    /// <summary>What of them says where classes are found.</summary>
    private static readonly string[] Classes = ["psr-4", "psr-0", "classmap"];

    /// <summary>
    /// The tools packages are built and tested with, each by its documentation: Composer, PHP and the frameworks'
    /// environments, and the runners whose tests the graph reads (<see cref="CodeTestFrameworks"/>), whose configuration
    /// may run the tests of the packages below its own directory. Pest's <c>tests/Helpers.php</c> is none of what is
    /// looked for: its functions are found by their names.
    /// </summary>
    private static readonly PackageTools Tools = new(
        ["composer.lock", ".php-version", ".env", ".env.test", ".env.testing"],
        [.. XmlExtractor.PhpUnitConfigurations, "tests/Pest.php", "tests/Datasets.php", "tests/Expectations.php"],
        new HashSet<string>(StringComparer.Ordinal) { "php", "phpunit", "simple-phpunit", "pest", "paratest" },
        new HashSet<string>(StringComparer.Ordinal));

    /// <inheritdoc/>
    public string Language => "composer";

    /// <inheritdoc/>
    public int Version => 6;

    /// <inheritdoc/>
    public CodeGraphClaims Claims { get; } = new([new("composer.json")], []);

    /// <inheritdoc/>
    public bool Outlines => true;

    /// <inheritdoc/>
    public CodeGraphExtractorHelp Help { get; } = new(
        "Composer packages (composer.json): a project node for each, named by its name, its summary from its description, and a projectReference to each package it requires that the repository holds - a path repository's. What a package is built and tested with it imports: composer.lock, .php-version and the environment files (.env, .env.test, .env.testing) beside it; PHPUnit's phpunit.xml, phpunit.dist.xml and phpunit.xml.dist, and Pest's tests/Pest.php, tests/Datasets.php and tests/Expectations.php, in its directory and each above it; the files its autoload and autoload-dev load before any other code; and the file a script gives PHP, PHPUnit, Pest or ParaTest by an option (--configuration, --bootstrap and the like). What its psr-4, psr-0 and classmap find outside its directory it takes in",
        [
            ("registry-packages", "a package from Packagist, from git or from an archive: no project of the repository, unless one of the repository's packages has its name"),
            ("autoload", "which class the autoload's psr-4, psr-0 and classmap find where: a class is found by its namespace, whichever directory holds it"),
            ("other-configurations", "a configuration under a name no tool looks for, unless a script's option names it as a path with no space; what a configuration names in turn, unless its own language links it as the XML reader does phpunit.xml's bootstrap; the files of Pest's tests/Datasets and tests/Expectations directories; and what only checks, formats or measures code, such as PHPStan's and PHP CS Fixer's configurations"),
            ("package-contents", "what bin, extra and archive name: the package's own programs, what each Composer plugin reads, and what its archive leaves out, none of which it is built or tested with or takes in"),
            ("other-links", "what repositories, replace, provide, conflict and suggest name: not read as references"),
            JsonOutline.Unread,
        ]);

    /// <inheritdoc/>
    public IEnumerable<CodeToken>? TokensOf(CodeFileInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        return CodeTokens.Json(input.Text);
    }

    /// <inheritdoc/>
    public FileExtract Extract(CodeFileInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        // vendor/package; php, ext-json, lib-curl and composer-plugin-api are the platform's, no package's.
        return PackageManifest.Read(Language, input, Sections, name => name.Contains('/', StringComparison.Ordinal), Tools, Says);
    }

    /// <summary>Gathers what the autoload of the file <paramref name="root"/> says of other files into <paramref name="files"/>: those it loads first, and where outside the package it finds classes.</summary>
    private static void Says(JsonOutlineValue root, ProjectFiles files)
    {
        foreach (var autoload in Autoloads.Select(name => root[name]).OfType<JsonOutlineValue>())
        {
            foreach (var file in PackageManifest.Strings(autoload["files"]))
            {
                files.Import([file.Text!], file.Line);
            }

            foreach (var place in Classes.SelectMany(name => PackageManifest.Strings(autoload[name])))
            {
                files.TakeOutside(ProjectFiles.WithContents(PathText.Glob(CodeGraphIds.Slashed(place.Text!))), place.Line);
            }
        }
    }
}
