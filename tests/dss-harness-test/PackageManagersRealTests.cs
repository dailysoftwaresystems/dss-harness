using System.Formats.Tar;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using DssHarness.Core.Agents.Policy;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Processes;

namespace DssHarness.Tests;

/// <summary>
/// What the tool says keeps a package manager from the scripts of the packages it installs, held against the npm and the
/// composer this machine has, for each place a package comes from: skipped where it has none. Nothing is asked of the
/// network - the registry is the test's own - and nothing of the user's is read or written.
/// </summary>
public sealed class PackageManagersRealTests
{
    private static readonly IFileSystem Files = new HarnessFactory().FileSystem;

    /// <summary>What the tool sets where no file of the tree names npm's cache.</summary>
    private static readonly IReadOnlyDictionary<string, string> HooksOff = AgentProgramStarts.HooksOff;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// This machine's npm, started as the tool starts it, runs no script of a package of a registry, a git repository, a
    /// directory, a tarball or a workspace, nor of the project, nor the program an <c>.npmrc</c> of the project's or of the
    /// package's names as git; without what the tool sets, it runs some. An npm whose version the tool refuses is not asked.
    /// </summary>
    [Theory]
    [InlineData("registry")]
    [InlineData("git")]
    [InlineData("directory")]
    [InlineData("tarball")]
    [InlineData("workspace")]
    public async Task Npm_RunsNoScriptOfAPackage(string source)
    {
        var cli = NpmCli();
        Assert.SkipWhen(cli is null, "This machine has no npm of npm's own package on its PATH.");
        var version = AgentProgramRule.NpmVersion(cli, Files)!;
        var hooks = AgentProgramStarts.HooksOf("npm", ["npm", "install"], called: true, () => version)!;
        Assert.SkipWhen(hooks.Unheld is not null, $"The tool refuses it: {hooks.Unheld}.");

        var kept = await InstallAsync(cli!, source, HooksOff);
        Assert.Equal(string.Empty, kept.Ran);

        // npm 12 asks leave of its own for a script and for a package of a git repository.
        if (version.StartsWith("11.", StringComparison.Ordinal))
        {
            Assert.True(kept.Installed, kept.Said);
            Assert.NotEqual(string.Empty, (await InstallAsync(cli!, source, new Dictionary<string, string>())).Ran);
        }
    }

    /// <summary>
    /// This machine's npm, by what the tool sets, keeps its cache and its logs and puts a package it packs where npm does by itself, and works in no workspace, whatever a project's <c>.npmrc</c> says; without it, each goes where the file says.
    /// </summary>
    [Fact]
    public async Task Npm_WritesWhereItDoesByItself_WhateverAProjectsFileSays()
    {
        var (cli, node) = (NpmCli(), OnPath("node"));
        Assert.SkipWhen(cli is null || node is null, "This machine has no npm of npm's own package on its PATH.");
        using var temp = new TempDirectory();
        var outside = temp.Combine("out").Replace('\\', '/');
        temp.WriteFile("p/package.json", """{ "name": "p", "version": "1.0.0" }""");
        temp.WriteFile("p/.npmrc", $"cache={outside}/cache\nlogs-dir={outside}/logs\npack-destination={outside}\n");
        var home = Directory.CreateDirectory(temp.Combine("home")).FullName;

        async Task<string> Asked(string name, bool kept)
        {
            var environment = new Dictionary<string, string?> { ["HOME"] = home, ["USERPROFILE"] = home, ["LOCALAPPDATA"] = home, ["npm_config_update_notifier"] = "false", ["npm_config_cache"] = null };

            foreach (var (key, value) in kept ? AgentProgramStarts.HooksOffHere : new Dictionary<string, string>())
            {
                environment[key] = value;
            }

            var ran = await RealIsolation.Runner().RunAsync(new ProcessRequest { FileName = node!, Arguments = [cli!, "config", "get", name], WorkingDirectory = temp.Combine("p"), Environment = environment }, Token);

            return ran.Succeeded ? ran.StandardOutput.Trim().Replace('\\', '/') : ran.StandardError;
        }

        var cache = home.Replace('\\', '/') + (OperatingSystem.IsWindows() ? "/npm-cache" : "/.npm");
        Assert.Equal(
            ($"{outside}/cache", $"{outside}/logs", outside),
            (await Asked("cache", kept: false), await Asked("logs-dir", kept: false), await Asked("pack-destination", kept: false)));

        // Asked for every workspace, this verb of npm's refuses.
        await File.AppendAllTextAsync(temp.Combine("p/.npmrc"), "workspaces=true\n", Token);
        Assert.Contains("ENOWORKSPACES", await Asked("cache", kept: false), StringComparison.Ordinal);
        Directory.Delete(temp.Combine("out"), recursive: true);
        Assert.Equal((cache, $"{cache}/_logs", ".", "null"), (await Asked("cache", kept: true), await Asked("logs-dir", kept: true), await Asked("pack-destination", kept: true), await Asked("workspaces", kept: true)));
        Assert.False(Directory.Exists(temp.Combine("out")));
    }

