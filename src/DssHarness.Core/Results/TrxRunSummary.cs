using System.Text.RegularExpressions;
using System.Xml;
using DssHarness.Core.Text;

namespace DssHarness.Core.Results;

/// <summary>
/// What a TRX says of the run it is of beside its tests: VSTest's word of whether the run failed, and each error a part of it
/// told - an adapter, a data collector, VSTest itself. The one reader of that part of the form.
/// </summary>
/// <remarks>
/// Measured of the .NET SDK 11.0.101, <c>Microsoft.NET.Test.Sdk</c> 18.13.0, xUnit's adapter 4.0.2 over xUnit 2.9.3, NUnit's
/// 6.4.0 over NUnit 5.0.0 and MSTest 4.5.3: a clean-up of a class, a collection, a set-up fixture or an assembly that threw, a
/// host that died, a session whose time ran out each leave an error there - MSTest its clean-up as a red result -, while of a
/// red test xUnit's adapter alone does, as the line <c>[xUnit.net 00:00:00.35]     Name [FAIL]</c>; an assembly that ran no
/// test where the run is asked to fail for it is a failed run of no red test.
/// </remarks>
/// <param name="Failed">Whether it says its run failed; <see langword="null"/> where it does not say how its run came out.</param>
/// <param name="Red">How many of its results are red.</param>
/// <param name="Errors">Each error it names that is not a red test's own line, in its order.</param>
internal sealed record TrxRunSummary(bool? Failed, int Red, IReadOnlyList<string> Errors)
{
    /// <summary>Reads the TRX <paramref name="stream"/> holds, one element of it held at a time.</summary>
    /// <param name="stream">The report.</param>
    /// <exception cref="XmlException">It is no whole document.</exception>
    public static TrxRunSummary Read(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);

        using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit });
        var red = new HashSet<string>(StringComparer.Ordinal);
        var said = new List<string>();
        var (count, error) = (0, false);
        bool? failed = null;

        while (reader.Read())
        {
            Work.Step();

            if (reader.NodeType != XmlNodeType.Element)
            {
                continue;
            }

            switch (reader.LocalName)
            {
                case "UnitTestResult" when ResultFiles.TrxFailedAs(reader.GetAttribute("outcome")) is not null:
                    count++;
                    red.Add(reader.GetAttribute("testName") ?? string.Empty);
                    break;

                case "ResultSummary":
                    failed = reader.GetAttribute("outcome") switch { null or "" => null, "Completed" or "Passed" => false, _ => true };
                    break;

                case "RunInfo":
                    error = reader.GetAttribute("outcome") is not ("Warning" or "Passed" or "Completed");
                    break;

                case "Text" when error:
                    said.Add(reader.ReadElementContentAsString().Trim());
                    error = false;
                    break;
            }
        }

        return new TrxRunSummary(failed, count, [.. said.Where(text => RedLine.Match(text) is not { Success: true } line || !red.Contains(line.Groups["name"].Value))]);
    }

    /// <summary>The line xUnit's adapter tells of a red test, as an error of the run.</summary>
    private static readonly Regex RedLine = LinearRegex.Compile(@"\A\[xUnit\.net [0-9:.]+\] +(?<name>.+) \[FAIL\]\z", RegexOptions.Singleline);
}
