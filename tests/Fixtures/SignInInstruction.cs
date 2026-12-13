using System.Text.RegularExpressions;

namespace Epic.Testing;

/// <summary>
/// Reads the instruction that a person who is not signed in to the host gets: the command to run, and where to run it.
/// </summary>
/// <remarks>
/// The process tests run the program with the .NET host from a folder of the checkout, which can have any name. Local
/// Epic prints the path of the program as it is for a terminal, and in single quotes for PowerShell when a shell reads
/// something in it. The two go together, because only PowerShell reads single quotes in that way. Which paths need the
/// quotes is the subject of the unit tests of the command line and not of this reader.
/// </remarks>
internal static partial class SignInInstruction
{
    /// <summary>
    /// Reads the instruction at the end of a report.
    /// </summary>
    /// <param name="report">The report that a sign-in is required.</param>
    /// <returns>
    /// The file that the .NET host runs, as the shell hands it over, and the words after it as they are printed. Nothing
    /// when the report ends in another way, or when the shell that it names does not read the path as it is printed.
    /// </returns>
    internal static (string Program, string Arguments)? Read(string report)
    {
        Match instruction = Instruction().Match(report);
        if (!instruction.Success)
        {
            return null;
        }

        string arguments = instruction.Groups["arguments"].Value;
        return instruction.Groups["plain"] is { Success: true } plain
            ? (plain.Value, arguments)
            : (DoubledQuote().Replace(instruction.Groups["quoted"].Value, "${quote}"), arguments);
    }

    // Any terminal gets a word without white space or quotes, and PowerShell a word in single quotes that holds single
    // quotes only in pairs. The typographic ones count as single quotes there.
    [GeneratedRegex("""
        Run[ ]this[ ]command[ ]in[ ]
        (?: a[ ]terminal[ ]on[ ]this[ ]PC,[ ]then[ ]try[ ]again:[ ]dotnet[ ](?<plain>[^\s'"‘-„]+)
          | PowerShell[ ]on[ ]this[ ]PC,[ ]then[ ]try[ ]again:[ ]dotnet[ ]'(?<quoted>(?:[^'‘-‛]|(?<quote>['‘-‛])\k<quote>)+)' )
        [ ](?<arguments>sign-in[ ].+)$
        """, RegexOptions.CultureInvariant | RegexOptions.IgnorePatternWhitespace)]
    private static partial Regex Instruction();

    [GeneratedRegex(@"(?<quote>['‘-‛])\k<quote>", RegexOptions.CultureInvariant)]
    private static partial Regex DoubledQuote();
}