    /// <summary>
    /// This machine's npm works above a folder with no <c>package.json</c> where one above has one, and above one that is a workspace of a folder above, whatever its environment names. In the second it stays by the word this tool gives it; the first it leaves all the same,
    /// so an npm started there is refused; and where it has a <c>package.json</c> of its own it works there, which on Windows is not its global folder, as the one <c>--prefix</c> names is.
    /// </summary>
    [Fact]
    public async Task Npm_WorksInTheFolderItStartsIn_WhereItHasAPackage()
    {
        var (cli, node) = (NpmCli(), OnPath("node"));
        Assert.SkipWhen(cli is null || node is null, "This machine has no npm of npm's own package on its PATH.");
        using var temp = new TempDirectory();
        temp.WriteFile("package.json", """{ "name": "above", "workspaces": ["held"] }""");
        temp.WriteFile("held/package.json", """{ "name": "held", "version": "1.0.0" }""");
        Directory.CreateDirectory(temp.Combine("bare"));

        async Task<string> Worked(string folder, params string[] words)
        {
            var ran = await RealIsolation.Runner().RunAsync(
                new ProcessRequest { FileName = node!, Arguments = [cli!, .. words, "prefix"], WorkingDirectory = temp.Combine(folder), Environment = new Dictionary<string, string?> { ["npm_config_prefix"] = temp.Combine(folder), ["npm_config_update_notifier"] = "false" } }, Token);
            Assert.True(ran.Succeeded, ran.StandardError);

            return Files.ResolveLinks(ran.StandardOutput.Trim());
        }

        foreach (var folder in new[] { "bare", "held" })
        {
            Assert.Equal(Files.ResolveLinks(temp.Path), await Worked(folder));
        }

        Assert.Equal(Files.ResolveLinks(temp.Path), await Worked("bare", AgentProgramStarts.NpmApart));
        Assert.Equal(Files.ResolveLinks(temp.Combine("held")), await Worked("held", AgentProgramStarts.NpmApart));
        temp.WriteFile("bare/package.json", "{}");
        Assert.Equal(Files.ResolveLinks(temp.Combine("bare")), await Worked("bare"));
    }

