using System.Runtime.CompilerServices;
using System.Text;

namespace DssHarness.Tests;

/// <summary>
/// Holds what a test looks at again and again - at every change of a run, at every step of a long list - saying what went
/// wrong only where something did: a text given to <see cref="Assert.True(bool?, string?)"/> is made whole before it is
/// asked, at each look that holds, and what a holder of every run says of one is as long as the run.
/// </summary>
internal static class Must
{
    /// <summary>Fails with <paramref name="said"/> where <paramref name="holds"/> is false; nothing <paramref name="said"/> names is read or made where it is true.</summary>
    /// <param name="holds">Whether what is looked at is as it must be.</param>
    /// <param name="said">What is said where it is not.</param>
    public static void Hold(bool holds, [InterpolatedStringHandlerArgument(nameof(holds))] Failing said)
    {
        if (!holds)
        {
            Assert.Fail(said.Text);
        }
    }

    /// <summary>What a failure says, made only where there is one.</summary>
    [InterpolatedStringHandler]
    internal readonly struct Failing
    {
        private readonly StringBuilder? _text;

        /// <param name="literalLength">How many characters of it are written out.</param>
        /// <param name="formattedCount">How many values it names.</param>
        /// <param name="holds">Whether what is looked at is as it must be.</param>
        /// <param name="made">Whether the text is made, and each value it names read.</param>
        public Failing(int literalLength, int formattedCount, bool holds, out bool made)
        {
            made = !holds;
            _text = holds ? null : new StringBuilder(literalLength + formattedCount);
        }

        /// <summary>The text; empty where none was made.</summary>
        public string Text => _text?.ToString() ?? string.Empty;

        /// <summary>Writes a part written out.</summary>
        public void AppendLiteral(string text) => _ = _text?.Append(text);

        /// <summary>Writes a value it names.</summary>
        public void AppendFormatted<T>(T value) => _ = _text?.Append(value?.ToString());
    }
}
