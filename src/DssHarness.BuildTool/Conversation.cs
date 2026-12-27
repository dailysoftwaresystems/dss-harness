using System.Collections;
using System.Text.Json;
using DssHarness.Core.Codebase.ToolServers;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;
using DssHarness.Core.Results;

namespace DssHarness.BuildTool;

/// <summary>Reads each question, has it answered, and writes the answer, or why there is none.</summary>
/// <param name="answered">Writes what a question asks, as members of the object begun; or says why it is not answered.</param>
/// <param name="input">Where the questions come from.</param>
/// <param name="output">Where the answers go.</param>
internal sealed class Conversation(Func<Question, Utf8JsonWriter, string?> answered, Stream input, Stream output)
{
    /// <summary>JSON-RPC's code of an error of the one asked.</summary>
    private const int NotAnswered = -32603;

    /// <summary>The variables it was started with, which each question is answered in.</summary>
    private readonly Dictionary<string, string> _environment = Environment.GetEnvironmentVariables().Cast<DictionaryEntry>().ToDictionary(set => (string)set.Key, set => (string)set.Value!);

    /// <summary>Answers until the input ends.</summary>
    public void Run()
    {
        var reader = ToolFraming.ContentLength.Read(message => Answered(JsonDepth.ParseDocument(message).RootElement));
        var arrived = new byte[1 << 16];

        while (input.Read(arrived) is > 0 and var read)
        {
            reader.Take(arrived.AsSpan(0, read));
        }
    }

    /// <summary>Answers one message.</summary>
    private void Answered(JsonPart asked)
    {
        using var written = new MemoryStream();

        using (var answer = new Utf8JsonWriter(written, JsonDepth.Writer))
        {
            answer.WriteStartObject();
            answer.WriteString("jsonrpc", "2.0");
            answer.WriteNumber("id", asked.GetProperty("id").GetInt64());
            Answer(answer, Question.Of(asked.GetProperty("method").GetString()!, asked.GetProperty("params")));
            answer.WriteEndObject();
        }

        output.Write(ToolFraming.ContentLength.Framed(written.GetBuffer().AsSpan(0, (int)written.Length)));
        output.Flush();
    }

    /// <summary>Writes the answer, whole before any of it is, so one that failed midway is a refusal alone.</summary>
    private void Answer(Utf8JsonWriter answer, Question question)
    {
        using var result = new MemoryStream();
        string? why;

        try
        {
            Stand(question);

            using var to = new Utf8JsonWriter(result, JsonDepth.Writer);
            to.WriteStartObject();
            why = answered(question, to);
            to.WriteEndObject();
        }
        catch (Exception ex) when (!KnownCauses.OutOfMemory(ex) && ex is not UntoldPathException)
        {
            // Whatever MSBuild, the compiler, a project's logic or a member an SDK lacks raised: this question's why, the next answered on.
            why = $"{ex.GetType().Name}: {ex.Message}";
        }

        if (why is null)
        {
            answer.WritePropertyName("result");
            answer.WriteRawValue(result.GetBuffer().AsSpan(0, (int)result.Length), skipInputValidation: true);
            return;
        }

        answer.WriteStartObject("error");
        answer.WriteNumber("code", NotAnswered);
        answer.WriteString("message", why);
        answer.WriteEndObject();
    }

    /// <summary>
    /// Has the process stand as one started for <paramref name="question"/> alone: in its folder, with the variables this one
    /// was started with, whatever a task or MSBuild set of them since, and the question's own.
    /// </summary>
    private void Stand(Question question)
    {
        Directory.SetCurrentDirectory(question.From);

        foreach (DictionaryEntry set in Environment.GetEnvironmentVariables())
        {
            if (!_environment.ContainsKey((string)set.Key) && !question.Environment.ContainsKey((string)set.Key))
            {
                Environment.SetEnvironmentVariable((string)set.Key, null);
            }
        }

        foreach (var (name, value) in _environment.Concat(question.Environment))
        {
            if (Environment.GetEnvironmentVariable(name) != value)
            {
                Environment.SetEnvironmentVariable(name, value);
            }
        }
    }
}

/// <summary>What is asked of a project.</summary>
/// <param name="Method">What: of MSBuild, <c>evaluate</c>, <c>preprocess</c>, <c>build</c>, or <c>renew</c>, which lets go of all it holds; of a compiler, <c>ready</c>, which it answers once it is loaded, or <c>compile</c>.</param>
/// <param name="Project">The project file's full path.</param>
/// <param name="From">The folder a run of its own would be started from.</param>
/// <param name="Given">The global properties, each value as a command line gives it.</param>
/// <param name="Environment">The variables of this question alone.</param>
/// <param name="Properties">The properties whose values are asked.</param>
/// <param name="Items">The item types whose items are asked, of a build.</param>
/// <param name="Target">The target built, of a build.</param>
/// <param name="Into">The file a preprocessed project is written to.</param>
/// <param name="Arguments">The compiler's command line.</param>
/// <param name="Unfiled">The text of each project it is of that is no file, by the path it is known by: a file-based app's.</param>
internal sealed record Question(string Method, string Project, string From, Dictionary<string, string> Given, Dictionary<string, string> Environment, List<string> Properties, List<string> Items, string? Target, string? Into, List<string> Arguments, Dictionary<string, string> Unfiled)
{
    /// <summary>The question <paramref name="method"/> of <paramref name="asked"/>.</summary>
    public static Question Of(string method, JsonPart asked)
    {
        return new Question(method, Text("project")!, Text("from")!, Values("given", StringComparer.OrdinalIgnoreCase), Values("environment", StringComparer.Ordinal), Names("properties"), Names("items"), Text("target"), Text("into"), Names("arguments"), Values("unfiled", StringComparer.Ordinal));

        string? Text(string name) => asked.TryGetProperty(name, out var value) ? value.GetString() : null;

        List<string> Names(string name) => asked.TryGetProperty(name, out var value) ? [.. value.EnumerateArray().Select(one => one.GetString()!)] : [];

        Dictionary<string, string> Values(string name, StringComparer comparer)
        {
            var values = new Dictionary<string, string>(comparer);

            if (asked.TryGetProperty(name, out var value))
            {
                foreach (var member in value.EnumerateObject())
                {
                    values[member.Name] = member.Value.GetString()!;
                }
            }

            return values;
        }
    }
}