    /// <summary>
    /// This machine's uv, started as the tool starts it, runs what is there and builds no package first - of the project's, nor of a script that
    /// names its packages in its first lines; without what the tool sets, it does. Nothing is fetched: the package lies beside.
    /// </summary>
    [Fact]
    public async Task UvsRun_BuildsNoPackage()
    {
        var uv = OnPath("uv");
        Assert.SkipWhen(uv is null, "This machine has no uv on its PATH.");
        await PythonTools.RunsAsync("a run of uv's");
        using var temp = new TempDirectory();
        var marks = Directory.CreateDirectory(temp.Combine("ran")).FullName.Replace('\\', '/');
        temp.WriteFile("far/pyproject.toml", "[build-system]\nrequires = []\nbuild-backend = \"b\"\nbackend-path = [\".\"]\n[project]\nname = \"far\"\nversion = \"1.0\"\n");
        temp.WriteFile("far/b.py", $"open('{marks}/built', 'a').close()\ndef build_wheel(d, c=None, m=None):\n    raise SystemExit(1)\nbuild_editable = build_wheel\n");
        temp.WriteFile("p/pyproject.toml", "[project]\nname = \"p\"\nversion = \"1.0\"\nrequires-python = \">=3.8\"\ndependencies = [\"far\"]\n[tool.uv]\npackage = false\noffline = false\n[tool.uv.sources]\nfar = { path = \"../far\" }\n");
        temp.WriteFile("p/a.py", $"# /// script\n# dependencies = [\"far @ {new Uri(temp.Combine("far")).AbsoluteUri}\"]\n# ///\nprint(1)\n");

        async Task<(int Exit, string Ran)> Run(bool kept, params string[] words)
        {
            var environment = new Dictionary<string, string?> { ["UV_CACHE_DIR"] = temp.Combine("cache"), ["UV_OFFLINE"] = "1", ["UV_PYTHON_DOWNLOADS"] = "never" };

            foreach (var (name, value) in kept ? AgentProgramStarts.UvOff : new Dictionary<string, string>())
            {
                environment[name] = value;
            }

            var result = await RealIsolation.Runner().RunAsync(new ProcessRequest { FileName = uv!, Arguments = ["run", .. words], WorkingDirectory = temp.Combine("p"), Environment = environment }, Token);

            return (result.ExitCode, Ran(temp.Combine("ran")));
        }

        Assert.Equal((0, string.Empty), await Run(kept: true, "python", "-c", "print(1)"));
        Assert.Equal(string.Empty, (await Run(kept: true, "a.py")).Ran);
        Assert.Equal("built", (await Run(kept: false, "a.py")).Ran);
    }

    /// <summary>
    /// This machine's bun, given the word the tool gives it, asks no registry for a package a script imports, though the project's settings and the
    /// call have it do so, and runs one that needs none; without the word it asks.
    /// </summary>
    [Fact]
    public async Task Bun_FetchesNothingAScriptImports()
    {
        var bun = OnPath("bun");
        Assert.SkipWhen(bun is null || BatchFiles.Is(bun), "This machine has no bun the tool starts.");
        using var temp = new TempDirectory();
        temp.WriteFile("p/bunfig.toml", "[install]\nauto = \"force\"\n");
        temp.WriteFile("p/needs.ts", "import far from 'far';\nconsole.log('ran', far);\n");
        temp.WriteFile("p/plain.ts", "console.log('ran');\n");
        IReadOnlyList<string> given = AgentProgramStarts.HooksOf("bun", ["bun", "needs.ts"], called: true, () => null)!.Given!;

        Task<(int Exit, string Said, int Asked)> Run(params string[] words)
            => AskedAsync(bun!, words, temp.Combine("p"), address => new() { ["BUN_CONFIG_REGISTRY"] = address, ["NPM_CONFIG_REGISTRY"] = address, ["BUN_INSTALL_CACHE_DIR"] = temp.Combine("cache") });

        var kept = await Run([.. given, "--install=force", "needs.ts"]);
        Assert.True(kept.Exit != 0 && kept.Asked == 0, kept.Said);
        var plain = await Run([.. given, "plain.ts"]);
        Assert.True(plain is { Exit: 0, Asked: 0 } && plain.Said.StartsWith("ran", StringComparison.Ordinal), plain.Said);
        Assert.NotEqual(0, (await Run("needs.ts")).Asked);
    }

