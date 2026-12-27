using System.CommandLine;
using System.Text;
using DssHarness.Core.Codebase;

namespace DssHarness.Cli.Commands;

/// <summary>
/// Wires the hidden <c>DssHarness graph-read</c>: the child the codebase graph reads a language's files in, by a library the tool's own
/// process does not load. Hidden because nobody types it.
/// </summary>
internal static class GraphReadCommand
{
    /// <summary>Builds the command.</summary>
    internal static Command Create()
    {
        var command = new Command(CodeGraphReadingChildren.CommandName, "Read each file asked for on standard input by the language's own library, and answer with what it binds.")
        {
            Hidden = true,
        };

        var language = new Argument<string>("language") { Description = "The language whose files are read." };
        var given = new Argument<string[]>("given") { Description = "What the language's reader gives its child.", Arity = ArgumentArity.ZeroOrMore };

        command.Arguments.Add(language);
        command.Arguments.Add(given);

        // The streams are the protocol's, as UTF-8 whatever the console's own encoding is.
        command.SetAction(parseResult =>
        {
            using var input = new StreamReader(Console.OpenStandardInput(), Encoding.UTF8);
            using var output = Console.OpenStandardOutput();

            return CodeGraphReadingChildren.Run(parseResult.GetValue(language)!, parseResult.GetValue(given) ?? [], input, output, Console.Error);
        });

        return command;
    }
}
