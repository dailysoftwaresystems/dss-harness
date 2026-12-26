using System.Reflection;
using System.Text.Json;
using DssHarness.Core.Configuration;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;
using DssHarness.Core.Testing;

namespace DssHarness.Tests;

public sealed class ConfigStoreTests
{
    /// <summary>An emulator declaration every leg test below can refer to.</summary>
    private const string QemuArm64 = """
        { "hostOs": "linux", "hostProcessor": "x86_64", "processor": "arm64", "launcher": ["qemu-aarch64"], "witness": { "command": ["/opt/arm64/uname", "-m"], "pattern": "^aarch64$" } }
        """;

    [Fact]
    public void Load_Throws_WhenTheFileIsMissing()
    {
        using var temp = new TempDirectory();

        var exception = Assert.Throws<ConfigException>(() => CreateStore().Load(temp.Combine("config.json")));

        Assert.Contains("init", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Load_Throws_WhenJsonIsMalformed()
    {
        var exception = LoadInvalid("{ this is not json");

        Assert.Contains("could not be read", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Load_AcceptsCommentsAndTrailingCommas()
    {
        var config = LoadValid("""
            {
              // config.json is hand edited, so this must parse.
              "version": 1,
              "defaults": { "buildCores": 8, },
            }
            """);

        Assert.Equal(1, config.Version);
        Assert.Equal(8, config.Defaults.BuildCores);
    }

    [Fact]
    public void Load_IsCaseInsensitiveOnPropertyNames()
    {
        var config = LoadValid("""{ "Version": 1, "Defaults": { "TestCores": 3 } }""");

        Assert.Equal(3, config.Defaults.TestCores);
    }

    [Fact]
    public void SaveThenLoad_PreservesEveryConfiguredSection()
    {
        using var temp = new TempDirectory();
        var store = CreateStore();
        var path = temp.Combine("config.json");

        var original = new HarnessConfig
        {
            Defaults = new HarnessDefaults { BuildCores = 12, TestCores = 4, MaxParallelLegs = 2 },
            Toolchains = { ["clang"] = new ToolchainConfig { Env = { ["CXX"] = "clang++" } } },
            Sanitizers = { ["asan"] = new VariantOverlay { Env = { ["CFLAGS"] = "-fsanitize=address" } } },
            BuildConfigs = { ["debug"] = new BuildConfiguration { CmakeBuildType = "Debug" } },
            Hosts = new HostsConfig
            {
                Local = new LocalHostConfig { BuildCores = 8 },
                Wsl = { ["Ubuntu"] = new WslHostConfig { RepositoryPath = "~/src/repo" } },
                Ssh = { ["vps"] = new SshHostConfig { RepositoryPath = "/home/dev/repo", BuildCores = 32, TestCores = 16 } },
            },
            SshItems = ["vps"],
            WslDistros = ["Ubuntu"],
            Emulators =
            {
                ["qemu-arm64"] = new EmulatorConfig
                {
                    HostOs = "linux",
                    HostProcessor = "x86_64",
                    Processor = "arm64",
                    Launcher = ["qemu-aarch64", "-L", "/usr/aarch64-linux-gnu"],
                    Requires = ["qemu-aarch64", "/usr/aarch64-linux-gnu"],
                    Witness = new EmulatorWitness { Command = ["/opt/arm64/uname", "-m"], Pattern = "^aarch64$" },
                },
            },
            Legs =
            {
                ["vps-debug"] = new LegConfig { Os = "linux", Processor = "x86_64", Ssh = "vps", Config = "debug", Toolchain = "clang", Sanitizer = "asan" },
                ["arm64-debug"] = new LegConfig { Os = "linux", Processor = "arm64", Emulator = "qemu-arm64", Wsl = "Ubuntu", Config = "debug" },
            },
            LegSets = { ["gate"] = ["vps-debug", "arm64-debug"] },
            SetUp =
            {
                ["e2e"] = new SetUpConfig
                {
                    Up = SetUpLine.Of("docker", "compose", "up", "-d"),
                    Down = SetUpLine.Keyed(
                    [
                        new("windows", SetUpSequence.Of(@"scripts\down.cmd")),
                        new("all", SetUpSequence.InOrder([SetUpCommand.Of("./scripts/stop.sh"), new SetUpCommand { Command = ["./scripts/down.sh"], WorkingDirectory = "e2e", Env = { ["PROFILE"] = "ci" } }])),
                    ]),
                },
            },
            Worktrees = new WorktreeSettings { MaxNameLength = 16, PathLimit = 1024 },
        };

        store.Save(path, original);
        var loaded = store.Load(path);

        Assert.Equal(12, loaded.Defaults.BuildCores);
        Assert.Equal(4, loaded.Defaults.TestCores);
        Assert.Equal(2, loaded.Defaults.MaxParallelLegs);
        Assert.Equal("clang++", loaded.Toolchains["clang"].Env["CXX"]);
        Assert.Equal("-fsanitize=address", loaded.Sanitizers["asan"].Env["CFLAGS"]);
        Assert.Equal("Debug", loaded.BuildConfigs["debug"].CmakeBuildType);
        Assert.Equal(8, loaded.Hosts.Local.BuildCores);
        Assert.Equal("~/src/repo", loaded.Hosts.Wsl["Ubuntu"].RepositoryPath);
        Assert.Equal("/home/dev/repo", loaded.Hosts.Ssh["vps"].RepositoryPath);
        Assert.Equal(32, loaded.Hosts.Ssh["vps"].BuildCores);
        Assert.Equal(16, loaded.Hosts.Ssh["vps"].TestCores);
        Assert.Equal(["qemu-aarch64", "-L", "/usr/aarch64-linux-gnu"], loaded.Emulators["qemu-arm64"].Launcher);
        Assert.Equal(["qemu-aarch64", "/usr/aarch64-linux-gnu"], loaded.Emulators["qemu-arm64"].Requires);
        Assert.Equal(["test"], loaded.Emulators["qemu-arm64"].Phases);
        Assert.Equal("^aarch64$", loaded.Emulators["qemu-arm64"].Witness.Pattern);
        Assert.Equal("vps", loaded.Legs["vps-debug"].Ssh);
        Assert.Equal("asan", loaded.Legs["vps-debug"].Sanitizer);
        Assert.Equal("qemu-arm64", loaded.Legs["arm64-debug"].Emulator);
        Assert.Equal("Ubuntu", loaded.Legs["arm64-debug"].Wsl);
        Assert.Equal(["vps-debug", "arm64-debug"], loaded.LegSets["gate"]);
        Assert.Equal(SetUpSequence.Of("docker", "compose", "up", "-d"), loaded.SetUp["e2e"].Up.Plain);
        Assert.Equal(original.SetUp["e2e"].Down, loaded.SetUp["e2e"].Down);
        Assert.Null(loaded.SetUp["e2e"].Down.Plain);
        Assert.Equal(16, loaded.Worktrees.MaxNameLength);
        Assert.Equal(1024, loaded.Worktrees.PathLimit);
    }

    [Fact]
    public void Serialize_DoesNotEscapePlusSigns()
    {
        // The default HTML-safe encoder writes each plus sign as a + escape: valid
        // JSON, and unreadable to whoever maintains the file.
        var config = new HarnessConfig
        {
            Toolchains = { ["gcc"] = new ToolchainConfig { Env = { ["CXX"] = "g++" } } },
        };

        var json = CreateStore().Serialize(config);

        Assert.Contains("g++", json, StringComparison.Ordinal);
        Assert.DoesNotContain("u002B", json, StringComparison.Ordinal);
    }

    [Fact]
    public void Serialize_OmitsEmptyCollections()
    {
        // A generated file full of "env": {} buries the settings that matter.
        var json = CreateStore().Serialize(new HarnessConfig());

        Assert.DoesNotContain("\"env\": {}", json, StringComparison.Ordinal);
        Assert.DoesNotContain("\"projects\": []", json, StringComparison.Ordinal);
    }

    [Fact]
    public void Serialize_WritesLineFeeds_OnEveryPlatform()
    {
        // config.json is tracked; its bytes must not depend on which machine ran init.
        var json = CreateStore().Serialize(DefaultConfigFactory.Create([], PlatformNames.Linux, PlatformNames.X64));

        Assert.DoesNotContain("\r", json, StringComparison.Ordinal);
        Assert.EndsWith("}\n", json, StringComparison.Ordinal);
    }

    [Fact]
    public void LoadedConfig_LooksUpKeysCaseInsensitively()
    {
        // Config keys are names a person typed. Looking up "Local-Debug" against a
        // config declaring "local-debug" must not report the leg as unknown, and the
        // in-memory config and the loaded one must not disagree about that.
        var config = LoadValid($$"""
            {
              "toolchains": { "msvc": { "generator": "Ninja", "env": { "CC": "cl" } } },
              "buildConfigs": { "debug": { "cmakeBuildType": "Debug" } },
              "sshItems": ["vps"], "wslDistros": ["Ubuntu"],
              "hosts": { "wsl": { "Ubuntu": { "repositoryPath": "/home/dev/repo" } }, "ssh": { "vps": { "repositoryPath": "/srv/repo" } } },
              "emulators": { "qemu-arm64": {{QemuArm64}} },
              "legs": { "local-debug": { "os": "linux", "processor": "x86_64", "config": "debug" } },
              "legSets": { "gate": ["local-debug"] },
              "setUp": { "e2e": { "up": ["docker", "compose", "up", "-d"], "down": ["docker", "compose", "down"] } }
            }
            """);

        Assert.True(config.Toolchains.ContainsKey("MSVC"), "toolchains");
        Assert.True(config.BuildConfigs.ContainsKey("Debug"), "buildConfigs");
        Assert.True(config.Hosts.Wsl.ContainsKey("ubuntu"), "hosts.wsl");
        Assert.True(config.Hosts.Ssh.ContainsKey("VPS"), "hosts.ssh");
        Assert.True(config.Emulators.ContainsKey("QEMU-ARM64"), "emulators");
        Assert.True(config.Legs.ContainsKey("Local-Debug"), "legs");
        Assert.True(config.LegSets.ContainsKey("Gate"), "legSets");
        Assert.True(config.SetUp.ContainsKey("E2E"), "setUp");
    }

    [Fact]
    public void LoadedConfig_ReplacesCollectionDefaults_RatherThanAppendingToThem()
    {
        // A toolchain declaring one platform must have exactly that platform. If
        // deserialization appended to the default instead of replacing it, a
        // Windows-only toolchain would silently become an everywhere toolchain.
        var config = LoadValid("""{ "toolchains": { "msvc": { "platforms": ["windows"], "env": { "CC": "cl" } } } }""");

        Assert.Equal(["windows"], config.Toolchains["msvc"].Platforms);
    }

    [Fact]
    public void Load_RejectsAnUnknownKey_RatherThanSilentlyIgnoringIt()
    {
        // A misspelled key that is dropped reverts a setting to its default while the
        // file plainly appears to set it - the most frequent failure a config-driven
        // tool has, and the hardest to see.
        var exception = LoadInvalid("""{ "worktrees": { "pathBudgetReserv": 400 } }""");

        Assert.Contains("pathBudgetReserv", exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{ "targets": { "root": { "transport": "local" } } }""", "targets")]
    [InlineData("""{ "defaults": { "legSet": "gate" } }""", "legSet")]
    [InlineData("""{ "projects": [ { "name": "main", "type": "cmake", "test": { "all": { "runner": "ctest", "successPattern": "ok" }, "testAgainstSshIfAvailable": [] } } ] }""", "testAgainstSshIfAvailable")]
    public void Load_RejectsSettingsThatNoLongerExist(string json, string setting)
    {
        // Silently ignored, a file written for the old shape would lose its legs' hosts and its
        // default selection without a word.
        var exception = LoadInvalid(json);

        Assert.Contains(setting, exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A map's key written twice in another case is refused naming both spellings, at the second key's own place and
    /// line: looked up ignoring case, the two would be one entry, silently discarding one.
    /// </summary>
    [Fact]
    public void Load_RejectsAKeyDeclaredTwice_InDifferentCase()
    {
        var exception = LoadInvalid("""
            {
              "buildConfigs": { "debug": {} },
              "legs": {
                "local": { "os": "linux", "processor": "x86_64", "config": "debug" },
                "LOCAL": { "os": "linux", "processor": "x86_64", "config": "debug" }
              }
            }
            """);

        Assert.EndsWith(
            "config.json' could not be read: 'local' is written twice, once as 'LOCAL': a key is the same in any case; write it once. (at $.legs.LOCAL, line 5)",
            exception.Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public void Load_NamesAMissingRequiredSetting()
    {
        var exception = LoadInvalid("""{ "hosts": { "ssh": { "vps": { "buildCores": 2 } } } }""");

        Assert.Contains("repositoryPath", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Load_RejectsNull_ForASettingThatCannotBeNull()
    {
        // Loaded, this would crash whatever first read the setting, far from the file.
        var exception = LoadInvalid("""{ "sync": { "neverTransfer": null } }""");

        Assert.Contains("neverTransfer", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Load_RejectsANullListItem_AndSaysWhichLine()
    {
        var exception = LoadInvalid("""
            {
              "legSets": {
                "gate": [null]
              }
            }
            """);

        Assert.Contains("cannot contain null", exception.Message, StringComparison.Ordinal);
        Assert.Contains("line 3", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Every options the harness reads a file of its own with but a saved ledger's, whose reader holds them to itself
    /// (<c>OutageLedgerTests</c> holds those): the configuration's, the state files' whole and a line at a time, the host
    /// agent's and a frozen definition's.
    /// </summary>
    private static readonly JsonSerializerOptions[] ReadingOptions =
        [
            JsonConfigOptions.Default,
            JsonStateFile.Options,
            JsonStateFile.LineOptions,
            Core.Hosts.HostAgentProtocol.JsonOptions,
            Core.Orchestration.Flow.FrozenDefinition.ReadOptions,
        ];

    /// <summary>
    /// A null item is refused in a list of every shape the serializer reads into a list - the concrete one and each
    /// interface it answers to - by every options the harness reads its own files with alike, named at the item's own
    /// place, and a list without one is read whole: a record declares its lists read-only, and a refusal that reached the
    /// concrete list alone would read a null into a list every reader trusts holds none.
    /// </summary>
    [Theory]
    [InlineData(typeof(List<string>))]
    [InlineData(typeof(IReadOnlyList<string>))]
    [InlineData(typeof(IReadOnlyCollection<string>))]
    [InlineData(typeof(IList<string>))]
    [InlineData(typeof(ICollection<string>))]
    [InlineData(typeof(IEnumerable<string>))]
    public void ANullItem_IsRefused_InAListOfEveryShape(Type shape)
    {
        foreach (var options in ReadingOptions)
        {
            var refused = Assert.Throws<JsonException>(() => JsonSerializer.Deserialize("""["a", null]""", shape, options));

            Assert.Equal(("Item 1 of a list is null; a list in this file cannot contain null.", "$[1]"), (refused.Message, refused.Path));
            Assert.Equal(["a", "b"], Assert.IsAssignableFrom<IEnumerable<string>>(JsonSerializer.Deserialize("""["a", "b"]""", shape, options)));
        }
    }

    /// <summary>
    /// What a list's item that is refused holds is named at the item's own place - the list's item, then its member - at
    /// the line and the byte after the value refused, by every options the harness reads its own files with: the
    /// serializer reads each list itself, never handing an item to a reader of the harness's own that would name the
    /// list's place for all of it.
    /// </summary>
    [Fact]
    public void ARefusalInsideAListsItem_IsNamedAtTheItemsOwnPlace()
    {
        foreach (var options in ReadingOptions)
        {
            var refused = Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<ListedItems>("""{"items":[{"name":"a"},{"name":5}]}""", options));

            Assert.Equal(
                ("The JSON value could not be converted to System.String. Path: $.items[1].name | LineNumber: 0 | BytePositionInLine: 32.",
                    "$.items[1].name",
                    (long?)0,
                    (long?)32),
                (refused.Message, refused.Path, refused.LineNumber, refused.BytePositionInLine));
        }
    }

    /// <summary>
    /// A list's null item is refused at the item's own place as its list ends, at the line and the byte after the list's
    /// end, before the record that holds the list is made - by every options the harness reads its own files with.
    /// </summary>
    [Fact]
    public void ANullItem_IsRefusedWhereItStands()
    {
        foreach (var options in ReadingOptions)
        {
            var refused = Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<ListedItems>("""{"items":[{"name":"a"},null]}""", options));

            Assert.Equal(
                ("Item 1 of a list is null; a list in this file cannot contain null.", "$.items[1]", (long?)0, (long?)28),
                (refused.Message, refused.Path, refused.LineNumber, refused.BytePositionInLine));
        }
    }

    /// <summary>A list's item the rows above read: a record that must name itself.</summary>
    public sealed record ListedItem
    {
        /// <summary>Its name.</summary>
        public required string Name { get; init; }
    }

    /// <summary>A record holding a list of <see cref="ListedItem"/>.</summary>
    public sealed record ListedItems
    {
        /// <summary>The items.</summary>
        public required IReadOnlyList<ListedItem> Items { get; init; }
    }

    /// <summary>
    /// What a map's value that is refused holds is named at the value's own place - the map's key, then the value's
    /// member - at the line and the byte after the value refused, by every options the harness reads its own files with:
    /// the serializer reads each map itself, never handing a value to a reader of the harness's own that would name the
    /// map's place for all of it. A list's null item inside a map's value is named where it stands too.
    /// </summary>
    [Fact]
    public void ARefusalInsideAMapsValue_IsNamedAtTheValuesOwnPlace()
    {
        foreach (var options in ReadingOptions)
        {
            var mistyped = Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<MappedItems>("""{"maps":{"a":{"items":[{"name":5}]}}}""", options));
            var nullItem = Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<MappedItems>("""{"maps":{"a":{"items":[{"name":"a"},null]}}}""", options));

            Assert.Equal(
                ("The JSON value could not be converted to System.String. Path: $.maps.a.items[0].name | LineNumber: 0 | BytePositionInLine: 32.",
                    "$.maps.a.items[0].name",
                    (long?)0,
                    (long?)32),
                (mistyped.Message, mistyped.Path, mistyped.LineNumber, mistyped.BytePositionInLine));
            Assert.Equal(
                ("Item 1 of a list is null; a list in this file cannot contain null.", "$.maps.a.items[1]", (long?)0, (long?)41),
                (nullItem.Message, nullItem.Path, nullItem.LineNumber, nullItem.BytePositionInLine));
        }
    }

    /// <summary>
    /// A map read by every options set that holds maps - the configuration's, on one line as written whole, and the host
    /// agent's - is read by both of their rules (<see cref="CaseInsensitiveDictionaries.Apply"/>): comparing its keys
    /// ignoring case, a look-up in another case finding its key once it is read; a key written twice refused in the
    /// harness's own words, naming both spellings where they differ, at the second key's own place, after its value; and a
    /// null value refused by its key at its own place, after the null - never at the map's end, nor at the place of the
    /// last key read, which is another value's.
    /// </summary>
    [Fact]
    public void AMap_IsReadIgnoringCase_AKeyWrittenTwiceRefusedWhereItStands_AndANullValueByItsKey()
    {
        foreach (var options in new[] { JsonConfigOptions.Default, JsonConfigOptions.OnOneLine, Core.Hosts.HostAgentProtocol.JsonOptions })
        {
            var read = JsonSerializer.Deserialize<MappedItems>("""{"maps":{"a":{"items":[]}}}""", options)!;
            var twice = Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<MappedItems>("""{"maps":{"a":{"items":[]},"A":{"items":[]}}}""", options));
            var again = Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<MappedItems>("""{"maps":{"a":{"items":[]},"a":{"items":[]}}}""", options));
            var nullValue = Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<MappedItems>("""{"maps":{"a":null,"b":{"items":[]}}}""", options));

            Assert.Empty(read.Maps["A"].Items);
            Assert.True(read.Maps.TryAdd("b", new ListedItems { Items = [] }));
            Assert.False(read.Maps.TryAdd("B", new ListedItems { Items = [] }));
            Assert.Equal(
                ("'a' is written twice, once as 'A': a key is the same in any case; write it once.", "$.maps.A", (long?)0, (long?)42),
                (twice.Message, twice.Path, twice.LineNumber, twice.BytePositionInLine));
            Assert.Equal(
                ("'a' is written twice; write it once.", "$.maps.a", (long?)0, (long?)42),
                (again.Message, again.Path, again.LineNumber, again.BytePositionInLine));
            Assert.Equal(
                ("'a' is null; give it a value or remove it.", "$.maps.a", (long?)0, (long?)17),
                (nullValue.Message, nullValue.Path, nullValue.LineNumber, nullValue.BytePositionInLine));
        }
    }

    /// <summary>
    /// An environment read by every options set that holds maps is read as the environment type, by its own rule
    /// (<see cref="EnvironmentVariables"/>): a name found in any case once it is read, and one set over it in another case
    /// standing in its place; a name written twice in any case refused in the harness's own words where the second
    /// stands, after its value; and a null value refused by its name at its own place.
    /// </summary>
    [Fact]
    public void AnEnvironment_IsReadAsTheEnvironmentType_ANameWrittenTwiceInAnyCaseRefused_AndANullValueByItsName()
    {
        foreach (var options in new[] { JsonConfigOptions.Default, JsonConfigOptions.OnOneLine, Core.Hosts.HostAgentProtocol.JsonOptions })
        {
            var read = JsonSerializer.Deserialize<Environmented>("""{"env":{"HOME":"a"}}""", options)!;
            var twice = Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<Environmented>("""{"env":{"HOME":"a","home":"b"}}""", options));
            var nullValue = Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<Environmented>("""{"env":{"HOME":null,"b":"x"}}""", options));

            Assert.Equal("a", read.Env["home"]);
            read.Env.Set("Home", "b");
            Assert.Equal(new KeyValuePair<string, string>("Home", "b"), Assert.Single(read.Env));
            Assert.Equal(
                ("'HOME' is written twice, once as 'home': a key is the same in any case; write it once.", "$.env.home", (long?)0, (long?)29),
                (twice.Message, twice.Path, twice.LineNumber, twice.BytePositionInLine));
            Assert.Equal(
                ("'HOME' is null; give it a value or remove it.", "$.env.HOME", (long?)0, (long?)19),
                (nullValue.Message, nullValue.Path, nullValue.LineNumber, nullValue.BytePositionInLine));
        }
    }

    /// <summary>A record holding an environment.</summary>
    public sealed record Environmented
    {
        /// <summary>The environment.</summary>
        public required EnvironmentVariables Env { get; init; }
    }

    /// <summary>A record holding a map of <see cref="ListedItems"/>.</summary>
    public sealed record MappedItems
    {
        /// <summary>The map.</summary>
        public required Dictionary<string, ListedItems> Maps { get; init; }
    }

    /// <summary>
    /// A record's key written twice is refused by the host agent's options as by the configuration's, at the second key's
    /// own place, after its value - where a map's key written twice is refused: read, a request would keep the last copy's
    /// value and drop the first's without a word.
    /// </summary>
    [Fact]
    public void ARecordsKeyWrittenTwice_IsRefused_ByTheHostAgentsOptionsAsByTheConfigurations()
    {
        foreach (var options in new[] { JsonConfigOptions.Default, Core.Hosts.HostAgentProtocol.JsonOptions })
        {
            var twice = Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<MappedItems>("""{"maps":{},"maps":{}}""", options));

            // The byte after the second '{}': the serializer says a member written twice once it has read its value.
            Assert.Equal(
                ("Duplicate property 'maps' encountered during deserialization of type 'DssHarness.Tests.ConfigStoreTests+MappedItems'.",
                    "$.maps",
                    (long?)0,
                    (long?)20),
                (twice.Message, twice.Path, twice.LineNumber, twice.BytePositionInLine));
        }
    }

    /// <summary>A map's null value is refused by its key, at its own place and line.</summary>
    [Fact]
    public void Load_RejectsANullMapValue()
    {
        var exception = LoadInvalid("""{ "toolchains": { "msvc": null } }""");

        Assert.EndsWith(
            "config.json' could not be read: 'msvc' is null; give it a value or remove it. (at $.toolchains.msvc, line 1)",
            exception.Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public void Load_RejectsANegativePathBudget_WhichWouldDisableTheGuard()
    {
        var exception = LoadInvalid("""{ "worktrees": { "pathBudgetReserve": -10000 } }""");

        Assert.Contains("disables the path budget", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// How check-ci-legs reads a workflow is held when the file is read: a pattern that does not compile, or
    /// lacks the group it is read by, a step named by nothing, and a workflow pattern naming no leg, which
    /// would find the same budget for every one.
    /// </summary>
    [Theory]
    [InlineData("""{ "ci": { "legJobPattern": "unit (" } }""", "ci.legJobPattern is not a valid regular expression")]
    [InlineData("""{ "ci": { "legJobPattern": "^unit \\((?<name>[^)]+)\\)" } }""", "ci.legJobPattern has no named group 'leg' to capture the leg's name")]
    [InlineData("""{ "ci": { "buildStep": " " } }""", "ci.buildStep is given empty, or as spaces alone")]
    [InlineData("""{ "ci": { "testStep": "" } }""", "ci.testStep is given empty, or as spaces alone")]
    [InlineData("""{ "ci": { "workflowBudgetPattern": "minutes: (?<budget>[0-9]+)" } }""", "ci.workflowBudgetPattern has no {leg}")]
    [InlineData("""{ "ci": { "workflowBudgetPattern": "{leg}: (?<minutes>[0-9]+)" } }""", "ci.workflowBudgetPattern has no named group 'budget'")]
    [InlineData("""{ "projects": [{ "name": "a", "type": "dart", "path": ".", "test": { "all": { "runner": "x", "successPattern": "ok", "countPattern": "(?<count>[0-9]+)" } } }] }""", "test.all.countPattern has no named group 'total' or 'part' to capture how many tests ran")]
    [InlineData("""{ "ci": { "workflowBudgetPattern": "{leg}: (?<budget>[0-9]+" } }""", "ci.workflowBudgetPattern is not a valid regular expression")]
    [InlineData("""{ "ci": { "legBudgetMinutes": -1 } }""", "ci.legBudgetMinutes cannot be negative, found -1")]
    public void Load_RejectsCiConventionsThatCannotBeRead(string json, string expected)
    {
        var exception = LoadInvalid(json);

        Assert.Contains(expected, exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Load_AcceptsCiConventions_ThatCanBeRead()
    {
        var config = LoadValid("""{ "ci": { "legJobPattern": "^unit \\((?<leg>[^,)]+)", "buildStep": "Build", "testStep": "Test", "workflowBudgetPattern": "leg: {leg}, minutes: (?<budget>[0-9]+)" } }""");

        Assert.Equal("^unit \\((?<leg>[^,)]+)", config.Ci.LegJobPattern);
        Assert.Equal("leg: {leg}, minutes: (?<budget>[0-9]+)", config.Ci.WorkflowBudgetPattern);
    }

    /// <summary>
    /// A host's hold between commands is some seconds or none, and holds the host with its keepAwake: a hold
    /// on a host that declares none would hold it with nothing.
    /// </summary>
    [Theory]
    [InlineData(-5, "[\"caffeinate\", \"-w\", \"{pid}\"]", "hosts.ssh 'mac' holdAwakeSeconds cannot be negative, found -5")]
    [InlineData(600, "null", "hosts.ssh 'mac' holdAwakeSeconds holds the host awake with its keepAwake, and it declares none")]
    public void Load_RejectsAHoldThatCannotHoldAnything(int seconds, string keepAwake, string expected)
    {
        var exception = LoadInvalid(
            "{ \"sshItems\": [\"mac\"], \"hosts\": { \"ssh\": { \"mac\": { \"repositoryPath\": \"/Users/me/repo\", \"keepAwake\": "
            + keepAwake + ", \"holdAwakeSeconds\": " + seconds.ToString(System.Globalization.CultureInfo.InvariantCulture) + " } } } }");

        Assert.Contains(expected, exception.Message, StringComparison.Ordinal);
    }

    /// <summary>A host's wake window is some seconds or none: a negative one is no window.</summary>
    [Fact]
    public void Load_RejectsANegativeWakeWindow()
    {
        var exception = LoadInvalid(
            "{ \"sshItems\": [\"mac\"], \"hosts\": { \"ssh\": { \"mac\": { \"repositoryPath\": \"/Users/me/repo\", \"wakeWaitSeconds\": -1 } } } }");

        Assert.Contains("hosts.ssh 'mac' wakeWaitSeconds cannot be negative, found -1", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>A leg's buildSpaceGiB is a positive number of GiB: none, or less, is no need anybody measured.</summary>
    [Theory]
    [InlineData("0")]
    [InlineData("-2")]
    public void Load_RejectsABuildSpaceThatIsNoRoom(string room)
    {
        var exception = LoadInvalid(
            "{ \"buildConfigs\": { \"debug\": {} }, \"legs\": { \"native\": { \"os\": \"linux\", \"processor\": \"x86_64\", \"config\": \"debug\", \"buildSpaceGiB\": "
            + room + " } } }");

        Assert.Contains($"leg 'native' buildSpaceGiB must be a positive number of GiB, found {room}", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Load_RejectsAPathLimitBelowOne()
    {
        var exception = LoadInvalid("""{ "worktrees": { "pathLimit": 0 } }""");

        Assert.Contains("worktrees.pathLimit", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Load_RejectsALegNamingSomethingUndeclared_ReportingEveryProblemAtOnce()
    {
        var exception = LoadInvalid("""
            {
              "buildConfigs": { "debug": { "cmakeBuildType": "Debug" } },
              "legs": { "bad": { "os": "linux", "processor": "x86_64", "ssh": "typo", "config": "nope", "sanitizer": "tsan" } }
            }
            """);

        // Fixing one problem only to be shown the next is a poor way to correct a file.
        Assert.Contains("ssh host 'typo'", exception.Message, StringComparison.Ordinal);
        Assert.Contains("config 'nope'", exception.Message, StringComparison.Ordinal);
        Assert.Contains("sanitizer 'tsan'", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Load_RejectsALegWorktreeThatIsNotAValidName()
    {
        var exception = LoadInvalid("""
            {
              "buildConfigs": { "debug": {} },
              "legs": { "in-worktree": { "os": "linux", "processor": "x86_64", "config": "debug", "worktree": "Bad_Name" } }
            }
            """);

        Assert.Contains("leg 'in-worktree' worktree", exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{ "os": "linx", "processor": "x86_64", "config": "debug" }""", "leg 'x' os is 'linx'")]
    [InlineData("""{ "os": "linux", "processor": "amd64", "config": "debug" }""", "leg 'x' processor is 'amd64'")]
    [InlineData("""{ "os": "linux", "processor": "x86_64", "config": "debug", "wsl": "Ubuntu", "ssh": "vps" }""", "names both a wsl and an ssh host")]
    [InlineData("""{ "os": "windows", "processor": "x86_64", "config": "debug", "wsl": "Ubuntu" }""", "names wsl host 'Ubuntu', which runs linux")]
    [InlineData("""{ "os": "linux", "processor": "x86_64", "config": "debug", "wsl": "Debian" }""", "wsl host 'Debian', which is not declared under hosts.wsl")]
    [InlineData("""{ "os": "linux", "processor": "arm64", "config": "debug", "emulator": "missing" }""", "emulator 'missing', which is not declared")]
    [InlineData("""{ "os": "linux", "processor": "riscv64", "config": "debug", "emulator": "qemu-arm64" }""", "but emulator 'qemu-arm64' runs arm64 programs")]
    [InlineData("""{ "os": "macos", "processor": "arm64", "config": "debug", "emulator": "qemu-arm64" }""", "but emulator 'qemu-arm64' runs on linux hosts")]
    [InlineData("""{ "os": "linux", "processor": "x86_64", "config": "debug", "wsl": "Ubuntu", "localCopy": true }""", "sets localCopy and names wsl 'Ubuntu'")]
    [InlineData("""{ "os": "linux", "processor": "x86_64", "config": "debug", "wsl": "Ubuntu", "localCopy": false }""", "sets localCopy and names wsl 'Ubuntu'")]
    [InlineData("""{ "os": "linux", "processor": "x86_64", "config": "debug", "ssh": "vps", "localCopy": true }""", "sets localCopy and names ssh 'vps'")]
    public void Load_RejectsALegThatCanNeverBePlaced(string leg, string expected)
    {
        var exception = LoadInvalid($$"""
            {
              "buildConfigs": { "debug": {} },
              "sshItems": ["vps"], "wslDistros": ["Ubuntu"],
              "hosts": { "wsl": { "Ubuntu": { "repositoryPath": "/home/dev/repo" } }, "ssh": { "vps": { "repositoryPath": "/srv/repo" } } },
              "emulators": { "qemu-arm64": {{QemuArm64}} },
              "legs": { "x": {{leg}} }
            }
            """);

        Assert.Contains(expected, exception.Message, StringComparison.Ordinal);

        if (leg.Contains("localCopy", StringComparison.Ordinal))
        {
            Assert.Contains("Remove one of the two.", exception.Message, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// A leg's own localCopy, a true one under a false default and a false one under a true, reads as it is; a true
    /// <c>defaults.localCopy</c> beside a leg a host runs is no problem: a default is for the legs it can apply to, and
    /// says nothing of one a host runs.
    /// </summary>
    [Fact]
    public void Load_AcceptsALegsLocalCopy_AndADefaultBesideALegAHostRuns()
    {
        var config = LoadValid("""
            {
              "buildConfigs": { "debug": {} },
              "wslDistros": ["Ubuntu"],
              "hosts": { "wsl": { "Ubuntu": { "repositoryPath": "/home/dev/repo" } } },
              "defaults": { "localCopy": true },
              "legs": {
                "here": { "os": "linux", "processor": "x86_64", "config": "debug", "localCopy": false },
                "also-here": { "os": "linux", "processor": "x86_64", "config": "debug" },
                "there": { "os": "linux", "processor": "x86_64", "config": "debug", "wsl": "Ubuntu" }
              }
            }
            """);

        Assert.True(config.Defaults.LocalCopy);
        Assert.False(config.Legs["here"].LocalCopy);
        Assert.Null(config.Legs["also-here"].LocalCopy);
        Assert.Null(config.Legs["there"].LocalCopy);
    }

    /// <summary>A runner's writesTree reads as it is, and a runner that says nothing of it works wherever its legs do.</summary>
    [Fact]
    public void Load_ARunnerMaySayItWritesTheTree()
    {
        var config = LoadValid("""
            {
              "predefinedRunners": {
                "format": { "phases": [ { "name": "tidy", "command": ["true"] } ], "writesTree": true },
                "corpus": { "phases": [ { "name": "sweep", "command": ["true"] } ] }
              }
            }
            """);

        Assert.True(config.PredefinedRunners["format"].WritesTree);
        Assert.False(config.PredefinedRunners["corpus"].WritesTree);
    }

    [Fact]
    public void Load_AcceptsALegThatNamesNoHost_BecauseWhereItRunsIsMeasured()
    {
        var config = LoadValid($$"""
            {
              "buildConfigs": { "debug": {} },
              "emulators": { "qemu-arm64": {{QemuArm64}} },
              "legs": { "arm64": { "os": "linux", "processor": "arm64", "emulator": "qemu-arm64", "config": "debug" } }
            }
            """);

        var leg = config.Legs["arm64"];
        Assert.Null(leg.Wsl);
        Assert.Null(leg.Ssh);
    }

    [Fact]
    public void Load_RejectsALegSetNamedLikeALeg()
    {
        var exception = LoadInvalid("""
            {
              "buildConfigs": { "debug": {} },
              "legs": { "gate": { "os": "linux", "processor": "x86_64", "config": "debug" } },
              "legSets": { "gate": ["gate"] }
            }
            """);

        Assert.Contains("legSet 'gate' has the same name as a leg", exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{ "legs": { "a,b": { "os": "linux", "processor": "x86_64", "config": "debug" } } }""", "leg 'a,b' cannot be selected with --legs")]
    [InlineData("""{ "legs": { "a b": { "os": "linux", "processor": "x86_64", "config": "debug" } } }""", "leg 'a b' cannot be selected with --legs")]
    [InlineData("""{ "legs": { "gate": { "os": "linux", "processor": "x86_64", "config": "debug" } }, "legSets": { "x,y": ["gate"] } }""", "legSet 'x,y' cannot be selected with --legs")]
    [InlineData("""{ "legs": { "gate": { "os": "linux", "processor": "x86_64", "config": "debug" } }, "legSets": { "set": ["missing"] } }""", "legSet 'set' names leg 'missing', which is not declared")]
    public void Load_RejectsALegOrLegSet_ThatLegsCouldNeverSelect(string json, string expected)
    {
        // --legs splits its value at commas and the command line at spaces, so such a name is unreachable.
        var exception = LoadInvalid(json.Replace("{ \"legs\"", "{ \"buildConfigs\": { \"debug\": {} }, \"legs\"", StringComparison.Ordinal));

        Assert.Contains(expected, exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{ "hosts": { "ssh": { "vps": { "repositoryPath": "repo" } } } }""", "repositoryPath 'repo' must be absolute")]
    [InlineData("""{ "hosts": { "ssh": { "vps": { "repositoryPath": "~" } } } }""", "is a home or root directory")]
    [InlineData("""{ "hosts": { "ssh": { "vps": { "repositoryPath": "~/" } } } }""", "is a home or root directory")]
    [InlineData("""{ "hosts": { "ssh": { "vps": { "repositoryPath": "/" } } } }""", "is a home or root directory")]
    [InlineData("""{ "hosts": { "ssh": { "vps": { "repositoryPath": "C:\\" } } } }""", "is a home or root directory")]
    [InlineData("""{ "hosts": { "ssh": { "vps": { "repositoryPath": "\\??\\C:\\" } } } }""", "is a home or root directory")]
    [InlineData("""{ "hosts": { "ssh": { "vps": { "repositoryPath": "\\??\\C:" } } } }""", "is a home or root directory")]
    [InlineData("""{ "hosts": { "ssh": { "vps": { "repositoryPath": "\\\\?\\C:\\" } } } }""", "is a home or root directory")]
    [InlineData("""{ "hosts": { "ssh": { "vps": { "repositoryPath": "\\??\\UNC\\machine.invalid\\share" } } } }""", "is a home or root directory")]
    [InlineData("""{ "hosts": { "ssh": { "vps": { "repositoryPath": "\\\\machine.invalid\\share\\" } } } }""", "is a home or root directory")]
    [InlineData("""{ "hosts": { "ssh": { "vps": { "repositoryPath": "\\\\?\\Volume{00000000-0000-0000-0000-000000000000}\\" } } } }""", "is a home or root directory")]
    [InlineData("""{ "hosts": { "ssh": { "vps": { "repositoryPath": "C:\\ " } } } }""", @"repositoryPath 'C:\ ' is a home or root directory; name a directory of its own for the copy")]
    [InlineData("""{ "hosts": { "ssh": { "vps": { "repositoryPath": "C:\\..." } } } }""", @"repositoryPath 'C:\...' is a home or root directory; name a directory of its own for the copy")]
    [InlineData("""{ "hosts": { "ssh": { "vps": { "repositoryPath": "\\\\?\\C:\\..." } } } }""", @"repositoryPath '\\?\C:\...' is a home or root directory; name a directory of its own for the copy")]
    [InlineData("""{ "hosts": { "ssh": { "vps": { "repositoryPath": "\\\\machine.invalid\\share\\ " } } } }""", @"repositoryPath '\\machine.invalid\share\ ' is a home or root directory; name a directory of its own for the copy")]
    [InlineData("""{ "hosts": { "ssh": { "vps": { "repositoryPath": "~/..." } } } }""", "repositoryPath '~/...' is a home or root directory; name a directory of its own for the copy")]
    [InlineData("""{ "hosts": { "ssh": { "vps": { "repositoryPath": "~/. " } } } }""", "repositoryPath '~/. ' is a home or root directory; name a directory of its own for the copy")]
    [InlineData("""{ "hosts": { "ssh": { "vps": { "repositoryPath": "~/.../" } } } }""", @"repositoryPath '~/.../' names a place Windows reads as another wherever it is read whole - a last name ending in a dot or a space, or a name after \\?\ that Windows reads otherwise without it; name a directory whose names Windows keeps as they are spelt")]
    [InlineData("""{ "hosts": { "ssh": { "vps": { "repositoryPath": "~/ /" } } } }""", @"repositoryPath '~/ /' names a place Windows reads as another wherever it is read whole - a last name ending in a dot or a space, or a name after \\?\ that Windows reads otherwise without it; name a directory whose names Windows keeps as they are spelt")]
    [InlineData("""{ "hosts": { "ssh": { "vps": { "repositoryPath": "C:\\ \\" } } } }""", @"repositoryPath 'C:\ \' names a place Windows reads as another wherever it is read whole - a last name ending in a dot or a space, or a name after \\?\ that Windows reads otherwise without it; name a directory whose names Windows keeps as they are spelt")]
    [InlineData("""{ "hosts": { "ssh": { "vps": { "repositoryPath": "C:\\src\\...\\" } } } }""", @"repositoryPath 'C:\src\...\' names a place Windows reads as another wherever it is read whole - a last name ending in a dot or a space, or a name after \\?\ that Windows reads otherwise without it; name a directory whose names Windows keeps as they are spelt")]
    [InlineData("""{ "hosts": { "ssh": { "vps": { "repositoryPath": "\\\\?\\C:\\src\\repo." } } } }""", @"repositoryPath '\\?\C:\src\repo.' names a place Windows reads as another wherever it is read whole - a last name ending in a dot or a space, or a name after \\?\ that Windows reads otherwise without it; name a directory whose names Windows keeps as they are spelt")]
    [InlineData("""{ "hosts": { "ssh": { "vps": { "repositoryPath": "C:\\src\\repo " } } } }""", @"repositoryPath 'C:\src\repo ' names a place Windows reads as another wherever it is read whole - a last name ending in a dot or a space, or a name after \\?\ that Windows reads otherwise without it; name a directory whose names Windows keeps as they are spelt")]
    [InlineData("""{ "hosts": { "ssh": { "vps": { "repositoryPath": "C:\\src\\repo.." } } } }""", @"repositoryPath 'C:\src\repo..' names a place Windows reads as another wherever it is read whole - a last name ending in a dot or a space, or a name after \\?\ that Windows reads otherwise without it; name a directory whose names Windows keeps as they are spelt")]
    [InlineData("""{ "hosts": { "ssh": { "vps": { "repositoryPath": "/.../" } } } }""", @"repositoryPath '/.../' names a place Windows reads as another wherever it is read whole - a last name ending in a dot or a space, or a name after \\?\ that Windows reads otherwise without it; name a directory whose names Windows keeps as they are spelt")]
    [InlineData("""{ "hosts": { "ssh": { "vps": { "repositoryPath": "/ /" } } } }""", @"repositoryPath '/ /' names a place Windows reads as another wherever it is read whole - a last name ending in a dot or a space, or a name after \\?\ that Windows reads otherwise without it; name a directory whose names Windows keeps as they are spelt")]
    [InlineData("""{ "hosts": { "ssh": { "vps": { "repositoryPath": "\\\\?\\GLOBALROOT\\Device\\HarddiskVolume3\\work" } } } }""", @"repositoryPath '\\?\GLOBALROOT\Device\HarddiskVolume3\work' starts from a root its text cannot place, no drive's, share's or volume's; name the directory from a drive or a share")]
    [InlineData("""{ "hosts": { "ssh": { "vps": { "repositoryPath": "\\??\\GLOBALROOT\\Device\\HarddiskVolume3\\work" } } } }""", @"repositoryPath '\??\GLOBALROOT\Device\HarddiskVolume3\work' starts from a root its text cannot place, no drive's, share's or volume's; name the directory from a drive or a share")]
    [InlineData("""{ "hosts": { "ssh": { "vps": { "repositoryPath": "\\?work" } } } }""", @"repositoryPath '\?work' starts from a root its text cannot place, no drive's, share's or volume's; name the directory from a drive or a share")]
    [InlineData("""{ "hosts": { "wsl": { "Ubuntu": { "repositoryPath": "C:\\src\\repo" } } } }""", "start with ~/ for the home directory inside the distribution")]
    [InlineData("""{ "hosts": { "ssh": { "-oProxyCommand=x": { "repositoryPath": "/r" } } } }""", "is not a usable name")]
    [InlineData("""{ "hosts": { "wsl": { "my distro": { "repositoryPath": "/r" } } } }""", "is not a usable name")]
    [InlineData("""{ "hosts": { "ssh": { "vps": { "repositoryPath": "~/src/.." } } } }""", "has a '.' or '..' segment")]
    [InlineData("""{ "hosts": { "wsl": { "Ubuntu": { "repositoryPath": "/home/dev/./repo" } } } }""", "has a '.' or '..' segment")]
    public void Load_RejectsAHostThatCannotBeUsed(string json, string expected)
    {
        var exception = LoadInvalid(json);

        Assert.Contains(expected, exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("/home/dev/repo")]
    [InlineData("~/src/repo")]
    [InlineData("C:\\\\src\\\\repo")]
    [InlineData("D:/src/repo")]
    [InlineData("\\\\\\\\?\\\\C:\\\\src\\\\repo")]
    [InlineData("\\\\\\\\?\\\\Volume{00000000-0000-0000-0000-000000000000}\\\\src\\\\repo")]
    [InlineData("C:\\\\src\\\\repo.")]
    [InlineData("\\\\\\\\?\\\\C:\\\\src\\\\repo\\\\")]
    [InlineData("C:\\\\src\\\\a \\\\repo")]
    [InlineData("/srv/repo.")]
    public void Load_AcceptsAnSshRepositoryPath_ThatNamesItsDirectory(string path)
    {
        var config = LoadValid($$"""{ "sshItems": ["vps"], "hosts": { "ssh": { "vps": { "repositoryPath": "{{path}}" } } } }""");

        Assert.True(config.Hosts.Ssh.ContainsKey("vps"));
    }

    /// <summary>
    /// A WSL distribution's repositoryPath is read as Linux reads it, never as Windows does: <c>//srv/repo</c> is Linux's
    /// <c>/srv/repo</c>, where Windows would read a share's root, and <c>~/...</c> and <c>~/.../</c> a directory in the home,
    /// which Windows would trim to the home itself.
    /// </summary>
    [Theory]
    [InlineData("//srv/repo")]
    [InlineData("~/...")]
    [InlineData("~/.../")]
    public void Load_AcceptsAWslRepositoryPath_ThatLinuxReadsAsItsDirectory(string path)
    {
        var config = LoadValid($$"""{ "wslDistros": ["Ubuntu"], "hosts": { "wsl": { "Ubuntu": { "repositoryPath": "{{path}}" } } } }""");

        Assert.Equal(path, config.Hosts.Wsl["Ubuntu"].RepositoryPath);
    }

    [Theory]
    [InlineData("""{ "hostOs": "beos", "hostProcessor": "x86_64", "processor": "arm64", "witness": { "command": ["w"], "pattern": "x" } }""", "emulator 'e' hostOs is 'beos'")]
    [InlineData("""{ "hostOs": "linux", "hostProcessor": "x86_64", "processor": "x86_64", "witness": { "command": ["w"], "pattern": "x" } }""", "which needs no emulator")]
    [InlineData("""{ "hostOs": "linux", "hostProcessor": "x86_64", "processor": "arm64", "launcher": [], "witness": { "command": ["w"], "pattern": "x" } }""", "launcher is empty")]
    [InlineData("""{ "hostOs": "linux", "hostProcessor": "x86_64", "processor": "arm64", "phases": ["deploy"], "witness": { "command": ["w"], "pattern": "x" } }""", "phases names 'deploy'")]
    [InlineData("""{ "hostOs": "linux", "hostProcessor": "x86_64", "processor": "arm64", "phases": [], "witness": { "command": ["w"], "pattern": "x" } }""", "phases is given empty, which is never read as the test phase alone: list test, build or both")]
    [InlineData("""{ "hostOs": "linux", "hostProcessor": "x86_64", "processor": "arm64", "witness": { "command": [], "pattern": "x" } }""", "witness has an empty command")]
    [InlineData("""{ "hostOs": "linux", "hostProcessor": "x86_64", "processor": "arm64", "witness": { "command": ["w"], "pattern": "(" } }""", "witness.pattern is not a valid regular expression")]
    [InlineData("""{ "hostOs": "linux", "hostProcessor": "x86_64", "processor": "arm64", "tool": "qemu", "witness": { "command": ["w"], "pattern": "x" } }""", "names tool 'qemu', which is not declared")]
    [InlineData("""{ "hostOs": "linux", "hostProcessor": "x86_64", "processor": "arm64", "requires": [" "], "witness": { "command": ["w"], "pattern": "x" } }""", "requires contains a blank entry")]
    [InlineData("""{ "hostOs": "linux", "hostProcessor": "x86_64", "processor": "arm64", "launcher": ["./qemu-aarch64"], "witness": { "command": ["w"], "pattern": "x" } }""", "launcher './qemu-aarch64' must be a program name, looked up on the PATH, or an absolute path")]
    [InlineData("""{ "hostOs": "windows", "hostProcessor": "arm64", "processor": "x86_64", "launcher": ["tools\\prism.exe"], "witness": { "command": ["w"], "pattern": "x" } }""", "launcher 'tools\\prism.exe' must be a program name")]
    [InlineData("""{ "hostOs": "windows", "hostProcessor": "arm64", "processor": "x86_64", "launcher": ["C:prism.exe"], "witness": { "command": ["w"], "pattern": "x" } }""", "launcher 'C:prism.exe' must be a program name")]
    [InlineData("""{ "hostOs": "linux", "hostProcessor": "x86_64", "processor": "arm64", "witness": { "command": ["bin/uname"], "pattern": "x" } }""", "witness 'bin/uname' must be a program name")]
    [InlineData("""{ "hostOs": "linux", "hostProcessor": "x86_64", "processor": "arm64", "requires": ["~/sysroot"], "witness": { "command": ["w"], "pattern": "x" } }""", "requires '~/sysroot' must be a program name")]
    [InlineData("""{ "hostOs": "linux", "hostProcessor": "x86_64", "processor": "arm64", "launcher": ["qemu-aarch64"], "witness": { "command": ["uname", "-m"], "pattern": "x" } }""", "witness 'uname' must be an absolute path: behind a launcher it is found by the launcher")]
    public void Load_RejectsAnEmulatorThatCannotWork(string emulator, string expected)
    {
        var exception = LoadInvalid($$"""{ "emulators": { "e": {{emulator}} } }""");

        Assert.Contains(expected, exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("qemu-aarch64")]
    [InlineData("/usr/bin/qemu-aarch64")]
    [InlineData("C:/Tools/qemu-aarch64.exe")]
    [InlineData("C:\\\\Tools\\\\qemu-aarch64.exe")]
    public void Load_AcceptsAnEmulatorProgram_NamedOrGivenByAnAbsolutePath(string program)
    {
        var config = LoadValid($$"""
            { "emulators": { "e": {
                "hostOs": "linux", "hostProcessor": "x86_64", "processor": "arm64",
                "launcher": ["{{program}}"], "requires": ["{{program}}"],
                "witness": { "command": ["/opt/arm64/uname"], "pattern": "x" } } } }
            """);

        Assert.True(config.Emulators.ContainsKey("e"));
    }

    [Fact]
    public void Load_AcceptsAWitnessNamedWithoutAPath_WhenNoLauncherStandsBeforeIt()
    {
        // With no launcher the witness is started like any program, so it is looked up on the PATH.
        var config = LoadValid("""
            { "emulators": { "prism": {
                "hostOs": "windows", "hostProcessor": "arm64", "processor": "x86_64",
                "witness": { "command": ["x64-witness"], "pattern": "x" } } } }
            """);

        Assert.Null(config.Emulators["prism"].Launcher);
    }

    [Theory]
    [InlineData("""{ "commit": { "template": "{area}: {summary}", "variables": { "area": {} } } }""", "commit.template uses {summary}, which is not declared")]
    [InlineData("""{ "commit": { "template": "{area}: fix", "variables": { "area": {}, "scope": {} } } }""", "commit.variables 'scope' is never used")]
    [InlineData("""{ "commit": { "variables": { "area": {} } } }""", "there is no commit.template to use them")]
    [InlineData("""{ "commit": { "template": "{area}", "variables": { "area": { "required": true, "default": "core" } } } }""", "is required and has a default")]
    [InlineData("""{ "commit": { "template": "{1area}", "variables": { "1area": {} } } }""", "commit.variables '1area' must be letters")]
    [InlineData("""{ "commit": { "template": " " } }""", "commit.template is blank")]
    [InlineData("""{ "commit": { "template": "{area: fix", "variables": { "area": {} } } }""", "commit.template is not written whole: the placeholder at column 1 of line 1 is never closed")]
    public void Load_RejectsACommitPolicyThatCannotWork(string json, string expected)
    {
        var exception = LoadInvalid(json);

        Assert.Contains(expected, exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Load_AcceptsACommitTemplate_WhoseEveryPlaceholderIsDeclared()
    {
        var config = LoadValid("""
            { "commit": { "template": "{area}: {summary}", "variables": { "area": { "required": true }, "summary": { "default": "update" } } } }
            """);

        Assert.Equal(2, config.Commit.Variables.Count);
    }

    [Theory]
    [InlineData("""{ "sync": { "exclude": ["../outside"] } }""", "sync.exclude entry '../outside'")]
    [InlineData("""{ "sync": { "neverTransfer": ["/etc"] } }""", "sync.neverTransfer entry '/etc'")]
    [InlineData("""{ "sync": { "exclude": [""] } }""", "sync.exclude entry ''")]
    public void Load_RejectsASyncPathOutsideTheTree(string json, string expected)
    {
        var exception = LoadInvalid(json);

        Assert.Contains(expected, exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A configured path that climbs out of the tree is refused as outside it, and every other problem it has is said
    /// beside that, in the order the file is checked, as released: a '*' the list does not understand, a doubled
    /// separator. A '..' alone is said once - it is no misspelling to the lists' spelling rule - and a rule that left
    /// a climbing entry unchecked to keep it so dropped every other reason with it.
    /// </summary>
    [Theory]
    [InlineData(
        """{ "sync": { "exclude": ["../cache/*"] } }""",
        "sync.exclude entry '../cache/*' must be a relative path inside the tree, without '..'",
        "sync.exclude names '../cache/*', which holds '*', which is only understood as a leading '**/' meaning that name at any depth")]
    [InlineData(
        """{ "sync": { "neverTransfer": ["../{.env,secrets}"], "exclude": ["{a,b}"] }, "lineEndings": { "exclude": ["docs/{x,y}"] } }""",
        "sync.neverTransfer entry '../{.env,secrets}' must be a relative path inside the tree, without '..'",
        "sync.neverTransfer names '../{.env,secrets}', which holds a choice '{a,b}', which a list of paths does not read: write one entry each",
        "sync.exclude names '{a,b}', which holds a choice '{a,b}', which a list of paths does not read: write one entry each",
        "lineEndings.exclude names 'docs/{x,y}', which holds a choice '{a,b}', which a list of paths does not read: write one entry each")]
    [InlineData(
        """{ "worktrees": { "root": "../a//b" } }""",
        "worktrees.root entry '../a//b' must be a relative path inside the tree, without '..'",
        "worktrees.root names '../a//b', which holds a '.' segment or a doubled separator, which the file system reads past and a comparison of paths never does; write '../a/b'")]
    [InlineData(
        """{ "mutations": { "registry": "../t//arms.registry" } }""",
        "mutations.registry entry '../t//arms.registry' must be a relative path inside the tree, without '..'",
        "mutations.registry names '../t//arms.registry', which holds a '.' segment or a doubled separator, which the file system reads past and a comparison of paths never does; write '../t/arms.registry'")]
    [InlineData(
        """{ "sync": { "exclude": ["../outside"] } }""",
        "sync.exclude entry '../outside' must be a relative path inside the tree, without '..'")]
    public void Load_RefusesAPathThatClimbsOut_WithEveryOtherProblemItHas(string json, params string[] problems)
    {
        var exception = LoadInvalid(json);
        const string Listed = "  - ";

        Assert.Equal(
            problems,
            exception.Message.Split(Environment.NewLine).Where(line => line.StartsWith(Listed, StringComparison.Ordinal)).Select(line => line[Listed.Length..]));
    }

    /// <summary>
    /// A worktrees root or a sync path spelled with a '.' segment or a doubled separator inside it is
    /// compared as written - by sync's lists, and by init's ignore rule for the root - and so would
    /// withhold and ignore nothing it names: refused, with the one spelling to write.
    /// </summary>
    [Theory]
    [InlineData("""{ "worktrees": { "root": ".harness-config/./worktrees" } }""", "worktrees.root names '.harness-config/./worktrees'", ".harness-config/worktrees")]
    [InlineData("""{ "sync": { "neverTransfer": ["build//x"] } }""", "sync.neverTransfer names 'build//x'", "build/x")]
    [InlineData("""{ "sync": { "exclude": ["docs/./old"] } }""", "sync.exclude names 'docs/./old'", "docs/old")]
    public void Load_RejectsAPathSpelledTwoWays_NamingTheOneSpelling(string json, string named, string spelling)
    {
        var exception = LoadInvalid(json);

        Assert.Contains(named, exception.Message, StringComparison.Ordinal);
        Assert.Contains($"write '{spelling}'", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A worktrees root that is the tree itself is refused as that, and only as that: it is no path
    /// spelled two ways, and a line saying to write '' would send the reader nowhere.
    /// </summary>
    [Theory]
    [InlineData(".")]
    [InlineData("./")]
    public void Load_RejectsAWorktreesRootThatIsTheTreeItself_AsThatAlone(string root)
    {
        var exception = LoadInvalid($$"""{ "worktrees": { "root": "{{root}}" } }""");

        Assert.Contains("worktrees.root cannot be the repository root itself", exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("doubled separator", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A worktrees root that is git's own directory, the orchestrators directory or a slot a tree keeps its own copies
    /// in, or is inside one, is refused: worktrees made there would mix with git's records, an orchestrator's, or a
    /// sweep's workers and a leg's copies.
    /// </summary>
    [Theory]
    [InlineData(".orchestrators")]
    [InlineData(".orchestrators/trees")]
    [InlineData(".Orchestrators")]
    [InlineData(".git")]
    [InlineData(".git/worktrees")]
    [InlineData(".m")]
    [InlineData(".m/trees")]
    [InlineData(".mutations")]
    [InlineData(".mutations/trees")]
    [InlineData(".legs")]
    [InlineData(".Legs/trees")]
    public void Load_RejectsAWorktreesRootThatIsOrIsInsideGitTheOrchestratorsDirectoryOrASlot(string root)
    {
        var exception = LoadInvalid($$"""{ "worktrees": { "root": "{{root}}" } }""");

        Assert.Contains($"worktrees.root names '{root}', which is or is inside '", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Load_RejectsAnUnsupportedVersion()
    {
        var exception = LoadInvalid("""{ "version": 99 }""");

        Assert.Contains("version 99", exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{ "defaults": { "buildCores": 0 } }""", "defaults.buildCores")]
    [InlineData("""{ "defaults": { "testCores": -1 } }""", "defaults.testCores")]
    [InlineData("""{ "defaults": { "maxParallelLegs": 0 } }""", "defaults.maxParallelLegs")]
    [InlineData("""{ "hosts": { "local": { "buildCores": 0 } } }""", "hosts.local buildCores")]
    [InlineData("""{ "hosts": { "ssh": { "vps": { "repositoryPath": "/r", "testCores": 0 } } } }""", "hosts.ssh 'vps' testCores")]
    public void Load_RejectsACoreCountBelowOne(string json, string setting)
    {
        var exception = LoadInvalid(json);

        Assert.Contains(setting, exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Load_RejectsATestSectionThatDeclaresNoInvocation()
    {
        var exception = LoadInvalid("""
            { "projects": [ { "name": "main", "type": "cmake", "test": {} } ] }
            """);

        Assert.Contains("declares no invocation", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Load_RejectsASuccessPatternThatIsNotARegularExpression()
    {
        // Found at load this is a clear message; found mid-run, a crash in an unrelated phase.
        var exception = LoadInvalid("""
            { "projects": [ { "name": "main", "type": "cmake", "test": { "all": { "runner": "ctest", "successPattern": "(" } } } ] }
            """);

        Assert.Contains("not a valid regular expression", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// What a failed run keeps as evidence could name none if it left the build directory, named the build directory
    /// itself or a directory besides it, or spelled a pattern no reader reads: refused when the file is read, naming
    /// the key, before a run has spent its build on evidence it could never keep.
    /// </summary>
    [Theory]
    [InlineData("""{ "projects": [ { "name": "main", "type": "cmake", "test": { "all": { "runner": "ctest", "successPattern": "x", "keepOnFailure": [] } } } ] }""", "test.all.keepOnFailure is given empty")]
    [InlineData("""{ "projects": [ { "name": "main", "type": "cmake", "test": { "all": { "runner": "ctest", "successPattern": "x", "keepOnFailure": ["C:/evidence"] } } } ] }""", "test.all.keepOnFailure entry 'C:/evidence' must be a relative path inside the build directory")]
    [InlineData("""{ "projects": [ { "name": "main", "type": "cmake", "test": { "all": { "runner": "ctest", "successPattern": "x", "keepOnFailure": ["../out"] } } } ] }""", "test.all.keepOnFailure entry '../out' must be a relative path inside the build directory")]
    [InlineData("""{ "projects": [ { "name": "main", "type": "cmake", "test": { "all": { "runner": "ctest", "successPattern": "x", "keepOnFailure": ["."] } } } ] }""", "test.all.keepOnFailure names '.', which is the build directory itself")]
    [InlineData("""{ "projects": [ { "name": "main", "type": "cmake", "test": { "all": { "runner": "ctest", "successPattern": "x", "keepOnFailure": ["{buildDir}"] } } } ] }""", "test.all.keepOnFailure names '{buildDir}', which is the build directory itself")]
    [InlineData("""{ "projects": [ { "name": "main", "type": "cmake", "test": { "all": { "runner": "ctest", "successPattern": "x", "keepOnFailure": ["{buildDir}/."] } } } ] }""", "test.all.keepOnFailure names '{buildDir}/.', which is the build directory itself")]
    [InlineData("""{ "projects": [ { "name": "main", "type": "cmake", "test": { "windows": { "keepOnFailure": ["{treeDir}/out"] } } } ] }""", "test.windows.keepOnFailure names '{treeDir}', which is not under the build directory")]
    [InlineData("""{ "projects": [ { "name": "main", "type": "cmake", "test": { "all": { "runner": "ctest", "successPattern": "x", "keepOnFailure": ["out//report.json"] } } } ] }""", "test.all.keepOnFailure names 'out//report.json', which holds a '.' segment or a doubled separator")]
    [InlineData("""{ "projects": [ { "name": "main", "type": "cmake", "test": { "all": { "runner": "ctest", "successPattern": "x", "keepOnFailure": ["out/**x"] } } } ] }""", "which holds '**' inside a segment")]
    [InlineData("""{ "projects": [ { "name": "main", "type": "cmake", "test": { "all": { "runner": "ctest", "successPattern": "x", "keepOnFailure": ["out"], "keepOnFailureCapBytes": 0 } } } ] }""", "test.all.keepOnFailureCapBytes must be at least 1 byte, found 0")]
    [InlineData("""{ "projects": [ { "name": "main", "type": "cmake", "test": { "all": { "runner": "ctest", "successPattern": "x", "keepOnFailure": ["out/*.{log,xml"] } } } ] }""", "test.all.keepOnFailure names 'out/*.{log,xml', which holds a '{' no '}' closes")]
    [InlineData("""{ "projects": [ { "name": "main", "type": "cmake", "test": { "all": { "runner": "ctest", "successPattern": "x", "keepOnFailure": ["!out"] } } } ] }""", "test.all.keepOnFailure names '!out', which begins with '!'")]
    [InlineData("""{ "projects": [ { "name": "main", "type": "cmake", "test": { "all": { "runner": "ctest", "successPattern": "x", "keepOnFailure": ["out/{a,{b,c}}"] } } } ] }""", "test.all.keepOnFailure names 'out/{a,{b,c}}', which holds a '{' no '}' closes: write a choice '{a,b}', or '?' where the character is part of a name - a brace written twice is one here")]
    [InlineData("""{ "projects": [ { "name": "main", "type": "cmake", "test": { "all": { "runner": "ctest", "successPattern": "x" }, "inputs": ["fixtures/*.[jx"] } } ] }""", "test.inputs names 'fixtures/*.[jx', which holds a '[' no ']' of the same name closes")]
    [InlineData("""{ "projects": [ { "name": "main", "type": "cmake", "test": { "all": { "runner": "ctest", "successPattern": "x", "keepOnFailure": ["{buildDir}/{a,}"] } } } ] }""", "test.all.keepOnFailure names '{buildDir}/{a,}', which holds nothing with one of its alternatives written in its place")]
    [InlineData("""{ "projects": [ { "name": "main", "type": "cmake", "test": { "all": { "runner": "ctest", "successPattern": "x" }, "inputs": ["!gen/*.json"] } } ] }""", "test.inputs names '!gen/*.json', which begins with '!'")]
    public void Load_RejectsKeepOnFailureThatCouldNameNoEvidence(string json, string fragment)
    {
        var exception = LoadInvalid(json);

        Assert.Contains(fragment, exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A test invocation's <c>results</c> names the files that hold the runner's structured results, under the directory
    /// the harness makes empty for each run of it, as the keep's paths are under the build directory: a path anywhere else
    /// - the build directory, which every earlier run wrote too - could be any run's, and is refused when the file is read,
    /// as a path that could never name a file is. The run's results directory is neither evidence under the build directory
    /// nor where a runner starts.
    /// </summary>
    [Theory]
    [InlineData("""{ "projects": [ { "name": "main", "type": "cmake", "test": { "all": { "runner": "ctest", "successPattern": "x", "results": [] } } } ] }""", "test.all.results is given empty")]
    [InlineData("""{ "projects": [ { "name": "main", "type": "cmake", "test": { "all": { "runner": "ctest", "successPattern": "x", "results": ["../out.trx"] } } } ] }""", "test.all.results entry '../out.trx' must be a relative path inside the run's results directory")]
    [InlineData("""{ "projects": [ { "name": "main", "type": "cmake", "test": { "all": { "runner": "ctest", "successPattern": "x", "results": ["{resultsDir}"] } } } ] }""", "test.all.results names '{resultsDir}', which is the run's results directory itself")]
    [InlineData("""{ "projects": [ { "name": "main", "type": "cmake", "test": { "all": { "runner": "ctest", "successPattern": "x", "results": ["{resultsDir}/."] } } } ] }""", "test.all.results names '{resultsDir}/.', which is the run's results directory itself")]
    [InlineData("""{ "projects": [ { "name": "main", "type": "cmake", "test": { "all": { "runner": "ctest", "successPattern": "x", "results": ["{buildDir}/*.trx"] } } } ] }""", "test.all.results names '{buildDir}', which is not under the run's results directory")]
    [InlineData("""{ "projects": [ { "name": "main", "type": "cmake", "test": { "windows": { "results": ["{treeDir}/out.trx"] } } } ] }""", "test.windows.results names '{treeDir}', which is not under the run's results directory")]
    [InlineData("""{ "projects": [ { "name": "main", "type": "cmake", "test": { "all": { "runner": "ctest", "successPattern": "x", "results": ["out/**x"] } } } ] }""", "which holds '**' inside a segment")]
    [InlineData("""{ "projects": [ { "name": "main", "type": "cmake", "test": { "all": { "runner": "ctest", "successPattern": "x", "keepOnFailure": ["{resultsDir}/junit.xml"] } } } ] }""", "test.all.keepOnFailure names '{resultsDir}', which is not under the build directory")]
    [InlineData("""{ "projects": [ { "name": "main", "type": "cmake", "test": { "all": { "runner": "ctest", "successPattern": "x", "workingDirectory": "{resultsDir}/run" } } } ] }""", "test.all.workingDirectory names '{resultsDir}', which is where the runner writes its results, never where it starts")]
    [InlineData("""{ "projects": [ { "name": "main", "type": "cmake", "test": { "all": { "runner": "ctest", "successPattern": "x", "results": ["{resultsDir}/*.trx", "junit.xml"] } } } ] }""", null)]
    public void Load_HoldsResultsToTheRunsResultsDirectory(string json, string? refused)
    {
        if (refused is null)
        {
            Assert.NotNull(LoadValid(json));

            return;
        }

        Assert.Contains(refused, LoadInvalid(json).Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A test invocation may name a WSL item's distribution, <c>{distribution.&lt;item&gt;}</c>, for an item wslDistros
    /// declares, matched ignoring case as the item is; one it does not declare is refused when the file is read, naming
    /// the declared ones - never left to a leg's build to find nothing there.
    /// </summary>
    [Theory]
    [InlineData("""["-d", "{distribution.Debian}"]""", "test.all.args names '{distribution.Debian}', and no WSL item 'Debian' is declared under wslDistros: the declared ones are 'Ubuntu'.")]
    [InlineData("""["-d", "{distribution.ubuntu}", "{distribution}"]""", null)]
    public void Load_AWslItemsDistributionNamed_IsOneWslDistrosDeclares(string args, string? refused)
    {
        var json = $$"""
            {
              "buildConfigs": { "debug": {} },
              "wslDistros": ["Ubuntu"],
              "hosts": { "wsl": { "Ubuntu": { "repositoryPath": "/home/dev/repo" } } },
              "projects": [ { "name": "main", "type": "cmake", "test": { "all": { "runner": "ctest", "successPattern": "x", "args": {{args}} } } } ]
            }
            """;

        if (refused is null)
        {
            Assert.Equal(["-d", "{distribution.ubuntu}", "{distribution}"], LoadValid(json).Projects.Single().Test!.All!.Args);
        }
        else
        {
            Assert.Contains(refused, LoadInvalid(json).Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Load_KeepsWhatAFailedRunNames_UnderTheBuildDirectory()
    {
        var config = LoadValid("""
            {
              "projects": [
                {
                  "name": "main",
                  "type": "cmake",
                  "test": {
                    "all": { "runner": "ctest", "successPattern": "x", "keepOnFailure": ["{buildDir}/corpus-out"], "keepOnFailureCapBytes": 1048576 }
                  }
                }
              ]
            }
            """);

        var invocation = config.Projects.Single().Test!.All!;

        Assert.Equal(["{buildDir}/corpus-out"], invocation.KeepOnFailure);
        Assert.Equal(1048576, invocation.KeepOnFailureCapBytes);
    }

    /// <summary>
    /// A cap on what keepOnFailure keeps is read only where an invocation it applies to keeps something: given where none
    /// does - no list anywhere, a system's own cap where only another system keeps, or 'all's where every system that
    /// keeps gives a cap of its own - it is refused, naming what it needs, for a key that loads is a key that is read.
    /// A cap where a list stands beside it, or 'all's list a system's cap applies to, loads.
    /// </summary>
    [Fact]
    public void AKeepOnFailureCap_WhereNoListItAppliesTo_IsRefused()
    {
        static IReadOnlyList<string> Problems(TestConfig test)
            => HarnessConfigValidator.Validate(new HarnessConfig { Projects = [new ProjectConfig { Name = "main", Type = "cmake", Test = test }] });

        static string Refused(string section)
            => $"project 'main' test.{section}.keepOnFailureCapBytes caps what keepOnFailure keeps, and no keepOnFailure it applies to names a path; "
                + "name what a failed run keeps in keepOnFailure, or leave the cap out";

        TestInvocation Ran(List<string>? keep = null, long? cap = null)
            => new() { Runner = "ctest", SuccessPattern = "x", KeepOnFailure = keep, KeepOnFailureCapBytes = cap };

        Assert.Equal([Refused("all")], Problems(new TestConfig { All = Ran(cap: 1024) }));
        Assert.Equal([Refused("windows")], Problems(new TestConfig { All = Ran(), Windows = new TestInvocation { KeepOnFailureCapBytes = 10 }, Linux = new TestInvocation { KeepOnFailure = ["out"] } }));
        Assert.Equal(
            [Refused("all")],
            Problems(new TestConfig
            {
                All = Ran(cap: 1024),
                Windows = new TestInvocation { KeepOnFailure = ["out"], KeepOnFailureCapBytes = 10 },
                Linux = new TestInvocation { KeepOnFailure = ["out"], KeepOnFailureCapBytes = 10 },
                Macos = new TestInvocation { KeepOnFailure = ["out"], KeepOnFailureCapBytes = 10 },
            }));

        Assert.Empty(Problems(new TestConfig { All = Ran(["out"], 1024) }));
        Assert.Empty(Problems(new TestConfig { All = Ran(["out"]), Windows = new TestInvocation { KeepOnFailureCapBytes = 10 } }));
        Assert.Empty(Problems(new TestConfig { All = Ran(cap: 1024), Linux = new TestInvocation { KeepOnFailure = ["out"] } }));
    }

    /// <summary>
    /// An entry naming a directory nothing fills in is refused with the one sentence every setting's unknown name is
    /// refused with, naming the key - and nothing else is said of it.
    /// </summary>
    [Fact]
    public void AKeepOnFailureEntryNamingNothingAPlaceholderFills_IsRefusedNamingTheKey()
    {
        var problems = HarnessConfigValidator.Validate(new HarnessConfig
        {
            Projects = [new ProjectConfig { Name = "main", Type = "cmake", Test = new TestConfig { All = new TestInvocation { Runner = "ctest", SuccessPattern = "x", KeepOnFailure = ["{nowhere}/out"] } } }],
        });

        var unknown = Assert.Throws<DssHarness.Core.Results.HarnessException>(() => DssHarness.Core.Execution.LegPathNames.RefuseUnknown("{nowhere}/out", "project 'main' test.all.keepOnFailure"));

        Assert.StartsWith("project 'main' test.all.keepOnFailure names '{nowhere}'", unknown.Message, StringComparison.Ordinal);
        Assert.Equal([unknown.Message], problems);
    }

    /// <summary>
    /// An entry that names a drive - <c>C:x.log</c>, which Windows reads against that drive's current directory - is
    /// rooted, refused as every keepOnFailure entry outside the build directory is, on every system: the configuration
    /// is shared.
    /// </summary>
    [Fact]
    public void ADriveRelativeKeepOnFailureEntry_IsRefusedAsRooted()
    {
        var problems = HarnessConfigValidator.Validate(new HarnessConfig
        {
            Projects = [new ProjectConfig { Name = "main", Type = "cmake", Test = new TestConfig { All = new TestInvocation { Runner = "ctest", SuccessPattern = "x", KeepOnFailure = ["C:x.log"] } } }],
        });

        Assert.Equal(["project 'main' test.all.keepOnFailure entry 'C:x.log' must be a relative path inside the build directory, without '..'"], problems);
    }

    [Fact]
    public void Defaults_AreUsable_WithoutAnyConfiguration()
    {
        var config = new HarnessConfig();

        Assert.Equal(6, HarnessDefaults.DefaultCores);
        Assert.Equal(HarnessDefaults.DefaultCores, config.Defaults.BuildCores);
        Assert.Equal(HarnessDefaults.DefaultCores, config.Defaults.TestCores);
        Assert.Null(config.Defaults.MaxParallelLegs);
        Assert.Null(config.Worktrees.MaxNameLength);
        Assert.True(config.Commit.SignOff);
        Assert.Empty(HarnessConfigValidator.Validate(config));
    }

    [Fact]
    public void TheSyncFloor_CannotBeRemovedByConfiguration()
    {
        // A floor held as a default value would be replaced by whatever list the file
        // declares, including an empty one, and sync would then carry .git and ssh secrets.
        var emptied = LoadValid("""{ "sync": { "neverTransfer": [] } }""");
        var replaced = LoadValid("""{ "sync": { "neverTransfer": ["out"] } }""");

        Assert.Equal(SyncConfig.NeverTransferFloor, emptied.Sync.EffectiveNeverTransfer);
        Assert.Equal([.. SyncConfig.NeverTransferFloor, "out"], replaced.Sync.EffectiveNeverTransfer);
        Assert.Contains(".git", SyncConfig.NeverTransferFloor);

        // The harness's own state is withheld by code rather than by that list, so emptying the list
        // reaches it no more than it reaches .git: a host's credentials are neither sent nor deleted.
        var exclusions = new DssHarness.Core.Sync.SyncExclusions(emptied.Sync, emptied.Worktrees.Root);

        foreach (var local in new[] { ".git/config", ".harness-config/sshItems/vps/.env", ".harness-config/runner/.secrets/ci.env" })
        {
            Assert.True(exclusions.IsWithheldFromTransfer(local), $"'{local}' should never be sent");
            Assert.True(exclusions.IsProtectedFromDeletion(local), $"'{local}' should never be deleted");
        }
    }

    [Fact]
    public void SaveThenLoad_PreservesTheLegIntegritySettings()
    {
        using var temp = new TempDirectory();
        var store = CreateStore();
        var path = temp.Combine("config.json");

        var original = new HarnessConfig
        {
            Defaults = new HarnessDefaults
            {
                DurationWarningFactor = 2.5,
                ClockStepToleranceMilliseconds = 500,
                ProcessSampleSeconds = 2,
            },
            Contention = new ContentionConfig { BuildTools = ["ninja"], SharedResourceTools = ["compiler-daemon"] },
            SshItems = ["mac"],
            Hosts = new HostsConfig
            {
                Ssh =
                {
                    ["mac"] = new SshHostConfig
                    {
                        RepositoryPath = "/Users/dev/repo",
                        KeepAwake = ["caffeinate", "-dimsu", "-w", "{pid}"],
                        ConnectTimeoutSeconds = 10,
                        KeepAliveSeconds = 15,
                    },
                },
            },
            Projects =
            {
                new ProjectConfig
                {
                    Name = "main",
                    Type = "cmake",
                    BuildOutputs = ["bin/tool"],
                    Test = new TestConfig
                    {
                        Inputs = ["config/**"],
                        All = new TestInvocation
                        {
                            Runner = "ctest",
                            CoresArgs = ["-j", "{cores}"],
                            CoresEnv = ["CTEST_PARALLEL_LEVEL"],
                            SuccessPattern = "tests passed",
                            CountPattern = @"out of (?<total>\d+)",
                        },
                    },
                },
            },
        };

        store.Save(path, original);
        var loaded = store.Load(path);

        Assert.Equal(2.5, loaded.Defaults.DurationWarningFactor);
        Assert.Equal(500, loaded.Defaults.ClockStepToleranceMilliseconds);
        Assert.Equal(2, loaded.Defaults.ProcessSampleSeconds);
        Assert.Equal(["ninja"], loaded.Contention.BuildTools);
        Assert.Equal(["compiler-daemon"], loaded.Contention.SharedResourceTools);
        Assert.Equal(["caffeinate", "-dimsu", "-w", "{pid}"], loaded.Hosts.Ssh["mac"].KeepAwake);
        Assert.Equal(10, loaded.Hosts.Ssh["mac"].ConnectTimeoutSeconds);
        Assert.Equal(15, loaded.Hosts.Ssh["mac"].KeepAliveSeconds);

        var project = Assert.Single(loaded.Projects);
        Assert.Equal(["bin/tool"], project.BuildOutputs);
        Assert.Equal(["config/**"], project.Test?.Inputs);
        Assert.Equal(["-j", "{cores}"], project.Test?.All?.CoresArgs);
        Assert.Equal(["CTEST_PARALLEL_LEVEL"], project.Test?.All?.CoresEnv);
        Assert.Equal(@"out of (?<total>\d+)", project.Test?.All?.CountPattern);
    }

    [Fact]
    public void LegIntegrityDefaults_ApplyWithoutConfiguration()
    {
        var config = new HarnessConfig();
        var host = new SshHostConfig { RepositoryPath = "/srv/repo" };

        Assert.Equal(3.0, config.Defaults.DurationWarningFactor);
        Assert.Equal(2000, config.Defaults.ClockStepToleranceMilliseconds);
        Assert.Equal(5, config.Defaults.ProcessSampleSeconds);
        Assert.Contains("ctest", config.Contention.BuildTools);
        Assert.Contains("ninja", config.Contention.BuildTools);
        Assert.Empty(config.Contention.SharedResourceTools);
        Assert.Equal(25, host.ConnectTimeoutSeconds);
        Assert.Equal(30, host.KeepAliveSeconds);
        Assert.Null(host.KeepAwake);
    }

    [Theory]
    [InlineData("""{ "defaults": { "durationWarningFactor": 0.5 } }""", "defaults.durationWarningFactor")]
    [InlineData("""{ "defaults": { "clockStepToleranceMilliseconds": -1 } }""", "defaults.clockStepToleranceMilliseconds")]
    [InlineData("""{ "defaults": { "processSampleSeconds": 0 } }""", "defaults.processSampleSeconds")]
    [InlineData("""{ "contention": { "buildTools": ["ninja", " "] } }""", "contention.buildTools contains a blank name")]
    [InlineData("""{ "hosts": { "local": { "keepAwake": [] } } }""", "keepAwake has an empty command")]
    [InlineData("""{ "hosts": { "local": { "keepAwake": ["caffeinate", "-w", "{leg}"] } } }""", "keepAwake names '{leg}', which nothing fills in: it can hold only {pid}")]
    [InlineData("""{ "hosts": { "local": { "keepAwake": ["./awake.sh"] } } }""", "keepAwake './awake.sh' must be a program name")]
    [InlineData("""{ "hosts": { "ssh": { "vps": { "repositoryPath": "/r", "connectTimeoutSeconds": 0 } } } }""", "connectTimeoutSeconds")]
    [InlineData("""{ "hosts": { "ssh": { "vps": { "repositoryPath": "/r", "keepAliveSeconds": 0 } } } }""", "keepAliveSeconds")]
    [InlineData("""{ "projects": [ { "name": "main", "type": "cmake", "buildOutputs": ["../other/bin"] } ] }""", "buildOutputs entry '../other/bin'")]
    [InlineData("""{ "projects": [ { "name": "main", "type": "cmake", "buildOutputs": ["/abs/bin"] } ] }""", "buildOutputs entry '/abs/bin'")]
    [InlineData("""{ "projects": [ { "name": "main", "type": "cmake", "buildOutputs": ["C:/bin"] } ] }""", "buildOutputs entry 'C:/bin'")]
    public void Load_RejectsALegIntegritySettingThatCannotWork(string json, string expected)
    {
        var exception = LoadInvalid(json);

        Assert.Contains(expected, exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Load_RequiresASuccessPattern_OnEveryPlatformATestRunsOn()
    {
        // A zero exit code alone has been measured, three separate times, to mean nothing ran.
        var exception = LoadInvalid("""
            { "projects": [ { "name": "main", "type": "cmake", "test": { "all": { "runner": "ctest" } } } ] }
            """);

        Assert.Contains("no successPattern for windows, linux, macos", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Load_AcceptsPlatformSections_ThatSupplyWhatAllLeavesOut()
    {
        // Platform sections merge over 'all' field by field, so the requirement is checked on
        // the merged result rather than on each section alone.
        var config = LoadValid("""
            {
              "projects": [
                {
                  "name": "main",
                  "type": "cmake",
                  "test": {
                    "all": { "runner": "ctest" },
                    "windows": { "successPattern": "tests passed" },
                    "linux": { "successPattern": "tests passed" },
                    "macos": { "successPattern": "tests passed" }
                  }
                }
              ]
            }
            """);

        Assert.Equal("ctest", Assert.Single(config.Projects).Test?.All?.Runner);
    }

    [Fact]
    public void Load_RequiresARunner_ForAPlatformSectionThatStandsAlone()
    {
        var exception = LoadInvalid("""
            { "projects": [ { "name": "main", "type": "cmake", "test": { "linux": { "successPattern": "ok" } } } ] }
            """);

        Assert.Contains("names no runner for linux", exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{ "runner": "ctest", "successPattern": "" }""", "successPattern is empty")]
    [InlineData("""{ "runner": "ctest", "successPattern": "ok", "countPattern": "out of (\\d+)" }""", "no named group 'total'")]
    [InlineData("""{ "runner": "ctest", "successPattern": "ok", "countPattern": "(" }""", "countPattern is not a valid regular expression")]
    [InlineData("""{ "runner": "ctest", "successPattern": "ok", "coresArgs": ["-j", "8"] }""", "never uses {cores}")]
    [InlineData("""{ "runner": "ctest", "successPattern": "ok", "coresEnv": [""] }""", "coresEnv contains a blank variable name")]
    [InlineData("""{ "runner": "ctest", "successPattern": "ok", "testSet": " " }""", "testSet is blank; leave it out for the project's shared test set")]
    [InlineData("""{ "runner": "ctest", "successPattern": "ok", "excludeArg": "-LE", "excludeJoin": "|", "remoteExcludes": ["git-state", " "] }""", "remoteExcludes cannot reach the runner on windows, linux, macos: An exclusion was given empty, or as spaces alone")]
    [InlineData("""{ "runner": "ctest", "successPattern": "ok", "remoteExcludes": ["git-state"] }""", "remoteExcludes cannot reach the runner on windows, linux, macos: An exclusion was given, but the test settings declare no excludeArg")]
    [InlineData("""{ "runner": "ctest", "successPattern": "ok", "excludeArg": "-LE", "remoteExcludes": ["git-state"] }""", "with no excludeJoin it would take them apart, never leaving out what each names; declare \"excludeJoin\": \"|\"")]
    [InlineData("""{ "runner": "ctest", "successPattern": "ok", "args": ["--rerun-failed"], "excludeArg": "-LE", "excludeJoin": "|", "remoteExcludes": ["git-state"] }""", "run ctest with --rerun-failed")]
    [InlineData("""{ "runner": "ctest", "successPattern": "ok", "args": ["-U", "ON"], "excludeArg": "-LE", "excludeJoin": "|", "remoteExcludes": ["git-state"] }""", "run ctest with --union")]
    [InlineData("""{ "runner": "ctest", "successPattern": "ok", "args": ["-U", "ON", "-R", "unit"], "excludeArg": "-E", "excludeJoin": "|", "remoteExcludes": ["git_state"] }""", "run ctest with --union and -R")]
    [InlineData("""{ "runner": "ctest", "successPattern": "ok", "args": ["-L", "git-state"], "excludeArg": "-LE", "excludeJoin": "|", "remoteExcludes": ["git-state"] }""", "remoteExcludes cannot reach the runner on windows, linux, macos: -L 'git-state' in the test settings' args chooses only tests carrying a label that matches it, and the exclusion 'git-state', given with -LE, leaves every one of them out, so ctest would choose no test")]
    [InlineData("""{ "runner": "ctest", "successPattern": "ok", "filterArg": "-E" }""", "test on windows, linux, macos: filterArg '-E' leaves tests out to ctest, so --filter would run every test but those it names; declare an option that chooses them, such as '-R'")]
    [InlineData("""{ "runner": "ctest", "successPattern": "ok", "labelArg": "--label-exclude" }""", "test on windows, linux, macos: labelArg '--label-exclude' leaves tests out to ctest, so --label would run every test but those carrying it; declare '-L'")]
    [InlineData("""{ "runner": "ctest", "successPattern": "ok", "labelArg": "-R" }""", "test on windows, linux, macos: labelArg '-R' chooses tests by name to ctest, so --label would read a label as a name; declare '-L'")]
    [InlineData("""{ "runner": "ctest", "successPattern": "ok", "excludeArg": "-L" }""", "test on windows, linux, macos: excludeArg '-L' chooses tests to ctest, so --exclude would run only the tests it names; declare an option that leaves them out, such as '-LE'")]
    [InlineData("""{ "runner": "ctest", "successPattern": "ok", "excludeArg": "-LE", "excludeJoin": ";" }""", "test on windows, linux, macos: excludeJoin ';' joins nothing to ctest, which reads what it joins as one pattern holding ';', so joined exclusions would leave out no test; declare \"excludeJoin\": \"|\"")]
    [InlineData("""{ "runner": "ctest", "successPattern": "ok", "filterArg": "-R", "filterJoin": ";" }""", "test on windows, linux, macos: filterJoin ';' joins nothing to ctest, which reads what it joins as one regular expression holding ';', so joined filter units would not choose the tests any of them names; leave filterJoin out, and they reach it joined by '|'")]
    [InlineData("""{ "runner": "./unit", "successPattern": "ok", "filterArg": "--gtest_filter" }""", "test on windows, linux, macos: filterArg '--gtest_filter' is an option of GoogleTest's, which reads its value only after a '=': given it apart, it prints its help, runs no test and exits 0; declare '--gtest_filter='")]
    [InlineData("""{ "runner": "./unit", "successPattern": "ok", "filterArg": "--gtest_filter=", "filterJoin": "|" }""", "test on windows, linux, macos: filterJoin '|' joins nothing to GoogleTest, which reads what it joins as one filter holding '|', so joined filter units would not choose the tests any of them names; leave filterJoin out, and they reach it joined by ':'")]
    [InlineData("""{ "runner": "./unit", "successPattern": "ok", "excludeArg": "--gtest_filter=" }""", "test on windows, linux, macos: excludeArg '--gtest_filter=' chooses tests by name to GoogleTest, so --exclude would run only the tests it names; leave it out, for GoogleTest has no option of its own for that")]
    [InlineData("""{ "runner": "./unit", "successPattern": "ok", "labelArg": "--gtest_filter" }""", "test on windows, linux, macos: labelArg '--gtest_filter' chooses tests by name to GoogleTest, so --label would read a label as a name; leave it out, for GoogleTest has no option of its own for that")]
    [InlineData("""{ "runner": "ctest", "successPattern": "ok", "filterArg": "-R=" }""", "test on windows, linux, macos: filterArg '-R=' ends with a '=', which is for a runner that reads a value only after one, and this one's option is known as '-R' alone, which it reads a value after; declare '-R'")]
    [InlineData("""{ "runner": "ctest", "successPattern": "ok", "excludeArg": "-LE=" }""", "test on windows, linux, macos: excludeArg '-LE=' ends with a '='")]
    [InlineData("""{ "runner": "dart", "args": ["test"], "successPattern": "ok", "filterArg": "--name=" }""", "test on windows, linux, macos: filterArg '--name=' ends with a '='")]
    [InlineData("""{ "runner": "npx", "args": ["playwright", "test"], "successPattern": "ok", "filterArg": "--grep=" }""", "test on windows, linux, macos: filterArg '--grep=' ends with a '=', which is for a runner that reads a value only after one, and this one's option is known as '--grep' alone, which it reads a value after; declare '--grep'")]
    public void Load_RejectsATestInvocationThatCannotWork(string invocation, string expected)
    {
        var exception = LoadInvalid(
            $$"""{ "projects": [ { "name": "main", "type": "cmake", "test": { "all": {{invocation}} } } ] }""");

        Assert.Contains(expected, exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A shard form that could not list its tests, give a shard its own or say where a report goes is refused as the file
    /// is read, and so is a name nothing fills in there, whether another part of the form may hold it or not. One that can
    /// do each loads, whichever of its parts says where its report goes.
    /// </summary>
    [Theory]
    [InlineData("""{ "run": ["{units}"], "report": ["{resultsDir}"] }""", "its shard form has no list, the arguments that have its runner name each test and run none: without them nothing would show that its shards ran every test between them")]
    [InlineData("""{ "list": [], "run": ["{units}"], "report": ["{resultsDir}"] }""", "its shard form has no list, the arguments that have its runner name each test and run none: without them nothing would show that its shards ran every test between them")]
    [InlineData("""{ "list": ["--list={units}"], "run": ["{units}"], "report": ["{resultsDir}"] }""", "its shard form's list names '{units}', and nothing is filled in there; a brace it means is written twice")]
    [InlineData("""{ "list": ["--list"], "run": ["{units}", "{resultsDir}"], "report": ["{resultsDir}"] }""", "its shard form's run names '{resultsDir}', and it can hold only {units}, {shard}, {shards}")]
    [InlineData("""{ "list": ["--list"], "run": ["{units}"], "report": ["{resultsDir}/{shard}"] }""", "its shard form's report names '{shard}', and it can hold only {resultsDir}")]
    [InlineData("""{ "list": ["--list"], "run": ["{units}"], "env": { "OUT": "{buildDir}" }, "report": ["{resultsDir}"] }""", "its shard form's env names '{buildDir}', and it can hold only {units}, {shard}, {shards}, {resultsDir}")]
    [InlineData("""{ "list": ["--list"], "run": ["{shard}/{shards}"], "env": { "ONLY": "{{units}}" }, "report": ["{resultsDir}"] }""", "its shard form never names {units}, the file of the units a shard runs, so each shard would run every test; name it in the form's run or its env")]
    [InlineData("""{ "list": ["--list"], "run": ["{units}"], "env": { "BOTH": "{units} {resultsDir}" } }""", "nothing of it names {resultsDir}, where the report that shows what a process ran must go; name it in args, in its shard form's report, or in a value of the form's env that does not name {units}")]
    [InlineData("""{ "list": ["--list"], "run": ["{units}"], "report": ["--report={resultsDir}"] }""", null)]
    [InlineData("""{ "list": ["--list"], "env": { "ONLY": "{shard} of {shards}: {units}", "REPORT": "{resultsDir}/r.xml" } }""", null)]
    public void Load_RejectsAShardFormThatCannotWork(string form, string? problem)
    {
        var json = $$"""{ "projects": [ { "name": "main", "type": "cmake", "test": { "all": { "runner": "mytool", "successPattern": "ok", "shard": {{form}} } } } ] }""";

        if (problem is null)
        {
            Assert.Equal(["--list"], Assert.Single(LoadValid(json).Projects).Test!.All!.Shard!.List);

            return;
        }

        Assert.Contains($"test on windows, linux, macos: {problem}\n", LoadInvalid(json).Message + "\n", StringComparison.Ordinal);
    }

    /// <summary>A form is held to the args of each system it is for: where one's name a directory for its report and another's do not, the other is named.</summary>
    [Fact]
    public void Load_HoldsAShardFormToTheArgsOfEachSystem()
    {
        var exception = LoadInvalid("""
            {
              "projects": [
                {
                  "name": "main",
                  "type": "cmake",
                  "test": {
                    "all": { "runner": "mytool", "args": ["--report={resultsDir}"], "successPattern": "ok", "shard": { "list": ["--list"], "run": ["{units}"] } },
                    "macos": { "args": ["--all"] }
                  }
                }
              ]
            }
            """);

        Assert.Contains("test on macos: nothing of it names {resultsDir}", exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("test on windows", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// How --filter, --label and --exclude reach ctest is judged on each operating system's merged invocation, each
    /// problem said once with the systems it holds for; another runner's options are its own.
    /// </summary>
    [Fact]
    public void Load_RejectsAnOptionCtestWouldReadOtherwise_OnTheSystemsItHoldsFor()
    {
        var exception = LoadInvalid("""
            {
              "projects": [
                {
                  "name": "main",
                  "type": "cmake",
                  "test": {
                    "all": { "runner": "ctest", "successPattern": "ok", "filterArg": "-R", "excludeArg": "-LE", "excludeJoin": "|" },
                    "windows": { "filterArg": "-E" },
                    "linux": { "excludeJoin": "," },
                    "macos": { "filterArg": "-E" }
                  }
                },
                {
                  "name": "app",
                  "type": "cmake",
                  "test": { "all": { "runner": "dart", "successPattern": "ok", "filterArg": "-E", "excludeJoin": ";" } }
                }
              ]
            }
            """);

        Assert.Contains("test on windows, macos: filterArg '-E' leaves tests out to ctest", exception.Message, StringComparison.Ordinal);
        Assert.Contains("test on linux: excludeJoin ','", exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("linux, macos: filterArg", exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("excludeJoin ';'", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Each runner the harness knows a filter of by its command - ctest, dotnet test, package:test however it is started,
    /// jest, vitest, Playwright, PHPUnit - is refused, when the file is read, an invocation that declares a filterJoin that
    /// would give it several filter units as anything but the tests any of them names: an empty one - each unit after an
    /// option of its own, of which ctest keeps the last, dotnet test refuses a second, package:test runs only a test every
    /// one matches, vitest refuses a second and Playwright keeps the last - and a join but '|', each problem naming the
    /// join a filterJoin left out gives it; and package:test's --plain-name, which takes several units neither way,
    /// naming --name.
    /// </summary>
    [Theory]
    [InlineData("""{ "runner": "ctest", "successPattern": "ok", "filterArg": "--label-regex", "filterJoin": "" }""", "filterArg '--label-regex' would reach ctest once for each filter unit, an empty filterJoin joining none of them, and of --label-regex it reads each as one more that a test must match - never the tests any unit names; leave filterJoin out, and they reach it as one regular expression, joined by '|'")]
    [InlineData("""{ "runner": "dotnet", "args": ["test", "--no-build"], "successPattern": "ok", "filterArg": "--filter", "filterJoin": "" }""", "filterArg '--filter' would reach dotnet test once for each filter unit, an empty filterJoin joining none of them, and of --filter it takes one alone, refusing a command line that gives it twice - never the tests any unit names; leave filterJoin out, and they reach it as one filter expression, joined by '|'")]
    [InlineData("""{ "runner": "C:/Program Files/dotnet/dotnet.exe", "args": ["-d", "test"], "successPattern": "ok", "filterArg": "--filter", "filterJoin": "&" }""", "filterJoin '&' joins nothing to dotnet test, which reads what it joins as one filter expression holding '&', so joined filter units would not choose the tests any of them names; leave filterJoin out, and they reach it joined by '|'")]
    [InlineData("""{ "runner": "dart", "args": ["test"], "successPattern": "ok", "filterArg": "-n", "filterJoin": "," }""", "filterJoin ',' joins nothing to dart test, which reads what it joins as one regular expression holding ',', so joined filter units would not choose the tests any of them names; leave filterJoin out, and they reach it joined by '|'")]
    [InlineData("""{ "runner": "dart", "args": ["test"], "successPattern": "ok", "filterArg": "--plain-name" }""", "filterArg '--plain-name' gives dart test plain text, so several filter units would reach it neither apart, where it runs only a test whose name holds every one, nor joined, where it would look for the join as text; declare '--name', which reads a regular expression, and they reach it joined by '|'")]
    [InlineData("""{ "runner": "dart", "args": ["test"], "successPattern": "ok", "filterArg": "--plain-name", "filterJoin": "|" }""", "filterArg '--plain-name' gives dart test plain text, so several filter units would reach it neither apart, where it runs only a test whose name holds every one, nor joined, where it would look for the join as text; declare '--name', which reads a regular expression, and they reach it joined by '|'")]
    [InlineData("""{ "runner": "flutter", "args": ["test"], "successPattern": "ok", "filterArg": "--name", "filterJoin": "" }""", "filterArg '--name' would reach flutter test once for each filter unit, an empty filterJoin joining none of them, and of --name it runs only a test whose name matches every one - never the tests any unit names; leave filterJoin out, and they reach it as one regular expression, joined by '|'")]
    [InlineData("""{ "runner": "fvm", "args": ["flutter", "test"], "successPattern": "ok", "filterArg": "--plain-name" }""", "filterArg '--plain-name' gives flutter test plain text, so several filter units would reach it neither apart, where it runs only a test whose name holds every one, nor joined, where it would look for the join as text; declare '--name', which reads a regular expression, and they reach it joined by '|'")]
    [InlineData("""{ "runner": "dart", "args": ["run", "test"], "successPattern": "ok", "filterArg": "-n", "filterJoin": "," }""", "filterJoin ',' joins nothing to dart test, which reads what it joins as one regular expression holding ',', so joined filter units would not choose the tests any of them names; leave filterJoin out, and they reach it joined by '|'")]
    [InlineData("""{ "runner": "npx", "args": ["jest"], "successPattern": "ok", "filterArg": "-t", "filterJoin": "," }""", "filterJoin ',' joins nothing to jest, which reads what it joins as one regular expression holding ',', so joined filter units would not choose the tests any of them names; leave filterJoin out, and they reach it joined by '|'")]
    [InlineData("""{ "runner": "npx", "args": ["vitest", "run"], "successPattern": "ok", "filterArg": "-t", "filterJoin": "" }""", "filterArg '-t' would reach vitest once for each filter unit, an empty filterJoin joining none of them, and of -t it refuses more than one, running no test - never the tests any unit names; leave filterJoin out, and they reach it as one regular expression, joined by '|'")]
    [InlineData("""{ "runner": "npx", "args": ["playwright", "test"], "successPattern": "ok", "filterArg": "--grep", "filterJoin": "" }""", "filterArg '--grep' would reach Playwright once for each filter unit, an empty filterJoin joining none of them, and of --grep it keeps only the last - never the tests any unit names; leave filterJoin out, and they reach it as one regular expression, joined by '|'")]
    [InlineData("""{ "runner": "vendor/bin/phpunit", "successPattern": "ok", "filterArg": "--filter", "filterJoin": ";" }""", "filterJoin ';' joins nothing to PHPUnit, which reads what it joins as one expression holding ';', so joined filter units would not choose the tests any of them names; leave filterJoin out, and they reach it joined by '|'")]
    public void Load_RefusesAFilterArgSeveralUnitsWouldNotReachAsAlternatives_NamingTheJoin(string invocation, string problem)
    {
        var exception = LoadInvalid(
            $$"""{ "projects": [ { "name": "main", "type": "cmake", "test": { "all": {{invocation}} } } ] }""");

        Assert.Contains($"test on windows, linux, macos: {problem}\n", exception.Message + "\n", StringComparison.Ordinal);
    }

    /// <summary>
    /// What a leg's build is given is named in a test invocation's args alone, by a dotnet test alone, and {buildArgs} as
    /// an argument of its own. With it, dotnet test must build nothing and be of the file the leg builds, both before any
    /// -- that hands the rest to the test application. What coresArgs add, after the rest, counts as the args do where a run
    /// adds it, and not where the args already set its option. Each problem is found as the file is read, before a leg is
    /// built for it, on each system whose args have it. What else the args could have it do is told as it runs.
    /// </summary>
    [Theory]
    [InlineData("""{ "all": { "runner": "dotnet", "args": ["test", "{buildProject}", "--no-build", "{buildArgs}", "--", "x", "@y", "--no-build=false"], "successPattern": "ok" } }""", null)]
    [InlineData("""{ "all": { "runner": "dotnet", "args": ["test", "--solution", "{buildProject}", "{buildArgs}", "--no-build"], "coresArgs": ["-m:{cores}"], "successPattern": "ok" } }""", null)]
    [InlineData("""{ "all": { "runner": "dotnet", "args": ["test", "{buildProject}", "{buildArgs}"], "coresArgs": ["-m:{cores}", "--no-build"], "successPattern": "ok" } }""", null)]
    [InlineData("""{ "all": { "runner": "dotnet", "args": ["test", "{buildProject}", "{buildArgs}", "-m:1"], "coresArgs": ["-m", "{cores}", "--no-build"], "successPattern": "ok" } }""", "test on windows, linux, macos: its args name '{buildArgs}' with no --no-build before any --")]
    [InlineData("""{ "all": { "runner": "dotnet", "args": ["test", "{buildProject}", "{buildArgs}"], "coresArgs": ["--", "{cores}", "--no-build"], "successPattern": "ok" } }""", "test on windows, linux, macos: its args name '{buildArgs}' with no --no-build before any --")]
    [InlineData("""{ "all": { "runner": "dotnet", "args": ["test", "{buildProject}", "--no-build", "{buildArgs}", "-p:CollectCoverage=true", "@more.rsp", "-t:Build"], "successPattern": "ok" } }""", null)]
    [InlineData("""{ "all": { "runner": "dotnet", "args": ["test", "{buildProject}", "--no-build", "false"], "successPattern": "ok" } }""", null)]
    [InlineData("""{ "all": { "runner": "run-suite", "args": ["--with={buildArgs}"], "successPattern": "ok" } }""", "test.all.args holds '--with={buildArgs}', and '{buildArgs}' stands for several arguments; write it as an argument of its own")]
    [InlineData("""{ "all": { "runner": "run-suite", "args": ["{buildArgs}", "{buildProject}"], "successPattern": "ok" } }""", "test on windows, linux, macos: its args name '{buildArgs}' and '{buildProject}', which are for 'dotnet test' alone: nothing says what another command would build, and test")]
    [InlineData("""{ "all": { "runner": "dotnet", "args": ["run", "{buildArgs}"], "successPattern": "ok" } }""", "its args name '{buildArgs}', which are for 'dotnet test' alone")]
    [InlineData("""{ "all": { "runner": "run-suite", "workingDirectory": "{buildProject}", "successPattern": "ok" } }""", "test.all.workingDirectory names '{buildProject}', which nothing")]
    [InlineData("""{ "all": { "runner": "run-suite", "coresArgs": ["-m:{cores}", "{buildArgs}"], "successPattern": "ok" } }""", "test.all.coresArgs names '{buildArgs}', which nothing")]
    [InlineData("""{ "all": { "runner": "run-suite", "results": ["{buildProject}/x.trx"], "successPattern": "ok" } }""", "test.all.results names '{buildProject}', which nothing")]
    [InlineData("""{ "all": { "runner": "dotnet", "args": ["test", "{buildProject}", "{buildArgs}", "--", "--no-build"], "successPattern": "ok" } }""", "test on windows, linux, macos: its args name '{buildArgs}' with no --no-build before any --, so dotnet test would build in the leg's own directory, where no record knows of what it makes; add --no-build")]
    [InlineData("""{ "all": { "runner": "dotnet", "args": ["test", "App.slnx", "--no-build", "{buildArgs}", "--", "{buildProject}"], "successPattern": "ok" } }""", "test on windows, linux, macos: its args name '{buildArgs}' and do not name '{buildProject}' as an argument of its own before any --, so dotnet test could be of another project than the leg builds; name it as what is tested - on Microsoft.Testing.Platform, after --solution or --project - and choose fewer tests with a filter")]
    [InlineData("""{ "all": { "runner": "dotnet", "args": ["test", "{buildProject}", "--no-build", "--", "{buildArgs}"], "successPattern": "ok" } }""", "test on windows, linux, macos: its args name '{buildArgs}' after --, where dotnet test hands it to the test application and reads none of it; name it before --")]
    [InlineData("""{ "all": { "runner": "dotnet", "args": ["test", "{buildProject}", "--no-build", "{buildArgs}"], "successPattern": "ok" }, "linux": { "args": ["test", "{buildProject}", "{buildArgs}"] } }""", "test on linux: its args name '{buildArgs}' with no --no-build before any --")]
    [InlineData("""{ "all": { "runner": "dotnet", "args": ["test", "{buildProject}", "--no-build", "{buildArgs}"], "successPattern": "ok" }, "macos": { "runner": "run-suite" } }""", "test on macos: its args name '{buildProject}' and '{buildArgs}', which are for 'dotnet test' alone")]
    public void Load_HoldsWhatALegsBuildIsGiven_ToATestInvocationsArgs(string test, string? refused)
    {
        var json = $$"""{ "projects": [ { "name": "main", "type": "dotnet", "path": "App.slnx", "test": {{test}} } ] }""";

        if (refused is null)
        {
            Assert.NotNull(LoadValid(json));

            return;
        }

        Assert.Contains(refused, LoadInvalid(json).Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A runner the harness does not know reads its filter option given twice as its own, so a filterArg with no join
    /// loads for it - dotnet and dart run with a command other than test among them - as it does for a known runner whose
    /// filterJoin is '|', or left out (<see cref="Load_AFilterArgWithNoFilterJoin_OfARunnerTheHarnessKnows_LoadsAndJoinsSeveralUnitsAsAlternatives"/>).
    /// A runner a script of its project starts is not known while the file is read, which sees no tree: its join is held
    /// as a run starts (<see cref="TestInvocationResolverTests.SeveralFilterUnits_ReachARunnerAScriptStartsJoined_WhereTheTreeIsKnown"/>).
    /// </summary>
    [Theory]
    [InlineData("""{ "runner": "run-suite", "successPattern": "ok", "filterArg": "--name" }""")]
    [InlineData("""{ "runner": "npm", "args": ["test", "--"], "successPattern": "ok", "filterArg": "-t", "filterJoin": "," }""")]
    [InlineData("""{ "runner": "dotnet", "args": ["run", "--project", "tests"], "successPattern": "ok", "filterArg": "--filter" }""")]
    [InlineData("""{ "runner": "dart", "args": ["run", "tool/test.dart"], "successPattern": "ok", "filterArg": "--name" }""")]
    [InlineData("""{ "runner": "dotnet", "args": ["test"], "successPattern": "ok", "filterArg": "--filter-class" }""")]
    [InlineData("""{ "runner": "ctest", "successPattern": "ok", "filterArg": "-R", "filterJoin": "|" }""")]
    [InlineData("""{ "runner": "dotnet", "args": ["test"], "successPattern": "ok", "filterArg": "--filter", "filterJoin": "|" }""")]
    [InlineData("""{ "runner": "dart", "args": ["test"], "successPattern": "ok", "filterArg": "--name", "filterJoin": "|" }""")]
    public void Load_AcceptsAFilterArg_ThatSeveralUnitsReachAsAlternatives_OrAnUnknownRunnersOwn(string invocation)
    {
        var config = LoadValid(
            $$"""{ "projects": [ { "name": "main", "type": "cmake", "test": { "all": {{invocation}} } } ] }""");

        Assert.NotNull(Assert.Single(config.Projects).Test!.All!.FilterArg);
    }

    /// <summary>
    /// The harness owns the join of each runner it knows, so an invocation of ctest, dotnet test, package:test, jest,
    /// vitest, Playwright or PHPUnit that declares a filterArg and no filterJoin - every config.json an earlier init wrote
    /// among them - loads, and several filter units
    /// reach the runner as one value joined by '|', the tests any of them names, on every operating system: a key left
    /// out reads as the one value that works, never as a refusal of the whole file.
    /// </summary>
    /// <param name="invocation">The test invocation, as an earlier init seeded it.</param>
    /// <param name="expected">The arguments several units reach its runner with.</param>
    [Theory]
    [InlineData("""{ "runner": "ctest", "successPattern": "ok", "filterArg": "-R" }""", new[] { "-R", "parser|lexer" })]
    [InlineData("""{ "runner": "dotnet", "args": ["test"], "successPattern": "ok", "filterArg": "--filter" }""", new[] { "test", "--filter", "parser|lexer" })]
    [InlineData("""{ "runner": "dart", "args": ["test"], "successPattern": "ok", "filterArg": "--name" }""", new[] { "test", "--name", "parser|lexer" })]
    [InlineData("""{ "runner": "flutter", "args": ["test"], "successPattern": "ok", "filterArg": "--name" }""", new[] { "test", "--name", "parser|lexer" })]
    [InlineData("""{ "runner": "npx", "args": ["jest"], "successPattern": "ok", "filterArg": "--testNamePattern" }""", new[] { "jest", "--testNamePattern", "parser|lexer" })]
    [InlineData("""{ "runner": "npx", "args": ["playwright", "test"], "successPattern": "ok", "filterArg": "-g" }""", new[] { "playwright", "test", "-g", "parser|lexer" })]
    [InlineData("""{ "runner": "php", "args": ["vendor/bin/phpunit"], "successPattern": "ok", "filterArg": "--filter" }""", new[] { "vendor/bin/phpunit", "--filter", "parser|lexer" })]
    public void Load_AFilterArgWithNoFilterJoin_OfARunnerTheHarnessKnows_LoadsAndJoinsSeveralUnitsAsAlternatives(string invocation, string[] expected)
    {
        var config = LoadValid(
            $$"""{ "projects": [ { "name": "main", "type": "cmake", "test": { "all": {{invocation}} } } ] }""");
        var test = Assert.Single(config.Projects).Test!;

        Assert.Null(test.All!.FilterJoin);
        Assert.All(
            [PlatformNames.Windows, PlatformNames.Linux, PlatformNames.MacOs],
            platform => Assert.Equal(
                expected,
                TestInvocationResolver.CommandFor(TestInvocationResolver.Resolve(test, platform), cores: 6, filters: ["parser", "lexer"], excludes: null).Arguments));
    }

    /// <summary>
    /// remoteExcludes that can reach the runner as declared load: joined for ctest, by -E beside a union in
    /// the args, and beside a test preset, whose files are read as the leg starts, not here.
    /// </summary>
    [Theory]
    [InlineData("""{ "runner": "ctest", "successPattern": "ok", "excludeArg": "-LE", "excludeJoin": "|", "remoteExcludes": ["git-state", "gpu"] }""")]
    [InlineData("""{ "runner": "ctest", "successPattern": "ok", "args": ["-U", "ON"], "excludeArg": "-E", "excludeJoin": "|", "remoteExcludes": ["git_state"] }""")]
    [InlineData("""{ "runner": "ctest", "successPattern": "ok", "args": ["--preset", "ci"], "excludeArg": "-LE", "excludeJoin": "|", "remoteExcludes": ["git-state"] }""")]
    [InlineData("""{ "runner": "dart", "successPattern": "ok", "excludeArg": "--exclude-tags", "remoteExcludes": ["git-state", "gpu"] }""")]
    public void Load_AcceptsRemoteExcludes_ThatCanReachTheRunnerAsDeclared(string invocation)
    {
        var config = LoadValid(
            $$"""{ "projects": [ { "name": "main", "type": "cmake", "test": { "all": {{invocation}} } } ] }""");

        Assert.NotEmpty(Assert.Single(config.Projects).Test!.All!.RemoteExcludes!);
    }

    [Fact]
    public void Load_RejectsATestInputOutsideTheTree()
    {
        var exception = LoadInvalid("""
            {
              "projects": [
                {
                  "name": "main",
                  "type": "cmake",
                  "test": { "inputs": ["../shared/**"], "all": { "runner": "ctest", "successPattern": "ok" } }
                }
              ]
            }
            """);

        Assert.Contains("test.inputs entry '../shared/**'", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AnchorSettings_DefaultToTheConventionalRegistries()
    {
        var anchors = new HarnessConfig().Anchors;

        Assert.Equal(".plans/_deferred-anchor-registry.md", anchors.PendingAnchorsPath);
        Assert.Equal(".plans/_deferred-anchor-registry-done.md", anchors.DoneAnchorsPath);
        Assert.Equal("D", anchors.IdPrefix);
        Assert.Equal(3, anchors.MinimumIdSegments);
    }

    [Fact]
    public void SeededConfiguration_NamesTheAnchorRegistries()
    {
        var json = CreateStore().Serialize(DefaultConfigFactory.Create([], PlatformNames.Linux, PlatformNames.X64));

        Assert.Contains("\"pendingAnchorsPath\": \".plans/_deferred-anchor-registry.md\"", json, StringComparison.Ordinal);
        Assert.Contains("\"doneAnchorsPath\": \".plans/_deferred-anchor-registry-done.md\"", json, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{ "anchors": { "pendingAnchorsPath": "../outside.md" } }""", "anchors.pendingAnchorsPath entry '../outside.md'")]
    [InlineData("""{ "anchors": { "doneAnchorsPath": "/abs/done.md" } }""", "anchors.doneAnchorsPath entry '/abs/done.md'")]
    [InlineData("""{ "anchors": { "pendingAnchorsPath": "notes/pending.txt" } }""", "must be a markdown (.md) file")]
    [InlineData("""{ "anchors": { "pendingAnchorsPath": "a.md", "doneAnchorsPath": "./A.md" } }""", "name the same file")]
    [InlineData("""{ "anchors": { "pendingAnchorsPath": "plans/work.md", "doneAnchorsPath": "plans/./work.md" } }""", "anchors.doneAnchorsPath names 'plans/./work.md', which holds a '.' segment or a doubled separator, which the file system reads past and a comparison of paths never does; write 'plans/work.md'")]
    [InlineData("""{ "anchors": { "pendingAnchorsPath": "docs//pending.md" } }""", "anchors.pendingAnchorsPath names 'docs//pending.md', which holds a '.' segment or a doubled separator, which the file system reads past and a comparison of paths never does; write 'docs/pending.md'")]
    [InlineData("""{ "anchors": { "citationRoots": ["src/./lib"] } }""", "anchors.citationRoots names 'src/./lib', which holds a '.' segment or a doubled separator, which the file system reads past and a comparison of paths never does; write 'src/lib'")]
    [InlineData("""{ "anchors": { "idPrefix": "D-" } }""", "anchors.idPrefix")]
    [InlineData("""{ "anchors": { "minimumIdSegments": 0 } }""", "anchors.minimumIdSegments")]
    [InlineData("""{ "anchors": { "passWords": [] } }""", "anchors.passWords names none; leave it out to check for the word 'passed'")]
    [InlineData("""{ "anchors": { "passWords": ["passed", " "] } }""", "anchors.passWords names a word that is empty or whitespace")]
    [InlineData("""{ "anchors": { "passWords": ["passed", "PASSED"] } }""", "anchors.passWords names a word twice, ignoring case")]
    [InlineData("""{ "anchors": { "historyForms": ["swept {sha}"] } }""", "'{sha}', which is no placeholder")]
    [InlineData("""{ "anchors": { "historyForms": [" "] } }""", "anchors.historyForms names a form that is empty or whitespace")]
    public void Load_RejectsAnchorSettingsThatCannotWork(string json, string expected)
    {
        var exception = LoadInvalid(json);

        Assert.Contains(expected, exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A configuration naming no mutations takes the defaults - two workers, a mutated run bound at ten times the
    /// unmutated one, no registry - and one that names them is read as written.
    /// </summary>
    [Fact]
    public void MutationSettings_DefaultToTwoWorkers_AndATenfoldBound()
    {
        var defaults = new HarnessConfig().Mutations;
        var named = LoadValid("""
            {
              "mutations": {
                "registry": "tests/mutations/arms.registry",
                "textDirectory": ".harness-config/runner/actions/sweep/texts",
                "workers": 3,
                "reportArgs": ["--reporters=junit", "--out={report}"],
                "runTimeFactor": 4.5,
                "runReads": { "fixture_tests": ["tests/data", "**/golden.txt"], "nobody_runs_this": ["x"] }
              }
            }
            """).Mutations;

        Assert.Equal((null, null, MutationSettings.DefaultWorkers, null, MutationSettings.DefaultRunTimeFactor), (defaults.Registry, defaults.TextDirectory, defaults.Workers, defaults.ReportArgs, defaults.RunTimeFactor));
        Assert.Equal((2, 10.0), (MutationSettings.DefaultWorkers, MutationSettings.DefaultRunTimeFactor));
        Assert.Equal(("tests/mutations/arms.registry", ".harness-config/runner/actions/sweep/texts", 3, 4.5), (named.Registry, named.TextDirectory, named.Workers, named.RunTimeFactor));
        Assert.Equal(["--reporters=junit", "--out={report}"], named.ReportArgs);
        Assert.Null(defaults.RunReads);
        Assert.Equal(["tests/data", "**/golden.txt"], named.RunReads!["fixture_tests"]);
        Assert.Equal(["x"], named.RunReads["nobody_runs_this"]);
    }

    /// <summary>
    /// What check-mutations could not use is refused when the file is read: a registry or text directory outside the
    /// tree, spelt two ways, inside the harness's own directory, which sync never carries to another host but for its
    /// runner actions, or where the configuration's own sync settings or its worktrees root keep a sync from carrying it -
    /// a worker is a copy a sync makes, and a host sweeps its own; fewer than one worker; report arguments naming
    /// anything in braces but {report}, or never naming it; and a bound on a mutated run at or below the unmutated run's
    /// own duration.
    /// </summary>
    [Theory]
    [InlineData("""{ "mutations": { "registry": "../arms.registry" } }""", "mutations.registry entry '../arms.registry' must be a relative path inside the tree")]
    [InlineData("""{ "mutations": { "textDirectory": "/texts" } }""", "mutations.textDirectory entry '/texts' must be a relative path inside the tree")]
    [InlineData("""{ "mutations": { "registry": "tests/./arms.registry" } }""", "mutations.registry names 'tests/./arms.registry', which holds a '.' segment")]
    [InlineData("""{ "mutations": { "registry": ".harness-config/arms.registry" } }""", "mutations.registry names '.harness-config/arms.registry', inside the harness's own directory, which sync never carries")]
    [InlineData("""{ "mutations": { "textDirectory": ".harness-config/runner/actions/sweep/build" } }""", "mutations.textDirectory names '.harness-config/runner/actions/sweep/build', inside the harness's own directory")]
    [InlineData(
        """{ "mutations": { "registry": "tests/arms.registry" }, "sync": { "neverTransfer": ["tests/"] } }""",
        "mutations.registry names 'tests/arms.registry', which a sync withholds from every copy of the tree - sync.neverTransfer, sync.exclude or worktrees.root covers it - so no worker, and no host sweeping a leg, would hold it: keep it where a sync carries it")]
    [InlineData(
        """{ "mutations": { "textDirectory": "tests/texts" }, "sync": { "exclude": ["tests/texts"] } }""",
        "mutations.textDirectory names 'tests/texts', which a sync withholds from every copy of the tree - sync.neverTransfer, sync.exclude or worktrees.root covers it")]
    [InlineData(
        """{ "mutations": { "registry": "kept/trees/arms.registry" }, "worktrees": { "root": "kept/trees" } }""",
        "mutations.registry names 'kept/trees/arms.registry', which a sync withholds from every copy of the tree - sync.neverTransfer, sync.exclude or worktrees.root covers it")]
    [InlineData("""{ "mutations": { "workers": 0 } }""", "mutations.workers must be at least 1, found 0")]
    [InlineData("""{ "mutations": { "reportArgs": ["--out={reprot}"] } }""", "mutations.reportArgs names '{reprot}', which nothing fills in: it can hold only {report}.")]
    [InlineData("""{ "mutations": { "reportArgs": ["--gtest_output=xml"] } }""", "mutations.reportArgs never names {report}, so a test binary would write its report where no arm reads it")]
    [InlineData("""{ "mutations": { "runTimeFactor": 1 } }""", "mutations.runTimeFactor must be above 1, found 1")]
    [InlineData("""{ "mutations": { "runTimeFactor": 0.5 } }""", "mutations.runTimeFactor must be above 1, found 0.5")]
    [InlineData("""{ "mutations": { "runReads": { "fixture_tests": [] } } }""", "mutations.runReads.fixture_tests names no file: name what its runs read at run time, or leave the runner out")]
    [InlineData("""{ "mutations": { "runReads": { "fixture_tests": ["../data"] } } }""", "mutations.runReads.fixture_tests entry '../data' must be a relative path inside the tree")]
    [InlineData("""{ "mutations": { "runReads": { "fixture_tests": ["/data"] } } }""", "mutations.runReads.fixture_tests entry '/data' must be a relative path inside the tree")]
    [InlineData("""{ "mutations": { "runReads": { "fixture_tests": ["data/*.txt"] } } }""", "mutations.runReads.fixture_tests names 'data/*.txt', which holds '*'")]
    [InlineData("""{ "mutations": { "runReads": { "fixture_tests": ["."] } } }""", "mutations.runReads.fixture_tests names '.', the whole tree: name the files and directories its runs read")]
    [InlineData("""{ "mutations": { "runReads": { "fixture_tests": ["./."] } } }""", "mutations.runReads.fixture_tests names './.', the whole tree: name the files and directories its runs read")]
    public void Load_RejectsMutationSettingsThatCannotWork(string json, string expected)
    {
        var exception = LoadInvalid(json);

        Assert.Contains(expected, exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A registry under a runner action's directory is carried by sync like the action, and so is accepted, as are report
    /// arguments given empty, which name none, as left out does.
    /// </summary>
    [Fact]
    public void Load_AcceptsARegistryUnderAnActionsDirectory_AndNoReportArgument()
    {
        // Beside what a sync withholds, and under none of it.
        var config = LoadValid("""
            {
              "mutations": { "registry": ".harness-config/runner/actions/sweep/arms.registry", "textDirectory": "tests/texts", "reportArgs": [] },
              "sync": { "neverTransfer": ["tests/texts-old"], "exclude": ["tests/text"] }
            }
            """);

        Assert.Equal(".harness-config/runner/actions/sweep/arms.registry", config.Mutations.Registry);
        Assert.True(config.Mutations.ReportArgs is null or { Count: 0 }, "report arguments given empty were read as some");
    }

    /// <summary>
    /// Every way a runner's action can be spelled wrong, refused when the file is read rather than
    /// when a runner is finally invoked. The rule needs no file system, so it belongs here: a
    /// configuration <c>legs</c> calls valid is one <c>run</c> can act on, and the promise that
    /// every problem is listed at once covers this one too.
    /// </summary>
    [Theory]
    [InlineData("corpus.yml", "corpus/corpus.yml")]
    [InlineData("corpus.yaml", "corpus/corpus.yml")]
    [InlineData("../outside.yml", "without '.' or '..'")]
    [InlineData("a/../../outside.yml", "without '.' or '..'")]
    [InlineData("./corpus/corpus.yml", "without '.' or '..'")]
    [InlineData("/etc/passwd.yml", "absolute path")]
    [InlineData("C:/windows/evil.yml", "absolute path")]
    [InlineData("corpus/nested/corpus.yml", "carries its directory's name")]
    [InlineData("corpus/steps.yml", "carries its directory's name")]
    [InlineData("corpus/corpus.txt", "does not end in")]
    public void Load_RejectsARunnerActionThatIsNotOneDirectoryPerAction(string action, string expected)
    {
        var exception = LoadInvalid($$"""
            {
              "predefinedRunners": { "corpus": { "action": {{System.Text.Json.JsonSerializer.Serialize(action)}} } }
            }
            """);

        Assert.Contains("predefined runner 'corpus' action", exception.Message, StringComparison.Ordinal);
        Assert.Contains(expected, exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// What a runner's own steps cannot say, refused when the file is read: steps on a runner of phases,
    /// which has no step to name; none at all, which would run nothing; and a step named blank or twice.
    /// Which steps its action declares is asked when that file is read.
    /// </summary>
    [Theory]
    [InlineData("""{ "phases": [ { "name": "go", "command": ["dotnet", "--info"] } ], "steps": ["go"] }""", "names steps, which only an action file has")]
    [InlineData("""{ "action": "corpus/corpus.yml", "steps": [] }""", "steps is given empty, which is never read as every step that is not manual: name the steps it runs")]
    [InlineData("""{ "action": "corpus/corpus.yml", "steps": [" "] }""", "names a blank step under steps")]
    [InlineData("""{ "action": "corpus/corpus.yml", "steps": ["bench", "bench"] }""", "names step 'bench' more than once under steps")]
    public void Load_RejectsARunnersStepsThatCannotBeRun(string runner, string expected)
    {
        var exception = LoadInvalid($$"""
            {
              "predefinedRunners": { "corpus": {{runner}} }
            }
            """);

        Assert.Contains($"predefined runner 'corpus' {expected}", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>A runner naming steps of its action loads, and keeps them in the order written.</summary>
    [Fact]
    public void Load_ReadsARunnersOwnSteps()
    {
        using var temp = new TempDirectory();
        var path = Path.Combine(temp.Path, "config.json");
        File.WriteAllText(path, """
            {
              "predefinedRunners": { "bench": { "action": "corpus/corpus.yml", "steps": ["bench", "profile"] } }
            }
            """);

        var config = new JsonConfigStore(new PhysicalFileSystem(FilePermissionsFactory.Create())).Load(path);

        Assert.Equal(["bench", "profile"], config.PredefinedRunners["bench"].Steps);
    }

    /// <summary>
    /// Directories above an action's own group actions and are the author's to arrange. A corpus
    /// large enough to be a harness of its own is unreadable as a flat pile of names carrying their
    /// grouping as a prefix, and what identifies an action is unchanged: the file carries the name
    /// of the directory that directly contains it.
    /// </summary>
    [Theory]
    [InlineData("corpus/corpus.yml")]
    [InlineData("corpus/corpus.yaml")]
    [InlineData("real-examples/sqlite/sqlite.yml")]
    [InlineData("real-examples/c/probe-nest/probe-nest.yml")]
    public void Load_AcceptsARunnerActionInItsOwnDirectory(string action)
    {
        var config = LoadValid($$"""
            {
              "predefinedRunners": { "corpus": { "action": {{System.Text.Json.JsonSerializer.Serialize(action)}} } }
            }
            """);

        Assert.Equal(action, config.PredefinedRunners["corpus"].Action);
    }

    /// <summary>
    /// A ceiling below the per-machine cap makes the per-machine number a claim nothing can honour,
    /// so the file would say one thing and the run show another.
    /// </summary>
    [Fact]
    public void Load_RejectsAFleetCeilingBelowThePerMachineCap()
    {
        var exception = LoadInvalid("""
            { "defaults": { "maxParallelLegs": 4, "maxParallelLegsTotal": 2 } }
            """);

        Assert.Contains("maxParallelLegsTotal", exception.Message, StringComparison.Ordinal);
        Assert.Contains("maxParallelLegs", exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{ "defaults": { "maxParallelLegsTotal": 0 } }""", "defaults.maxParallelLegsTotal")]
    [InlineData("""{ "testTimingRegex": ["(unclosed"] }""", "testTimingRegex[0]")]
    public void Load_RejectsParallelismAndTimingSettingsThatCannotWork(string json, string expected)
    {
        var exception = LoadInvalid(json);

        Assert.Contains(expected, exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Load_AcceptsAFleetCeilingAtOrAboveThePerMachineCap()
    {
        var config = LoadValid("""
            { "defaults": { "maxParallelLegs": 2, "maxParallelLegsTotal": 6 } }
            """);

        Assert.Equal(2, config.Defaults.MaxParallelLegs);
        Assert.Equal(6, config.Defaults.MaxParallelLegsTotal);
    }

    /// <summary>
    /// A keyed entry that covers no platform some leg builds on would leave that leg with one
    /// fewer witness than the file appears to give it, which is the failure buildOutputs exists to
    /// prevent. Refused when the file is read, naming the leg: every declared leg and its operating
    /// system are known then.
    /// </summary>
    [Fact]
    public void Load_RejectsABuildOutputThatNoLegsPlatformIsCoveredBy()
    {
        var exception = LoadInvalid("""
            {
              "buildConfigs": { "debug": {} },
              "projects": [
                { "name": "app", "type": "cmake", "buildOutputs": [ { "windows": "bin/app.exe" } ] }
              ],
              "legs": {
                "win": { "os": "windows", "processor": "x86_64", "config": "debug" },
                "nix": { "os": "linux", "processor": "x86_64", "config": "debug" }
              }
            }
            """);

        Assert.Contains("names no path for 'linux'", exception.Message, StringComparison.Ordinal);
        Assert.Contains("leg 'nix'", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A .NET project whose file is a solution's only in another letter case is refused when the file is read, for each leg
    /// that builds it on a system where MSBuild compares a path's letters exactly - Linux, and not Windows or macOS
    /// (SolutionFile.ComparisonOn): MSBuild there reads it as a project's and never builds it, and a test of it as the leg's
    /// build the same. Named with the leg and the name to give it; nothing is said of a leg building another project, of a
    /// solution spelt as MSBuild spells one, of a project of another type, or of a leg whose system is none known - refused
    /// by its own check alone - whatever system this test runs on.
    /// </summary>
    [Fact]
    public void ADotnetProjectWhoseSolutionIsSpeltInAnotherCase_IsRefusedForEachLegOnASystemThatComparesLettersExactly()
    {
        var problems = HarnessConfigValidator.Validate(new HarnessConfig
        {
            BuildConfigs = { ["debug"] = new BuildConfiguration() },
            Projects =
            [
                new ProjectConfig { Name = "app", Type = "dotnet", Path = "src/App.SLN" },
                new ProjectConfig { Name = "spelt", Type = "dotnet", Path = "Spelt.slnx" },
                new ProjectConfig { Name = "native", Type = "cmake", Path = "App.SLN" },
            ],
            Legs =
            {
                ["win"] = new LegConfig { Os = "windows", Processor = "x86_64", Config = "debug", Project = "app" },
                ["mac"] = new LegConfig { Os = "macos", Processor = "arm64", Config = "debug", Project = "app" },
                ["nix"] = new LegConfig { Os = "Linux", Processor = "x86_64", Config = "debug", Project = "app" },
                ["nix-spelt"] = new LegConfig { Os = "linux", Processor = "x86_64", Config = "debug", Project = "spelt" },
                ["nix-native"] = new LegConfig { Os = "linux", Processor = "x86_64", Config = "debug", Project = "native" },
                ["odd"] = new LegConfig { Os = "plan9", Processor = "x86_64", Config = "debug", Project = "app" },
            },
        });

        Assert.Equal(
            [
                "project 'app' path 'src/App.SLN' is a solution's name only in another letter case, and MSBuild on Linux, where "
                + "leg 'nix' builds it, compares a path's letters exactly: it reads the file as a project's and never builds it; "
                + "rename it 'App.sln'",
                "leg 'odd' os is 'plan9'; expected one of windows, linux, macos",
            ],
            problems);
    }

    [Fact]
    public void Load_AcceptsAKeyedBuildOutputThatCoversEveryLeg()
    {
        var config = LoadValid("""
            {
              "buildConfigs": { "debug": {} },
              "projects": [
                { "name": "app", "type": "cmake",
                  "buildOutputs": [ "compile_commands.json", { "windows": "bin/app.exe", "all": "bin/app" } ] }
              ],
              "legs": {
                "win": { "os": "windows", "processor": "x86_64", "config": "debug" },
                "nix": { "os": "linux", "processor": "x86_64", "config": "debug" }
              }
            }
            """);

        var outputs = Assert.Single(config.Projects).BuildOutputs;

        Assert.Equal(2, outputs.Count);
        Assert.Equal("compile_commands.json", outputs[0].For("linux"));
        Assert.Equal("bin/app.exe", outputs[1].For("windows"));
        Assert.Equal("bin/app", outputs[1].For("linux"));
    }

    [Theory]
    [InlineData("""{ "projects": [ { "name": "a", "type": "cmake", "buildOutputs": [ { "freebsd": "bin/a" } ] } ] }""", "expected one of")]
    [InlineData("""{ "projects": [ { "name": "a", "type": "cmake", "buildOutputs": [ { "all": "/etc/passwd" } ] } ] }""", "relative path")]
    [InlineData("""{ "projects": [ { "name": "a", "type": "cmake", "buildOutputs": [ { "all": "../escape" } ] } ] }""", "relative path")]
    public void Load_RejectsABuildOutputThatCannotWork(string json, string expected)
    {
        var exception = LoadInvalid(json);

        Assert.Contains(expected, exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A bare string is what every configuration written before platform keying used, and it still
    /// means the same thing, written back the same way.
    /// </summary>
    [Fact]
    public void ABuildOutput_WrittenAsAString_RoundTripsAsAString()
    {
        using var temp = new TempDirectory();
        var store = CreateStore();
        var path = temp.Combine("config.json");

        store.Save(path, new HarnessConfig
        {
            Projects = { new ProjectConfig { Name = "a", Type = "cmake", BuildOutputs = ["bin/a"] } },
        });

        Assert.Contains("\"bin/a\"", File.ReadAllText(path), StringComparison.Ordinal);
        Assert.Equal([(BuildOutput)"bin/a"], Assert.Single(store.Load(path).Projects).BuildOutputs);
    }

    /// <summary>
    /// A tool needed only on one platform stops being reported missing on the others. Without this
    /// a repository declaring both MSVC and a POSIX compiler could never have every leg provisioned.
    /// </summary>
    [Fact]
    public void ATool_MayNameThePlatformsItIsNeededOn()
    {
        var config = LoadValid("""
            {
              "tools": [
                { "name": "cl", "platforms": ["windows"] },
                { "name": "cmake" }
              ]
            }
            """);

        Assert.Equal(["windows"], config.Tools[0].Platforms);
        Assert.Null(config.Tools[1].Platforms);
    }

    /// <summary>
    /// A list whose absence means every one of what it names, or a set the tool chooses, is refused given empty, by one
    /// rule in one wording, naming the key and both remedies. Read as the key left out, a runner's <c>"legs": []</c>
    /// synced the tree to every host and ran on all eight legs, as <c>--legs</c> given no name would have.
    /// </summary>
    [Theory]
    [InlineData("""{ "predefinedRunners": { "probe": { "legs": [], "action": "probe/probe.yml" } } }""", "predefined runner 'probe' legs", "every declared leg")]
    [InlineData("""{ "tools": [ { "name": "cl", "platforms": [] } ] }""", "tool 'cl' platforms", "every platform")]
    [InlineData("""{ "tools": [ { "name": "cl", "toolchains": [] } ] }""", "tool 'cl' toolchains", "every toolchain")]
    [InlineData("""{ "tools": [ { "name": "cl", "legs": [] } ] }""", "tool 'cl' legs", "every leg")]
    [InlineData("""{ "tools": [ { "name": "cl", "processors": [] } ] }""", "tool 'cl' processors", "every processor")]
    [InlineData("""{ "tools": [ { "name": "cl", "emulators": [] } ] }""", "tool 'cl' emulators", "every leg, emulated or not")]
    [InlineData("""{ "toolchains": { "gcc": { "platforms": [], "env": { "CC": "gcc" } } } }""", "toolchain 'gcc' platforms", "every platform")]
    [InlineData("""{ "ci": { "workflows": [] } }""", "ci.workflows", "every workflow directly in .github/workflows")]
    [InlineData("""{ "projects": [ { "name": "main", "type": "cmake", "targets": [] } ] }""", "project 'main' targets", "the project's own default target")]
    [InlineData("""{ "projects": [ { "name": "main", "type": "cmake", "rebuildableFormats": [] } ] }""", "project 'main' rebuildableFormats", "the set its type 'cmake' uses")]
    [InlineData("""{ "projects": [ { "name": "main", "type": "cmake", "test": { "inputs": [], "all": { "runner": "ctest", "successPattern": "passed" } } } ] }""", "project 'main' test.inputs", "every file git tracks")]
    [InlineData("""{ "toolSearchDirectories": { "linux": [] } }""", "toolSearchDirectories.linux", "the directories this build already knows to look in")]
    [InlineData("""{ "predefinedRunners": { "probe": { "steps": [], "action": "probe/probe.yml" } } }""", "predefined runner 'probe' steps", "every step that is not manual")]
    public void Load_RefusesAListGivenEmpty_WhereLeavingItOutMeansEvery(string json, string setting, string leftOut)
    {
        var exception = LoadInvalid(json);

        Assert.Contains($"{setting} is given empty, which is never read as {leftOut}:", exception.Message, StringComparison.Ordinal);
        Assert.Contains($"or leave the key out for {leftOut}", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Refused alone: only the empty lists are named, not what follows from them - an empty scope covering no leg, a
    /// toolchain given no platform lacking one - so the one line to fix is the one line said.
    /// </summary>
    [Fact]
    public void AListGivenEmpty_IsTheOneProblemSaid_NotItsConsequences()
    {
        var exception = LoadInvalid("""
            {
              "buildConfigs": { "debug": {} },
              "toolchains": { "gcc": { "platforms": [], "env": { "CC": "gcc" } } },
              "legs": { "nix": { "os": "linux", "processor": "x86_64", "config": "debug", "toolchain": "gcc" } },
              "tools": [ { "name": "cl", "platforms": [], "legs": ["nix"] } ]
            }
            """);

        Assert.Contains("has 2 problem(s)", exception.Message, StringComparison.Ordinal);
        Assert.Contains("toolchain 'gcc' platforms is given empty", exception.Message, StringComparison.Ordinal);
        Assert.Contains("tool 'cl' platforms is given empty", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>A key left out still means every one of what it names: nothing written before this changes.</summary>
    [Fact]
    public void AListLeftOut_StillMeansEvery()
    {
        var config = LoadValid("""
            {
              "predefinedRunners": { "probe": { "action": "probe/probe.yml" } },
              "tools": [ { "name": "cmake" } ],
              "projects": [ { "name": "main", "type": "cmake" } ]
            }
            """);

        Assert.Null(config.PredefinedRunners["probe"].Legs);
        Assert.Null(config.Tools[0].Legs);
        Assert.Null(config.Ci.Workflows);
        Assert.Null(config.Projects[0].Targets);
        Assert.Null(config.Projects[0].RebuildableFormats);
        Assert.Null(config.Workflows);
    }

    /// <summary>
    /// The workflows a configuration declares are names and nothing else: an empty list is refused as an empty list is,
    /// saying that leaving the key out declares no workflow; a name a workflow's directory cannot carry - a separator, a
    /// drive, a character some file system refuses, a dot or a space at either end - is refused naming the one-word spelling; one
    /// named twice is said to be, and two that differ only by case are refused as one directory on a file system that
    /// does not tell them apart; and neither the slot the run's keys are read from nor the workflow cache's place is a
    /// workflow's name.
    /// </summary>
    [Theory]
    [InlineData("""{ "workflows": [] }""", "workflows is given empty, which is never read as no workflow: name a workflow, or leave the key out for no workflow")]
    [InlineData("""{ "workflows": ["release/one"] }""", "workflows: 'release/one' holds a path separator; a workflow is named in one word, as '.harness-config/workflows/<name>/<name>.yml', and its files live in its directory of that name")]
    [InlineData("""{ "workflows": ["default", "Default"] }""", "workflows names 'Default' and 'default', which differ only by case; a workflow directory is the file system's to tell apart, and not every file system does")]
    [InlineData("""{ "workflows": ["release", "release"] }""", "workflows names 'release' twice; declare each workflow once")]
    [InlineData("""{ "workflows": [".env"] }""", "workflows: '.env' is the name the workflows directory keeps for the slot the run's keys are read from; call the workflow something else, as '.harness-config/workflows/<name>/<name>.yml'")]
    [InlineData("""{ "workflows": ["remote"] }""", "workflows: 'remote' is the name the workflows directory keeps for the workflow cache's place, where a remote workflow's files are read; call the workflow something else, as '.harness-config/workflows/<name>/<name>.yml'")]
    [InlineData("""{ "workflows": [".."] }""", "workflows: '..' starts or ends with a dot or a space; a workflow is named in one word, as '.harness-config/workflows/<name>/<name>.yml'")]
    [InlineData("""{ "workflows": ["release."] }""", "workflows: 'release.' starts or ends with a dot or a space; a workflow is named in one word, as '.harness-config/workflows/<name>/<name>.yml'")]
    [InlineData("""{ "workflows": [" release"] }""", "workflows: ' release' starts or ends with a dot or a space; a workflow is named in one word, as '.harness-config/workflows/<name>/<name>.yml'")]
    [InlineData("""{ "workflows": ["a:b"] }""", "workflows: 'a:b' is an absolute path; a workflow is named in one word, as '.harness-config/workflows/<name>/<name>.yml'")]
    [InlineData("""{ "workflows": ["re:lease"] }""", "workflows: 're:lease' holds a character no file name can carry on every platform this tool runs on; a workflow is named in one word, as '.harness-config/workflows/<name>/<name>.yml'")]
    public void Load_RefusesAWorkflowNameAWorkflowsDirectoryCannotCarry(string json, string expected)
    {
        var exception = LoadInvalid(json);

        Assert.Contains(expected, exception.Message, StringComparison.Ordinal);
    }

    /// <summary>A workflow's name reaching its file is the configuration's alone here: that the file is there is validate-workflow's.</summary>
    [Fact]
    public void Load_ReadsTheDeclaredWorkflowNames()
    {
        var config = LoadValid("""{ "workflows": ["default", "release"] }""");

        Assert.Equal(["default", "release"], config.Workflows);
    }

    /// <summary>
    /// Each workflow name a configuration declares is looked up among those before it by its key, case ignored: 1,000,
    /// 2,000 and 3,000 names, each declared once, are checked in work linear in them. Red where a name is looked up by going
    /// through the names before it (HarnessConfigValidator.ValidateWorkflows).
    /// </summary>
    [Fact]
    public void ManyWorkflowNames_AreEachLookedUpByKey_InWorkLinearInThem()
        => LinearWork.Holds(
            size =>
            {
                var config = new HarnessConfig { Workflows = [.. Enumerable.Range(1, size).Select(at => $"w{at}")] };

                return () => Assert.Empty(HarnessConfigValidator.Validate(config));
            },
            1_000,
            "workflow names looked up");

    /// <summary>
    /// Each ssh host and each WSL distribution a configuration reaches is looked up among the names its connection data
    /// declares by its key, case ignored: 1,000, 2,000 and 3,000 of each, each with its entry, are checked in work linear in
    /// them. Red where a host is looked up by going through the names declared (HarnessConfigValidator.ValidateSecretItems).
    /// </summary>
    [Fact]
    public void ManyHostsAndTheirEntries_AreEachLookedUpByKey_InWorkLinearInThem()
        => LinearWork.Holds(
            size =>
            {
                var names = Enumerable.Range(1, size).Select(at => $"h{at}").ToList();
                var hosts = new HostsConfig();

                foreach (var name in names)
                {
                    hosts.Ssh[name] = new SshHostConfig { RepositoryPath = "/home/dev/repo" };
                    hosts.Wsl[name] = new WslHostConfig { RepositoryPath = "~/src/repo" };
                }

                var config = new HarnessConfig { Hosts = hosts, SshItems = names, WslDistros = [.. names] };

                return () => Assert.Empty(HarnessConfigValidator.Validate(config));
            },
            1_000,
            "hosts looked up among their entries");

    /// <summary>
    /// A test section's <c>configs</c> was written by init and checked against buildConfigs, and nothing read
    /// it: a file naming release there tested only the config each leg names. Refused as the key nothing reads it is, saying what
    /// decides the config a leg tests.
    /// </summary>
    [Theory]
    [InlineData("""{ "projects": [ { "name": "main", "type": "cmake", "test": { "configs": ["debug"] } } ] }""", "project 'main' test configs")]
    [InlineData("""{ "legs": { "nix": { "test": { "configs": [] } } } }""", "leg 'nix' test configs")]
    public void Load_RefusesATestSectionsConfigs_AsAKeyNothingReads(string json, string owner)
    {
        var exception = LoadInvalid(json);

        Assert.Contains($"{owner} is not read, and never was", exception.Message, StringComparison.Ordinal);
        Assert.Contains("Each leg builds and tests the one build config its 'config' names", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Load_RejectsAToolPlatformThatIsNotOne()
    {
        var exception = LoadInvalid("""{ "tools": [ { "name": "cl", "platforms": ["windoze"] } ] }""");

        Assert.Contains("windoze", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A toolchain's platforms used to be validated for spelling and then read by nothing, so a leg
    /// naming a compiler that does not exist on its own operating system was attempted anyway and
    /// failed much later as a missing program.
    /// </summary>
    [Fact]
    public void Load_RejectsALegNamingAToolchainThatDoesNotExistOnItsPlatform()
    {
        var exception = LoadInvalid("""
            {
              "buildConfigs": { "debug": {} },
              "toolchains": { "msvc": { "platforms": ["windows"], "env": { "CC": "cl" } } },
              "legs": {
                "nix": { "os": "linux", "processor": "x86_64", "config": "debug", "toolchain": "msvc" }
              }
            }
            """);

        Assert.Contains("leg 'nix'", exception.Message, StringComparison.Ordinal);
        Assert.Contains("does not exist on 'linux'", exception.Message, StringComparison.Ordinal);

        // Its platforms said as one list.
        var two = LoadInvalid("""
            {
              "buildConfigs": { "debug": {} },
              "toolchains": { "apple": { "platforms": ["windows", "macos"], "env": { "CC": "clang" } } },
              "legs": {
                "nix": { "os": "linux", "processor": "x86_64", "config": "debug", "toolchain": "apple" }
              }
            }
            """);

        Assert.Contains("names toolchain 'apple', which declares platforms windows and macos, and so does not exist on 'linux'", two.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{ "platforms": ["linux"], "env": { "CC": "gcc" } }""")]
    [InlineData("""{ "platforms": ["all"], "env": { "CC": "gcc" } }""")]
    [InlineData("""{ "env": { "CC": "gcc" } }""")]
    public void Load_AcceptsALegWhoseToolchainExistsOnItsPlatform(string toolchain)
    {
        var config = LoadValid($$"""
            {
              "buildConfigs": { "debug": {} },
              "toolchains": { "gcc": {{toolchain}} },
              "legs": {
                "nix": { "os": "linux", "processor": "x86_64", "config": "debug", "toolchain": "gcc" }
              }
            }
            """);

        Assert.Equal("gcc", config.Legs["nix"].Toolchain);
    }

    /// <summary>
    /// The same contradiction reached through a project's default rather than a leg's own name.
    /// A key naming one platform says which platform it is for; <c>all</c> does not, so it is
    /// checked against the operating systems the legs building that project declare.
    /// </summary>
    [Theory]
    [InlineData("windows", "defaultToolchain['windows']")]
    [InlineData("all", "defaultToolchain['all']")]
    public void Load_RejectsADefaultToolchainThatDoesNotExistOnThePlatformItServes(string key, string expected)
    {
        var exception = LoadInvalid($$"""
            {
              "buildConfigs": { "debug": {} },
              "toolchains": { "gcc": { "platforms": ["linux"], "env": { "CC": "gcc" } } },
              "projects": [ { "name": "app", "type": "cmake", "defaultToolchain": { "{{key}}": "gcc" } } ],
              "legs": {
                "win": { "os": "windows", "processor": "x86_64", "config": "debug" }
              }
            }
            """);

        Assert.Contains(expected, exception.Message, StringComparison.Ordinal);
        Assert.Contains("does not exist on 'windows'", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// An <c>all</c> default serving only legs it can serve is fine: the key covers every platform,
    /// but only the ones some leg actually builds on have to be satisfiable.
    /// </summary>
    [Fact]
    public void Load_AcceptsAnAllDefaultToolchain_WhenEveryLegBuildingItIsOnAPlatformItExistsOn()
    {
        var config = LoadValid("""
            {
              "buildConfigs": { "debug": {} },
              "toolchains": { "gcc": { "platforms": ["linux"], "env": { "CC": "gcc" } } },
              "projects": [ { "name": "app", "type": "cmake", "defaultToolchain": { "all": "gcc" } } ],
              "legs": {
                "nix": { "os": "linux", "processor": "x86_64", "config": "debug" }
              }
            }
            """);

        Assert.Equal("gcc", Assert.Single(config.Projects).DefaultToolchain["all"]);
    }

    /// <summary>
    /// Every way a buildOutputs entry can be malformed is refused where the file is read, so the
    /// reader is told which line is wrong rather than handed a degenerate entry that witnesses
    /// nothing later.
    /// </summary>
    [Theory]
    [InlineData("""{ "projects": [ { "name": "a", "type": "cmake", "buildOutputs": [ 3 ] } ] }""", "a path, or a mapping")]
    [InlineData("""{ "projects": [ { "name": "a", "type": "cmake", "buildOutputs": [ ["x"] ] } ] }""", "a path, or a mapping")]
    [InlineData("""{ "projects": [ { "name": "a", "type": "cmake", "buildOutputs": [ { "windows": 3 } ] } ] }""", "is not a path")]
    [InlineData("""{ "projects": [ { "name": "a", "type": "cmake", "buildOutputs": [ { "windows": { "x": "y" } } ] } ] }""", "is not a path")]
    [InlineData("""{ "projects": [ { "name": "a", "type": "cmake", "buildOutputs": [ {} ] } ] }""", "names no path at all")]
    [InlineData("""{ "projects": [ { "name": "a", "type": "cmake", "buildOutputs": [ "" ] } ] }""", "empty path")]
    public void Load_RefusesAMalformedBuildOutput(string json, string expected)
    {
        var exception = LoadInvalid(json);

        Assert.Contains(expected, exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Two spellings of one platform are one key on the entry, so the second would silently replace
    /// the first and a leg would be witnessed by a file nobody meant to name.
    /// </summary>
    [Fact]
    public void Load_RefusesABuildOutputThatNamesOnePlatformTwice()
    {
        var exception = LoadInvalid("""
            {
              "projects": [
                { "name": "a", "type": "cmake",
                  "buildOutputs": [ { "windows": "bin/a.exe", "WINDOWS": "bin/b.exe" } ] }
              ]
            }
            """);

        Assert.Contains("names platform 'WINDOWS' twice", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A keyed entry comes back keyed. Written back as a bare string it would lose every platform
    /// but one; written back as a map, an entry spelled as a string would turn every save into a
    /// diff against a file nobody edited.
    /// </summary>
    [Fact]
    public void ABuildOutput_RoundTripsInTheShapeItWasWritten()
    {
        using var temp = new TempDirectory();
        var store = CreateStore();
        var path = temp.Combine("config.json");

        store.Save(path, new HarnessConfig
        {
            Projects =
            {
                new ProjectConfig
                {
                    Name = "a",
                    Type = "cmake",
                    BuildOutputs =
                    [
                        "compile_commands.json",
                        BuildOutput.Keyed([
                            new KeyValuePair<string, string>("windows", "bin/a.exe"),
                            new KeyValuePair<string, string>("all", "bin/a"),
                        ]),
                    ],
                },
            },
        });

        var text = File.ReadAllText(path);

        // The plain entry stays plain, and the keyed one keeps every platform it named.
        Assert.Contains("\"compile_commands.json\"", text, StringComparison.Ordinal);
        Assert.Contains("\"windows\"", text, StringComparison.Ordinal);

        var outputs = Assert.Single(store.Load(path).Projects).BuildOutputs;

        Assert.Equal("compile_commands.json", outputs[0].Plain);
        Assert.Null(outputs[1].Plain);
        Assert.Equal("bin/a.exe", outputs[1].For("windows"));
        Assert.Equal("bin/a", outputs[1].For("linux"));
    }

    /// <summary>
    /// A list naming only platforms no leg runs on removes the tool from every host, which reads
    /// exactly like never having declared it — and the spelling that causes it is one mistyped word.
    /// </summary>
    [Fact]
    public void Load_RejectsAToolNeededOnlyWhereNoLegRuns()
    {
        var exception = LoadInvalid("""
            {
              "buildConfigs": { "debug": {} },
              "tools": [ { "name": "clang", "platforms": ["macos"] } ],
              "legs": { "nix": { "os": "linux", "processor": "x86_64", "config": "debug" } }
            }
            """);

        Assert.Contains("tool 'clang'", exception.Message, StringComparison.Ordinal);
        Assert.Contains("never be checked anywhere", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A tool may be scoped narrower than an operating system: to toolchains, legs or leg sets,
    /// processors and emulators, each read as written.
    /// </summary>
    [Fact]
    public void ATool_MayNameTheToolchainsLegsProcessorsAndEmulatorsItIsNeededFor()
    {
        var tool = Assert.Single(LoadValid($$"""
            {
              "buildConfigs": { "debug": {} },
              "toolchains": { "gcc": { "platforms": ["linux"], "env": { "CC": "gcc" } } },
              "emulators": { "qemu-arm64": {{QemuArm64}} },
              "legs": { "arm": { "os": "linux", "processor": "arm64", "config": "debug", "toolchain": "gcc", "emulator": "qemu-arm64" } },
              "legSets": { "gate": ["arm"] },
              "tools": [ { "name": "qemu-aarch64", "toolchains": ["gcc"], "legs": ["gate"], "processors": ["arm64"], "emulators": ["qemu-arm64"] } ]
            }
            """).Tools);

        Assert.Equal(["gcc"], tool.Toolchains);
        Assert.Equal(["gate"], tool.Legs);
        Assert.Equal(["arm64"], tool.Processors);
        Assert.Equal(["qemu-arm64"], tool.Emulators);
    }

    /// <summary>
    /// A scope naming nothing declared is refused naming it: read as no scope, the tool would be
    /// needed everywhere, and read as an empty one, nowhere.
    /// </summary>
    [Theory]
    [InlineData("\"toolchains\": [\"msvcc\"]", "tool 'cl' names toolchain 'msvcc', which is not declared under toolchains")]
    [InlineData("\"legs\": [\"wn\"]", "tool 'cl' names leg 'wn', which is neither a leg nor a leg set")]
    [InlineData("\"emulators\": [\"qemu\"]", "tool 'cl' names emulator 'qemu', which is not declared under emulators")]
    [InlineData("\"processors\": [\"aarch64\"]", "tool 'cl' names processor 'aarch64', which is not a processor; expected one of")]
    public void Load_RejectsAToolScopeThatNamesNothingDeclared(string scope, string expected)
    {
        var exception = LoadInvalid($$"""
            {
              "buildConfigs": { "debug": {} },
              "legs": { "win": { "os": "windows", "processor": "x86_64", "config": "debug" } },
              "tools": [ { "name": "cl", {{scope}} } ]
            }
            """);

        Assert.Contains(expected, exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A tool's minimum version is read by the parser every copy's version is compared with, so one that would never
    /// compare - two parts, which a looser parser took - is refused where it is written, rather than leaving every copy
    /// of the tool unknown everywhere it runs; and a minimum needs a probe to read a copy's version by.
    /// </summary>
    [Theory]
    [InlineData("\"minVersion\": \"3.12\", \"probe\": {}", "tool 'python3' minVersion '3.12' is not a version written as major.minor.patch, such as '1.2.0'")]
    [InlineData("\"minVersion\": \"3.12.0\"", "tool 'python3' declares a minVersion and no probe, so no copy's version can be read to hold to it")]
    public void Load_RejectsAMinVersion_NoCopyCouldBeHeldTo(string declared, string expected)
    {
        var exception = LoadInvalid($$"""
            {
              "buildConfigs": { "debug": {} },
              "legs": { "win": { "os": "windows", "processor": "x86_64", "config": "debug" } },
              "tools": [ { "name": "python3", {{declared}} } ]
            }
            """);

        Assert.Contains(expected, exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Every scope must hold at once, so two that no one leg satisfies together cover nothing: the
    /// tool would never be checked anywhere, which reads exactly like never having declared it.
    /// </summary>
    [Fact]
    public void Load_RejectsAToolWhoseScopesTogetherCoverNoLeg()
    {
        var exception = LoadInvalid("""
            {
              "buildConfigs": { "debug": {} },
              "toolchains": { "msvc": { "platforms": ["windows"], "env": { "CC": "cl" } }, "gcc": { "platforms": ["linux"], "env": { "CC": "gcc" } } },
              "legs": {
                "win": { "os": "windows", "processor": "x86_64", "config": "debug", "toolchain": "msvc" },
                "nix": { "os": "linux", "processor": "x86_64", "config": "debug", "toolchain": "gcc" }
              },
              "tools": [ { "name": "cl", "platforms": ["linux"], "toolchains": ["msvc"] } ]
            }
            """);

        Assert.Contains(
            "tool 'cl' is needed only by legs of platforms linux and toolchains msvc, and no declared leg is one, so it would never be checked anywhere",
            exception.Message,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A toolchain CMake builds with names the compiler it builds with - as a CMake project's default,
    /// or as a CMake leg's own. One naming none left CMake to take whatever it found first, which is how
    /// a leg named msvc built with MinGW's gcc on every run.
    /// </summary>
    [Theory]
    [InlineData("""{ "projects": [{ "name": "app", "type": "cmake", "path": ".", "defaultToolchain": { "linux": "gcc" } }] }""")]
    [InlineData("""{ "projects": [{ "name": "app", "type": "cmake", "path": "." }], "buildConfigs": { "debug": {} }, "legs": { "lin": { "os": "linux", "processor": "x86_64", "config": "debug", "toolchain": "gcc" } } }""")]
    public void Load_RejectsAToolchainCMakeBuildsWith_ThatNamesNoCompiler(string uses)
    {
        var exception = LoadInvalid(
            uses[..^1] + """, "toolchains": { "gcc": { "platforms": ["linux"], "generator": "Ninja", "env": { "CFLAGS": "-O2" } } } }""");

        Assert.Contains(
            "toolchain 'gcc', which CMake builds with, names no compiler: declare CC or CXX under its env, CMAKE_C_COMPILER, "
            + "CMAKE_CXX_COMPILER or CMAKE_TOOLCHAIN_FILE under its cacheVars, or the compilerId CMake must configure it with",
            exception.Message,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// Any of these names a compiler for CMake: either language, in its environment or in the cache
    /// variable CMake is given for it - the one CMake itself reads first - a toolchain file, which
    /// names it for CMake, or the compilerId the build is held to.
    /// </summary>
    [Theory]
    [InlineData("\"env\": { \"CC\": \"gcc\" }")]
    [InlineData("\"env\": { \"CXX\": \"g++\" }")]
    [InlineData("\"cacheVars\": { \"CMAKE_C_COMPILER\": \"gcc\" }")]
    [InlineData("\"cacheVars\": { \"CMAKE_CXX_COMPILER\": \"g++\" }")]
    [InlineData("\"cacheVars\": { \"CMAKE_TOOLCHAIN_FILE\": \"cmake/arm-gcc.cmake\" }")]
    [InlineData("\"compilerId\": { \"C\": \"GNU\" }")]
    public void AToolchainNamingOneCompiler_AnyWay_IsAccepted(string names)
    {
        var config = LoadValid(
            $$"""{ "projects": [{ "name": "app", "type": "cmake", "path": ".", "defaultToolchain": { "linux": "gcc" } }], "toolchains": { "gcc": { "platforms": ["linux"], {{names}} } } }""");

        Assert.True(config.Toolchains.ContainsKey("gcc"));
    }

    /// <summary>
    /// A toolchain only a .NET or Dart project builds with names no compiler: their build systems
    /// resolve their own, and its cacheVars are that build's properties. Refused for it, a
    /// configuration that built was refused as a whole.
    /// </summary>
    [Fact]
    public void AToolchainOnlyANonCMakeProjectBuildsWith_NeedNameNoCompiler()
    {
        var config = LoadValid(
            """{ "projects": [{ "name": "app", "type": "dotnet", "path": "App.slnx", "defaultToolchain": { "all": "net" } }], "toolchains": { "net": { "platforms": ["all"], "cacheVars": { "TargetFramework": "net9.0" } } } }""");

        Assert.Equal("net9.0", config.Toolchains["net"].CacheVars["TargetFramework"]);
    }

    /// <summary>A toolchain may declare the compiler CMake must configure it with, by language.</summary>
    [Fact]
    public void AToolchain_MayDeclareTheCompilerCMakeMustConfigureItWith()
    {
        var config = LoadValid("""{ "toolchains": { "msvc": { "env": { "CC": "cl" }, "compilerId": { "C": "MSVC", "CXX": "MSVC" } } } }""");

        Assert.Equal("MSVC", config.Toolchains["msvc"].CompilerId["cxx"]);
    }

    /// <summary>
    /// A language CMake has no name like, or a language given no id, is refused: read as declared,
    /// it would never be answered, and every build would be unwitnessed over a typo.
    /// </summary>
    [Theory]
    [InlineData("\"C++\": \"MSVC\"", "toolchain 'msvc' compilerId names language 'C++', which is not a CMake language name such as C or CXX")]
    [InlineData("\"C\": \" \"", "toolchain 'msvc' compilerId gives 'C' no compiler id")]
    public void Load_RejectsACompilerIdThatNamesNoLanguageOrNoId(string entry, string expected)
    {
        var exception = LoadInvalid($$"""{ "toolchains": { "msvc": { "env": { "CC": "cl" }, "compilerId": { {{entry}} } } } }""");

        Assert.Contains(expected, exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A toolchain may name the developer environment its legs start in, declared once under
    /// developerEnvironments; Visual Studio's asks for the C++ build tools unless it names another
    /// component.
    /// </summary>
    [Fact]
    public void AToolchain_MayNameTheDeveloperEnvironmentItsLegsStartIn()
    {
        var config = LoadValid(
            """{ "developerEnvironments": { "vs": { "kind": "visualStudio" } }, "toolchains": { "msvc": { "platforms": ["windows"], "env": { "CC": "cl" }, "developerEnvironment": "vs" } } }""");

        Assert.Equal("vs", config.Toolchains["msvc"].DeveloperEnvironment);
        Assert.Equal(DeveloperEnvironmentKinds.VisualStudio, config.DeveloperEnvironments["VS"].Kind);
        Assert.Equal(DeveloperEnvironmentConfig.DefaultVisualStudioComponent, config.DeveloperEnvironments["vs"].RequiresComponent);

        // Naming no toolset is the default, and the toolset is the one vcvarsall.bat sets up by default.
        Assert.Null(config.DeveloperEnvironments["vs"].ToolsVersion);
    }

    /// <summary>
    /// A developer environment may name the MSVC toolset its legs build with - by its line's two numbers or all three -
    /// so two environments of one kind keep two toolsets apart on one machine; it is read as written, and a null is no
    /// toolset named.
    /// </summary>
    [Theory]
    [InlineData("\"14.44\"", "14.44")]
    [InlineData("\"14.44.35207\"", "14.44.35207")]
    [InlineData("null", null)]
    public void ADeveloperEnvironment_MayNameTheToolsetItsLegsBuildWith(string toolsVersion, string? read)
    {
        var config = LoadValid(
            $$"""{ "developerEnvironments": { "vs": { "kind": "visualStudio" }, "cuda": { "kind": "visualStudio", "toolsVersion": {{toolsVersion}} } } }""");

        Assert.Equal(read, config.DeveloperEnvironments["cuda"].ToolsVersion);
        Assert.Null(config.DeveloperEnvironments["vs"].ToolsVersion);
    }

    /// <summary>
    /// A toolsVersion that names no toolset as VC\Tools\MSVC names them is refused when the file is read, whole: its form
    /// alone is held, and never a particular toolset, which is the repository's to name and the survey's to find.
    /// </summary>
    [Theory]
    [InlineData("14")]
    [InlineData("14.44.17.14")]
    [InlineData("v143")]
    [InlineData("Preview")]
    [InlineData("14.44 ")]
    [InlineData("14..44")]
    [InlineData("14.x")]
    [InlineData("\u0661\u0664.\u0664\u0664")]
    public void Load_RejectsAToolsVersionThatNamesNoToolset(string toolsVersion)
    {
        var exception = LoadInvalid($$"""{ "developerEnvironments": { "cuda": { "kind": "visualStudio", "toolsVersion": "{{toolsVersion}}" } } }""");

        Assert.Contains(
            $"developer environment 'cuda' toolsVersion '{toolsVersion}' names no MSVC toolset; name one as VC\\Tools\\MSVC does, by its "
            + "first two numbers or all three - such as 14.44 or 14.44.35207 - or leave it out for the toolset vcvarsall.bat sets up by default",
            exception.Message,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A developer environment this build cannot set up is refused when the file is read, and so is a
    /// toolchain naming one that is not declared, or Visual Studio's on a platform it never exists on:
    /// a leg there would be turned away on every run for want of it.
    /// </summary>
    [Theory]
    [InlineData(
        """{ "developerEnvironments": { "vs": { "kind": "xcode" } } }""",
        "developer environment 'vs' has kind 'xcode'; this build sets up visualStudio")]
    [InlineData(
        """{ "developerEnvironments": { "vs": { "kind": "visualStudio", "requiresComponent": " " } } }""",
        "developer environment 'vs' requiresComponent is blank; leave it out for the C++ build tools")]
    [InlineData(
        """{ "developerEnvironments": { "vs": { "kind": "visualStudio", "toolsVersion": " " } } }""",
        "developer environment 'vs' toolsVersion is blank; leave it out for the toolset vcvarsall.bat sets up by default")]
    [InlineData(
        """{ "developerEnvironments": { "vs": { "kind": "visualStudio", "toolsVersion": "" } } }""",
        "developer environment 'vs' toolsVersion is blank; leave it out for the toolset vcvarsall.bat sets up by default")]
    [InlineData(
        """{ "toolchains": { "msvc": { "platforms": ["windows"], "env": { "CC": "cl" }, "developerEnvironment": "vs" } } }""",
        "toolchain 'msvc' names developer environment 'vs', which is not declared under developerEnvironments")]
    [InlineData(
        """{ "developerEnvironments": { "vs": { "kind": "visualStudio" } }, "toolchains": { "msvc": { "platforms": ["windows", "linux"], "env": { "CC": "cl" }, "developerEnvironment": "vs" } } }""",
        "toolchain 'msvc' names developer environment 'vs', which Visual Studio sets up on windows alone, and declares platforms windows and linux; declare \"platforms\": [\"windows\"] for it")]
    [InlineData(
        """{ "developerEnvironments": { "vs": { "kind": "visualStudio" } }, "toolchains": { "msvc": { "env": { "CC": "cl" }, "developerEnvironment": "vs" } } }""",
        "toolchain 'msvc' names developer environment 'vs', which Visual Studio sets up on windows alone, and declares platforms all; declare \"platforms\": [\"windows\"] for it")]
    public void Load_RejectsADeveloperEnvironmentNoLegCouldStartIn(string json, string expected)
    {
        var exception = LoadInvalid(json);

        Assert.Contains(expected, exception.Message, StringComparison.Ordinal);
    }

    private static JsonConfigStore CreateStore() => new(new PhysicalFileSystem(FilePermissionsFactory.Create()));

    /// <summary>
    /// Admission is read where it is declared - under defaults, hosts.local and each ssh host - in the words the file
    /// spells it, and a machine's section replaces the defaults' one field at a time: what neither says is the built-in
    /// value, and a machine where neither declares one admits every leg at once.
    /// </summary>
    [Fact]
    public void Admission_IsReadWhereDeclared_AndAMachinesSectionReplacesTheDefaultsFieldByField()
    {
        var config = LoadValid("""
            {
              "defaults": { "admission": { "heavyLegs": 3, "maxMemoryPercent": 80, "settleSeconds": [5, 10], "minFreeGiB": 4.5 } },
              "hosts": {
                "local": { "admission": { "heavyLegs": 1, "pollSeconds": 10, "maxWaitMinutes": 0.5, "minFreeGiB": 0 } },
                "ssh": { "vps": { "repositoryPath": "/r" } }
              },
              "sshItems": ["vps"]
            }
            """);

        var local = AdmissionSettings.RuleFor(config.Hosts.Local.Admission, config.Defaults.Admission);
        var vps = AdmissionSettings.RuleFor(config.Hosts.Ssh["vps"].Admission, config.Defaults.Admission);

        Assert.Equal(new AdmissionRule(1, 80, TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(30), 0) { Processes = null, Agents = AdmissionSettings.DefaultAgents }, local);
        Assert.Equal(new AdmissionRule(3, 80, TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(60), 9L << 29) { Processes = null, Agents = AdmissionSettings.DefaultAgents }, vps);
        Assert.Null(AdmissionSettings.RuleFor(null, null));
        Assert.Equal(
            new AdmissionRule(2, 76, TimeSpan.FromSeconds(90), TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(60), 2L << 30) { Processes = null, Agents = AdmissionSettings.DefaultAgents },
            AdmissionSettings.RuleFor(new AdmissionSettings(), null));
    }

    /// <summary>A section's every field is one a machine can admit heavy legs by, or the file is refused naming it.</summary>
    [Theory]
    [InlineData("""{ "defaults": { "admission": { "heavyLegs": 0 } } }""", "defaults.admission heavyLegs must be at least 1, found 0")]
    [InlineData("""{ "defaults": { "admission": { "maxMemoryPercent": 0 } } }""", "defaults.admission maxMemoryPercent must be above 0 and at most 100, found 0")]
    [InlineData("""{ "hosts": { "local": { "admission": { "maxMemoryPercent": 101 } } } }""", "hosts.local admission maxMemoryPercent must be above 0 and at most 100, found 101")]
    [InlineData("""{ "defaults": { "admission": { "settleSeconds": [90, 15] } } }""", "defaults.admission settleSeconds is [least, most], two whole numbers of seconds from 0 to 3600 with the least first, found [90, 15]")]
    [InlineData("""{ "defaults": { "admission": { "settleSeconds": [15] } } }""", "defaults.admission settleSeconds is [least, most]")]
    [InlineData("""{ "defaults": { "admission": { "settleSeconds": [0, 2147483647] } } }""", "found [0, 2147483647]")]
    [InlineData("""{ "defaults": { "admission": { "pollSeconds": 0 } } }""", "defaults.admission pollSeconds must be from 1 to 3600, found 0")]
    [InlineData("""{ "defaults": { "admission": { "pollSeconds": 5000000 } } }""", "defaults.admission pollSeconds must be from 1 to 3600, found 5000000")]
    [InlineData("""{ "hosts": { "ssh": { "vps": { "repositoryPath": "/r", "admission": { "maxWaitMinutes": 0 } } } }, "sshItems": ["vps"] }""", "hosts.ssh 'vps' admission maxWaitMinutes must be above 0 and at most 10080, found 0")]
    [InlineData("""{ "defaults": { "admission": { "maxWaitMinutes": 1e11 } } }""", "defaults.admission maxWaitMinutes must be above 0 and at most 10080, found 100000000000")]
    [InlineData("""{ "defaults": { "admission": { "maxWaitMinutes": 10080.5 } } }""", "defaults.admission maxWaitMinutes must be above 0 and at most 10080, found 10080.5")]
    [InlineData("""{ "defaults": { "admission": { "maxMemoryPercent": 100.5 } } }""", "defaults.admission maxMemoryPercent must be above 0 and at most 100, found 100.5")]
    [InlineData("""{ "defaults": { "admission": { "pollSeconds": 3601 } } }""", "defaults.admission pollSeconds must be from 1 to 3600, found 3601")]
    [InlineData("""{ "defaults": { "admission": { "settleSeconds": [-1, 5] } } }""", "found [-1, 5]")]
    [InlineData("""{ "defaults": { "admission": { "heavyLegs": -2 } } }""", "defaults.admission heavyLegs must be at least 1, found -2")]
    [InlineData("""{ "defaults": { "admission": { "minFreeGiB": -0.5 } } }""", "defaults.admission minFreeGiB must be from 0 and under 8589934592, the GiB a count of bytes holds, found -0.5")]
    [InlineData("""{ "hosts": { "local": { "admission": { "minFreeGiB": 1e10 } } } }""", "hosts.local admission minFreeGiB must be from 0 and under 8589934592, the GiB a count of bytes holds, found 10000000000")]
    [InlineData("""{ "defaults": { "admission": { "processes": 0 } } }""", "defaults.admission processes must be at least 1, found 0")]
    [InlineData("""{ "hosts": { "local": { "admission": { "agents": 0 } } } }""", "hosts.local admission agents must be at least 1, found 0")]
    public void Admission_ThatNoMachineCouldAdmitBy_IsRefused(string json, string expected)
        => Assert.Contains(expected, LoadInvalid(json).Message, StringComparison.Ordinal);

    /// <summary>Every bound admits the value at its edge: the least and the most a section may say load, and are the rule.</summary>
    [Fact]
    public void Admission_AtEveryBound_Loads()
    {
        var most = LoadValid("""{ "defaults": { "admission": { "heavyLegs": 1, "maxMemoryPercent": 100, "settleSeconds": [0, 3600], "pollSeconds": 3600, "maxWaitMinutes": 10080, "minFreeGiB": 1024 } } }""");
        var least = LoadValid("""{ "defaults": { "admission": { "maxMemoryPercent": 0.5, "settleSeconds": [5, 5], "pollSeconds": 1, "maxWaitMinutes": 0.1, "minFreeGiB": 0 } } }""");

        Assert.Equal(
            new AdmissionRule(1, 100, TimeSpan.FromSeconds(3600), TimeSpan.FromSeconds(3600), TimeSpan.FromMinutes(10080), 1L << 40) { Processes = null, Agents = AdmissionSettings.DefaultAgents },
            AdmissionSettings.RuleFor(null, most.Defaults.Admission));
        Assert.Equal(
            new AdmissionRule(2, 0.5, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(1), TimeSpan.FromMinutes(0.1), 0) { Processes = null, Agents = AdmissionSettings.DefaultAgents },
            AdmissionSettings.RuleFor(null, least.Defaults.Admission));
    }

    /// <summary>
    /// The dispatch queue's aging bound is any number of minutes from none to all a span of time holds - one longer than
    /// any wait asks that no share age, which a machine may ask - and only a number outside that is refused: the range is
    /// the time the bound is kept as, never a choice of the tool's.
    /// </summary>
    [Fact]
    public void AnAgingBound_IsAnyNumberOfMinutesASpanOfTimeHolds()
    {
        var month = LoadValid("""{ "defaults": { "admission": { "ageAfterMinutes": 43200 } } }""");

        Assert.Equal(TimeSpan.FromDays(30), AdmissionSettings.RuleFor(null, month.Defaults.Admission)!.AgeAfter);
        Assert.Equal(TimeSpan.Zero, AdmissionSettings.RuleFor(null, new AdmissionSettings { AgeAfterMinutes = 0 })!.AgeAfter);
        Assert.Equal(TimeSpan.MaxValue, AdmissionSettings.RuleFor(null, new AdmissionSettings { AgeAfterMinutes = AdmissionSettings.MostAgeAfterMinutes })!.AgeAfter);

        foreach (var (given, said) in new[] { ("-1", "-1"), ("1e300", "1E+300") })
        {
            Assert.Contains(
                $"defaults.admission ageAfterMinutes must be from 0 and no more minutes than a span of time holds "
                    + $"({AdmissionSettings.MostAgeAfterMinutes.ToString(System.Globalization.CultureInfo.InvariantCulture)}), found {said}",
                LoadInvalid($$"""{ "defaults": { "admission": { "ageAfterMinutes": {{given}} } } }""").Message,
                StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// A rule built from sections no file was read into is held to the bounds a file is: refused, naming what is out of
    /// them, rather than waited by - a count of none would hold every leg back, and a settle whose least passes its most
    /// would fail the leg picking it.
    /// </summary>
    [Fact]
    public void AnAdmissionRuleBuiltInCode_IsHeldToTheBoundsAFileIs()
    {
        var refusal = Assert.Throws<ConfigException>(() => AdmissionSettings.RuleFor(
            new AdmissionSettings { HeavyLegs = 0, SettleSeconds = [20, 10] },
            null));

        Assert.Contains("admission heavyLegs must be at least 1, found 0", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("admission settleSeconds is [least, most]", refusal.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A WSL distribution runs on this machine, whose slots and memory its legs share, so a section of its own would be
    /// a second rule for them: refused, pointing at hosts.local and defaults.
    /// </summary>
    [Fact]
    public void Admission_UnderAWslDistribution_IsRefused()
    {
        var exception = LoadInvalid("""
            {
              "hosts": { "wsl": { "Ubuntu": { "repositoryPath": "/home/dev/repo", "admission": { "heavyLegs": 1 } } } },
              "wslDistros": ["Ubuntu"]
            }
            """);

        Assert.Contains("hosts.wsl 'Ubuntu' admission: a WSL distribution runs on this machine", exception.Message, StringComparison.Ordinal);
        Assert.Contains("declare admission under hosts.local or defaults", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A runner that requires the build is heavy, since its build is: one saying heavy is false is refused rather than
    /// believed, offering either fix, since either works.
    /// </summary>
    [Fact]
    public void ARunnerSayingItIsNotHeavy_WhileItRequiresTheBuild_IsRefused()
    {
        var exception = LoadInvalid("""
            { "predefinedRunners": { "bench": { "action": "bench/bench.yml", "requireBuild": true, "heavy": false } } }
            """);

        Assert.Contains(
            "predefined runner 'bench' says heavy is false, and builds its legs first, which is heavy - the runner requires the "
            + "build: leave heavy out, or drop requireBuild",
            exception.Message,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// Build and test legs are heavy; a runner's are where it builds or says it is heavy; a copy's, and a runner's that
    /// only reads the tree, are light.
    /// </summary>
    [Fact]
    public void WhatIsHeavy_IsWhatBuildsOrTests_OrARunnerSaysIs()
    {
        Assert.True(Core.Legs.LegWorkload.BuildOnly.Heavy);
        Assert.True(Core.Legs.LegWorkload.BuildAndTest.Heavy);
        Assert.True(new Core.Legs.LegWorkload(Build: false, Test: true, []).Heavy);
        Assert.False(Core.Legs.LegWorkload.Copy.Heavy);

        Assert.True(Core.Legs.LegWorkload.ForRunner(new RunnerConfig { Action = "a/a.yml", RequireBuild = true }, null).Heavy);
        Assert.True(Core.Legs.LegWorkload.ForRunner(new RunnerConfig { Action = "a/a.yml", Heavy = true }, null).Heavy);
        Assert.False(Core.Legs.LegWorkload.ForRunner(new RunnerConfig { Action = "a/a.yml" }, null).Heavy);
        Assert.True(Core.Legs.LegWorkload.ForRunner(new RunnerConfig { Action = "a/a.yml", Heavy = true }, null).On("linux").Heavy);
    }

    /// <summary>
    /// A runner its expected exceptions' run checks name runs within its legs, so one of them heavy - requiring the build,
    /// or saying so - makes the legs heavy, whatever the runner carrying the checks says of its own work.
    /// </summary>
    [Fact]
    public void ARunnerWhoseRunChecksNameAHeavyRunner_IsHeavy()
    {
        var light = new RunnerConfig { Action = "a/a.yml" };

        Assert.True(Core.Legs.LegWorkload.ForRunner(light, null, [("b", new RunnerConfig { Action = "b/b.yml", Heavy = true }, null, false)]).Heavy);
        Assert.True(Core.Legs.LegWorkload.ForRunner(light, null, [("b", new RunnerConfig { Action = "b/b.yml", RequireBuild = true }, null, false)]).Heavy);
        Assert.False(Core.Legs.LegWorkload.ForRunner(light, null, [("b", new RunnerConfig { Action = "b/b.yml" }, null, false)]).Heavy);
        Assert.False(Core.Legs.LegWorkload.ForRunner(light, null, []).Heavy);

        // One whose steps could not be read counts heavy: nothing says it is not.
        Assert.True(Core.Legs.LegWorkload.ForRunner(light, null, [("b", new RunnerConfig { Action = "b/b.yml" }, null, true)]).Heavy);
    }

    /// <summary>
    /// A step declared heavy makes heavy every leg of a run that runs it - named with --manual-step, through a runner that
    /// says nothing of its weight or says it is light - and a run that leaves it out stays as light as its runner. One
    /// limited by runOn makes heavy the legs of those systems alone. A run check's runner whose steps include one is heavy
    /// the same way. Declared only on runners, a light runner sharing an action with a heavy manual step started it with
    /// no slot at all.
    /// </summary>
    [Fact]
    public void AHeavyStep_MakesHeavyARunThatRunsIt_WhicheverRunnerStartsIt()
    {
        var action = ActionKit.Parse(
            Path.Combine("actions", "sqlite", "sqlite.yml"),
            """
            steps:
              - name: self-test
                run: [[python3, self_test.py]]
              - name: recompile
                manual: true
                heavy: true
                successPattern: '^built'
                run: [[cmake, --build, build]]
              - name: profile
                manual: true
                heavy: true
                runOn: [linux]
                successPattern: '^profiled'
                run: [[perf, record, ./app]]
            """);

        Assert.True(action.Steps[1].Heavy);
        Assert.False(action.Steps[0].Heavy);

        Core.Legs.LegWorkload Run(RunnerConfig runner, params string[] manual)
            => Core.Legs.LegWorkload.ForRunner(runner, Core.Runners.StepSelection.For(runner, manual).Apply("sqlite", action).File);

        foreach (var runner in new[] { new RunnerConfig { Action = "sqlite" }, new RunnerConfig { Action = "sqlite", Heavy = false } })
        {
            Assert.False(Run(runner).On("linux").Heavy);
            Assert.True(Run(runner, "recompile").On("windows").Heavy);
            Assert.True(Run(runner, "profile").On("linux").Heavy);
            Assert.False(Run(runner, "profile").On("windows").Heavy);
        }

        var checks = new RunnerConfig { Action = "sqlite", Steps = ["recompile"] };
        var light = new RunnerConfig { Action = "a/a.yml" };

        Assert.True(Core.Legs.LegWorkload.ForRunner(light, null, [("rebuild", checks, Core.Runners.StepSelection.For(checks, []).Apply("rebuild", action).File, false)]).Heavy);
    }

    /// <summary>
    /// A step whose run line - its program included - or working directory names what the build makes, {product} or
    /// {buildDir}, builds every leg of a run that runs it first: by default, named with --manual-step, or needed by a step
    /// named, through a runner that declares no requireBuild or says it is light; and a run that leaves it out builds
    /// nothing. One limited by runOn builds, and so makes heavy, the legs of those systems alone. A brace written
    /// doubled, and another expander's ${...}, name nothing. A runner's own phase naming either - in its command, or as
    /// its working directory - builds as a step does. Unbuilt, such a step read whatever the last build left.
    /// </summary>
    [Fact]
    public void AStepNamingWhatTheBuildMakes_BuildsTheLegsOfARunThatRunsIt_WhicheverRunnerStartsIt()
    {
        var action = ActionKit.Parse(
            Path.Combine("actions", "sqlite", "sqlite.yml"),
            """
            steps:
              - name: self-test
                run: [[python3, self_test.py, '--app={{product}}', '${buildDir}']]
              - name: recompile
                manual: true
                successPattern: '^built'
                run: [[python3, recompile.py, '--app={product}', '--out={buildDir}/recompile']]
              - name: report
                manual: true
                needs: [recompile]
                successPattern: '^reported'
                run: [[python3, report.py]]
              - name: deps
                manual: true
                successPattern: '^deps'
                workingDirectory: '{buildDir}'
                run: [[python3, deps.py]]
              - name: bench
                manual: true
                successPattern: '^benched'
                run: [['{buildDir}/bin/app', --bench]]
              - name: profile
                manual: true
                runOn: [linux]
                successPattern: '^profiled'
                run: [[perf, record, '{buildDir}/bin/app']]
            """);

        Assert.Equal([false, true, false, true, true, true], action.Steps.Select(step => step.NeedsBuild));
        Assert.Equal(["product", "buildDir"], action.Steps[1].NamesOfTheBuild);

        Core.Legs.LegWorkload Run(RunnerConfig runner, params string[] manual)
            => Core.Legs.LegWorkload.ForRunner(runner, Core.Runners.StepSelection.For(runner, manual).Apply("sqlite", action).File);

        foreach (var runner in new[] { new RunnerConfig { Action = "sqlite" }, new RunnerConfig { Action = "sqlite", Heavy = false } })
        {
            Assert.False(Run(runner).On("linux").Build);
            Assert.False(Run(runner).On("linux").Heavy);
            Assert.True(Run(runner, "recompile").On("windows").Build);
            Assert.True(Run(runner, "recompile").On("windows").Heavy);
            Assert.True(Run(runner, "report").On("windows").Build);
            Assert.True(Run(runner, "deps").On("windows").Build);
            Assert.True(Run(runner, "bench").On("windows").Build);
            Assert.True(Run(runner, "profile").On("Linux").Build);
            Assert.True(Run(runner, "profile").On("linux").Heavy);
            Assert.False(Run(runner, "profile").On("windows").Build);
            Assert.False(Run(runner, "profile").On("windows").Heavy);
        }

        // Which legs a step limited by runOn builds is known once each leg's system is: asked before, it builds none yet.
        Assert.False(Run(new RunnerConfig { Action = "sqlite" }, "profile").Build);

        Assert.Equal("step 'recompile' names {product} and {buildDir}", Assert.Single(Run(new RunnerConfig { Action = "sqlite" }, "recompile").BuiltBy).Reason);

        // A step every run runs builds every leg of a run that names none.
        var corpus = ActionKit.Parse(
            Path.Combine("actions", "corpus", "corpus.yml"),
            """
            steps:
              - name: corpus
                run: [[python3, corpus.py, '--app={product}']]
            """);

        Assert.True(Core.Legs.LegWorkload.ForRunner(new RunnerConfig { Action = "corpus" }, Core.Runners.StepSelection.Default.Apply("corpus", corpus).File).Build);

        var phases = new RunnerConfig { Phases = [new RunnerPhase { Name = "deps", Command = ["python3", "deps.py", "{buildDir}"] }] };
        var inTheBuild = new RunnerConfig { Phases = [new RunnerPhase { Name = "ctest", Command = ["ctest"], WorkingDirectory = "{buildDir}" }] };
        var reads = new RunnerConfig { Phases = [new RunnerPhase { Name = "lint", Command = ["python3", "lint.py"], WorkingDirectory = "{treeDir}" }] };

        Assert.True(Core.Legs.LegWorkload.ForRunner(phases, null).Build);
        Assert.True(Core.Legs.LegWorkload.ForRunner(inTheBuild, null).Build);
        Assert.False(Core.Legs.LegWorkload.ForRunner(reads, null).Build);
    }

    /// <summary>
    /// A run check runs on its leg as the runner carrying it left it, and is never built itself, so a check whose runner
    /// needs the build - requiring it, or by a step or phase naming what the build makes, on every system or on those its
    /// runOn names - builds the carrier's legs first, and says whose need it is. One whose steps could not be read is
    /// heavy, and builds nothing, whatever its runner requires: the check that runs it is refused, so a build made for it
    /// would be made for nothing.
    /// </summary>
    [Fact]
    public void ARunnerWhoseRunCheckNeedsTheBuild_BuildsItsLegsFirst()
    {
        var action = ActionKit.Parse(
            Path.Combine("actions", "sqlite", "sqlite.yml"),
            """
            steps:
              - name: self-test
                run: [[python3, self_test.py]]
              - name: recompile
                manual: true
                successPattern: '^built'
                run: [[python3, recompile.py, '--app={product}']]
              - name: profile
                manual: true
                runOn: [linux]
                successPattern: '^profiled'
                run: [[perf, record, '{product}']]
            """);

        var light = new RunnerConfig { Action = "a/a.yml" };

        Core.Legs.LegWorkload Carrying(params string[] steps)
        {
            var check = new RunnerConfig { Action = "sqlite", Steps = steps.Length == 0 ? null : [.. steps] };

            return Core.Legs.LegWorkload.ForRunner(
                light,
                null,
                [("confirm", check, Core.Runners.StepSelection.For(check, []).Apply("confirm", action).File, false)]);
        }

        Assert.True(Carrying("recompile").Build);
        Assert.Equal(
            "step 'recompile' of runner 'confirm', which a run check names, names {product}",
            Assert.Single(Carrying("recompile").BuiltBy).Reason);
        Assert.False(Carrying().Build);
        Assert.False(Carrying("profile").Build);
        Assert.True(Carrying("profile").On("linux").Build);
        Assert.False(Carrying("profile").On("windows").Build);

        var requiring = Core.Legs.LegWorkload.ForRunner(light, null, [("confirm", new RunnerConfig { Action = "b/b.yml", RequireBuild = true }, null, false)]);

        Assert.True(requiring.Build);
        Assert.Equal("runner 'confirm', which a run check names, requires the build", Assert.Single(requiring.BuiltBy).Reason);

        var phased = new RunnerConfig { Phases = [new RunnerPhase { Name = "deps", Command = ["python3", "deps.py"], WorkingDirectory = "{buildDir}" }] };

        Assert.Equal(
            "phase 'deps' of runner 'confirm', which a run check names, names {buildDir}",
            Assert.Single(Core.Legs.LegWorkload.ForRunner(light, null, [("confirm", phased, null, false)]).BuiltBy).Reason);

        var unread = Core.Legs.LegWorkload.ForRunner(light, null, [("confirm", new RunnerConfig { Action = "b/b.yml", RequireBuild = true }, null, true)]);

        Assert.True(unread.Heavy);
        Assert.False(unread.Build);
        Assert.Empty(unread.BuiltBy);
        Assert.False(unread.On("linux").Build);
    }

    /// <summary>
    /// A leg a run would build that cannot be built - it names no project, or no toolchain for its system - is refused
    /// before any host is measured, naming every such leg, why, and what builds it; so is a step of the run's own runner
    /// naming {product} on a leg whose project declares no one file for its system; one refusal names both kinds at once.
    /// A leg the run does not build is asked nothing, and a product a run check's step names is that check's to refuse.
    /// For a runner requiring the build, the first was found only where the leg's build began: it ended the whole run
    /// once its hosts were measured, without saying what built the leg; the second was refused only after the build it
    /// had cost.
    /// </summary>
    [Fact]
    public void ALegARunWouldBuild_ThatCannotBeBuilt_OrHasNoProduct_IsRefusedBeforeAnythingStarts()
    {
        var config = new HarnessConfig
        {
            Toolchains = { ["sdk"] = new ToolchainConfig { Platforms = ["windows", "linux", "macos"] } },
            BuildConfigs = { ["debug"] = new BuildConfiguration() },
            Projects =
            {
                new ProjectConfig { Name = "app", Type = "dotnet", Path = "app.csproj", BuildOutputs = [BuildOutput.Keyed([new("windows", "app.exe"), new("linux", "app")])] },
                new ProjectConfig { Name = "tool", Type = "dotnet", Path = "tool.csproj" },
                new ProjectConfig { Name = "engine", Type = "cmake", BuildOutputs = [BuildOutput.Everywhere("engine")] },
            },
            Legs =
            {
                ["win"] = new LegConfig { Os = "windows", Processor = "x86_64", Config = "debug", Toolchain = "sdk", Project = "app" },
                ["mac"] = new LegConfig { Os = "macos", Processor = "arm64", Config = "debug", Toolchain = "sdk", Project = "app" },
                ["lone"] = new LegConfig { Os = "linux", Processor = "x86_64", Config = "debug" },
                ["bare"] = new LegConfig { Os = "linux", Processor = "arm64", Config = "debug", Project = "engine" },
            },
        };

        var action = ActionKit.Parse(
            Path.Combine("actions", "probe", "probe.yml"),
            """
            steps:
              - name: version
                run: [[python3, version.py]]
              - name: measure
                manual: true
                successPattern: '^measured'
                run: [[python3, measure.py, '--app={product}']]
              - name: winbench
                manual: true
                runOn: [windows]
                successPattern: '^benched'
                run: [[python3, bench.py, '--out={buildDir}']]
            """);

        var light = new RunnerConfig { Action = "probe" };
        var requiring = new RunnerConfig { Action = "probe", RequireBuild = true };

        Core.Legs.LegWorkload Run(RunnerConfig runner, params string[] manual)
            => Core.Legs.LegWorkload.ForRunner(runner, Core.Runners.StepSelection.For(runner, manual).Apply("probe", action).File);

        List<Core.Legs.SelectedLeg> Legs(params string[] names) => [.. names.Select(name => new Core.Legs.SelectedLeg(name, config.Legs[name]))];

        Core.Results.HarnessException Refusal(Core.Legs.LegWorkload workload, params string[] names)
            => Assert.Throws<Core.Results.HarnessException>(() => workload.RequireBuildable(config, "probe", Legs(names)));

        // A run that builds nothing is asked nothing, nor one building a leg it can build whose product it can name, nor
        // one whose step limited by runOn builds no leg of the system asked about.
        Run(light).RequireBuildable(config, "probe", Legs("lone", "bare", "mac"));
        Run(light, "measure").RequireBuildable(config, "probe", Legs("win"));
        Run(light, "winbench").RequireBuildable(config, "probe", Legs("lone", "bare"));

        var unbuildable = Refusal(Run(light, "measure"), "lone", "bare", "win");

        Assert.Equal(Core.Results.HarnessExit.ConfigInvalid, unbuildable.ExitCode);
        Assert.Equal(
            string.Join(
                Environment.NewLine,
                [
                    "A run of runner 'probe' cannot run every leg it reaches, so nothing was run.",
                    "It builds 2 legs first that cannot be built: leave them out of the run - with --legs, or from the runner's own "
                        + "legs - or give each a project and a toolchain to build:",
                    "  - Leg 'lone' cannot be built: it names no project, and neither defaults.project nor a single declared "
                        + "project supplies one. The run builds it first because step 'measure' names {product}.",
                    "  - Leg 'bare' cannot be built: it names no toolchain, and project 'engine' declares no default toolchain for "
                        + "linux, nor is of a type whose build picks its own compiler (dotnet, dart). The run builds it first "
                        + "because step 'measure' names {product}.",
                ]),
            unbuildable.Message);

        Assert.Contains(
            "The run builds it first because the runner requires the build.",
            Refusal(Run(requiring), "lone").Message,
            StringComparison.Ordinal);

        var productless = Refusal(Run(requiring, "measure"), "mac", "win");

        Assert.Equal(Core.Results.HarnessExit.ConfigInvalid, productless.ExitCode);
        Assert.Equal(
            string.Join(
                Environment.NewLine,
                [
                    "A run of runner 'probe' cannot run every leg it reaches, so nothing was run.",
                    "It runs a step or phase naming {product} where no one product fills it in: leave the leg out, or declare one "
                        + "build output for its system:",
                    "  - Leg 'mac': step 'measure' names {product}, and project 'app' declares no buildOutputs for macos.",
                ]),
            productless.Message);

        // Both kinds in one refusal, so the reader has every leg to deal with at once rather than one kind per run.
        var both = Refusal(Run(requiring, "measure"), "lone", "mac");

        Assert.Contains("It builds a leg first that cannot be built: leave it out of the run", both.Message, StringComparison.Ordinal);
        Assert.Contains("  - Leg 'lone' cannot be built: it names no project", both.Message, StringComparison.Ordinal);
        Assert.Contains("  - Leg 'mac': step 'measure' names {product}, and project 'app'", both.Message, StringComparison.Ordinal);

        // A phase of the run's own runner naming {product} is refused as a step is, and called a phase.
        var phased = new RunnerConfig { Phases = [new RunnerPhase { Name = "measure", Command = ["{product}"] }] };

        Assert.Contains(
            "  - Leg 'mac': phase 'measure' names {product}, and project 'app' declares no buildOutputs for macos.",
            Refusal(Core.Legs.LegWorkload.ForRunner(phased, null), "mac").Message,
            StringComparison.Ordinal);

        // A workload that builds every leg as such names nothing that builds it, and says only why it cannot be built.
        Assert.EndsWith(
            "  - Leg 'lone' cannot be built: it names no project, and neither defaults.project nor a single declared project "
                + "supplies one.",
            Refusal(Core.Legs.LegWorkload.BuildOnly, "lone").Message,
            StringComparison.Ordinal);

        // A product a run check's step names is the check's to refuse, when it runs; a leg the check builds and that
        // cannot be built is refused here, naming the check.
        var check = new RunnerConfig { Action = "probe", Steps = ["measure"] };
        var carrying = Core.Legs.LegWorkload.ForRunner(
            light,
            Core.Runners.StepSelection.For(light, []).Apply("probe", action).File,
            [("confirm", check, Core.Runners.StepSelection.For(check, []).Apply("confirm", action).File, false)]);

        carrying.RequireBuildable(config, "probe", Legs("mac"));

        Assert.Contains(
            "The run builds it first because step 'measure' of runner 'confirm', which a run check names, names {product}.",
            Refusal(carrying, "lone").Message,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A step or a runner's phase naming one of the leg's compilers - as its program, in an argument, or as its working
    /// directory - reads what the build identified, so every leg of a run that runs it is built first, as for
    /// {product}. Where no build of the leg's project identifies a compiler - another tool than CMake builds it - the
    /// run is refused before any host is measured, naming the leg, the step and why: refused after its build, the leg
    /// would have cost that build to say what the configuration already said. A run check's step naming one is the
    /// check's to refuse, when it runs.
    /// </summary>
    [Fact]
    public void AStepNamingTheLegsCompiler_BuildsItsLegFirst_AndIsRefusedWhereNoBuildIdentifiesOne()
    {
        var config = new HarnessConfig
        {
            Toolchains = { ["sdk"] = new ToolchainConfig { Platforms = ["windows", "linux"] } },
            BuildConfigs = { ["debug"] = new BuildConfiguration() },
            Projects =
            {
                new ProjectConfig { Name = "engine", Type = "cmake" },

                // It declares what it builds, so nothing but its compiler is wrong with it.
                new ProjectConfig { Name = "app", Type = "dotnet", Path = "app.csproj", BuildOutputs = ["app.dll"] },
            },
            Legs =
            {
                ["native"] = new LegConfig { Os = "linux", Processor = "x86_64", Config = "debug", Toolchain = "sdk", Project = "engine" },
                ["managed"] = new LegConfig { Os = "linux", Processor = "x86_64", Config = "debug", Toolchain = "sdk", Project = "app" },
                ["win"] = new LegConfig { Os = "windows", Processor = "x86_64", Config = "debug", Toolchain = "sdk", Project = "app" },
            },
        };

        var action = ActionKit.Parse(
            Path.Combine("actions", "census", "census.yml"),
            """
            steps:
              - name: version
                run: [[python3, version.py]]
              - name: census
                manual: true
                successPattern: '^counted'
                run: [[python3, census.py, --cc, '{compiler_C}', --cxx, '{compiler_CXX}', --into, '{buildDir}']]
              - name: probe
                manual: true
                runOn: [linux]
                successPattern: 'Free Software'
                run: [['{compiler_CXX}', --version]]
              - name: literal
                manual: true
                successPattern: '^said'
                run: [[python3, say.py, '{{compiler_C}}', '${compiler_CXX}']]
            """);

        Assert.Equal([false, true, true, false], action.Steps.Select(step => step.NeedsBuild));
        Assert.Equal(["compiler_C", "compiler_CXX", "buildDir"], action.Steps[1].NamesOfTheBuild);
        Assert.Equal(["compiler_CXX"], action.Steps[2].NamesOfTheBuild);

        var light = new RunnerConfig { Action = "census", Heavy = false };

        Core.Legs.LegWorkload Run(params string[] manual)
            => Core.Legs.LegWorkload.ForRunner(light, Core.Runners.StepSelection.For(light, manual).Apply("census", action).File);

        List<Core.Legs.SelectedLeg> Legs(params string[] names) => [.. names.Select(name => new Core.Legs.SelectedLeg(name, config.Legs[name]))];

        Assert.False(Run().Build);
        Assert.False(Run("literal").Build);
        Assert.True(Run("census").Build);
        Assert.True(Run("census").Heavy);
        Assert.True(Run("probe").On("linux").Build);
        Assert.False(Run("probe").On("windows").Build);
        Assert.Equal("step 'census' names {compiler_C}, {compiler_CXX} and {buildDir}", Assert.Single(Run("census").BuiltBy).Reason);

        var phased = new RunnerConfig { Phases = [new RunnerPhase { Name = "probe", Command = ["{compiler_C}", "-dumpversion"] }] };
        var inside = new RunnerConfig { Phases = [new RunnerPhase { Name = "probe", Command = ["python3", "probe.py"], WorkingDirectory = "{compiler_CXX}" }] };

        Assert.True(Core.Legs.LegWorkload.ForRunner(phased, null).Build);
        Assert.Equal("phase 'probe' names {compiler_CXX}", Assert.Single(Core.Legs.LegWorkload.ForRunner(inside, null).BuiltBy).Reason);

        // A leg CMake builds is asked nothing more: which compiler its build identifies is the build's to say.
        Run("census").RequireBuildable(config, "census", Legs("native"));
        Run("probe").RequireBuildable(config, "census", Legs("native", "win"));
        Run().RequireBuildable(config, "census", Legs("managed"));
        Run("literal").RequireBuildable(config, "census", Legs("managed"));

        var refusal = Assert.Throws<Core.Results.HarnessException>(() => Run("census", "probe").RequireBuildable(config, "census", Legs("native", "managed", "win")));

        Assert.Equal(Core.Results.HarnessExit.ConfigInvalid, refusal.ExitCode);
        Assert.Equal(
            string.Join(
                Environment.NewLine,
                [
                    "A run of runner 'census' cannot run every leg it reaches, so nothing was run.",
                    "It runs a step or phase naming a compiler where no build of the leg identifies one: leave the leg out, or take the "
                        + "name out:",
                    "  - Leg 'managed': step 'census' names {compiler_C} and {compiler_CXX}, and project 'app' is built by dotnet, which "
                        + "identifies no compiler: only a build CMake configures records one.",
                    "  - Leg 'managed': step 'probe' names {compiler_CXX}, and project 'app' is built by dotnet, which identifies no "
                        + "compiler: only a build CMake configures records one.",
                    "  - Leg 'win': step 'census' names {compiler_C} and {compiler_CXX}, and project 'app' is built by dotnet, which "
                        + "identifies no compiler: only a build CMake configures records one.",
                ]),
            refusal.Message);

        // A phase of the run's own runner is refused as a step is, and called a phase.
        Assert.Contains(
            "  - Leg 'managed': phase 'probe' names {compiler_C}, and project 'app' is built by dotnet",
            Assert.Throws<Core.Results.HarnessException>(() => Core.Legs.LegWorkload.ForRunner(phased, null).RequireBuildable(config, "census", Legs("managed"))).Message,
            StringComparison.Ordinal);

        // A run check's step naming one is the check's to refuse, when it runs.
        var check = new RunnerConfig { Action = "census", Steps = ["census"] };
        var carrying = Core.Legs.LegWorkload.ForRunner(
            light,
            Core.Runners.StepSelection.For(light, []).Apply("census", action).File,
            [("confirm", check, Core.Runners.StepSelection.For(check, []).Apply("confirm", action).File, false)]);

        Assert.True(carrying.Build);
        carrying.RequireBuildable(config, "census", Legs("managed"));
    }

    /// <summary>
    /// What a run's refusal gives for a leg is what builds that leg, on its own system - a step limited by runOn to
    /// another names nothing there - and a leg is refused for its product only where a step names {product}: a step
    /// naming the build directory alone reads no one file, so a project declaring several asks nothing of it, while one
    /// naming the product is refused, naming the files there are to choose from.
    /// </summary>
    [Fact]
    public void ARunsRefusal_NamesWhatBuildsTheLegOnItsSystem_AndAProductOnlyWhereOneIsNamed()
    {
        var config = new HarnessConfig
        {
            Toolchains = { ["sdk"] = new ToolchainConfig { Platforms = ["windows", "linux", "macos"] } },
            BuildConfigs = { ["debug"] = new BuildConfiguration() },
            Projects =
            {
                new ProjectConfig { Name = "many", Type = "dotnet", Path = "many.csproj", BuildOutputs = [BuildOutput.Everywhere("a"), BuildOutput.Everywhere("b")] },
                new ProjectConfig { Name = "engine", Type = "cmake" },
            },
            Legs =
            {
                ["lone"] = new LegConfig { Os = "linux", Processor = "x86_64", Config = "debug", Project = "engine" },
                ["twice"] = new LegConfig { Os = "linux", Processor = "arm64", Config = "debug", Toolchain = "sdk", Project = "many" },
            },
        };

        var action = ActionKit.Parse(
            Path.Combine("actions", "probe", "probe.yml"),
            """
            steps:
              - name: version
                run: [[python3, version.py]]
              - name: measure
                manual: true
                successPattern: '^measured'
                run: [[python3, measure.py, '--app={product}']]
              - name: winbench
                manual: true
                runOn: [windows]
                successPattern: '^benched'
                run: [[python3, bench.py, '--out={buildDir}']]
              - name: linbench
                manual: true
                runOn: [linux]
                successPattern: '^benched'
                run: [[python3, bench.py, '--out={buildDir}']]
            """);

        var runner = new RunnerConfig { Action = "probe" };

        Core.Legs.LegWorkload Run(params string[] manual)
            => Core.Legs.LegWorkload.ForRunner(runner, Core.Runners.StepSelection.For(runner, manual).Apply("probe", action).File);

        List<Core.Legs.SelectedLeg> Legs(params string[] names) => [.. names.Select(name => new Core.Legs.SelectedLeg(name, config.Legs[name]))];

        // 'lone' names no toolchain, nor does its CMake project for linux, so it cannot be built; winbench builds no linux leg.
        var lone = Assert.Throws<Core.Results.HarnessException>(() => Run("measure", "winbench").RequireBuildable(config, "probe", Legs("lone")));

        Assert.Contains("The run builds it first because step 'measure' names {product}.", lone.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("winbench", lone.Message, StringComparison.Ordinal);

        Run("linbench").RequireBuildable(config, "probe", Legs("twice"));

        var several = Assert.Throws<Core.Results.HarnessException>(() => Run("measure", "linbench").RequireBuildable(config, "probe", Legs("twice")));

        Assert.Contains(
            "  - Leg 'twice': step 'measure' names {product}, and project 'many' declares 2 buildOutputs for linux (a, b)",
            several.Message,
            StringComparison.Ordinal);
        Assert.DoesNotContain("linbench", several.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A runner's own phase naming what the build makes builds its legs, and a build is heavy: one saying heavy is false
    /// beside it is refused, as one beside requireBuild is, rather than believed. Every phase that builds is named, and
    /// requireBuild beside them, and dropping requireBuild is not offered where a phase would still build: named one at a
    /// time, the fix offered for the first led to a second refusal.
    /// </summary>
    [Fact]
    public void ARunnerSayingItIsNotHeavy_WhileAPhaseOfItBuilds_IsRefused()
    {
        var exception = LoadInvalid("""
            { "predefinedRunners": { "deps": { "phases": [ { "name": "deps", "command": ["python3", "deps.py", "{buildDir}"] } ], "heavy": false } } }
            """);

        Assert.Contains(
            "predefined runner 'deps' says heavy is false, and builds its legs first, which is heavy - phase 'deps' names "
            + "{buildDir}: leave heavy out",
            exception.Message,
            StringComparison.Ordinal);
        Assert.DoesNotContain("drop requireBuild", exception.Message, StringComparison.Ordinal);

        var both = LoadInvalid("""
            {
              "predefinedRunners": {
                "deps": {
                  "requireBuild": true,
                  "heavy": false,
                  "phases": [
                    { "name": "deps", "command": ["python3", "deps.py"], "workingDirectory": "{buildDir}" },
                    { "name": "lint", "command": ["python3", "lint.py"] },
                    { "name": "measure", "command": ["{product}", "--{{literal}}"] }
                  ]
                }
              }
            }
            """);

        Assert.Contains(
            "predefined runner 'deps' says heavy is false, and builds its legs first, which is heavy - the runner requires the "
            + "build; phase 'deps' names {buildDir}; phase 'measure' names {product}: leave heavy out",
            both.Message,
            StringComparison.Ordinal);
        Assert.DoesNotContain("drop requireBuild", both.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A runner's phases are told apart by name - each writes the log its name names, a resumed run skips the ones its
    /// name says were done, a refusal names one by it - so a blank name, and one given twice in any case, are refused when
    /// the file is read, rather than once a leg has been built for the run.
    /// </summary>
    [Fact]
    public void ARunnersPhase_WithABlankName_OrANameGivenTwice_IsRefused()
    {
        var exception = LoadInvalid("""
            {
              "predefinedRunners": {
                "blank": { "phases": [ { "name": " ", "command": ["python3", "a.py"] } ] },
                "twice": {
                  "phases": [
                    { "name": "measure", "command": ["python3", "a.py"] },
                    { "name": "Measure", "command": ["python3", "b.py"] },
                    { "name": "report", "command": ["python3", "c.py"] }
                  ]
                }
              }
            }
            """);

        Assert.Contains("predefined runner 'blank' has a phase with a blank name", exception.Message, StringComparison.Ordinal);
        Assert.Contains("predefined runner 'twice' names phase 'measure' more than once", exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("phase 'report' more than once", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A runner's cleanDirectories are deleted, with all they hold, before its first step starts - after the build a run
    /// makes first - so one that is, holds or is inside what the run stands on is refused when the file is read: where the
    /// builds are kept, which a run building first would delete straight after making, the harness's own directory, and
    /// what a tree never moves; and so is the whole tree, one outside it and one misspelled. Compared ignoring case. A
    /// directory of the run's own is taken.
    /// </summary>
    [Fact]
    public void CleanDirectories_ThatHoldWhatTheRunStandsOn_AreRefused()
    {
        var exception = LoadInvalid("""
            {
              "worktrees": { "root": ".worktrees" },
              "predefinedRunners": {
                "corpus": {
                  "phases": [ { "name": "corpus", "command": ["python3", "corpus.py"] } ],
                  "cleanDirectories": [
                    "out/run", "build", "Build/x64-gcc-debug", "./build", ".git", ".harness-config/runner",
                    ".worktrees", ".orchestrators/agent", ".", "../elsewhere", "/abs/scratch", "out//run", "builds", "src/build"
                  ]
                }
              }
            }
            """);

        const string Setting = "predefined runner 'corpus' cleanDirectories";

        foreach (var (declared, held) in new[]
        {
            ("build", "build"), ("Build/x64-gcc-debug", "build"), ("./build", "build"), (".git", ".git"),
            (".harness-config/runner", ".harness-config"), (".worktrees", ".worktrees"), (".orchestrators/agent", ".orchestrators"),
        })
        {
            Assert.Contains($"{Setting} names '{declared}', which is, holds or is inside '{held}', ", exception.Message, StringComparison.Ordinal);
        }

        Assert.Contains(
            $"{Setting} names 'build', which is, holds or is inside 'build', where every leg's build is kept: a build stays "
            + "incremental, and a run that builds first would delete what it had just built",
            exception.Message,
            StringComparison.Ordinal);
        Assert.Contains($"{Setting} names '.', which is the leg's whole tree", exception.Message, StringComparison.Ordinal);
        Assert.Contains($"{Setting} entry '../elsewhere' must be a relative path inside the tree, without '..'", exception.Message, StringComparison.Ordinal);
        Assert.Contains($"{Setting} entry '/abs/scratch' must be a relative path inside the tree, without '..'", exception.Message, StringComparison.Ordinal);
        Assert.Contains($"{Setting} names 'out//run', which holds a '.' segment or a doubled separator", exception.Message, StringComparison.Ordinal);

        foreach (var taken in new[] { "'out/run'", "'builds'", "'src/build'" })
        {
            Assert.DoesNotContain($"{Setting} names {taken}", exception.Message, StringComparison.Ordinal);
        }

        // The worktrees are made inside the harness's own directory unless the file says otherwise: one entry, one problem.
        var nested = LoadInvalid("""
            { "predefinedRunners": { "corpus": { "phases": [ { "name": "corpus", "command": ["python3", "corpus.py"] } ], "cleanDirectories": [".harness-config/worktrees/a"] } } }
            """);

        Assert.Single(nested.Message.Split('\n'), line => line.Contains("cleanDirectories names", StringComparison.Ordinal));

        // One holding what the run stands on is refused as one inside it is: deleted, it takes that with it.
        var holding = LoadInvalid("""
            {
              "worktrees": { "root": "scratch/worktrees" },
              "predefinedRunners": { "corpus": { "phases": [ { "name": "corpus", "command": ["python3", "corpus.py"] } ], "cleanDirectories": ["scratch"] } }
            }
            """);

        Assert.Contains(
            "predefined runner 'corpus' cleanDirectories names 'scratch', which is, holds or is inside 'scratch/worktrees', which a "
            + "tree never moves",
            holding.Message,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A runner of phases takes "heavy" on itself: a phase declaring it is refused, as every key only a step takes is, and
    /// the refusal says where the runner's weight is declared.
    /// </summary>
    [Fact]
    public void HeavyOnAPhase_IsRefused_SayingItIsTheRunnersToSay()
    {
        var exception = LoadInvalid("""
            { "predefinedRunners": { "guard": { "phases": [ { "name": "check", "command": ["python3", "check.py"], "heavy": true } ] } } }
            """);

        Assert.Contains("predefined runner 'guard' phase 'check' declares 'heavy', which only a step of an action file takes", exception.Message, StringComparison.Ordinal);
        Assert.Contains("Whether a runner's legs are heavy is said on the runner itself, as \"heavy\": true beside its phases.", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// exec, whose named commands no command ever ran, is refused wherever the file still says it - given empty, holding
    /// entries, in any case - saying that each is a set-up's command now and how to run one: a file that still declares it
    /// reads as declaring something the tool does.
    /// </summary>
    [Theory]
    [InlineData("""{ "exec": {} }""")]
    [InlineData("""{ "Exec": {} }""")]
    [InlineData("""{ "exec": { "e2e": { "command": ["docker", "compose", "up"] } } }""")]
    public void Exec_IsRefused_EvenEmpty_SayingSetUpTookItsPlace(string json)
    {
        var exception = LoadInvalid(json);

        Assert.Contains("exec is no longer read, and no command ever ran what it named.", exception.Message, StringComparison.Ordinal);
        Assert.Contains("\"setUp\": { \"<name>\": { \"up\": [\"<program>\", \"<argument>\"], \"down\": [\"<program>\", \"<argument>\"] } }", exception.Message, StringComparison.Ordinal);
        Assert.Contains("'dssharness up <name>' and 'dssharness down <name>'", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A set-up's commands written in a shape that is no list of commands - a number, an empty list, a map naming nothing, a
    /// platform's entry that is no list, a platform named twice, a list mixing words and commands, a word or a command's word
    /// that is no string, a command in a phase's shape with a key it does not take, without its command, or naming a
    /// variable twice in any case - are refused where the file is read, naming what a command is.
    /// </summary>
    [Theory]
    [InlineData("""{ "setUp": { "e2e": { "up": 3, "down": ["x"] } } }""", "A setUp command is a list of words, a list of commands, or a mapping of platform to either, found Number.")]
    [InlineData("""{ "setUp": { "e2e": { "up": ["x"], "down": [] } } }""", "A setUp command is an empty list, which names no program; a set-up that runs nothing brings nothing up and nothing down.")]
    [InlineData("""{ "setUp": { "e2e": { "up": {}, "down": ["x"] } } }""", "A setUp command names no platform's commands at all; a set-up that runs nothing brings nothing up and nothing down.")]
    [InlineData("""{ "setUp": { "e2e": { "up": { "windows": 3 }, "down": ["x"] } } }""", "A setUp command for 'windows' is a list of words or a list of commands, found Number.")]
    [InlineData("""{ "setUp": { "e2e": { "up": { "linux": [] }, "down": ["x"] } } }""", "A setUp command for 'linux' is an empty list, which names no program; a set-up that runs nothing brings nothing up and nothing down.")]
    [InlineData("""{ "setUp": { "e2e": { "up": { "windows": ["a"], "WINDOWS": ["b"] }, "down": ["x"] } } }""", "A setUp command names platform 'WINDOWS' twice; nothing could say which commands it meant.")]
    [InlineData("""{ "setUp": { "e2e": { "up": ["a", ["b"]], "down": ["x"] } } }""", "A setUp command mixes words and commands in one list: a list of strings is one command, its program and then its arguments, and a list of lists or objects runs each command in turn.")]
    [InlineData("""{ "setUp": { "e2e": { "up": [["a"], "b"], "down": ["x"] } } }""", "A setUp command mixes words and commands in one list: a list of strings is one command, its program and then its arguments, and a list of lists or objects runs each command in turn.")]
    [InlineData("""{ "setUp": { "e2e": { "up": [{ "command": ["a"] }, "b"], "down": ["x"] } } }""", "A setUp command mixes words and commands in one list:")]
    [InlineData("""{ "setUp": { "e2e": { "up": ["a", 3], "down": ["x"] } } }""", "A setUp command holds a Number in its list; a word is a string, and a command a list of words or an object.")]
    [InlineData("""{ "setUp": { "e2e": { "up": [["a", 3]], "down": ["x"] } } }""", "A setUp command holds a command with a Number among its words; each word is a string.")]
    [InlineData("""{ "setUp": { "e2e": { "up": [{ "command": ["a"], "shell": true }], "down": ["x"] } } }""", "'shell'")]
    [InlineData("""{ "setUp": { "e2e": { "up": [{ "workingDirectory": "a" }], "down": ["x"] } } }""", "'command'")]
    [InlineData("""{ "setUp": { "e2e": { "up": [{ "command": ["a"], "env": { "A": "1", "a": "2" } }], "down": ["x"] } } }""", "'A' is written twice, once as 'a': a key is the same in any case; write it once.")]
    public void Load_RefusesSetUpCommandsInAShapeThatIsNoList(string json, string expected)
    {
        var exception = LoadInvalid(json);

        Assert.Contains(expected, exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A set-up declares both of its lines: one with no down would bring up what nothing brings down, and one with no up
    /// would bring down what nothing brought up.
    /// </summary>
    [Theory]
    [InlineData("""{ "setUp": { "e2e": { "up": ["x"] } } }""", "down")]
    [InlineData("""{ "setUp": { "e2e": { "down": ["x"] } } }""", "up")]
    public void Load_RefusesASetUpWithoutBothLines(string json, string missing)
    {
        var exception = LoadInvalid(json);

        Assert.Contains($"'{missing}'", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A set-up's command the run could not start as written is refused when the file is read, each problem named with the
    /// set-up, the direction and the command's words: a first word that is blank, which names no program; a working
    /// directory given blank; a platform no machine is; and a name the command line could not select.
    /// </summary>
    [Theory]
    [InlineData("""{ "setUp": { "e2e": { "up": [""], "down": ["x"] } } }""", "setUp 'e2e' up [\"\"] names no program: a command's first word is its program")]
    [InlineData("""{ "setUp": { "e2e": { "up": ["x"], "down": { "linux": [["a"], [" ", "b"]] } } } }""", "setUp 'e2e' down [\" \", \"b\"] names no program: a command's first word is its program")]
    [InlineData("""{ "setUp": { "e2e": { "up": [{ "command": ["x"], "workingDirectory": " " }], "down": ["x"] } } }""", "setUp 'e2e' up [\"x\"] has a blank workingDirectory; leave it out to run where a set-up's commands run by default ('help setups')")]
    [InlineData("""{ "setUp": { "e2e": { "up": { "plan9": ["x"] }, "down": ["x"] } } }""", "setUp 'e2e' up has an entry for 'plan9'; expected one of")]
    [InlineData("""{ "setUp": { "e 2e": { "up": ["x"], "down": ["x"] } } }""", "setUp 'e 2e' cannot be selected with up and down; use a name with no commas or spaces")]
    public void Load_RefusesASetUpCommandTheRunCouldNotStart(string json, string expected)
    {
        var exception = LoadInvalid(json);

        Assert.Contains(expected, exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A runner or a test invocation naming a set-up setUp does not declare is refused, as is one naming a set-up twice,
    /// in any case: each is found out when the file is read, never by the run that would bring it up.
    /// </summary>
    [Theory]
    [InlineData("""{ "predefinedRunners": { "r": { "phases": [ { "name": "p", "command": ["x"] } ], "setUp": ["db"] } } }""", "predefined runner 'r' setUp names set-up 'db', which is not declared under setUp")]
    [InlineData("""{ "projects": [ { "name": "a", "type": "cmake", "test": { "all": { "setUp": ["db"] } } } ] }""", "project 'a' test.all.setUp names set-up 'db', which is not declared under setUp")]
    [InlineData("""{ "buildConfigs": { "debug": {} }, "legs": { "l": { "os": "linux", "processor": "x86_64", "config": "debug", "test": { "linux": { "setUp": ["db"] } } } } }""", "leg 'l' test.linux.setUp names set-up 'db', which is not declared under setUp")]
    [InlineData("""{ "setUp": { "e2e": { "up": ["x"], "down": ["y"] } }, "predefinedRunners": { "r": { "phases": [ { "name": "p", "command": ["x"] } ], "setUp": ["e2e", "E2E"] } } }""", "predefined runner 'r' setUp names set-up 'e2e' twice")]
    public void Load_RefusesASetUpNameNothingDeclares_OrOneNamedTwice(string json, string expected)
    {
        var exception = LoadInvalid(json);

        Assert.Contains(expected, exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A set-up a runner or a test invocation names is matched ignoring case, as every declared name is, and its commands
    /// are read in the shape they were written - one command's words, or a list of commands, each its words or a phase's
    /// shape, for every platform or in a map - and written back in that shape.
    /// </summary>
    [Fact]
    public void Load_AcceptsSetUpsNamedInAnyCase_TheirCommandsInEveryShape()
    {
        var config = LoadValid("""
            {
              "setUp": {
                "E2E": {
                  "up": ["docker", "compose", "up", "-d"],
                  "down": { "windows": ["scripts/down.cmd"], "all": [["./scripts/stop.sh"], { "command": ["./scripts/wait.sh"] }, { "command": ["./scripts/down.sh", "{profile}"], "workingDirectory": "e2e", "env": { "PROFILE": "{profile}" } }] },
                  "inputs": { "profile": { "default": "ci" } }
                }
              },
              "predefinedRunners": { "r": { "phases": [ { "name": "p", "command": ["x"] } ], "setUp": ["e2e"] } },
              "projects": [ { "name": "a", "type": "cmake", "test": { "all": { "runner": "ctest", "successPattern": "tests passed", "setUp": ["E2e"] } } } ]
            }
            """);

        var setUp = config.SetUp["e2e"];

        Assert.Equal(SetUpSequence.Of("docker", "compose", "up", "-d"), setUp.Up.Plain);
        Assert.True(setUp.Up.Plain!.Words);
        Assert.Equal(setUp.Up.Plain, setUp.Up.For("macos"));
        Assert.Null(setUp.Down.Plain);
        Assert.Equal(SetUpSequence.Of("scripts/down.cmd"), setUp.Down.For("windows"));

        var linux = setUp.Down.For("linux")!;

        Assert.False(linux.Words);
        Assert.Equal([["./scripts/stop.sh"], ["./scripts/wait.sh"], ["./scripts/down.sh", "{profile}"]], linux.Commands.Select(command => command.Command.ToArray()));
        Assert.Equal(("e2e", "{profile}"), (linux.Commands[2].WorkingDirectory, linux.Commands[2].Env["profile"]));
        Assert.Equal("""["docker","compose","up","-d"]""", JsonSerializer.Serialize(setUp.Up, JsonConfigOptions.OnOneLine));
        Assert.Equal(
            """{"windows":["scripts/down.cmd"],"all":[["./scripts/stop.sh"],{"command":["./scripts/wait.sh"]},{"command":["./scripts/down.sh","{profile}"],"workingDirectory":"e2e","env":{"PROFILE":"{profile}"}}]}""",
            JsonSerializer.Serialize(setUp.Down, JsonConfigOptions.OnOneLine));
        Assert.Equal<SetUpUse>(["e2e"], config.PredefinedRunners["r"].SetUp!);
    }

    /// <summary>
    /// A set-up's inputs are read with its lines: a brace no input fills, an input no brace can name, a value given an
    /// input the set-up does not declare, and an input left with no value and no default are each refused when the file
    /// is read, never by the run that would bring the set-up up.
    /// </summary>
    [Theory]
    [InlineData("""{ "setUp": { "e2e": { "up": ["x", "{profile}"], "down": ["y"] } } }""", "setUp 'e2e' up [\"x\", \"{profile}\"] names '{profile}', which nothing fills in: it can hold no name in braces, and a brace it means is written twice.")]
    [InlineData("""{ "setUp": { "e2e": { "up": ["x"], "down": ["y", "{profile}"], "inputs": { "port": { "default": "1" } } } } }""", "setUp 'e2e' down [\"y\", \"{profile}\"] names '{profile}', which nothing fills in: it can hold only {port}.")]
    [InlineData("""{ "setUp": { "e2e": { "up": [{ "command": ["x"], "workingDirectory": "{where}" }], "down": ["y"] } } }""", "setUp 'e2e' up [\"x\"] names '{where}', which nothing fills in: it can hold no name in braces, and a brace it means is written twice.")]
    [InlineData("""{ "setUp": { "e2e": { "up": [{ "command": ["x"], "env": { "A": "{value}" } }], "down": ["y"] } } }""", "setUp 'e2e' up [\"x\"] names '{value}', which nothing fills in: it can hold no name in braces, and a brace it means is written twice.")]
    [InlineData("""{ "setUp": { "e2e": { "up": ["x"], "down": ["y"], "inputs": { "1st": { "default": "1" } } } } }""", "setUp 'e2e' input '1st' cannot be named in braces: a name starts with a letter or '_'")]
    [InlineData("""{ "setUp": { "e2e": { "up": ["x"], "down": ["y"] } }, "predefinedRunners": { "r": { "phases": [ { "name": "p", "command": ["x"] } ], "setUp": [ { "name": "e2e", "with": { "nope": "1" } } ] } } }""", "predefined runner 'r' setUp gives 'nope' a value, and set-up 'e2e' declares no such input: it declares none")]
    [InlineData("""{ "setUp": { "e2e": { "up": ["x", "{region}"], "down": ["y"], "inputs": { "region": { "description": "where it runs" } } } }, "predefinedRunners": { "r": { "phases": [ { "name": "p", "command": ["x"] } ], "setUp": ["e2e"] } } }""", "predefined runner 'r' setUp gives input 'region' of set-up 'e2e' no value, and it has no default (where it runs)")]
    [InlineData("""{ "setUp": { "e2e": { "up": ["x"], "down": ["y"] } }, "predefinedRunners": { "r": { "phases": [ { "name": "p", "command": ["x"] } ], "setUp": [ { "name": "e2e", "using": { } } ] } } }""", "using")]
    public void Load_RefusesSetUpInputsALineOrAUseCouldNotHave(string json, string expected)
    {
        var exception = LoadInvalid(json);

        Assert.Contains(expected, exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A set-up's command written as one string, the form read up to 0.7.2 - for every platform or as a platform's entry -
    /// is refused before the file is read, naming the set-up, the way it runs and the list of words the string was read
    /// as, so the list written in its place runs exactly what the string did; one no split can read - a quote left open,
    /// nothing but quotes - is told the list's general form. Every string the file holds is said, one after another.
    /// </summary>
    [Theory]
    [InlineData(
        """{ "setUp": { "e2e": { "up": "docker compose -f \"my file.yml\" up", "down": ["x"] } } }""",
        "setUp 'e2e' up is one string, 'docker compose -f \"my file.yml\" up', which is no longer read: a command is a list of words, its program "
            + "and then its arguments, handed to it with no shell between - write it as [\"docker\", \"compose\", \"-f\", \"my file.yml\", \"up\"], "
            + "the words it was read as; a list of such lists runs each in turn.")]
    [InlineData(
        """{ "setUp": { "e2e": { "up": ["x"], "down": { "windows": ["a"], "linux": "./down.sh $HOME" } } } }""",
        "setUp 'e2e' down for 'linux' is one string, './down.sh $HOME', which is no longer read: a command is a list of words, its program "
            + "and then its arguments, handed to it with no shell between - write it as [\"./down.sh\", \"$HOME\"], the words it was read as; a list "
            + "of such lists runs each in turn.")]
    [InlineData(
        """{ "setUp": { "e2e": { "up": "docker \"compose up", "down": ["x"] } } }""",
        "setUp 'e2e' up is one string, 'docker \"compose up', which is no longer read: a command is a list of words, its program and then its "
            + "arguments, handed to it with no shell between - write it as [\"<program>\", \"<argument>\", ...], one string for each word; a list of "
            + "such lists runs each in turn.")]
    [InlineData(
        """{ "setUp": { "e2e": { "up": "\"\"", "down": "y z" } } }""",
        "setUp 'e2e' up is one string, '\"\"', which is no longer read: a command is a list of words, its program and then its arguments, handed to it "
            + "with no shell between - write it as [\"<program>\", \"<argument>\", ...], one string for each word; a list of such lists runs each in turn.\n"
            + "setUp 'e2e' down is one string, 'y z', which is no longer read: a command is a list of words, its program and then its arguments, handed "
            + "to it with no shell between - write it as [\"y\", \"z\"], the words it was read as; a list of such lists runs each in turn.")]
    public void Load_RefusesASetUpCommandWrittenAsOneString_NamingTheListItWasReadAs(string json, string expected)
    {
        var exception = LoadInvalid(json);

        // One on the line that says the file was not read; several each on a line of its own.
        var problems = expected.Split('\n');
        var said = problems is [var alone] ? $": {alone}" : $", for it has 2 problem(s):{string.Concat(problems.Select(problem => $"{Environment.NewLine}  - {problem}"))}";

        Assert.EndsWith($"' could not be read{said}", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// The reader of a set-up's commands refuses one string as the scan before it does, naming the list it was read as, so
    /// nothing that reads a set-up without the scan - a document read alone - loads one.
    /// </summary>
    [Theory]
    [InlineData("\"docker up\"", "A setUp command is one string, 'docker up', which is no longer read: a command is a list of words, its program and then its arguments, handed to it with no shell between - write it as [\"docker\", \"up\"], the words it was read as; a list of such lists runs each in turn.")]
    [InlineData("""{ "all": "a" }""", "A setUp command for 'all' is one string, 'a', which is no longer read: a command is a list of words, its program and then its arguments, handed to it with no shell between - write it as [\"a\"], the words it was read as; a list of such lists runs each in turn.")]
    public void TheReaderOfSetUpCommands_RefusesOneString_AsTheScanDoes(string json, string expected)
    {
        var refused = Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<SetUpLine>(json, JsonConfigOptions.Default));

        Assert.Equal(expected, refused.Message);
    }

    /// <summary>
    /// A set-up's models say nothing of their own: a command's words are shown by the one form of a command shown
    /// (CommandList.Said), and a command written as one string is refused by the one refusal of that form
    /// (CommandLineText.Retired), which the scan and the reader both call - neither SetUpLine nor SetUpCommand declares a
    /// static wording beside them, which would be a second place for either rule. Red where one is put back (SetUpLine,
    /// SetUpCommand).
    /// </summary>
    [Fact]
    public void ASetUpsModels_DeclareNoWordingOfTheirOwn_TheOwnersSayIt()
    {
        foreach (var model in new[] { typeof(SetUpLine), typeof(SetUpCommand) })
        {
            Assert.Equal(
                (model.Name, string.Empty),
                (model.Name, string.Join(", ", model.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly)
                    .Where(method => method.ReturnType == typeof(string))
                    .Select(method => method.Name))));
        }

        Assert.Equal("[\"docker\", \"compose up\"]", SetUpCommand.Of("docker", "compose up").ToString());
    }

    /// <summary>
    /// A test invocation's runner is one word, its program, which no shell splits: one holding a space is refused naming the
    /// key, where its arguments go and how a program whose path holds a space is named.
    /// </summary>
    [Fact]
    public void Load_RefusesATestRunnerOfMoreThanOneWord()
    {
        var exception = LoadInvalid("""{ "projects": [ { "name": "a", "type": "cmake", "test": { "all": { "runner": "ctest --output-on-failure", "successPattern": "x" } } } ] }""");

        Assert.Contains(
            "project 'a' test.all.runner 'ctest --output-on-failure' is more than one word, and names one program, by its name or its path: its arguments go "
            + "under project 'a' test.all.args, each one string, and a program whose path holds a space is named by its name, found on the PATH or in "
            + "toolSearchDirectories",
            exception.Message,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// Who shares a set-up is the legs of one tree, or of the machine: anything else is refused when the file is read, and
    /// a set-up that says nothing is shared by tree.
    /// </summary>
    [Fact]
    public void Load_ReadsWhoSharesASetUp_AndRefusesAnythingElse()
    {
        var exception = LoadInvalid("""{ "setUp": { "e2e": { "up": ["x"], "down": ["y"], "shared": "everywhere" } } }""");

        Assert.Contains(
            "setUp 'e2e' shared must be 'tree' (the legs working in one tree of a machine share it) or 'machine' (every leg of the repository on the machine shares it), found 'everywhere'",
            exception.Message,
            StringComparison.Ordinal);

        var config = LoadValid("""{ "setUp": { "e2e": { "up": ["x"], "down": ["y"], "shared": "machine" }, "db": { "up": ["x"], "down": ["y"] } } }""");

        Assert.True(config.SetUp["e2e"].MachineWide);
        Assert.False(config.SetUp["db"].MachineWide);
    }

    /// <summary>
    /// What names a set-up gives its inputs values as an object, its name and inputs matched ignoring case; a brace
    /// written twice is a brace, never an input.
    /// </summary>
    [Fact]
    public void Load_AcceptsASetUpNamedWithValues()
    {
        var config = LoadValid("""
            {
              "setUp": { "e2e": { "up": ["x", "{profile}", "{{literal}}"], "down": ["y"], "inputs": { "profile": { "default": "dev", "description": "which services" } } } },
              "predefinedRunners": { "r": { "phases": [ { "name": "p", "command": ["x"] } ], "setUp": [ { "name": "E2E", "with": { "PROFILE": "ci" } } ] } }
            }
            """);

        var uses = config.PredefinedRunners["r"].SetUp!;

        Assert.Equal("E2E", uses[0].Name);
        Assert.Equal("ci", uses[0].With["profile"]);
        Assert.Equal("dev", config.SetUp["e2e"].Inputs["Profile"].Default);
    }

    private static HarnessConfig LoadValid(string json)
    {
        using var temp = new TempDirectory();
        return CreateStore().Load(temp.WriteFile("config.json", json));
    }

    /// <summary>
    /// A key this tool retired is refused like any unknown one, saying what took its place: told only
    /// that compilerCacheDirectory is unknown, a reader deletes the line and loses the per-host store
    /// it was there for.
    /// </summary>
    [Theory]
    [InlineData("""{ "hosts": { "local": { "compilerCacheDirectory": "/cache" } } }""", "hosts.local compilerCacheDirectory")]
    [InlineData("""{ "hosts": { "ssh": { "mac.mini": { "repositoryPath": "/r", "CompilerCacheDirectory": "/cache" } } } }""", "hosts.ssh 'mac.mini' compilerCacheDirectory")]
    [InlineData("""{ "hosts": { "wsl": { "Ubuntu": { "repositoryPath": "~/r", "compilerCacheDirectory": "/cache" } } } }""", "hosts.wsl 'Ubuntu' compilerCacheDirectory")]
    public void ARetiredKey_IsRefused_SayingWhatTookItsPlace(string json, string where)
    {
        var exception = LoadInvalid(json);

        Assert.Contains($"{where} is no longer read", exception.Message, StringComparison.Ordinal);
        Assert.Contains("\"CCACHE_DIR\"", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// The agent sections of the plan before the configuration owned them are refused naming the sections that
    /// replaced them, so a reader moves their meaning instead of deleting their lines.
    /// </summary>
    [Theory]
    [InlineData("""{ "agentProviders": [] }""", "agentProviders is no longer read: a provider and its models are declared under providers, and a step names none of it - a model's code is listed by one provider, which it names")]
    [InlineData("""{ "agentProviders": [{ "name": "anthropic" }] }""", "agentProviders is no longer read: a provider and its models are declared under providers, and a step names none of it - a model's code is listed by one provider, which it names")]
    [InlineData("""{ "agentTiers": { "best": [] } }""", "agentTiers is no longer read: which models a tier runs on, in the order they are tried, is declared under tierConfig")]
    public void TheRetiredAgentSections_AreRefusedNamingWhatTookTheirPlace(string json, string expected)
    {
        var exception = LoadInvalid(json);

        Assert.Contains(expected, exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// The one-name form of a provider's keys, of the plan before 2026-10-20, is refused naming the list that
    /// replaced it: a reader moves the key's name into the list instead of deleting its line.
    /// </summary>
    [Theory]
    [InlineData("""{ "providers": [{ "name": "zai", "apiKeyName": "ZAI_API_KEY" }] }""", "providers 'zai': 'apiKeyName' is no key of a provider: list its keys under apiKeyNames, in the order they are tried")]
    [InlineData("""{ "providers": [{ "apiKeyName": "ZAI_API_KEY" }] }""", "providers #1: 'apiKeyName' is no key of a provider: list its keys under apiKeyNames, in the order they are tried")]
    public void AProvidersOneNameFormOfItsKeys_IsRefusedNamingTheList(string json, string expected)
    {
        var exception = LoadInvalid(json);

        Assert.Contains(expected, exception.Message, StringComparison.Ordinal);
    }

    /// <summary>Both retired agent sections in one file are each refused, each naming what took its place: neither hides the other.</summary>
    [Fact]
    public void BothRetiredAgentSections_AreEachRefused()
    {
        using var temp = new TempDirectory();
        var path = temp.WriteFile("config.json", """{ "agentProviders": [], "agentTiers": {} }""");

        var exception = Assert.Throws<ConfigException>(() => CreateStore().Load(path));

        Assert.Equal(
            $"'{path}' could not be read, for it has 2 problem(s):"
                + $"{Environment.NewLine}  - agentProviders is no longer read: a provider and its models are declared under providers, and a step names none of it - a model's code is listed by one provider, which it names"
                + $"{Environment.NewLine}  - agentTiers is no longer read: which models a tier runs on, in the order they are tried, is declared under tierConfig",
            exception.Message);
    }

    /// <summary>
    /// A client's contextTokens and maxOutputTokens, keys of a client before 2026-10-19, are refused naming the model's
    /// keys that hold them now: no key of a client holds a size, which is its model's, under its provider.
    /// </summary>
    [Fact]
    public void AClientsRetiredSizes_AreRefusedNamingTheModelsKeys()
    {
        using var temp = new TempDirectory();
        var path = temp.WriteFile("config.json", """{ "agentClients": { "claude-api": { "contextTokens": 1000000, "maxOutputTokens": 128000 }, "glm": { "maxOutputTokens": 131072 } } }""");

        var exception = Assert.Throws<ConfigException>(() => CreateStore().Load(path));

        Assert.Equal(
            $"'{path}' could not be read, for it has 3 problem(s):"
                + $"{Environment.NewLine}  - agentClients 'claude-api': 'contextTokens' is no key of a client: what a model's context holds is its own entry's contextTokens, under its provider"
                + $"{Environment.NewLine}  - agentClients 'claude-api': 'maxOutputTokens' is no key of a client: the most a model's reply holds is its own entry's maxOutputTokens, under its provider"
                + $"{Environment.NewLine}  - agentClients 'glm': 'maxOutputTokens' is no key of a client: the most a model's reply holds is its own entry's maxOutputTokens, under its provider",
            exception.Message);
    }

    /// <summary>
    /// The API clients' keys are read from config.json as written - their extras as the JSON they are - and one that sets
    /// what the tool sends itself is refused where the file is read, naming the file.
    /// </summary>
    [Fact]
    public void TheApiClientsKeys_AreReadAsWritten_AndRefusedWhereTheFileIsRead()
    {
        using var temp = new TempDirectory();
        var path = temp.WriteFile(
            "config.json",
            """{ "agentClients": { "claude-api": { "maxRetries": 2, "maxRetryWaitSeconds": 30, "cacheTtl": "1h", "requestExtras": { "metadata": { "user_id": "u1" } }, "betas": ["b-2026-01-01"] } } }""");

        var api = CreateStore().Load(path).AgentClients["claude-api"];

        Assert.Equal((2, 30, "1h", """{"metadata":{"user_id":"u1"}}"""), (api.MaxRetries, api.MaxRetryWaitSeconds, api.CacheTtl, System.Text.Json.JsonSerializer.Serialize(api.RequestExtras)));
        Assert.Equal(["b-2026-01-01"], api.Betas);

        // A value holding a comment and a trailing comma, as config.json may, reaches every request as what it says.
        var commented = temp.WriteFile(
            "commented.json",
            """{ "agentClients": { "claude-api": { "requestExtras": { "metadata": { "user_id": "u1", /* the run's */ }, "stop_sequences": ["END", "STOP",], } } } }""");
        var extras = CreateStore().Load(commented).AgentClients["claude-api"];
        var request = new DssHarness.Core.Agents.Loop.ChatRequest("claude-opus-5-5", null, "s", "[]", ["""{"role":"user","content":[{"type":"text","text":"Go."}]}"""], 16, new DssHarness.Core.Agents.AgentKey("K", "v"), null);
        var body = System.Text.Json.Nodes.JsonNode.Parse(DssHarness.Core.Agents.ClaudeApi.ClaudeApiRequest.Body(request, DssHarness.Core.Agents.ClaudeApi.ClaudeApiSettings.Of(extras)))!;

        Assert.Equal(("""{"user_id":"u1"}""", """["END","STOP"]"""), (body["metadata"]!.ToJsonString(), body["stop_sequences"]!.ToJsonString()));

        var owned = temp.WriteFile("owned.json", """{ "agentClients": { "claude-api": { "requestExtras": { "model": "claude-other" } } } }""");

        Assert.Equal(
            $"'{owned}' could not be read: agentClients 'claude-api' requestExtras.model is refused: the tool sends it itself",
            Assert.Throws<ConfigException>(() => CreateStore().Load(owned)).Message);

        var glm = CreateStore().Load(temp.WriteFile(
            "glm.json",
            """{ "agentClients": { "glm": { "maxRetries": 1, "maxRetryWaitSeconds": 5, "preserveThinking": true, "requestExtras": { "user_id": "u1" } } } }""")).AgentClients["glm"];

        Assert.Equal((1, 5, true, """{"user_id":"u1"}"""), (glm.MaxRetries, glm.MaxRetryWaitSeconds, glm.PreserveThinking, System.Text.Json.JsonSerializer.Serialize(glm.RequestExtras)));

        var thinking = temp.WriteFile("thinking.json", """{ "agentClients": { "glm": { "requestExtras": { "thinking": { "clear_thinking": true } } } } }""");

        Assert.Equal(
            $"'{thinking}' could not be read: agentClients 'glm' requestExtras.thinking.clear_thinking is refused: the tool sends it itself",
            Assert.Throws<ConfigException>(() => CreateStore().Load(thinking)).Message);
    }

    /// <summary>
    /// The agent sections' own refusals are made where config.json is read: a file whose providers do not read does not
    /// load, naming the file and the problem, so a config that loads is one the tool can use.
    /// </summary>
    [Fact]
    public void AProvidersSectionThatDoesNotRead_IsRefusedWhereTheFileIsRead()
    {
        using var temp = new TempDirectory();
        var path = temp.WriteFile(
            "config.json",
            """
            {
              "providers": [
                { "name": "zai", "type": "zai", "api": "api.z.ai", "apiKeyNames": ["ZAI_API_KEY"], "client": "glm",
                  "models": [{ "code": "glm-5.3", "name": "GLM 5.3", "tiers": [], "efforts": ["low"], "contextTokens": 1000, "maxOutputTokens": 100 }] }
              ]
            }
            """);

        var exception = Assert.Throws<ConfigException>(() => CreateStore().Load(path));

        Assert.Equal(
            $"'{path}' could not be read: providers[0] 'zai' api 'api.z.ai' is no absolute https address; an address is the company's own or a gateway's, and http only for localhost",
            exception.Message);
    }

    /// <summary>A file whose providers and agent policy both do not read is refused once, naming every problem of the two.</summary>
    [Fact]
    public void TheProvidersAndTheAgentPolicysProblems_AreSaidTogether()
    {
        using var temp = new TempDirectory();
        var path = temp.WriteFile(
            "config.json",
            """
            {
              "providers": [
                { "name": "zai", "type": "zai", "api": "api.z.ai", "apiKeyNames": ["ZAI_API_KEY"], "client": "glm",
                  "models": [{ "code": "glm-5.3", "name": "GLM 5.3", "tiers": [], "efforts": ["low"], "contextTokens": 1000, "maxOutputTokens": 100 }] }
              ],
              "agentPolicy": { "restrictions": ["Fly(a*b)"] }
            }
            """);

        var exception = Assert.Throws<ConfigException>(() => CreateStore().Load(path));

        Assert.Equal(
            $"'{path}' could not be read, for it has 2 problem(s):{Environment.NewLine}  - providers[0] 'zai' api 'api.z.ai' is no absolute https address; an address is the company's own or a gateway's, and http only for localhost"
                + $"{Environment.NewLine}  - agentPolicy.restrictions[0] 'Fly(a*b)' is no rule this tool reads: the verbs are Write, Read and Web",
            exception.Message);
    }

    /// <summary>
    /// agentPolicy.commandTimeoutSeconds and maxCommandTimeoutSeconds are retired, for no agent runs a command line: a
    /// configuration that names either is refused, each said - one never hides the other - naming what bounds a leg tool's
    /// run, and nothing of it is read.
    /// </summary>
    [Fact]
    public void CommandTimeoutSeconds_IsRefusedNamingWhatBoundsALegTool()
    {
        var both = LoadInvalid("""{ "agentPolicy": { "commandTimeoutSeconds": 60, "maxCommandTimeoutSeconds": 3600 } }""");

        foreach (var key in new[] { "commandTimeoutSeconds", "maxCommandTimeoutSeconds" })
        {
            Assert.Contains(
                $"agentPolicy.{key} is no longer read: no agent runs a command line. A leg tool's run is bounded as a leg step's is - its "
                    + "legs' own bounds, the step's stallSeconds, timeoutMinutes and budget - and a program an agent runs by the step's alone",
                both.Message,
                StringComparison.Ordinal);
        }

        var one = LoadInvalid("""{ "agentPolicy": { "commandTimeoutSeconds": 60 } }""");

        Assert.Contains("agentPolicy.commandTimeoutSeconds is no longer read: no agent runs a command line.", one.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("maxCommandTimeoutSeconds", one.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A Run(...) rule is retired, for no agent runs a command line: one the configuration declares is refused by its index,
    /// whatever its pattern says, saying to delete it - and a rule of another verb beside it reads.
    /// </summary>
    [Fact]
    public void ARunRule_IsRefusedAsRetired()
    {
        var exception = LoadInvalid("""{ "agentPolicy": { "restrictions": ["Write(.github/**)", "Run(git push *)", "Run(a*b)"] } }""");

        foreach (var (at, rule) in new[] { (1, "Run(git push *)"), (2, "Run(a*b)") })
        {
            Assert.Contains(
                $"agentPolicy.restrictions[{at}] '{rule}' is no longer read: no agent runs a command line, and no rule narrows which program "
                    + "its run capability runs; delete the rule",
                exception.Message,
                StringComparison.Ordinal);
        }

        Assert.DoesNotContain("restrictions[0]", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>An unknown key that was never read is refused as unknown, with nothing said to take its place.</summary>
    [Fact]
    public void AnUnknownKey_IsNotMistakenForARetiredOne()
    {
        var exception = LoadInvalid("""{ "hosts": { "local": { "compilerCache": "/cache" } } }""");

        Assert.Contains("compilerCache", exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("no longer read", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A key only a step of an action file takes, written on a runner's phase, is refused naming the
    /// runner, the phase and the key, pointing to an action file's step, where it is read, and saying
    /// what a phase does take; for outputs and persist, for the reason <see cref="RunnerPhase.Outputs"/> gives.
    /// </summary>
    [Theory]
    [InlineData("""{ "name": "go", "command": ["tool"], "outputs": ["result.txt"] }""", "phase 'go' declares 'outputs', which")]
    [InlineData("""{ "name": "go", "command": ["tool"], "Persist": true }""", "phase 'go' declares 'persist', which")]
    [InlineData("""{ "name": "go", "command": ["tool"], "outputs": ["result.txt"], "persist": true }""", "phase 'go' declares 'outputs', 'persist', which")]
    [InlineData("""{ "command": ["tool"], "runOn": ["linux"] }""", "phase #1 declares 'runOn', which")]
    public void APhase_DeclaringAKeyOnlyAStepTakes_IsRefused_PointingToAnActionFile(string phase, string expected)
    {
        var exception = LoadInvalid($$"""
            { "predefinedRunners": { "bench": { "phases": [ {{phase}} ] } } }
            """);

        Assert.Contains($"predefined runner 'bench' {expected} only a step of an action file takes", exception.Message, StringComparison.Ordinal);
        Assert.Contains("Declare the work as a step of an action file", exception.Message, StringComparison.Ordinal);
        Assert.Contains(
            $"A phase takes '{string.Join("', '", KeyDescription.Names(ConfigKeys.Of<RunnerPhase>()))}'.",
            exception.Message,
            StringComparison.Ordinal);
    }

    /// <summary>A phase takes stepName; what it does is pinned where a run reports it.</summary>
    [Fact]
    public void APhase_TakesStepName()
    {
        var config = LoadValid("""
            { "predefinedRunners": { "bench": { "phases": [ { "name": "go", "command": ["tool"], "stepName": "measure" } ] } } }
            """);

        Assert.Equal("measure", Assert.Single(config.PredefinedRunners["bench"].Phases).StepName);
    }

    /// <summary>
    /// A step's key on a phase is refused naming it however the file is laid out: behind a runner of an
    /// action and a phase that declares none, in any case, among comments and trailing commas, and on a
    /// phase named only by its place.
    /// </summary>
    [Theory]
    [InlineData("""{ "predefinedRunners": { "corpus": { "action": "corpus/corpus.yml" }, "bench": { "phases": [ { "name": "warm", "command": ["tool"] }, { "name": "go", "command": ["tool"], "outputs": ["r.txt"] } ] } } }""", "phase 'go' declares 'outputs'")]
    [InlineData("""{ "PredefinedRunners": { "bench": { "Phases": [ { "name": "go", "command": ["tool"], "outputs": ["r.txt"] } ] } } }""", "phase 'go' declares 'outputs'")]
    [InlineData("{ // hand edited\n \"predefinedRunners\": { \"bench\": { \"phases\": [ { \"name\": \"go\", \"command\": [\"tool\"], \"outputs\": [\"r.txt\"], }, ], }, }, }", "phase 'go' declares 'outputs'")]
    [InlineData("""{ "predefinedRunners": { "bench": { "phases": [ 5, { "command": ["tool"], "runOn": ["linux"] } ] } } }""", "phase #2 declares 'runOn'")]
    public void AStepsKeyOnAPhase_IsRefused_HoweverTheFileIsLaidOut(string json, string expected)
        => Assert.Contains($"predefined runner 'bench' {expected}", LoadInvalid(json).Message, StringComparison.Ordinal);

    /// <summary>
    /// A key written twice is refused naming it, in any case and whatever it holds: read, the file kept
    /// the last copy's value and dropped the first's without a word.
    /// </summary>
    [Theory]
    [InlineData("""{ "sync": { "maxDeleteFraction": 0.5, "maxDeleteFraction": 0.1 } }""", "'maxDeleteFraction'")]
    [InlineData("""{ "sync": { "maxDeleteFraction": 0.5, "MaxDeleteFraction": 0.1 } }""", "'maxDeleteFraction'")]
    [InlineData("""{ "predefinedRunners": { "a": { "phases": [ { "name": "go", "command": ["tool"] } ] } }, "PredefinedRunners": { "b": { "phases": [ { "name": "go", "command": ["tool"] } ] } } }""", "'predefinedRunners'")]
    [InlineData("""{ "predefinedRunners": { "a": { "legs": ["x"], "legs": ["y"], "phases": [ { "name": "go", "command": ["tool"] } ] } } }""", "'legs'")]
    public void AKeyWrittenTwice_IsRefused_NamingIt(string json, string key)
    {
        var exception = LoadInvalid(json);

        Assert.Contains("is written twice; write it once", exception.Message, StringComparison.Ordinal);
        Assert.Contains(key, exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A step's key in the second copy of a section written twice is refused too, where the check that
    /// points to an action file reads only the first: the reader refuses it, as any key nothing reads.
    /// </summary>
    [Theory]
    [InlineData("""{ "predefinedRunners": {}, "PredefinedRunners": { "bench": { "phases": [ { "name": "go", "command": ["tool"], "outputs": ["r.txt"] } ] } } }""")]
    [InlineData("""{ "predefinedRunners": { "bench": { "phases": [], "Phases": [ { "name": "go", "command": ["tool"], "outputs": ["r.txt"] } ] } } }""")]
    public void AStepsKeyInASecondCopyOfASection_IsRefused(string json)
        => Assert.Contains("'outputs'", LoadInvalid(json).Message, StringComparison.Ordinal);

    /// <summary>
    /// A key naming a member the reader never reads is refused like any other key nothing reads:
    /// sync's computed effectiveNeverTransfer, and a phase's outputs read on its own, without the check
    /// that says where it belongs.
    /// </summary>
    [Fact]
    public void AKeyNamingAMemberTheReaderIgnores_IsRefusedLikeAnyUnknownKey()
    {
        Assert.Contains("effectiveNeverTransfer", LoadInvalid("""{ "sync": { "effectiveNeverTransfer": ["x"] } }""").Message, StringComparison.Ordinal);
        Assert.Throws<System.Text.Json.JsonException>(() => System.Text.Json.JsonSerializer.Deserialize<RunnerPhase>(
            """{ "name": "go", "command": ["tool"], "outputs": ["r.txt"] }""",
            JsonConfigOptions.Default));
    }

    /// <summary>A runner section of the wrong shape is refused as the file, never reported as a defect in the tool.</summary>
    [Theory]
    [InlineData("""{ "predefinedRunners": [] }""")]
    [InlineData("""{ "predefinedRunners": { "bench": null } }""")]
    [InlineData("""{ "predefinedRunners": { "bench": { "phases": {} } } }""")]
    public void AMisshapenRunnerSection_IsRefusedAsTheFile(string json) => LoadInvalid(json);

    /// <summary>An expected exception that names no messages is refused as the file is read, saying which key.</summary>
    [Fact]
    public void AnExpectedExceptionNamingNoMessages_IsRefused()
    {
        var exception = LoadInvalid("""
            { "predefinedRunners": { "bench": {
                "phases": [ { "name": "go", "command": ["tool"] } ],
                "expectedExceptions": [ { "exceptionType": "IOException", "message": "m", "earnedOn": "2026-01-01", "earnedAt": "a leg", "mechanism": "a lock", "anchor": "A-1" } ] } } }
            """);

        Assert.Contains("messages", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A key or a value spelling half a character - an escape of a lone surrogate - is refused as the
    /// file, naming the line and what it said, wherever it stands: no text can hold it, and reading one
    /// stopped the command as a defect in this tool.
    /// </summary>
    [Theory]
    [InlineData("{ \"predefinedRunners\": { \"b\\ud800\": { \"phases\": [ { \"name\": \"go\", \"command\": [\"tool\"] } ] } } }", 1, "b\\ud800")]
    [InlineData("{\n  \"sync\": { \"never\\udc00\": [\"x\"] }\n}", 2, "never\\udc00")]
    [InlineData("{\n  \"predefinedRunners\": {\n    \"bench\": { \"description\": \"half \\ud83d\", \"phases\": [ { \"name\": \"go\", \"command\": [\"tool\"] } ] } } }", 3, "half \\ud83d")]
    [InlineData("{ \"predefinedRunners\": { \"bench\": { \"legs\": [\"\\udfff\"], \"phases\": [ { \"name\": \"go\", \"command\": [\"tool\"] } ] } } }", 1, "\\udfff")]
    [InlineData("{ \"\\ud800\": 1 }", 1, "\\ud800")]
    [InlineData("{ \"hosts\": { \"ssh\": { \"m\\ud800\": { \"repositoryPath\": \"~/r\" } } } }", 1, "m\\ud800")]
    public void AStringSpellingHalfACharacter_IsRefusedAsTheFile_NamingItsLine(string json, int line, string spelt)
    {
        var exception = LoadInvalid(json);

        Assert.Contains($"line {line}: '{spelt}' spells half a character", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>A whole character, spelt as the pair of escapes it takes, is read as that character.</summary>
    [Fact]
    public void ACharacterSpeltAsItsPairOfEscapes_IsRead()
    {
        var config = LoadValid("{ \"predefinedRunners\": { \"bench\": { \"description\": \"\\ud83d\\ude00\", \"phases\": [ { \"name\": \"go\", \"command\": [\"tool\"] } ] } } }");

        Assert.Equal("\U0001F600", config.PredefinedRunners["bench"].Description);
    }

    /// <summary>
    /// A web search that cannot be used is refused as the file is read, each problem naming its source and key (V56), and a
    /// key no part of agentWebSearch takes is refused by name.
    /// </summary>
    [Theory]
    [InlineData("""{ "agentWebSearch": { "sources": { "gov": { "kind": "feed" } } } }""", "agentWebSearch.sources.gov (feed): 'url' is missing: a source of kind 'feed' gives it - the address asked: a template whose {query} is the query, {limit} how many results a page holds (pageSize) where the search takes one, {page} the page asked and {start} how many results come before it; one that names neither {page} nor {start} asks one page")]
    [InlineData("""{ "agentWebSearch": { "sources": { "stackoverflow": { "perDay": -1 } } } }""", "agentWebSearch.sources.stackoverflow (json-api): 'perDay' is a whole number from 1 to 2,147,483,647, and is -1")]
    [InlineData("""{ "agentWebSearch": { "defaults": ["nowhere"] } }""", "agentWebSearch.defaults names 'nowhere', which is no source or tag of agentWebSearch; sources: stackoverflow, github-repos, github-issues, nuget, npm, pub-dev, learn, mdn, wikipedia, hackernews, readthedocs; tags: qa, code, packages, dotnet, js, dart, docs, docs-web, reference, blogs, docs-rtd")]
    [InlineData("""{ "agentWebSearch": { "maxPerStep": 0 } }""", "agentWebSearch.maxPerStep is 0; it is the most requests of sources one step makes, a later page of a source's results among them, from 1 to 1,000")]
    [InlineData("""{ "agentWebSearch": { "engines": {} } }""", "'engines' is a key nothing reads there; the keys read are 'sources', 'defaults', 'maxPerStep' (at $.agentWebSearch.engines, line 1)")]
    public void AWebSearchThatCannotBeUsed_IsRefusedAsTheFile(string json, string expected)
        => Assert.EndsWith($"config.json' could not be read: {expected}", LoadInvalid(json).Message, StringComparison.Ordinal);

    /// <summary>A web search that holds is read as written: a built-in changed, a source added, the bounds kept.</summary>
    [Fact]
    public void AWebSearchThatHolds_IsRead()
    {
        var config = LoadValid("""
            { "agentWebSearch": {
                "sources": { "npm": { "enabled": false }, "gov": { "kind": "feed", "url": "https://gov.example.test/feed?q={query}" } },
                "defaults": ["gov", "qa"], "maxPerStep": 12 } }
            """);
        var search = DssHarness.Core.Web.Search.WebSearchSources.Of(config, DssHarness.Core.Web.Search.WebSearchKinds.OfThisBuild);

        Assert.Empty(search.Problems);
        Assert.Equal(12, search.MaxPerStep);
        Assert.Equal(["gov", "stackoverflow"], search.Chosen(null).Select(source => source.Name));
        Assert.False(search.Find("npm")!.Enabled);
    }

    /// <summary>How deep the deep configuration's free value nests: objects in objects, a number at the bottom.</summary>
    private const int DeepConfig = 10_000;

    /// <summary>
    /// A floor has no ceiling of the tool's own: 2,000 GiB - more than the tebibyte it was once held under - loads and is
    /// the rule in bytes, and only a number of GiB whose bytes no count holds is refused, saying so.
    /// </summary>
    [Fact]
    public void MinFreeGiBOfTwoThousand_IsAccepted()
    {
        var config = LoadValid("""{ "defaults": { "admission": { "minFreeGiB": 2000 } } }""");

        Assert.Equal(2000L << 30, AdmissionSettings.RuleFor(null, config.Defaults.Admission)!.MinFreeBytes);
        Assert.Contains(
            "defaults.admission minFreeGiB must be from 0 and under 8589934592, the GiB a count of bytes holds, found 8589934592",
            LoadInvalid("""{ "defaults": { "admission": { "minFreeGiB": 8589934592 } } }""").Message,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A run check may name a runner that carries checks of its own, and that one's checks another again, to any depth: a
    /// chain three deep is no problem of the file's. Only a chain that leads back to the runner carrying a check is
    /// refused, at each check on it, naming the runner it leads back to: its runs would never end, and the runner would
    /// confirm itself.
    /// </summary>
    [Fact]
    public void ChecksThreeDeep_AreAccepted_ACycleIsRefused()
    {
        static RunnerConfig Checking(string action, params string[] checks) => new()
        {
            Action = action,
            ExpectedExceptions = checks.Length == 0
                ? []
                : [ExpectedExceptionMatcherTests.Entry(messages: ["the device was busy"], runChecks: [.. checks.Select(name => new RunCheck { PredefinedRunner = name })])],
        };

        var deep = new HarnessConfig
        {
            PredefinedRunners =
            {
                ["a"] = Checking("a/a.yml", "b"),
                ["b"] = Checking("b/b.yml", "c"),
                ["c"] = Checking("c/c.yml", "d"),
                ["d"] = Checking("d/d.yml"),
            },
        };
        var cycle = new HarnessConfig
        {
            PredefinedRunners =
            {
                ["a"] = Checking("a/a.yml", "b"),
                ["b"] = Checking("b/b.yml", "c"),
                ["c"] = Checking("c/c.yml", "a"),
            },
        };

        Assert.DoesNotContain(HarnessConfigValidator.Validate(deep), problem => problem.Contains("runChecks", StringComparison.Ordinal));
        Assert.Equal(
            [
                "predefined runner 'a' expectedExceptions[0] runChecks[0] names predefined runner 'b', whose run checks lead back to 'a', so the check would confirm itself",
                "predefined runner 'b' expectedExceptions[0] runChecks[0] names predefined runner 'c', whose run checks lead back to 'b', so the check would confirm itself",
                "predefined runner 'c' expectedExceptions[0] runChecks[0] names predefined runner 'a', whose run checks lead back to 'c', so the check would confirm itself",
            ],
            HarnessConfigValidator.Validate(cycle).Where(problem => problem.Contains("runChecks", StringComparison.Ordinal)));
    }

    /// <summary>
    /// A configuration's patterns are compiled to .NET's linear-time matcher, never matched against a clock: a construct
    /// that matcher lacks - a backreference - is refused where the file is read, naming the pattern and the construct,
    /// where a pattern timed by a second's timeout was taken as it was.
    /// </summary>
    [Fact]
    public void ConfigPatterns_AreLinear()
    {
        Assert.Contains(
            @"ci.legJobPattern is not a valid regular expression: The pattern '^unit (?<leg>a)\1$' holds a backreference, which .NET's linear-time matcher lacks.",
            LoadInvalid("""{ "ci": { "legJobPattern": "^unit (?<leg>a)\\1$" } }""").Message,
            StringComparison.Ordinal);

        // A pattern a backtracking matcher takes exponential time over is one the linear matcher reads like any other.
        Assert.Equal(@"^unit (?<leg>(a|aa)+)$", LoadValid("""{ "ci": { "legJobPattern": "^unit (?<leg>(a|aa)+)$" } }""").Ci.LegJobPattern);
    }

    /// <summary>
    /// A value of the wrong form, a key nothing reads, a key left out, a null and a key written twice are said in the file's
    /// own words - what stands there and what is wanted, by the key's path and line - and never by a .NET type's name. Red
    /// where the serializer's own message is said.
    /// </summary>
    [Theory]
    [InlineData("""{ "tools": { "node": {} } }""", "an object stands where this is wanted: a list, each item an object of the keys 'name', 'probe', ", "(at $.tools, line 1)")]
    [InlineData("{\n  \"tools\": [\"node\"] }", "a text stands where this is wanted: an object of the keys 'name', 'probe', ", "(at $.tools[0], line 2)")]
    [InlineData("""{ "defaults": { "stallSeconds": "ten" } }""", "a text stands where this is wanted: a whole number ", "(at $.defaults.stallSeconds, line 1)")]
    [InlineData("""{ "defaults": { "stallSeconds": 1.5 } }""", "a number stands where this is wanted: a whole number from -2147483648 to 2147483647 ", "(at $.defaults.stallSeconds, line 1)")]
    [InlineData("""{ "tools": [{ "name": 5 }] }""", "a number stands where this is wanted: a text ", "(at $.tools[0].name, line 1)")]
    [InlineData("""{ "balanceKeyUsage": "yes" }""", "a text stands where this is wanted: true or false ", "(at $.balanceKeyUsage, line 1)")]
    [InlineData("""{ "legs": [] }""", "a list stands where this is wanted: an object of names, each with an object of the keys ", "(at $.legs, line 1)")]
    [InlineData("""{ "tools": [{ "naem": "node" }] }""", "'naem' is a key nothing reads there; the keys read are 'name', 'probe', ", "(at $.tools[0].naem, line 1)")]
    [InlineData("""{ "tools": [{ "minVersion": "1.0.0" }] }""", "what must be given is missing: 'name' ", "(at $.tools[0], line 1)")]
    [InlineData("""{ "tools": [{ "name": null }] }""", "'name' is null; give it a value or remove it ", "(at $.tools[0].name, line 1)")]
    [InlineData("""{ "tools": [{ "name": "node", "name": "npm" }] }""", "'name' is written twice; write it once ", "(at $.tools[0].name, line 1)")]
    public void AMistakeOfForm_IsSaidInTheFilesOwnWords(string json, string said, string where)
    {
        var message = LoadInvalid(json).Message;

        Assert.Contains($"config.json' could not be read: {said}", message, StringComparison.Ordinal);
        Assert.EndsWith(where, message, StringComparison.Ordinal);
        Assert.DoesNotContain("System.", message, StringComparison.Ordinal);
        Assert.DoesNotContain("DssHarness.", message, StringComparison.Ordinal);
        Assert.DoesNotContain(".NET", message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Several problems of the agent sections, or several misplaced keys, stand each on a line of its own, for none need end
    /// as a sentence; one alone stays on the line that says the file could not be read. Red where they are run together.
    /// </summary>
    [Fact]
    public void SeveralProblems_StandEachOnItsLine()
    {
        var one = LoadInvalid("""{ "agentClients": { "nobody": {} } }""").Message;
        var two = LoadInvalid("""{ "agentClients": { "nobody": {}, "noone": {} } }""").Message.Split(Environment.NewLine);

        Assert.Contains("config.json' could not be read: agentClients 'nobody' is not a client this tool builds in: ", one, StringComparison.Ordinal);
        Assert.DoesNotContain(Environment.NewLine, one, StringComparison.Ordinal);
        Assert.EndsWith("config.json' could not be read, for it has 2 problem(s):", two[0], StringComparison.Ordinal);
        Assert.Equal(["  - agentClients 'nobody' is", "  - agentClients 'noone' is"], two[1..].Select(line => line.Split(" not a client")[0]));
    }

    /// <summary>
    /// A config.json nested ten thousand deep is read wherever its shape holds any depth - a client's requestExtras, read
    /// whole - and refused where a typed place cannot hold what is written there, for that shape and never for the
    /// depth. Read in a child on a small stack, so a reading that recursed would end that child, never this run.
    /// </summary>
    [Fact]
    public async Task ATenThousandDeepConfig_IsReadOrRefusedByShape()
    {
        var answer = await ChildRun.MethodAsync(typeof(ConfigStoreTests), nameof(ReadDeepConfigs), TestContext.Current.CancellationToken);

        Assert.Equal(
            new ChildRunAnswer(
                0,
                "requestExtras: 10001 places, the deepest 10000 deep\n"
                + "maxDeleteFraction: refused at $.sync.maxDeleteFraction, never for its depth\n",
                string.Empty),
            answer);
    }

    /// <summary>
    /// <see cref="ATenThousandDeepConfig_IsReadOrRefusedByShape"/>'s child: a value <see cref="DeepConfig"/> objects deep as a
    /// client's requestExtras, read and walked, and the same value where a number belongs, refused.
    /// </summary>
    private static string ReadDeepConfigs() => SmallStack.Run(() =>
    {
        using var temp = new TempDirectory();
        var deep = string.Concat(Enumerable.Repeat("{\"a\":", DeepConfig)) + "0" + new string('}', DeepConfig);

        var extras = CreateStore().Load(temp.WriteFile("extras.json", $$"""{ "agentClients": { "claude-api": { "requestExtras": {{deep}} } } }"""))
            .AgentClients["claude-api"].RequestExtras!.Value;
        var places = DssHarness.Core.Json.JsonWalk.Descendants(DssHarness.Core.Json.JsonText.Of(extras)).ToList();

        var refused = Assert.Throws<ConfigException>(() => CreateStore().Load(temp.WriteFile("typed.json", $$"""{ "sync": { "maxDeleteFraction": {{deep}} } }"""))).Message;
        var shape = refused.Contains("$.sync.maxDeleteFraction", StringComparison.Ordinal) && !refused.Contains("depth", StringComparison.OrdinalIgnoreCase)
            ? "refused at $.sync.maxDeleteFraction, never for its depth"
            : refused;

        return $"requestExtras: {places.Count} places, the deepest {places.Max(place => place.Place.Depth)} deep\nmaxDeleteFraction: {shape}\n";
    });

    private static ConfigException LoadInvalid(string json)
    {
        using var temp = new TempDirectory();
        var path = temp.WriteFile("config.json", json);

        return Assert.Throws<ConfigException>(() => CreateStore().Load(path));
    }
}