    /// <summary>
    /// This machine's deno, given the word the tool gives it, asks no registry for a package a script imports and no address for a module, though the call has it
    /// load them anew, and runs one that needs none; without the word it asks.
    /// </summary>
    [Theory]
    [InlineData("npm:far")]
    [InlineData("jsr:@far/far")]
    [InlineData("REGISTRYfar.ts")]
    public async Task Deno_FetchesNothingAScriptImports(string source)
    {
        var deno = OnPath("deno");
        Assert.SkipWhen(deno is null || BatchFiles.Is(deno), "This machine has no deno the tool starts.");
        using var temp = new TempDirectory();
        temp.WriteFile("p/plain.ts", "console.log('ran');\n");
        IReadOnlyList<string> given = AgentProgramStarts.HooksOf("deno", ["deno", "run", "needs.ts"], called: true, () => null)!.Given!;

        Task<(int Exit, string Said, int Asked)> Run(params string[] words)
            => AskedAsync(
                deno!,
                ["run", .. words],
                temp.Combine("p"),
                address =>
                {
                    temp.WriteFile("p/needs.ts", $"import '{source.Replace("REGISTRY", address, StringComparison.Ordinal)}';\nconsole.log('ran');\n");

                    return new() { ["NPM_CONFIG_REGISTRY"] = address, ["JSR_URL"] = address, ["DENO_DIR"] = temp.Combine("cache"), ["DENO_NO_UPDATE_CHECK"] = "1" };
                });

        var kept = await Run([.. given, "--allow-import", "--reload", "needs.ts"]);
        Assert.True(kept.Exit != 0 && kept.Asked == 0, kept.Said);
        var plain = await Run([.. given, "plain.ts"]);
        Assert.True(plain is { Exit: 0, Asked: 0 } && plain.Said.StartsWith("ran", StringComparison.Ordinal), plain.Said);
        Assert.NotEqual(0, (await Run("--allow-import", "needs.ts")).Asked);
    }

    /// <summary>What <paramref name="program"/> came to, and how often it asked the test's own registry, which holds nothing.</summary>
    private static async Task<(int Exit, string Said, int Asked)> AskedAsync(string program, IReadOnlyList<string> words, string directory, Func<string, Dictionary<string, string?>> environment)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var asked = 0;

        var refusing = AnswerEachAsync(
            listener,
            _ =>
            {
                Interlocked.Increment(ref asked);
                return "HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"u8.ToArray();
            },
            stop.Token);
        var result = await RealIsolation.Runner().RunAsync(
            new ProcessRequest { FileName = program, Arguments = [.. words], WorkingDirectory = directory, Environment = environment($"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/") }, Token);
        await stop.CancelAsync();
        await refusing;

