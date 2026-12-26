using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// The errors the compiler finds in one file, asked of it once, the first time one is wanted: of a place alone it compiles each body the place is in whole and keeps nothing, so a body of many names, as a web application's routes
/// are, would be compiled again for each of them.
/// </summary>
/// <param name="model">The compiler's reading of the file; asked while its binding lasts.</param>
internal sealed class CSharpFileErrors(SemanticModel model)
{
    /// <summary>Each error, in the order <see cref="CSharpCompilations.Errors"/> gives them.</summary>
    private IReadOnlyList<Diagnostic>? _errors;

    /// <summary>The furthest any error up to each of them ends.</summary>
    private int[] _ends = [];

    /// <summary>The first error that <paramref name="span"/> meets; null where there is none. A search of the errors by halves.</summary>
    /// <param name="span">A place of the file.</param>
    public Diagnostic? First(TextSpan span)
    {
        if (_errors is null)
        {
            // What it costs the compiler, which reads the file's every body.
            Work.Steps(model.SyntaxTree.Length);
            _errors = [.. CSharpCompilations.Errors(model.GetDiagnostics().Where(error => error.Location.SourceTree == model.SyntaxTree))];
            _ends = new int[_errors.Count];

            for (var each = 0; each < _ends.Length; each++)
            {
                Work.Step();
                _ends[each] = Math.Max(each == 0 ? 0 : _ends[each - 1], _errors[each].Location.SourceSpan.End);
            }
        }

        // The first that ends no sooner than the place begins is where the furthest end first comes to it; whichever begins before it ends too soon, and none after it begins sooner.
        var (at, past) = (0, _ends.Length);

        while (at < past)
        {
            Work.Step();
            var middle = at + ((past - at) / 2);
            (at, past) = _ends[middle] < span.Start ? (middle + 1, past) : (at, middle);
        }

        return at < _errors.Count && _errors[at].Location.SourceSpan.Start <= span.End ? _errors[at] : null;
    }
}
