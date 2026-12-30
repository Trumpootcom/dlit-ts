using System.Globalization;

namespace Smts.Core;

public sealed record ScriptCommand(string Name, string[] Arguments, int Line);

public static class MidiScript
{
    public static IReadOnlyList<ScriptCommand> Parse(string script)
    {
        var result = new List<ScriptCommand>();
        int start = 0, depth = 0, line = 1, startLine = 1;
        for (int i = 0; i <= script.Length; i++)
        {
            char c = i == script.Length ? '\n' : script[i];
            if (c == '(') depth++;
            if (c == ')' && --depth < 0) throw new FormatException($"Line {line}: unexpected ')'.");
            if (depth == 0 && c is '\n' or ';')
            {
                string statement = script[start..i].Trim();
                if (statement.Length > 0) result.Add(ParseCommand(statement, startLine));
                start = i + 1;
                startLine = line + (c == '\n' ? 1 : 0);
            }
            if (c == '\n') line++;
        }
        if (depth != 0) throw new FormatException($"Line {startLine}: missing ')'.");
        return result;
    }

    private static ScriptCommand ParseCommand(string statement, int line)
    {
        int opening = statement.IndexOf('(');
        if (opening <= 0 || !statement.EndsWith(')'))
            throw new FormatException($"Line {line}: expected COMMAND(arguments).");
        string name = statement[..opening].Trim().ToUpperInvariant();
        int count = name switch
        {
            "REST" or "TEMPO" or "TRANSPOSE" => 1,
            "SLICE" or "CHORD" or "REPEAT" => 2,
            _ => throw new FormatException($"Line {line}: unknown command {name}.")
        };
        string[] arguments = statement[(opening + 1)..^1]
            .Split(',', name == "REPEAT" ? 2 : int.MaxValue, StringSplitOptions.TrimEntries);
        if (arguments.Length != count || arguments.Any(string.IsNullOrWhiteSpace))
            throw new FormatException($"Line {line}: {name} needs {count} argument(s).");
        return new(name, arguments, line);
    }

    public static string Generate(double tempo, int transpose, double introBeats, int verses)
    {
        var lines = new List<string>
        {
            FormattableString.Invariant($"TEMPO({tempo})"),
            FormattableString.Invariant($"TRANSPOSE({transpose})")
        };
        if (introBeats != 0)
            lines.Add(FormattableString.Invariant($"SLICE({-Math.Abs(introBeats)},END)"));
        lines.Add(FormattableString.Invariant($"REPEAT({verses},SLICE(START,END))"));
        return string.Join(Environment.NewLine, lines);
    }

    internal static double Number(string value)
    {
        if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double number) || !double.IsFinite(number))
            throw new FormatException($"Invalid number '{value}'.");
        return number;
    }

    internal static int Integer(string value) => int.Parse(value, NumberStyles.Integer, CultureInfo.InvariantCulture);
}