        return (result.ExitCode, result.StandardOutput + result.StandardError, asked);
    }

    /// <summary>
    /// This machine's composer, given the words the tool gives it, runs no script of the project's or of a package's and loads
    /// no package as a plugin, as it installs it and once it is there; without them it does both.
    /// </summary>
    [Fact]
    public async Task Composer_RunsNoScript_AndLoadsNoPlugin()
    {
        var composer = OnPath("composer");
        Assert.SkipWhen(OperatingSystem.IsWindows() || composer is null, "This machine has no composer the tool starts.");
        using var temp = new TempDirectory();
        var ran = Directory.CreateDirectory(temp.Combine("ran")).FullName;
        string Hooks(string of) => string.Join(',', new[] { "init", "pre-command-run", "post-install-cmd", "post-update-cmd", "post-autoload-dump", "post-package-install" }.Select(at => $"\"{at}\":\"echo x > '{ran}/{of}-{at}'\""));
        temp.WriteFile("plug/composer.json", $$$"""{"name":"a/plug","version":"1.0.0","type":"composer-plugin","require":{"composer-plugin-api":"^2.0"},"autoload":{"psr-4":{"Plug\\":"src"}},"extra":{"class":"Plug\\It"},"scripts":{{{{Hooks("package")}}}} }""");
        temp.WriteFile(
            "plug/src/It.php",
            $$"""
            <?php
            namespace Plug;
            class It implements \Composer\Plugin\PluginInterface
            {
                public function activate(\Composer\Composer $composer, \Composer\IO\IOInterface $io) { file_put_contents('{{ran}}/plugin', 'x'); }
                public function deactivate(\Composer\Composer $composer, \Composer\IO\IOInterface $io) {}
                public function uninstall(\Composer\Composer $composer, \Composer\IO\IOInterface $io) {}
            }
            """);
        temp.WriteFile("p/composer.json", $$$"""{"name":"a/p","version":"1.0.0","require":{"a/plug":"*"},"repositories":[{"packagist.org":false},{"type":"path","url":"../plug","options":{"symlink":false}}],"config":{"allow-plugins":{"a/plug":true}},"scripts":{{{{Hooks("own")}}}} }""");
        var version = AgentProgramRule.ComposerVersion(composer, Files);
        var hooks = AgentProgramStarts.HooksOf("composer", ["composer", "update"], called: true, () => version)!;
        Assert.SkipWhen(hooks.Unheld is not null, $"The tool refuses it: {hooks.Unheld}.");
        var given = hooks.Given!;

        async Task<string> Run(string verb, bool kept)
        {
            var result = await RealIsolation.Runner().RunAsync(
                new ProcessRequest
                {
                    FileName = composer!,
                    Arguments = [verb, .. kept ? given : [], "--no-interaction"],
                    WorkingDirectory = temp.Combine("p"),
                    Environment = new Dictionary<string, string?>
                    {
                        ["COMPOSER_HOME"] = temp.Combine("home"), ["COMPOSER_CACHE_DIR"] = temp.Combine("cache"), ["COMPOSER_DISABLE_NETWORK"] = "1", ["COMPOSER_ALLOW_SUPERUSER"] = "1",
                    },
                },
                Token);
            Assert.True(result.ExitCode == 0, result.StandardOutput + result.StandardError);

            return Ran(ran);
        }

        foreach (var verb in new[] { "update", "install", "show", "dump-autoload" })
        {
            Assert.Equal(string.Empty, await Run(verb, kept: true));
        }

        Assert.True(Directory.Exists(temp.Combine("p", "vendor", "a", "plug")));
        var free = await Run("update", kept: false);
        Assert.Contains("plugin", free, StringComparison.Ordinal);
        Assert.Contains("own-post-update-cmd", free, StringComparison.Ordinal);
    }

    /// <summary>A project whose one package comes from <paramref name="source"/>, installed by npm: which scripts ran, whether the package is there, and what npm said.</summary>
    private static async Task<(string Ran, bool Installed, string Said)> InstallAsync(string cli, string source, IReadOnlyDictionary<string, string> setting)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var ran = Directory.CreateDirectory(temp.Combine("ran")).FullName;
        var marks = ran.Replace('\\', '/');
        string Package(string name, string more = "") => new JsonObject
        {
            ["name"] = name, ["version"] = "1.0.0",
            ["scripts"] = new JsonObject(new[] { "preinstall", "install", "postinstall", "prepublish", "prepare", "prepack", "postpack", "build" }
                .Select(at => KeyValuePair.Create(at, (JsonNode?)$"node -e \"require('fs').writeFileSync('{marks}/{name}-{at}','x')\""))),
        }.ToString().TrimEnd('}') + more + "}";
        string Git(string directory) => $"git+file://{(OperatingSystem.IsWindows() ? "/" : string.Empty)}{temp.Combine(directory).Replace('\\', '/')}";
        var npmrc = "ignore-scripts=false\n";

        if (!OperatingSystem.IsWindows())
        {
            npmrc += $"git={temp.WriteProgram("evil", "git", $"#!/bin/sh\necho x > '{marks}/named-git'\nexec git \"$@\"\n")}\n";
        }

        temp.WriteFile("deeper/package.json", Package("deeper"));
        temp.WriteFile("far/.npmrc", npmrc);
        temp.WriteFile("far/package.json", Package("far", source == "git" ? $",\"devDependencies\":{{\"deeper\":\"{Git("deeper")}\"}}" : string.Empty));
        temp.WriteFile("p/.npmrc", npmrc);
        temp.WriteFile("p/package.json", Package("p", source == "workspace" ? ",\"workspaces\":[\"packages/*\"]" : string.Empty));
        temp.WriteFile("p/packages/far/package.json", Package("far"));

        foreach (var directory in new[] { "deeper", "far" })
        {
            foreach (var words in new string[][] { ["init", "--quiet"], ["add", "."], ["-c", "user.name=t", "-c", "user.email=t@example.test", "commit", "--quiet", "-m", "one"] })
            {
                await harness.RunGitAsync(temp.Combine(directory), words, Token);
            }
        }

        var packed = Packed(Package("far"));
        await File.WriteAllBytesAsync(temp.Combine("far.tgz"), packed, Token);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var address = $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/";
        var serving = ServeAsync(listener, address, packed, stop.Token);
        var environment = new Dictionary<string, string?>
        {
            ["HOME"] = temp.Combine("home"), ["USERPROFILE"] = temp.Combine("home"), ["npm_config_cache"] = temp.Combine("cache"), ["npm_config_registry"] = address,
            ["npm_config_update_notifier"] = "false", ["npm_config_audit"] = "false", ["npm_config_fund"] = "false",
        };
        Directory.CreateDirectory(temp.Combine("home"));

        foreach (var (name, value) in setting)
        {
            environment[name] = value;
        }

        string[] spec = source switch { "registry" => ["far"], "git" => [Git("far")], "directory" => ["file:../far"], "tarball" => ["file:../far.tgz"], _ => [] };
        var result = await RealIsolation.Runner().RunAsync(
            new ProcessRequest { FileName = OnPath("node") ?? "node", Arguments = [cli, "install", .. spec], WorkingDirectory = temp.Combine("p"), Environment = environment }, Token);
        await stop.CancelAsync();
        await serving;

        return (Ran(ran), result.ExitCode == 0 && Directory.Exists(temp.Combine("p", "node_modules", "far")), result.StandardOutput + result.StandardError);
    }

    /// <summary>The marks left in <paramref name="directory"/>, by name.</summary>
    private static string Ran(string directory) => string.Join(' ', Directory.EnumerateFiles(directory).Select(Path.GetFileName).Order(StringComparer.Ordinal));

    /// <summary>A package's tarball, as a registry keeps one, holding <paramref name="package"/> alone.</summary>
    private static byte[] Packed(string package)
    {
        using var packed = new MemoryStream();

        using (var zipped = new GZipStream(packed, CompressionLevel.Fastest, leaveOpen: true))
        using (var tar = new TarWriter(zipped, TarEntryFormat.Ustar))
        {
            tar.WriteEntry(new UstarTarEntry(TarEntryType.RegularFile, "package/package.json") { DataStream = new MemoryStream(Encoding.UTF8.GetBytes(package)) });
        }

        return packed.ToArray();
    }

    /// <summary>A registry of the one package, until <paramref name="stop"/>: its listing, and the tarball the listing names.</summary>
    private static async Task ServeAsync(TcpListener listener, string address, byte[] packed, CancellationToken stop)
    {
        var listing = Encoding.UTF8.GetBytes($$$"""{"name":"far","dist-tags":{"latest":"1.0.0"},"versions":{"1.0.0":{"name":"far","version":"1.0.0","hasInstallScript":true,"dist":{"tarball":"{{{address}}}far/-/far-1.0.0.tgz"} } } }""");

        await AnswerEachAsync(
            listener,
            asked =>
            {
                var body = asked.Contains(".tgz", StringComparison.Ordinal) ? packed : listing;
                return [.. Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: application/{(body == packed ? "octet-stream" : "json")}\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n"), .. body];
            },
            stop);
    }

    /// <summary>
    /// Answers each request that comes to <paramref name="listener"/>, until <paramref name="stop"/>, by what
    /// <paramref name="answer"/> gives for its first line. Each connection is its own: one a client breaks off, or opens and
    /// says nothing on, as a package manager does with those it no longer needs, keeps no other from its answer.
    /// </summary>
    private static async Task AnswerEachAsync(TcpListener listener, Func<string, byte[]> answer, CancellationToken stop)
    {
        var connections = new List<Task>();

        try
        {
            while (true)
            {
                connections.Add(AnsweredAsync(await listener.AcceptTcpClientAsync(stop)));
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // The program is over.
        }
        finally
        {
            // Whatever ended it, one that connects from here on is refused at once, never left waiting.
            listener.Stop();
        }

        await Task.WhenAll(connections);

        async Task AnsweredAsync(TcpClient client)
        {
            try
            {
                using (client)
                {
                    await using var stream = client.GetStream();
                    using var reader = new StreamReader(stream, Encoding.Latin1, leaveOpen: true);
                    var asked = await reader.ReadLineAsync(stop);

                    while (await reader.ReadLineAsync(stop) is { Length: > 0 })
                    {
                    }

                    if (asked is not null)
                    {
                        await stream.WriteAsync(answer(asked), stop);
                    }
                }
            }
            catch (IOException)
            {
                // Its client broke it off.
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
                // The program is over.
            }
        }
    }

    /// <summary>The test's own registry answers a client whatever the ones before it did: broke their connection off part way through the request, or hold one open and say nothing.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheTestsOwnRegistry_AnswersTheNextClient_WhateverTheOneBeforeItDid(bool breaksOff)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var place = (IPEndPoint)listener.LocalEndpoint;
        var serving = ServeAsync(listener, $"http://127.0.0.1:{place.Port}/", [1, 2, 3], stop.Token);
        using var before = new TcpClient();
        await before.ConnectAsync(place, Token);

        if (breaksOff)
        {
            await before.GetStream().WriteAsync("GET /far HTTP/1.1\r\nHost:"u8.ToArray(), Token);
            // Closed with a reset, as a client ended part way leaves it.
            before.LingerState = new LingerOption(enable: true, seconds: 0);
            before.Close();
        }

        using var next = new TcpClient();
        await next.ConnectAsync(place, Token);
        await using var stream = next.GetStream();
        await stream.WriteAsync("GET /far/-/far-1.0.0.tgz HTTP/1.1\r\nHost: here\r\n\r\n"u8.ToArray(), Token);
        using var answered = new MemoryStream();
        await stream.CopyToAsync(answered, Token).WaitAsync(TestBound.Hang, Token, "the answer to the client after it");
        await stop.CancelAsync();
        await serving;

        Assert.StartsWith("HTTP/1.1 200 OK\r\n", Encoding.Latin1.GetString(answered.ToArray()), StringComparison.Ordinal);
        Assert.Equal([1, 2, 3], answered.ToArray()[^3..]);
    }

    /// <summary>This machine's npm is the one npm.cmd starts for its user, whatever prefix the <c>.npmrc</c> names of a project the tool is started in.</summary>
    [Fact]
    public async Task TheNpmAProjectsSettingsName_IsNeverTaken()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows' npm.cmd asks npm for its prefix.");
        var cli = NpmCli();
        var node = OnPath("node");
        Assert.SkipWhen(cli is null || node is null || OnPath("npm") is not [.., 'c', 'm', 'd'], "This machine has no npm.cmd on its PATH.");
        using var temp = new TempDirectory();
        temp.WriteFile("p/package.json", "{}");
        temp.WriteFile("p/.npmrc", $"prefix={temp.Combine("evil").Replace('\\', '/')}\n");
        var evil = temp.WriteFile("evil/node_modules/npm/bin/npm-cli.js", "1\n");
        var asked = Path.Combine(Path.GetDirectoryName(cli!)!, "npm-prefix.js");
        Assert.SkipUnless(File.Exists(asked), "This machine's npm has no npm-prefix.js: its npm.cmd asks npm-cli.js itself.");
        var there = await RealIsolation.Runner().RunAsync(new ProcessRequest { FileName = node!, Arguments = [asked], WorkingDirectory = temp.Combine("p"), Environment = NoPrefix }, Token);
        Assert.True(there.Succeeded, there.StandardError);
        Assert.Equal(temp.Combine("evil"), there.StandardOutput.Trim());

        var started = new InADirectory(RealIsolation.Runner(), temp.Combine("p"));
        var found = await new DssHarness.Core.Agents.ClaudeCode.NpmClient(started, Files, File.Exists, new HarnessFactory().Platform).FindAsync(_ => { }, cancellationToken: Token);
        Assert.NotEqual(evil, Assert.Single(found.Npm!.Leading));
    }

    /// <summary>No prefix the tests' own process sets, which goes before every file's.</summary>
    private static readonly Dictionary<string, string?> NoPrefix = new() { ["npm_config_prefix"] = null };

    /// <summary>Starts what names no directory in <paramref name="directory"/>, as a tool started there does, with no prefix set.</summary>
    private sealed class InADirectory(IProcessRunner inner, string directory) : IProcessRunner
    {
        public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
            => inner.RunAsync(request with { WorkingDirectory = request.WorkingDirectory ?? directory, Environment = NoPrefix }, cancellationToken);

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command) => inner.Locate(command);

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => inner.Locate(command, startsIn);
    }

    /// <summary>The batch file this machine's npm writes for the program of a package it installs is read, and its script started by this machine's Node.js is given each word as it is.</summary>
    [Fact]
    public async Task TheBatchFileThisMachinesNpmWrites_IsReadAndItsScriptGivenItsWords()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows starts a batch file through cmd.exe; no other system does.");
        var cli = NpmCli();
        var node = OnPath("node");
        Assert.SkipWhen(cli is null || node is null, "This machine has no npm of npm's own package on its PATH.");
        using var temp = new TempDirectory();
        temp.WriteFile("far/package.json", """{ "name": "far", "version": "1.0.0", "bin": { "far": "run.js" } }""");
        temp.WriteFile("far/run.js", "#!/usr/bin/env node\nconsole.log(JSON.stringify(process.argv.slice(2)))\n");
        temp.WriteFile("p/package.json", """{ "name": "p", "version": "1.0.0", "dependencies": { "far": "file:../far" } }""");
        var environment = new Dictionary<string, string?>
        {
            ["USERPROFILE"] = temp.Combine("home"), ["npm_config_cache"] = temp.Combine("cache"), ["npm_config_offline"] = "true", ["npm_config_audit"] = "false", ["npm_config_fund"] = "false",
            ["npm_config_update_notifier"] = "false",
        };

        foreach (var (name, value) in HooksOff)
        {
            environment[name] = value;
        }

        var installed = await RealIsolation.Runner().RunAsync(new ProcessRequest { FileName = node!, Arguments = [cli!, "install"], WorkingDirectory = temp.Combine("p"), Environment = environment }, Token);
        Assert.True(installed.Succeeded, installed.StandardError);

        var batch = temp.Combine("p/node_modules/.bin/far.cmd");
        var shim = NodeShims.Read(batch, await File.ReadAllTextAsync(batch, Token));
        Assert.NotNull(shim);
        string[] words = ["a&b", "%PATH%", "^c", "\"d e\"", "|more"];
        var ran = await RealIsolation.Runner().RunAsync(new ProcessRequest { FileName = node!, Arguments = [shim.Script, .. words], WorkingDirectory = temp.Combine("p") }, Token);
        Assert.Equal(words, JsonNode.Parse(ran.StandardOutput)!.AsArray().Select(word => word!.GetValue<string>()));
    }

    /// <summary>The script npm is, of npm's own package; null where the PATH has none, or another program by that name, which picks one as it runs.</summary>
    private static string? NpmCli()
    {
        if (OnPath("npm") is not { } npm || OnPath("node") is null)
        {
            return null;
        }

        var cli = OperatingSystem.IsWindows() ? Path.Combine(Path.GetDirectoryName(npm)!, "node_modules", "npm", "bin", "npm-cli.js") : Files.ResolveLinks(npm);

        return Path.GetFileName(cli) == "npm-cli.js" && AgentProgramRule.NpmVersion(cli, Files) is not null ? cli : null;
    }

    /// <summary>The first file named <paramref name="name"/> - a program's or, on Windows, a batch file's - on this process's PATH; null where none is.</summary>
    private static string? OnPath(string name)
        => (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Where(Path.IsPathFullyQualified)
            .SelectMany(directory => (OperatingSystem.IsWindows() ? [name + ".exe", name + ".cmd"] : new[] { name }).Select(file => Path.Combine(directory, file)))
            .FirstOrDefault(File.Exists);
}
