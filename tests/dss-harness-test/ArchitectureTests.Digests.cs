using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DssHarness.Tests;

public sealed partial class ArchitectureTests
{
    /// <summary>The one owner of the digest of a text, by its path relative to <c>src</c>.</summary>
    private const string DigestOwner = @"DssHarness.Core\FileSystem\FileContentHash.cs";

    /// <summary>
    /// The digest of a text is spelt in one place (<c>FileContentHash.OfText</c>): no other source hashes a text's UTF-8
    /// bytes itself, by SHA-256's own call or by the hash of bytes, so every key, slot and name the tool makes of a text is
    /// made one way. The one exception is the sum a tree's digest is kept as, which adds the digests' bytes themselves. Read
    /// from every source of the tool as the compiler's parser reads it.
    /// </summary>
    [Fact]
    public void TheDigestOfAText_IsSpeltByItsOneOwner()
    {
        string[] hashes = ["SHA256.HashData", "FileContentHash.Of", "FileContentHash.BytesOf"];

        var spelt = SourcesUnderSrc()
            .Where(source => !string.Equals(source.Relative, DigestOwner, StringComparison.Ordinal))
            .SelectMany(source => CSharpSyntaxTree.ParseText(string.Join('\n', source.Lines)).GetRoot(TestContext.Current.CancellationToken)
                .DescendantNodes()
                .OfType<InvocationExpressionSyntax>()
                .Where(call => Dotted(call.Expression) is { } called
                    && hashes.Any(hash => called == hash || called.EndsWith("." + hash, StringComparison.Ordinal))
                    && call.ArgumentList.Arguments.Any(argument => argument.Expression is InvocationExpressionSyntax made
                        && Dotted(made.Expression)?.EndsWith("UTF8.GetBytes", StringComparison.Ordinal) == true))
                .Select(call => $"{source.Relative}|{call.FirstAncestorOrSelf<MethodDeclarationSyntax>()?.Identifier.ValueText}"))
            .Order(StringComparer.Ordinal)
            .ToList();

        Assert.Equal([@"DssHarness.Core\Codebase\OrderFreeSum.cs|DigestOf"], spelt);
        Assert.Contains(
            Prose.Words("a text by its UTF-8 bytes (`FileContentHash.OfText` - every key, slot and name Core spells as a SHA-256 of a text reads it)"),
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The hash every digest of the tool is is taken in one place (<c>FileContentHash</c>: of bytes in hand, of a stream, of
    /// what a writer writes, a piece at a time through <c>FileContentHash.Running</c>, and as bytes, <c>FileContentHash.BytesOf</c>):
    /// no other source names SHA-256's own type, an incremental hash, the algorithm's name or a stream that hashes what is
    /// written through it - so a digest a copy, a page, a call's answer, a definition or an identity is made of is the same
    /// hash, spelt the same way, wherever it is made. Read from every source of the tool as the compiler's parser reads it.
    /// </summary>
    [Fact]
    public void TheHashOfEveryDigest_IsTakenByItsOneOwnerAlone()
    {
        string[] named = ["SHA256", "IncrementalHash", "HashAlgorithmName", "CryptoStream"];

        var taken = SourcesUnderSrc()
            .Where(source => !string.Equals(source.Relative, DigestOwner, StringComparison.Ordinal))
            .SelectMany(source => CSharpSyntaxTree.ParseText(string.Join('\n', source.Lines)).GetRoot(TestContext.Current.CancellationToken)
                .DescendantNodes()
                .OfType<IdentifierNameSyntax>()
                .Where(name => named.Contains(name.Identifier.ValueText, StringComparer.Ordinal))
                .Select(name => $"{source.Relative}|{MemberOf(name)}: {name}"))
            .ToList();

        Assert.Empty(taken);
        Assert.Contains(
            Prose.Words("SHA-256 is taken there alone - a digest made as its bytes are read, written or copied (`FileContentHash.Running`, `FileContentHash.Of`), and one compared or summed as bytes (`FileContentHash.BytesOf`, of what a stream holds `FileContentHash.BytesOfStream`)"),
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The shape of a digest is spelt in one place (<c>FileContentHash.Spells</c>, its length <c>FileContentHash.Length</c>,
    /// its first digits <c>FileContentHash.SpellsPrefix</c>, its patterns within a text <c>FileContentHash.Pattern</c> and
    /// <c>FileContentHash.PrefixPattern</c>, and in a pattern of file names <c>FileContentHash.NamePattern</c>): outside it, the row finds the owner's byte length - <c>FileContentHash.ByteLength</c>,
    /// or SHA-256's own size - on either side of any arithmetic with a number or with itself (<c>ByteLength * 2</c>,
    /// <c>2 * ByteLength</c>, <c>ByteLength &lt;&lt; 1</c>, <c>ByteLength + ByteLength</c>), a digest's length spelt again;
    /// a text - a literal, or a piece of an interpolated one - holding a count of 64, the digest's alphabet whole, or a
    /// class of hexadecimal digits whatever follows it (<c>[0-9a-f]</c>, <c>[\da-fA-F]</c>), or that is the inside of one
    /// held apart from its brackets (<c>0-9a-f</c>), or that is the sixteen hexadecimal digits alone, in either case and any
    /// order (<c>0123456789ABCDEFabcdef</c>); a test of a hexadecimal digit (<c>char.IsAsciiHexDigit</c> and its cased kin,
    /// <c>Uri.IsHexDigit</c>), and a number parsed as hexadecimal digits (<c>NumberStyles.AllowHexSpecifier</c>,
    /// <c>NumberStyles.HexNumber</c>); a range bounded by <c>'f'</c> or <c>'F'</c>, by an order, a pattern or
    /// <c>char.IsBetween</c>; and a 64 - in any base, of any numeric type - compared with, matched by a pattern or a case's
    /// label, given as any name's value, assigned, returned, passed as an argument or a member's body. Each shape it finds
    /// that is no digest of the tool's is named in the row with why; a new one is red until it is the owner's or named. Each
    /// reader that tells whether a value is one, or is made of its first digits, asks the owner: a record's digest
    /// (<c>OrchestrationRules.IsDigest</c>), each half of a report's (<c>ReportDigest.Of</c>), a step's key
    /// (<c>FlowInstanceId.IsKey</c>), a variant's copy key (<c>VariantKey.IsCopyKey</c>), a temporary's digits
    /// (<c>TemporaryBeside.Is</c>), the hash an edit's written lines are kept by (<c>GraphWrittenLines.Problem</c>), a graph's
    /// handles in a prompt (<c>CodebaseContextPack</c>'s pattern), a handle its lookups on disk are asked for
    /// (<c>GraphLookupsFile.Handled</c>), an id of a handed thing in one (<c>KeptResults.IdsIn</c>), a node line's hash (<c>GraphLines</c>' place), and a lock's
    /// name, a digest in capitals (<c>HeldDirectory.KeyOf</c> makes it, <c>MirrorLock.IsLockName</c> tells it). So the shape can
    /// never change in one reader and not in another; and git's whole object name, no digest of the tool's, has its own one
    /// owner (<c>GitObjectId.IsWhole</c>), which a record's commit or a graph's blob (<c>OrchestrationRules.IsObjectId</c>),
    /// an object git lists by the start of its id (<c>GitClient.ListCommitsStartingAsync</c>) and the id heading a batch
    /// answer (<c>GitBatchAnswers.NextAsync</c>) ask,
    /// and so has a run id's text (<c>RunId.Pattern</c>), which a pass cited beside one and history's <c>{run}</c> in an
    /// anchor registry's row are found by (<c>AnchorArmsService.CitationOf</c>, <c>AnchorArmsService.HistorySpansOf</c>).
    /// Read from every source of the tool as the compiler's parser reads it.
    /// </summary>
    [Fact]
    public void TheShapeOfADigest_IsSpeltByItsOneOwner_AndEachReaderAsksIt()
    {
        var roots = SourcesUnderSrc()
            .Where(source => !string.Equals(source.Relative, DigestOwner, StringComparison.Ordinal))
            .Select(source => (source.Relative, Root: CSharpSyntaxTree.ParseText(string.Join('\n', source.Lines)).GetRoot(TestContext.Current.CancellationToken)))
            .ToList();

        var spelt = roots
            .SelectMany(source => source.Root.DescendantNodes()
                .Where(node => node is BinaryExpressionSyntax doubled && IsTheByteLengthSpeltOver(doubled)
                    || node is LiteralExpressionSyntax { RawKind: (int)SyntaxKind.StringLiteralExpression } literal && SpellsADigestsShape(literal.Token.ValueText)
                    || node is InterpolatedStringTextSyntax text && SpellsADigestsShape(text.TextToken.ValueText)
                    || node is MemberAccessExpressionSyntax test && (IsAHexDigitTest(test) || IsAHexParse(test))
                    || node is InvocationExpressionSyntax between && IsAHexLettersBetween(between)
                    || node is BinaryExpressionSyntax compared && IsAComparison(compared) && (IsSixtyFour(compared.Left) || IsSixtyFour(compared.Right))
                    || node is BinaryExpressionSyntax bounded && IsAnOrder(bounded) && (IsAHexLettersBound(bounded.Left) || IsAHexLettersBound(bounded.Right))
                    || node is RelationalPatternSyntax relational && (IsSixtyFour(relational.Expression) || IsAHexLettersBound(relational.Expression))
                    || node is ConstantPatternSyntax constantPattern && IsSixtyFour(constantPattern.Expression)
                    || node is CaseSwitchLabelSyntax label && IsSixtyFour(label.Value)
                    || node is EqualsValueClauseSyntax initial && IsSixtyFour(initial.Value)
                    || node is AssignmentExpressionSyntax { RawKind: (int)SyntaxKind.SimpleAssignmentExpression } assigned && IsSixtyFour(assigned.Right)
                    || node is ReturnStatementSyntax { Expression: { } returned } && IsSixtyFour(returned)
                    || node is ArgumentSyntax argument && IsSixtyFour(argument.Expression)
                    || node is ArrowExpressionClauseSyntax body && IsSixtyFour(body.Expression))
                .Select(node => $"{source.Relative}|{MemberOf(node)}: {node}"))
            .ToList();

        // Each shape that is no digest of the tool's, named with why: a new one is red until it is the owner's or named here.
        Assert.Equal(
            [
                // MSVC's options that name another pass of its own to start, -B1 and -B2: no digits of anything.
                @"DssHarness.Core\Agents\Policy\AgentProgramStarts.cs|Everyday: ""-B1""",
                @"DssHarness.Core\Agents\Policy\AgentProgramStarts.cs|Everyday: ""-B2""",
                // A Windows short name's tail: the hexadecimal digits Windows writes in an 8.3 name.
                @"DssHarness.Core\Agents\Policy\WindowsNames.cs|MayShorten: char.IsAsciiHexDigit",
                // Git's: a commit's id or its start, as an agent names one.
                @"DssHarness.Core\Agents\Runtime\AgentCommit.cs|IdProblem: <= 'f'",
                // A letter JSON writes by its number, \uXXXX, as a model wrote it.
                @"DssHarness.Core\Agents\StoredStream.cs|NumbersRead: NumberStyles.AllowHexSpecifier",
                // Git's commit id or its start in an arm's text, either case, counted by AgentCommit's bounds.
                @"DssHarness.Core\Anchors\AnchorArmsService.cs|CommitText: [0-9a-fA-F]{{",
                // C's numeric escapes - \x, \u, \U - which read as a separator before an anchor's id.
                @"DssHarness.Core\Anchors\AnchorIdScanner.cs|FollowsEscape: Uri.IsHexDigit",
                // MSBuild's %XX escapes.
                @"DssHarness.Core\Build\MSBuildArguments.cs|Unescaped: NumberStyles.HexNumber",
                @"DssHarness.Core\Build\MSBuildArguments.cs|Unescaped: char.IsAsciiHexDigit",
                @"DssHarness.Core\Build\MSBuildArguments.cs|Unescaped: char.IsAsciiHexDigit",
                // A 64 that is no digest's length: how many random digits a witness's key is, in no file.
                @"DssHarness.Core\Build\MSBuildWitness.cs|_key: 64",
                // The class id of COFF's objects of many sections, as Microsoft writes it.
                @"DssHarness.Core\Build\ObjectSymbols.cs|Large: ""D1BAA1C7-BAEE-4ba9-AF20-FAF66AA4DCB8""",
                // A 64 that is no digest's length: how many blocks a text holds decoded.
                @"DssHarness.Core\Codebase\CodeText.cs|HeldBlocks: = 64",
                // A number a source writes in base 16 (0x1F), read whole as a deleted site's literal.
                @"DssHarness.Core\Codebase\CodebaseGraphQueries.cs|ReadsAsANumber: char.IsAsciiHexDigit",
                // A 64 that is no digest's length: a flag's bit.
                @"DssHarness.Core\Codebase\GraphFileAnswers.cs|EnumMemberDeclaration: = 64",
                // The ids a portable PDB names SHA-1 and SHA-256 by, as its format writes them.
                @"DssHarness.Core\Codebase\Languages\CSharpLent.cs|Sha1: ""ff1816ec-aa5e-4d10-87f7-6f4963833460""",
                @"DssHarness.Core\Codebase\Languages\CSharpLent.cs|Sha256: ""8829d00f-11b8-4213-878b-770e8597ac16""",
                // A 64 that is no digest's length: a flag's bit.
                @"DssHarness.Core\Codebase\Languages\CSharpLibraries.cs|EnumMemberDeclaration: = 64",
                // MSBuild's %XX escapes.
                @"DssHarness.Core\Codebase\Languages\MsbuildItems.cs|Escaped: ""%[0-9A-Fa-f]{2}""",
                @"DssHarness.Core\Codebase\Languages\MsbuildItems.cs|Unescaped: NumberStyles.AllowHexSpecifier",
                // A language's escapes in a literal - \x, \u, CSS's, an entity's - as the lexer reads them.
                @"DssHarness.Core\Codebase\Lexing\ScanLiteral.cs|Braced: char.IsAsciiHexDigit",
                @"DssHarness.Core\Codebase\Lexing\ScanLiteral.cs|CssEscape: char.IsAsciiHexDigit",
                @"DssHarness.Core\Codebase\Lexing\ScanLiteral.cs|CssEscape: char.IsAsciiHexDigit",
                @"DssHarness.Core\Codebase\Lexing\ScanLiteral.cs|CssEscaped: char.IsAsciiHexDigit",
                @"DssHarness.Core\Codebase\Lexing\ScanLiteral.cs|CssEscaped: char.IsAsciiHexDigit",
                @"DssHarness.Core\Codebase\Lexing\ScanLiteral.cs|Escape: char.IsAsciiHexDigit",
                @"DssHarness.Core\Codebase\Lexing\ScanLiteral.cs|Escape: char.IsAsciiHexDigit",
                @"DssHarness.Core\Codebase\Lexing\ScanLiteral.cs|Hex: char.IsAsciiHexDigit",
                @"DssHarness.Core\Codebase\Lexing\ScanLiteral.cs|Number: char.IsAsciiHexDigit",
                @"DssHarness.Core\Codebase\Lexing\ScanLiteral.cs|Reference: char.IsAsciiHexDigit",
                // A character name's code digits after its computed prefix, as CPython reads them.
                @"DssHarness.Core\Codebase\Lexing\UnicodeNames.cs|Digits: <= 'F'",
                @"DssHarness.Core\Codebase\Lexing\UnicodeNames.cs|Digits: <= 'f'",
                // A Python escape's digits - \x, \u, \U - in a pytest setting, as Python reads them.
                @"DssHarness.Core\Codebase\Pytest\PytestConfiguration.cs|Hex: NumberStyles.AllowHexSpecifier",
                // A line's character references and percent-escapes.
                @"DssHarness.Core\Execution\ILineMask.cs|Finished: char.IsAsciiHexDigit",
                @"DssHarness.Core\Execution\ILineMask.cs|HexDigits: ""0123456789ABCDEFabcdef""",
                @"DssHarness.Core\Execution\ILineMask.cs|Reference: char.IsAsciiHexDigit",
                // A 64 that is no digest's length: inotify's flag bit.
                @"DssHarness.Core\Execution\InotifyEvents.cs|MovedFrom: = 0x0000_0040",
                // A run id's random suffix, in the one pattern of a run id's text (RunId.Pattern).
                @"DssHarness.Core\Execution\RunId.cs|Pattern: [0-9a-f]{{",
                // A stamp's or a system's \uXXXX escapes, as the aside's name spells them.
                @"DssHarness.Core\FileSystem\RemovalAside.cs|Unspelt: NumberStyles.AllowHexSpecifier",
                // Git's: a loose object's path, the folder of its name's first two digits and the rest of its name.
                @"DssHarness.Core\FileSystem\TreeMirror.Back.cs|Carried: char.IsAsciiHexDigit",
                @"DssHarness.Core\FileSystem\TreeMirror.Back.cs|Carried: char.IsAsciiHexDigit",
                // Git LFS's: an object's oid in its path, as git-lfs lays its objects out.
                @"DssHarness.Core\FileSystem\TreeMirror.Back.cs|Hex: char.IsAsciiHexDigit",
                // A 64 that is no digest's length: where in macOS's struct stat its change time stands.
                @"DssHarness.Core\FileSystem\UnixFiles.cs|MacStanding: 64",
                // A 64 that is no digest's length: Windows' flag bits.
                @"DssHarness.Core\FileSystem\WindowsHeld.cs|CaseInsensitive: = 0x40",
                @"DssHarness.Core\FileSystem\WindowsHeld.cs|NonDirectoryFile: = 0x40",
                // A 64 that is no digest's length: a right of Windows', FILE_DELETE_CHILD.
                @"DssHarness.Core\FileSystem\WindowsHolds.cs|DeleteChild: = 0x00000040",
                // Git's: the empty tree's SHA-256 name, as git names it.
                @"DssHarness.Core\Git\GitClient.Reading.cs|EmptyTrees: ""6ef19b41225c5369f1c104d45d8d85efa9b057b53b14b4b9b939dd74decc5321""",
                // Git's: the start of an object's id, as a caller asks for the objects whose id begins with it.
                @"DssHarness.Core\Git\GitClient.Reading.cs|ListCommitsStartingAsync: char.IsAsciiHexDigitLower",
                // Git's: a whole object name, SHA-256's 64 digits or SHA-1's 40 (GitObjectId.IsWhole), its lengths' one owner.
                @"DssHarness.Core\Git\GitHistory.cs|IsWhole: <= 'f'",
                @"DssHarness.Core\Git\GitHistory.cs|Sha256Length: = 64",
                // Git's wildmatch class of hexadecimal digits.
                @"DssHarness.Core\Git\GitWildmatch.cs|Named: char.IsAsciiHexDigit",
                // A host run journal's %XX escapes, as it writes a part.
                @"DssHarness.Core\Hosts\HostRunJournal.cs|Unescaped: NumberStyles.AllowHexSpecifier",
                // .NET's own default depth of JSON, within which its own node is taken.
                @"DssHarness.Core\Json\JsonDepth.Nodes.cs|Shallow: = 64",
                // A JSON path's \uXXXX escapes.
                @"DssHarness.Core\Json\JsonPathParser.cs|ReadHex: NumberStyles.AllowHexSpecifier",
                // A long hexadecimal name in a test's failure text, any that differs from run to run, taken as one mark.
                @"DssHarness.Core\Orchestration\Flow\OlderReds.cs|Word: char.IsAsciiHexDigit",
                // A GUID's digits in a record's mark.
                @"DssHarness.Core\Orchestration\JournaledRecord.cs|MarkProblem: char.IsAsciiHexDigitLower",
                // A quoted text's \uXXXX escapes, as the one printer of a text writes them.
                @"DssHarness.Core\Output\ReportText.cs|Unquoted: NumberStyles.AllowHexSpecifier",
                // macOS' own flag of a spawn that replaces the process asking for it: a bit, no count.
                @"DssHarness.Core\Processes\Containment.cs|InPlace: = 0x0040",
                // Git's URL percent-escapes, as its url_decode reads them.
                @"DssHarness.Core\Processes\HostedOperands.cs|GitDecoded: <= 'F'",
                @"DssHarness.Core\Processes\HostedOperands.cs|GitDecoded: <= 'f'",
                // A 64 that is no digest's length: the size of macOS's struct proc_bsdshortinfo.
                @"DssHarness.Core\Processes\ProcessGoing.cs|MacShortSize: = 64",
                // A 64 that is no digest's length: a flag's bit.
                @"DssHarness.Core\Repository\GlobPlaces.cs|EnumMemberDeclaration: = 64",
                // A stack's addresses and bytes as a debugger or a sanitizer prints them.
                @"DssHarness.Core\Results\StackForms.cs|BuildId: @""^(?<rest>.*?) \(BuildId: [0-9a-f]+\)$""",
                @"DssHarness.Core\Results\StackForms.cs|Bytes: @""^(?: +[0-9a-f]{2}(?: {1,2}[0-9a-f]{2})*|<memory cannot be printed>)$""",
                @"DssHarness.Core\Results\StackForms.cs|Frame: @""^\s+#\d+ (?:0x[0-9a-f]+(?: in)? )?(?<rest>.+)$""",
                @"DssHarness.Core\Results\StackForms.cs|Frame: @""^\s+\d+: (?:0x[0-9a-f]+ - )?(?<symbol>.+)$""",
                @"DssHarness.Core\Results\StackForms.cs|GdbFrame: @""^#\d+ +(?:0x[0-9a-f]+ in )?(?<symbol>\S.*?) \((?<arguments>.*)\)(?: at (?<file>\S.*):(?<line>\d+)| from (?<module>\S+))?$""",
                @"DssHarness.Core\Results\StackForms.cs|LldbFrame: @""^\s+(?:\* )?frame #\d+: 0x[0-9a-f]+ (?<module>[^`\s]+)`(?<symbol>.+?)(?: at [^:\s]+:(?<line>\d+)(?::(?<col>\d+))?)?$""",
                @"DssHarness.Core\Results\StackForms.cs|Module: @""^(?<rest>.*?) ?\((?<module>[^()]+)\+0x[0-9a-f]+\)$""",
                @"DssHarness.Core\Results\StackForms.cs|Note: @""^(?:0x[0-9a-f]+|<unknown>|\(.+\+0x[0-9a-f]+\)|.+?:\d+(?::\d+)?): note: .+$""",
                @"DssHarness.Core\Results\StackForms.cs|Place: @""^\t(?<file>.+):(?<line>\d+)(?: \+0x[0-9a-f]+)?$""",
                @"DssHarness.Core\Results\StackForms.cs|Registers: @""^(?:\s*\w+ = 0x[0-9a-f]+)+\s*$""",
                @"DssHarness.Core\Results\StackForms.cs|Sentence: @""^(?:(?:READ|WRITE) of size \d+ at |(?:Address )?0x[0-9a-f]+ is """,
                @"DssHarness.Core\Results\StackForms.cs|Sentence: @""|(?:Direct|Indirect) leak of |The \d+ top leak\(s\):$|Objects leaked above:$|0x[0-9a-f]+ \(\d+ bytes\)$|Omitting \d+ more leak\(s\)\.$""",
                @"DssHarness.Core\Results\StackForms.cs|Sentence: @""|Shadow bytes around the buggy address:$|Shadow byte legend \(.+\):$|=>0x[0-9a-f]+: """,
                @"DssHarness.Core\Results\StackForms.cs|Stopped: @""^(?:0x[0-9a-f]+ in .+|\S+ \(.*\) at .+:\d+|\d+\t.*|warning: \d+\t.+|\((?:gdb|lldb)\) .*|(?:->| ) +\d+(?: +\t.*)?|\s+\t.*)$""",
                // Git's: a commit's pattern counted by AgentCommit's bounds.
                @"DssHarness.Core\Runners\ActionInput.Kinds.cs|FormPattern: ^[0-9a-f]{{",
                // A schema's uuid format: a GUID's digits.
                @"DssHarness.Core\Schemas\JsonSchemaSubset.cs|IsUuid: char.IsAsciiHexDigit",
                // A 64 that is no digest's length: the most shards a leg's tests run in.
                @"DssHarness.Core\Testing\Shards\ShardDealer.cs|Most: = 64",
                // A filter's numbered character references.
                @"DssHarness.Core\Testing\Shards\XunitFilter.cs|Numbered: char.IsAsciiHexDigit",
                // xUnit's: the id its runner gives a test, a SHA-256 of its own, by which a command is told to be xUnit's.
                @"DssHarness.Core\Testing\Shards\XunitShards.cs|IsId: char.IsAsciiHexDigitLower",
                @"DssHarness.Core\Testing\Shards\XunitShards.cs|IsId: value.Length == 64",
                // A URL's percent-escapes.
                @"DssHarness.Core\Web\Index\RobotsTxt.cs|Normalized: Uri.IsHexDigit",
                @"DssHarness.Core\Web\Index\RobotsTxt.cs|Normalized: Uri.IsHexDigit",
                // A 64 that is no digest's length: how many bits of an address a range's prefix holds.
                @"DssHarness.Core\Web\WebAddresses.cs|Version6: 64",
            ],
            spelt.Order(StringComparer.Ordinal).ToList());

        string[] readers =
        [
            @"DssHarness.Core\Agents\Runtime\CodebaseGraphTool.cs|Problem|SpellsPrefix",
            @"DssHarness.Core\Build\ReportDigest.cs|Of|Spells",
            @"DssHarness.Core\Build\VariantKey.cs|IsCopyKey|SpellsPrefix",
            @"DssHarness.Core\Codebase\CodebaseContextPack.cs|HexPattern|PrefixPattern",
            @"DssHarness.Core\Codebase\CodebaseGraphResults.cs|Place|PrefixPattern",
            @"DssHarness.Core\Codebase\GraphLookupsFile.cs|Handled|SpellsPrefix",
            @"DssHarness.Core\FileSystem\HeldDirectory.cs|KeyOf|InCapitals",
            @"DssHarness.Core\FileSystem\MirrorLock.cs|IsLockName|SpellsInCapitals",
            @"DssHarness.Core\FileSystem\TemporaryBeside.cs|Is|SpellsPrefix",
            @"DssHarness.Core\Orchestration\Flow\FlowInstanceId.cs|IsKey|SpellsPrefix",
            @"DssHarness.Core\Orchestration\Flow\ItemCodeReader.cs|PlaceOf|Spells",
            @"DssHarness.Core\Orchestration\Flow\ShippedCopies.cs|Parsed|Spells",
            @"DssHarness.Core\Orchestration\OrchestrationRecords.cs|IsDigest|Spells",
        ];
        string[] asked = ["Spells", "SpellsPrefix", "PrefixPattern", "InCapitals", "SpellsInCapitals"];
        var asking = Asking(roots, asked.Select(member => $"FileContentHash.{member}"));

        Assert.Equal(readers, readers.Where(asking.Contains).ToArray());

        // Git's whole object name is no digest of the tool's, and has one owner of its own that its readers ask.
        string[] gitReaders =
        [
            @"DssHarness.Core\Agents\Runtime\AgentCommit.cs|Longest|Sha256Length",
            @"DssHarness.Core\Git\GitBatchAnswers.cs|NextAsync|IsWhole",
            @"DssHarness.Core\Git\GitClient.Reading.cs|ListCommitsStartingAsync|IsWhole",
            @"DssHarness.Core\Orchestration\Flow\WorkflowRemote.cs|IsCommit|IsWhole",
            @"DssHarness.Core\Orchestration\Flow\WorkflowRemote.cs|IsCommit|Sha1Length",
            @"DssHarness.Core\Orchestration\OrchestrationRecords.cs|IsObjectId|IsWhole",
        ];

        Assert.Equal(gitReaders, gitReaders.Where(Asking(roots, ["GitObjectId.IsWhole", "GitObjectId.Sha1Length", "GitObjectId.Sha256Length"]).Contains).ToArray());

        // A commit's id or its start is counted by the bounds AgentCommit keeps of git's, wherever a pattern spells one.
        string[] commitReaders =
        [
            @"DssHarness.Core\Anchors\AnchorArmsService.cs|CommitText|Longest",
            @"DssHarness.Core\Anchors\AnchorArmsService.cs|CommitText|Shortest",
            @"DssHarness.Core\Runners\ActionInput.Kinds.cs|FormPattern|Longest",
            @"DssHarness.Core\Runners\ActionInput.Kinds.cs|FormPattern|Shortest",
        ];

        Assert.Equal(commitReaders, commitReaders.Where(Asking(roots, ["AgentCommit.Shortest", "AgentCommit.Longest"]).Contains).ToArray());
        Assert.Contains(
            Prose.Words("and its two lengths are kept there alone (`GitObjectId.Sha1Length`, `GitObjectId.Sha256Length`), which a forge's commit (`WorkflowRemoteSource.IsCommit`) and the most digits of a commit's id (`AgentCommit.Longest`) read"),
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);

        // A run id is no digest of the tool's either: its text has one pattern, its own, that each reader finding ids among
        // other words builds on.
        string[] runReaders =
        [
            @"DssHarness.Core\Anchors\AnchorArmsService.cs|CitationOf|Pattern",
            @"DssHarness.Core\Anchors\AnchorArmsService.cs|HistorySpansOf|Pattern",
        ];

        Assert.Equal(runReaders, runReaders.Where(Asking(roots, ["RunId.Pattern"]).Contains).ToArray());
        Assert.Contains(
            Prose.Words("and a run id, found by the one pattern of a run id's text (`RunId.Pattern`), which a run id is read back by too"),
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
        Assert.Contains(
            Prose.Words("whether a value is the whole name git gives an object, 40 or 64 lowercase hexadecimal digits, is told in one place too (`GitObjectId.IsWhole`)"),
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
        Assert.Contains(
            Prose.Words("whether a value is spelt as a digest is told in the same place alone (`FileContentHash.Spells`, its length `FileContentHash.Length`, its first digits `FileContentHash.SpellsPrefix`, its patterns within a text `FileContentHash.Pattern` and `FileContentHash.PrefixPattern`, and in a pattern of file names `FileContentHash.NamePattern`)"),
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
        // A digest cut to half is cut by its owner, and a sum of digests spelt by it.
        string[] halves =
        [
            @"DssHarness.Core\Codebase\CodeGraphResolvers.cs|Digest|HalfOf",
            @"DssHarness.Core\Codebase\Languages\CSharpResolver.cs|RecordName|HalfOf",
            @"DssHarness.Core\Codebase\Languages\CSharpResolver.cs|Share|HalfOf",
            @"DssHarness.Core\Codebase\Languages\CSharpResolver.cs|MachineAsync|HalfOf",
            @"DssHarness.Core\Codebase\OrderFreeSum.cs|ToString|Spelt",
            @"DssHarness.Core\Platform\MachineWideMutex.cs|NameFor|HalfOf",
        ];

        Assert.Equal(halves, halves.Where(Asking(roots, ["FileContentHash.HalfOf", "FileContentHash.Spelt"]).Contains).ToArray());
        Assert.Contains(
            Prose.Words("a digest is spelt from its bytes there alone, a sum of digests too (`FileContentHash.Spelt`, `OrderFreeSum`), and cut to half there alone for a name kept short (`FileContentHash.HalfOf`)"),
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
        Assert.Contains(
            Prose.Words("a lock's name is a digest in capitals, made and told by the owner alone (`FileContentHash.InCapitals`, `FileContentHash.SpellsInCapitals`)"),
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A graph node's hash is cut from its digest in one place (<c>CodeGraphIds.HashOf</c>), its length one constant
    /// (<c>CodeGraphIds.HashLength</c>): each reader that makes a hash asks the cut - a card's
    /// (<c>CodebaseGraphQueries.Card</c>), the one a node's span has now (<c>CodebaseGraphTool.Hash</c>), the one an edit's
    /// written lines are kept by (<c>GraphWrittenLines.Of</c>) and the one they are told by where they are found
    /// (<c>CodebaseWorkingSet.WrittenAt</c>) - the reader of an edit's written lines reads the length
    /// (<c>GraphWrittenLines.Problem</c>), and no source outside <c>CodeGraphIds</c> cuts a node's digest - one
    /// <c>CodeGraphIds.Digest</c> gives, or a node's <c>Digest</c> - by a range or a substring; and the graph tool compares a
    /// node's hash in one place alone (<c>CodebaseGraphTool.Same</c>), whatever compares it - an edit's hash with its card's
    /// or a part's, a body's served hash with its card's. So the length can never change in one reader and not in another,
    /// nor a hash be compared one way here and another there. Read from every source of the tool as the compiler's parser
    /// reads it.
    /// </summary>
    [Fact]
    public void TheHashOfAGraphNode_IsCutByItsOneOwner_AndEachReaderAsksIt()
    {
        var roots = SourcesUnderSrc()
            .Select(source => (source.Relative, Root: CSharpSyntaxTree.ParseText(string.Join('\n', source.Lines)).GetRoot(TestContext.Current.CancellationToken)))
            .ToList();

        string[] readers =
        [
            @"DssHarness.Core\Agents\Runtime\CodebaseGraphTool.cs|Hash|HashOf",
            @"DssHarness.Core\Agents\Runtime\CodebaseGraphTool.cs|Of|HashOf",
            @"DssHarness.Core\Agents\Runtime\CodebaseGraphTool.cs|Problem|HashLength",
            @"DssHarness.Core\Codebase\CodebaseGraphQueries.cs|Card|HashOf",
            @"DssHarness.Core\Codebase\CodebaseWorkingSet.cs|WrittenAt|HashOf",
        ];

        Assert.Equal(readers, readers.Where(Asking(roots, ["CodeGraphIds.HashOf", "CodeGraphIds.HashLength"]).Contains).ToArray());
        Assert.Contains(
            Prose.Words("cut in one place, `CodeGraphIds.HashOf`, which a card's, a span's now and an edit's written lines' hash each ask, and no other source cuts a node's digest; the graph tool compares one in one place, `CodebaseGraphTool.Same`)"),
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);

        var cut = roots
            .SelectMany(source => source.Root.DescendantNodes()
                .Where(node => (node is ElementAccessExpressionSyntax { ArgumentList.Arguments: [{ Expression: RangeExpressionSyntax }] } ranged && IsANodesDigest(ranged.Expression)
                        || node is InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Substring" or "AsSpan" or "Remove" } called } && IsANodesDigest(called.Expression))
                    && node.Ancestors().OfType<ClassDeclarationSyntax>().All(type => type.Identifier.ValueText != "CodeGraphIds"))
                .Select(node => $"{source.Relative}|{MemberOf(node)}: {node}"))
            .ToList();

        Assert.Empty(cut);

        var compared = roots
            .Where(source => string.Equals(source.Relative, @"DssHarness.Core\Agents\Runtime\CodebaseGraphTool.cs", StringComparison.Ordinal))
            .SelectMany(source => source.Root.DescendantNodes()
                .Where(node => (node is InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Equals" } equals } call
                            && (IsANodesHash(equals.Expression) || call.ArgumentList.Arguments.Any(argument => IsANodesHash(argument.Expression)))
                        || node is BinaryExpressionSyntax { RawKind: (int)SyntaxKind.EqualsExpression or (int)SyntaxKind.NotEqualsExpression } binary && (IsANodesHash(binary.Left) || IsANodesHash(binary.Right)))
                    && !string.Equals(MemberOf(node), "Same", StringComparison.Ordinal))
                .Select(node => $"{source.Relative}|{MemberOf(node)}: {node}"))
            .ToList();

        Assert.Empty(compared);
    }

    /// <summary>Whether <paramref name="expression"/>, its brackets taken off, is a node's or a card's hash: its <c>Hash</c>.</summary>
    /// <param name="expression">The expression.</param>
    private static bool IsANodesHash(ExpressionSyntax expression)
        => Unbracketed(expression) is MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Hash" };

    /// <summary>
    /// Whether <paramref name="expression"/>, its brackets taken off, is a graph node's digest: what <c>CodeGraphIds.Digest</c>
    /// gives, however its namespace is spelt before it, or a node's <c>Digest</c>.
    /// </summary>
    /// <param name="expression">The expression.</param>
    private static bool IsANodesDigest(ExpressionSyntax expression)
        => Unbracketed(expression) switch
        {
            InvocationExpressionSyntax call => Dotted(call.Expression) is { } called
                && (called == "CodeGraphIds.Digest" || called.EndsWith(".CodeGraphIds.Digest", StringComparison.Ordinal)),
            MemberAccessExpressionSyntax access => access.Name.Identifier.ValueText == "Digest",
            _ => false,
        };

    /// <summary>
    /// Each place a source asks one of <paramref name="owned"/> - a member of its one owner, by its type's name and its own,
    /// however its namespace is spelt before them - as <c>path|member|asked</c>.
    /// </summary>
    /// <param name="roots">Each source by its path relative to <c>src</c>, as the parser reads it.</param>
    /// <param name="owned">The members asked, each as <c>Type.Member</c>.</param>
    private static HashSet<string> Asking(IEnumerable<(string Relative, SyntaxNode Root)> roots, IEnumerable<string> owned)
    {
        var names = owned.ToList();

        return roots
            .SelectMany(source => source.Root.DescendantNodes()
                .OfType<MemberAccessExpressionSyntax>()
                .Where(access => Dotted(access) is { } dotted && names.Any(name => dotted == name || dotted.EndsWith("." + name, StringComparison.Ordinal)))
                .Select(access => $"{source.Relative}|{MemberOf(access)}|{access.Name.Identifier.ValueText}"))
            .ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>
    /// Whether a text a source holds says a digest's shape itself: a count of 64, the digest's alphabet whole, a class of
    /// hexadecimal digits (<see cref="HoldsAHexClass"/>) whatever follows it, the inside of one held apart from its brackets
    /// - ranges of hexadecimal digits alone, <c>0-9a-f</c> - or the sixteen hexadecimal digits alone, in either case and any
    /// order (<see cref="IsTheHexAlphabet"/>).
    /// </summary>
    /// <param name="text">The text, as its token's value reads.</param>
    private static bool SpellsADigestsShape(string text)
        => text.Contains("{64}", StringComparison.Ordinal) || text.Contains("0123456789abcdef", StringComparison.Ordinal) || HoldsAHexClass(text)
            || text.Contains('-', StringComparison.Ordinal) && IsAHexClass(text) || IsTheHexAlphabet(text);

    /// <summary>
    /// Whether <paramref name="text"/> is hexadecimal digits alone, all sixteen of them, each in either case, in any order -
    /// <c>0123456789ABCDEFabcdef</c> - as a set of the characters a digest is spelt in is written.
    /// </summary>
    /// <param name="text">The text, as its token's value reads.</param>
    private static bool IsTheHexAlphabet(string text)
        => text.All(char.IsAsciiHexDigit) && "0123456789abcdef".All(digit => text.Contains(digit, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Whether <paramref name="text"/> holds a class of hexadecimal digits: brackets around digits and the letters a to f, in
    /// either case, alone or in ranges - <c>[0-9a-f]</c>, <c>[0-9A-Fa-f]</c>, <c>[\da-f]</c> - whatever follows it. A class of
    /// digits alone is a decimal one, no digest's. Read in one pass: each class is looked into once, where it closes.
    /// </summary>
    /// <param name="text">The text, as its token's value reads.</param>
    private static bool HoldsAHexClass(string text)
    {
        var open = -1;

        for (var at = 0; at < text.Length; at++)
        {
            if (text[at] == '\\')
            {
                at++;
            }
            else if (text[at] == '[')
            {
                open = at;
            }
            else if (text[at] == ']' && open >= 0)
            {
                if (IsAHexClass(text.AsSpan(open + 1, at - open - 1)))
                {
                    return true;
                }

                open = -1;
            }
        }

        return false;
    }

    /// <summary>Whether the inside of a class, <paramref name="inner"/>, is hexadecimal digits alone: a digit and a letter a to f at least.</summary>
    /// <param name="inner">What stands between the class's brackets.</param>
    private static bool IsAHexClass(ReadOnlySpan<char> inner)
    {
        var (digit, letter) = (false, false);

        for (var at = 0; at < inner.Length; at++)
        {
            if (inner[at] == '\\' && at + 1 < inner.Length && inner[at + 1] == 'd')
            {
                (digit, at) = (true, at + 1);
            }
            else if (char.IsAsciiDigit(inner[at]))
            {
                digit = true;
            }
            else if (char.IsAsciiHexDigit(inner[at]))
            {
                letter = true;
            }
            else if (inner[at] != '-')
            {
                return false;
            }
        }

        return digit && letter;
    }

    /// <summary>
    /// Whether <paramref name="expression"/> is arithmetic over the digest's byte length (<see cref="IsTheByteLength"/>) on
    /// either side, with a number or with the byte length itself on the other: a length made of it again, as a digest's
    /// spelt length is twice it. A byte length added to another value - an offset past a digest's bytes - is no such length.
    /// </summary>
    /// <param name="expression">The binary expression.</param>
    private static bool IsTheByteLengthSpeltOver(BinaryExpressionSyntax expression)
        => expression.Kind() is SyntaxKind.AddExpression or SyntaxKind.SubtractExpression or SyntaxKind.MultiplyExpression
                or SyntaxKind.DivideExpression or SyntaxKind.ModuloExpression or SyntaxKind.LeftShiftExpression
                or SyntaxKind.RightShiftExpression or SyntaxKind.UnsignedRightShiftExpression
            && (IsTheByteLength(expression.Left) && (IsANumber(expression.Right) || IsTheByteLength(expression.Right))
                || IsTheByteLength(expression.Right) && IsANumber(expression.Left));

    /// <summary>
    /// Whether <paramref name="expression"/>, its brackets taken off, names the digest's byte length: its owner's
    /// <c>FileContentHash.ByteLength</c>, however its namespace is spelt before it, or SHA-256's own size.
    /// </summary>
    /// <param name="expression">The expression.</param>
    private static bool IsTheByteLength(ExpressionSyntax expression)
        => Dotted(Unbracketed(expression)) is { } dotted
            && (dotted is "FileContentHash.ByteLength" || dotted.EndsWith(".FileContentHash.ByteLength", StringComparison.Ordinal)
                || dotted.EndsWith("HashSizeInBytes", StringComparison.Ordinal));

    /// <summary>Whether <paramref name="expression"/>, its brackets taken off, is a number written out.</summary>
    /// <param name="expression">The expression.</param>
    private static bool IsANumber(ExpressionSyntax expression)
        => Unbracketed(expression) is LiteralExpressionSyntax { RawKind: (int)SyntaxKind.NumericLiteralExpression };

    /// <summary><paramref name="expression"/> with every pair of brackets around it taken off.</summary>
    /// <param name="expression">The expression.</param>
    private static ExpressionSyntax Unbracketed(ExpressionSyntax expression)
    {
        while (expression is ParenthesizedExpressionSyntax bracketed)
        {
            expression = bracketed.Expression;
        }

        return expression;
    }

    /// <summary>Whether <paramref name="access"/> names a test of a hexadecimal digit: <c>char.IsAsciiHexDigit</c>, its cased kin, or <c>Uri.IsHexDigit</c>.</summary>
    /// <param name="access">The member access.</param>
    private static bool IsAHexDigitTest(MemberAccessExpressionSyntax access)
        => access.Name.Identifier.ValueText is var name
            && (name.StartsWith("IsAsciiHexDigit", StringComparison.Ordinal) || string.Equals(name, "IsHexDigit", StringComparison.Ordinal));

    /// <summary>Whether <paramref name="access"/> names a number's hexadecimal form to parse: <c>NumberStyles.AllowHexSpecifier</c> or <c>NumberStyles.HexNumber</c>.</summary>
    /// <param name="access">The member access.</param>
    private static bool IsAHexParse(MemberAccessExpressionSyntax access)
        => access.Name.Identifier.ValueText is "AllowHexSpecifier" or "HexNumber";

    /// <summary>Whether <paramref name="call"/> asks whether a character lies between two others, one of them <c>'f'</c> or <c>'F'</c> (<c>char.IsBetween</c>).</summary>
    /// <param name="call">The call.</param>
    private static bool IsAHexLettersBetween(InvocationExpressionSyntax call)
        => Dotted(call.Expression) is { } called
            && (called == "IsBetween" || called.EndsWith(".IsBetween", StringComparison.Ordinal))
            && call.ArgumentList.Arguments.Any(argument => IsAHexLettersBound(argument.Expression));

    /// <summary>Whether <paramref name="expression"/> is the last letter a hexadecimal digit is, <c>'f'</c> or <c>'F'</c> - a range of hexadecimal digits' bound.</summary>
    /// <param name="expression">The expression.</param>
    private static bool IsAHexLettersBound(ExpressionSyntax expression)
        => expression is LiteralExpressionSyntax { RawKind: (int)SyntaxKind.CharacterLiteralExpression, Token.Value: 'f' or 'F' };

    /// <summary>Whether <paramref name="expression"/> compares two values: equal, unequal, less or greater.</summary>
    /// <param name="expression">The binary expression.</param>
    private static bool IsAComparison(BinaryExpressionSyntax expression)
        => expression.Kind() is SyntaxKind.EqualsExpression or SyntaxKind.NotEqualsExpression or SyntaxKind.LessThanExpression
            or SyntaxKind.LessThanOrEqualExpression or SyntaxKind.GreaterThanExpression or SyntaxKind.GreaterThanOrEqualExpression;

    /// <summary>Whether <paramref name="expression"/> orders two values: less or greater, or either or equal - what bounds a range.</summary>
    /// <param name="expression">The binary expression.</param>
    private static bool IsAnOrder(BinaryExpressionSyntax expression)
        => expression.Kind() is SyntaxKind.LessThanExpression or SyntaxKind.LessThanOrEqualExpression or SyntaxKind.GreaterThanExpression
            or SyntaxKind.GreaterThanOrEqualExpression;

    /// <summary>
    /// Whether <paramref name="expression"/>, its brackets taken off, is the number 64 written out, in any base and of any
    /// numeric type (<c>64</c>, <c>0x40</c>, <c>64L</c>, <c>64u</c>, <c>64.0</c>): its value, whatever its type.
    /// </summary>
    /// <param name="expression">The expression.</param>
    private static bool IsSixtyFour(ExpressionSyntax expression)
        => Unbracketed(expression) is LiteralExpressionSyntax { RawKind: (int)SyntaxKind.NumericLiteralExpression, Token.Value: { } value }
            && value switch
            {
                double real => real == 64,
                float real => real == 64,
                _ => Convert.ToDecimal(value, System.Globalization.CultureInfo.InvariantCulture) == 64m,
            };
}
