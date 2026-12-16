using System.Linq.Expressions;
using System.Text.RegularExpressions;
using Epic.Reviews.Live;

namespace Epic.Modules.Reviews.Live;

/// <summary>Execute only a closed grammar of pure Boolean expressions. No project loads, shell or repository callbacks.</summary>
internal static partial class PredicateCheck
{
    /// <summary>Unsupported syntax yields static evidence only. Both inputs must call exactly the same method.</summary>
    internal static BehaviorCheck? Measure(SourceTree source, Observation flag, int line)
    {
        BehaviorClaim rule = flag.Claim!;
        string[] lines = source.Files[flag.File].ReplaceLineEndings("\n").Split('\n');
        if (line < 1 || line > lines.Length || lines[line - 1].Length > 512 || !flag.File.EndsWith(".cs", StringComparison.Ordinal))
        {
            return null;
        }

        Match method = Method().Match(lines[line - 1]);
        if (!method.Success)
        {
            return null;
        }

        string[] names = method.Groups[2].Value.Split(',').Select(s => s.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries)[1]).ToArray();
        if (names.Distinct().Count() != names.Length || names.Any(n => n is "true" or "false"))
        {
            return null;
        }

        bool? Run(string call)
        {
            Match probe = Call().Match(call);
            if (!probe.Success || probe.Groups[1].Value != method.Groups[1].Value)
            {
                return null;
            }

            bool[] args = probe.Groups[2].Value.Split(',').Select(bool.Parse).ToArray();
            if (args.Length != names.Length)
            {
                return null;
            }

            Expression? Value(string word)
            {
                bool inverse = word.StartsWith('!', StringComparison.Ordinal);
                string atom = inverse ? word[1..].Trim() : word;
                int index = Array.IndexOf(names, atom);
                if (index < 0 && atom is not ("true" or "false"))
                {
                    return null;
                }

                bool value = index < 0 ? atom == "true" : args[index];
                return Expression.Constant(inverse ? !value : value);
            }

            Expression? result = null;
            foreach (string group in method.Groups[3].Value.Split("||"))
            {
                Expression? term = null;
                foreach (string atom in group.Split("&&"))
                {
                    Expression? value = Value(atom.Trim());
                    if (value == null)
                    {
                        return null;
                    }

                    term = term == null ? value : Expression.AndAlso(term, value);
                }

                result = result == null ? term : Expression.OrElse(result, term!);
            }

            return Expression.Lambda<Func<bool>>(result!).Compile(preferInterpretation: true)();
        }

        return Run(rule.Trigger) is bool actual && Run(rule.ControlCase) is bool control
            ? new(rule.Trigger, actual ? "true" : "false", rule.ControlCase, control ? "true" : "false") : null;
    }

    [GeneratedRegex(@"^\s*(?:(?:public|private|internal|static|protected) +)*bool +([a-zA-Z_]\w*)\s*\(\s*(bool +[a-zA-Z_]\w*(?:\s*,\s*bool +[a-zA-Z_]\w*)*)\s*\)\s*=>\s*([^;]+);\s*$", RegexOptions.NonBacktracking)]
    private static partial Regex Method();

    [GeneratedRegex(@"^([a-zA-Z_]\w*)\(\s*((?:true|false)(?:\s*,\s*(?:true|false))*)\s*\)$", RegexOptions.NonBacktracking)]
    private static partial Regex Call();
}
