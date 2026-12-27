using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;
using DssHarness.Core.Runners;

namespace DssHarness.Tests;

/// <summary>The values an action reads, and what keeps a secret out of everything that prints.</summary>
public sealed class ActionValuesTests
{
    /// <summary>
    /// A line too long to keep whole is cut where no secret is parted: before the longest end of it that is the start of
    /// one, and no earlier - a long secret costs a text that holds none of it nothing - and then before every secret the
    /// text holds that would still span the cut, until none does; with no secret, where it is full. Each side masked alone
    /// then masks what the whole would.
    /// </summary>
    [Theory]
    [InlineData("xxxxxxxxxxxxxxxxxxxx", 20)]
    [InlineData("xxxxxxxxxxxxxxxxxxTOP", 18)]
    [InlineData("xxxxxxxxxxxxxxxxxxxKE", 19)]
    [InlineData("xxxxxxxxTOPTOP", 11)]
    [InlineData("xxxxxxxxxxxxxTOPSECRETxx", 24)]
    [InlineData("xxxxxxxxxxxxxxTOPSECRET", 14)]
    [InlineData("xxxxxTOPSECRETKE", 5)]
    [InlineData("xxxxxxxTOPSECRETxxKEY12x", 24)]
    [InlineData("xxxxxxxTOPSECRETKEYxxxxx", 24)]
    [InlineData("TOPSECRE", 0)]
    [InlineData("TOPSECRET", 0)]
    public void Cut_PartsNoSecret(string text, int cut)
    {
        // RETKEY begins inside TOPSECRET: moved before the one, the cut is spanned by the other.
        var values = new ActionValues(
            new EnvironmentVariables(),
            new EnvironmentVariables { ["A"] = "TOPSECRET", ["B"] = "KEY12", ["C"] = "RETKEY" });

        Assert.Equal(cut, values.Cut(text));

        if (cut > 0)
        {
            Assert.Equal(values.Redact(text), values.Redact(text[..cut]) + values.Redact(text[cut..]));
        }

        Assert.Equal(20, ActionValues.Empty.Cut("xxxxxxxxxxxxxxxxxxxx"));
    }

    /// <summary>
    /// A secret is masked however what holds it was written - in JSON by either encoder, by one that escapes a '/', as Go, Python and PHP write it, in an address, in XML, in a word
    /// quoted for a shell -, the text around it as it was, and in a file read byte for byte of any encoding too; and no cut parts a form of it.
    /// </summary>
    [Theory]
    [InlineData("json")]
    [InlineData("json, relaxed")]
    [InlineData("json, slashes")]
    [InlineData("json, Go")]
    [InlineData("json, Python")]
    [InlineData("json, PHP")]
    [InlineData("address")]
    [InlineData("address, slashes kept")]
    [InlineData("address, small hex")]
    [InlineData("xml")]
    [InlineData("shell")]
    public void ASecret_IsMaskedHoweverItWasWritten(string by)
    {
        const string Secret = "a+b/c&d\"e\\f'g\u00e9\nh<i>\u0001";
        var values = new ActionValues(new EnvironmentVariables(), new EnvironmentVariables { ["AWKWARD"] = Secret });

        static string Numbered(string text) => text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal).Replace("\n", "\\n", StringComparison.Ordinal)
            .Replace("\u0001", "\\u0001", StringComparison.Ordinal).Replace("\u00e9", "\\u00e9", StringComparison.Ordinal);

        string Written(string text) => by switch
        {
            "json" => System.Text.Json.JsonSerializer.Serialize(new { said = text }),
            "json, relaxed" => System.Text.Json.JsonSerializer.Serialize(new { said = text }, new System.Text.Json.JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }),
            "json, slashes" => $"\"{text.Replace("/", "\\/", StringComparison.Ordinal)}\"",
            "json, Go" => $"\"{text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal).Replace("\n", "\\n", StringComparison.Ordinal).Replace("\u0001", "\\u0001", StringComparison.Ordinal).Replace("&", "\\u0026", StringComparison.Ordinal).Replace("<", "\\u003c", StringComparison.Ordinal).Replace(">", "\\u003e", StringComparison.Ordinal)}\"",
            "json, Python" => $"\"{Numbered(text)}\"",
            "json, PHP" => $"\"{Numbered(text).Replace("/", "\\/", StringComparison.Ordinal)}\"",
            "address" => $"https://example.com/?q={Uri.EscapeDataString(text)}&r=1",
            "address, slashes kept" => $"https://example.com/{Uri.EscapeDataString(text).Replace("%2F", "/", StringComparison.Ordinal)}/of",
            "address, small hex" => $"https://example.com/?q={System.Web.HttpUtility.UrlEncode(text)}&r=1",
            "xml" => $"<said>{System.Security.SecurityElement.Escape(text)}</said>",
            _ => $"echo '{text.Replace("'", "'\\''", StringComparison.Ordinal)}'",
        };

        var (written, masked) = (Written($"x{Secret}y"), Written("x***y").Replace("%2A%2A%2A", "***", StringComparison.Ordinal));
        Assert.Equal(masked, values.Redact(written));

        foreach (var encoding in new[] { System.Text.Encoding.UTF8, System.Text.Encoding.Unicode, System.Text.Encoding.BigEndianUnicode })
        {
            var read = values.ReadByteForByte().Redact(System.Text.Encoding.Latin1.GetString(encoding.GetBytes(written)));
            Assert.Equal(masked, encoding.GetString(System.Text.Encoding.Latin1.GetBytes(read)));
        }

        for (var at = 0; at <= written.Length; at++)
        {
            var cut = values.Cut(written[..at]);
            Assert.Equal(masked, values.Redact(written[..cut]) + values.Redact(written[cut..]));
        }
    }

    /// <summary>
    /// A secret is masked in what was written in Base64, as a client prints the header of a name and a password, wherever in it the secret begins and
    /// whatever stands behind it: all but the letters at its two ends that hold a part of a neighbour. One of fewer than four bytes is not looked for
    /// so, for its three letters stand in many a word.
    /// </summary>
    [Theory]
    [InlineData("abc", "YWJj***s=")]
    [InlineData("user:", "dXNlcjp***w==")]
    [InlineData("me:x", "bWU6eG***")]
    public void ASecret_IsMaskedInBase64_WhereverItBegins(string before, string masked)
    {
        var values = new ActionValues(new EnvironmentVariables(), new EnvironmentVariables { ["PASSWORD"] = "hunter2+", ["PIN"] = "abc" });

        Assert.Equal($"Authorization: Basic {masked}", values.Redact("Authorization: Basic " + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(before + "hunter2+"))));

        // What follows it changes no letter that is the secret's own.
        var (longer, ahead) = (Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(before + "hunter2+\u00ff")), masked[..masked.IndexOf('*')]);
        Assert.Equal($"{ahead}***{longer[(ahead.Length + 10)..]}", values.Redact(longer));
        Assert.Equal("YWJj and WJj", values.Redact("YWJj and WJj"));
    }

    /// <summary>A secret is masked in Base64 of the alphabet an address takes too, a token's, whose <c>-</c> and <c>_</c> stand for <c>+</c> and <c>/</c>. Red where only the plain one is known.</summary>
    [Theory]
    [InlineData("a~~~b", "YX5-fm")]
    [InlineData("a\u007f\u007f?b", "YX9_P2")]
    public void ASecret_IsMaskedInTheBase64OfAnAddress(string secret, string written)
    {
        var values = new ActionValues(new EnvironmentVariables(), new EnvironmentVariables { ["PASSWORD"] = secret });

        Assert.Equal("token ***I.x", values.Redact($"token {written}I.x"));
        Assert.Equal("token ***I.x", values.Redact($"token {written.Replace('-', '+').Replace('_', '/')}I.x"));
    }

    /// <summary>
    /// The plain values an action reads, and the copy a run line names them by, are handed out read-only: a caller that
    /// casts either back to a dictionary writes nothing, and the two never move apart.
    /// </summary>
    [Fact]
    public void ThePlainValues_AreHandedOutReadOnly_WhateverTheyAreCastTo()
    {
        var values = new ActionValues(new EnvironmentVariables { ["NAME"] = "plain" }, new EnvironmentVariables());

        Assert.Throws<NotSupportedException>(() => ((IDictionary<string, string>)values.Values)["NAME"] = "changed");
        Assert.Throws<NotSupportedException>(() => ((IDictionary<string, string>)values.Supplied)["NAME"] = "changed");
        Assert.Equal(("plain", "plain"), (values.Values["NAME"], values.Supplied["NAME"]));
    }

    /// <summary>
    /// Read byte for byte - Latin-1, one character a byte - a secret is masked as itself and as its bytes in UTF-8 and in
    /// UTF-16 of either byte order read so, whatever its characters, each with the mask in its own encoding: a secret of
    /// ASCII reads the same as itself in UTF-8 and is masked once for both, and in UTF-16 - what Windows PowerShell's
    /// redirection writes - once for each byte order.
    /// </summary>
    [Fact]
    public void ReadByteForByte_MasksEachSecretAsItself_AndAsItsUtf8AndUtf16Bytes()
    {
        var values = new ActionValues(
            new EnvironmentVariables(),
            new EnvironmentVariables { ["WIDE"] = "clé-ünï", ["PLAIN"] = "TOPSECRET" });
        static string Bytes(System.Text.Encoding encoding, string text) => System.Text.Encoding.Latin1.GetString(encoding.GetBytes(text));
        var utf8 = Bytes(System.Text.Encoding.UTF8, "clé-ünï");
        var little = Bytes(System.Text.Encoding.Unicode, "TOPSECRET");
        var big = Bytes(System.Text.Encoding.BigEndianUnicode, "clé-ünï");

        var read = values.ReadByteForByte();

        Assert.Equal($"a {utf8} b {little} c {big} d", values.Redact($"a {utf8} b {little} c {big} d"));
        Assert.Equal($"a *** b *** c *** d {Bytes(System.Text.Encoding.Unicode, "***")} e {Bytes(System.Text.Encoding.BigEndianUnicode, "***")} f", read.Redact($"a {utf8} b clé-ünï c TOPSECRET d {little} e {big} f"));

        // A form of one byte order a byte off inside text of the other is replaced with the very bytes the other's would be.
        Assert.Equal(Bytes(System.Text.Encoding.Unicode, "x *** y"), read.Redact(Bytes(System.Text.Encoding.Unicode, "x TOPSECRET y")));

        // Each and its three in Base64, in both of UTF-16; the wide one's two in an address and two in JSON too, which are ASCII, and itself in UTF-8.
        Assert.Equal(
            new[] { "PLAIN", "PLAIN#bytes", "WIDE", "WIDE#bytes" }.Concat(Enumerable.Range(2, 7).Select(at => $"PLAIN#bytes{at}")).Concat(Enumerable.Range(2, 16).Select(at => $"WIDE#bytes{at}")).Order(StringComparer.Ordinal),
            read.SecretNames.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task ReadAsync_MergesEveryFileInADirectory()
    {
        using var temp = new TempDirectory();
        temp.WriteFile("env/a.env", "CORPUS_ROOT=corpus\n# a comment\n\nJOBS=8\n");
        temp.WriteFile("env/b.env", "TARGET=all\n");

        var values = await ReadAsync(temp);

        Assert.Equal("corpus", values.Values["CORPUS_ROOT"]);
        Assert.Equal("8", values.Values["JOBS"]);
        Assert.Equal("all", values.Values["TARGET"]);
    }

    [Fact]
    public async Task ReadAsync_StripsAMatchingPairOfQuotes_AndKeepsAHashInsideAValue()
    {
        using var temp = new TempDirectory();
        temp.WriteFile("env/a.env", "PADDED=\"  spaced  \"\nSINGLE='quoted'\nTOKEN=ab#cd\n");

        var values = await ReadAsync(temp);

        Assert.Equal("  spaced  ", values.Values["PADDED"]);
        Assert.Equal("quoted", values.Values["SINGLE"]);

        // A generated credential contains '#' often enough that stripping it would produce a value
        // that is almost right, which fails later and somewhere else.
        Assert.Equal("ab#cd", values.Values["TOKEN"]);
    }

    [Fact]
    public async Task ReadAsync_Refuses_ANameDefinedTwiceInOneDirectory()
    {
        using var temp = new TempDirectory();
        temp.WriteFile("env/a.env", "JOBS=8\n");
        temp.WriteFile("env/b.env", "JOBS=4\n");

        var exception = await Assert.ThrowsAsync<HarnessException>(() => ReadAsync(temp));

        Assert.Equal(HarnessExit.ConfigInvalid, exception.ExitCode);
        Assert.Contains("'JOBS' is defined in", exception.Message, StringComparison.Ordinal);
        Assert.Contains("nothing can say which value a run used", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReadAsync_Refuses_ANameDefinedInBothDirectories()
    {
        // The dangerous one: redaction masks the secret's value while the run used the plain one.
        using var temp = new TempDirectory();
        temp.WriteFile("env/a.env", "TOKEN=plain\n");
        temp.WriteFile("secrets/a.env", "TOKEN=s3cret\n");

        var exception = await Assert.ThrowsAsync<HarnessException>(() => ReadAsync(temp));

        Assert.Contains("'TOKEN' is defined in", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A plain value is one a run line can name, so one named like a name this tool fills in is refused,
    /// as an input so named is: a run line naming it got this tool's value, or this one on a leg with
    /// none there, while the environment held this one.
    /// </summary>
    [Theory]
    [InlineData("product")]
    [InlineData("buildDir")]
    [InlineData("config")]
    [InlineData("compiler_C")]
    [InlineData("compiler_CXX")]
    public async Task ReadAsync_Refuses_APlainValueNamedLikeANameThisToolFillsIn(string name)
    {
        using var temp = new TempDirectory();
        temp.WriteFile("env/a.env", $"{name}=mine\n");

        var exception = await Assert.ThrowsAsync<HarnessException>(() => ReadAsync(temp));

        Assert.Equal(HarnessExit.ConfigInvalid, exception.ExitCode);
        Assert.Contains($"defines '{name}', a name this tool already fills in", exception.Message, StringComparison.Ordinal);
        Assert.Contains(temp.Combine("env", "a.env"), exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Only a plain value: a secret never fills a run line, so one so named is answered one way only,
    /// by the environment. And only the name as this tool spells it, since a run line's names are
    /// matched exactly.
    /// </summary>
    [Fact]
    public async Task ReadAsync_Accepts_ASecretOrAnotherSpelling_NamedLikeOne()
    {
        using var temp = new TempDirectory();
        temp.WriteFile("env/a.env", "PRODUCT=mine\n");
        temp.WriteFile("secrets/a.env", "config=s3cret\n");

        var values = await ReadAsync(temp);

        Assert.Equal("mine", values.Values["PRODUCT"]);
        Assert.Contains("config", values.SecretNames);
    }

    [Fact]
    public async Task ReadAsync_Refuses_ALineThatDefinesNothing()
    {
        using var temp = new TempDirectory();
        temp.WriteFile("env/a.env", "JOBS 8\n=nothing\nexport TOKEN=x\n");

        var exception = await Assert.ThrowsAsync<HarnessException>(() => ReadAsync(temp));

        Assert.Contains("line 1: no '='", exception.Message, StringComparison.Ordinal);
        Assert.Contains("line 2: the name before '=' is empty", exception.Message, StringComparison.Ordinal);
        Assert.Contains("line 3: 'export TOKEN' is not a name", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A values file that is there and cannot be read - this user may not, another process holds it, the disk fails -
    /// refuses what reads the values (a leg's run here, the offer of an agent's leg tools), a configuration error saying
    /// why, as a line that defines nothing does, never a defect of this tool; a place the walk to it cannot see past is
    /// raised as itself, naming that place. Red where the read's failure escapes as it came, or the untold place is made a
    /// refusal.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReadAsync_RefusesAFileItCannotRead_ButRaisesAPlaceItCannotSeePast(bool untold)
    {
        using var temp = new TempDirectory();
        temp.WriteFile("env/a.env", "USER=dev\n");
        var files = new ActionFileParserTests.FailingRead(new PhysicalFileSystem(FilePermissionsFactory.Create()), untold);

        if (untold)
        {
            Assert.Equal("/held", (await Assert.ThrowsAsync<UntoldPathException>(() => ReadAsync(temp, files))).Place);
            return;
        }

        var refused = await Assert.ThrowsAsync<HarnessException>(() => ReadAsync(temp, files));

        Assert.Equal(HarnessExit.FileFailed, refused.ExitCode);
        Assert.Equal("the runner value directories could not be read: Access to the file is denied.", refused.Message);
    }

    [Fact]
    public async Task ReadAsync_ReadsNothing_WhenTheDirectoriesAreAbsent()
    {
        using var temp = new TempDirectory();

        var values = await ReadAsync(temp);

        Assert.Empty(values.Values);
        Assert.Empty(values.SecretNames);
    }

    [Fact]
    public async Task ASecretNeverReachesARenderedCommand_AnErrorMessage_OrThePlainValues()
    {
        using var temp = new TempDirectory();
        temp.WriteFile("env/a.env", "USER=dev\n");
        temp.WriteFile("secrets/a.env", "TOKEN=s3cret-value\nPREFIX=s3cret\n");

        var values = await ReadAsync(temp);

        Assert.Equal(["PREFIX", "TOKEN"], values.SecretNames.Order(StringComparer.Ordinal).ToArray());
        Assert.DoesNotContain("s3cret", string.Join('|', values.Values.Values), StringComparison.Ordinal);
        Assert.DoesNotContain("s3cret", values.ToString(), StringComparison.Ordinal);

        var rendered = values.RedactAll(["curl", "--header", "Authorization: s3cret-value", "--user", "dev"]);

        Assert.Equal(["curl", "--header", "Authorization: ***", "--user", "dev"], rendered);

        // Longest first, so masking the shorter secret does not leave the longer one's tail behind.
        Assert.Equal(
            "curl failed: *** was rejected",
            values.Redact("curl failed: s3cret-value was rejected"));
    }

    [Fact]
    public void RevealSecrets_IsTheOnlyWayToTheRawValues()
    {
        var values = new ActionValues(
            new EnvironmentVariables { ["USER"] = "dev" },
            new EnvironmentVariables { ["TOKEN"] = "s3cret" });

        Assert.True(values.IsSecret("token"));
        Assert.False(values.Values.ContainsKey("TOKEN"));
        Assert.Equal("s3cret", values.RevealSecrets()["TOKEN"]);

        // The copy handed out cannot be used to reach back into the values.
        Assert.NotSame(values.RevealSecrets(), values.RevealSecrets());
    }

    [Fact]
    public void Redact_LeavesTextAloneWhenThereAreNoSecrets()
    {
        Assert.Equal("cmake --build build", ActionValues.Empty.Redact("cmake --build build"));
        Assert.Equal(string.Empty, ActionValues.Empty.Redact(null));
    }

    /// <summary>
    /// The runner's own values and secrets are read though the isolation its work holds hides them from that work: the tool
    /// hands them on, and masks them. Nothing else it reads there for the work is there, then or after.
    /// </summary>
    [Fact]
    public async Task ReadAsync_ReadsWhatTheIsolationHides_AsTheToolHandsItOn()
    {
        using var temp = new TempDirectory();
        temp.WriteFile("env/a.env", "USER=dev\n");
        temp.WriteFile("secrets/a.env", "TOKEN=s3cret\n");

        using var held = TestIsolation.Hiding(temp.Combine("env"), temp.Combine("secrets"));
        var fileSystem = new HarnessFactory().FileSystem;

        Assert.False(fileSystem.FileExists(temp.Combine("secrets", "a.env")));

        var values = await ReadAsync(temp, fileSystem);

        Assert.Equal("dev", values.Values["USER"]);
        Assert.Equal("s3cret", values.RevealSecrets()["TOKEN"]);
        Assert.Equal("the token is ***", values.Redact("the token is s3cret"));
        Assert.False(fileSystem.FileExists(temp.Combine("secrets", "a.env")));
    }

    private static Task<ActionValues> ReadAsync(TempDirectory temp, IFileSystem? fileSystem = null)
        => new ActionValuesReader(
                fileSystem ?? new PhysicalFileSystem(FilePermissionsFactory.Create()),
                new ConsoleHarnessOutput(new StringWriter(), new StringWriter(), verbose: false))
            .ReadAsync(temp.Combine("env"), temp.Combine("secrets"), TestContext.Current.CancellationToken);
}
