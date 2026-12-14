using System.Buffers;
using System.Text;

namespace Epic.Mcp.Host.Hosted;

/// <summary>
/// The program that runs local Epic, written as a person types it at the start of a command line.
/// </summary>
/// <remarks>
/// The installers put the program in a folder that is not on the PATH, so its bare name does not run. Its full path runs
/// unquoted in PowerShell and cmd, and on Linux in a POSIX shell, while it holds no white space and no character that
/// one of them reads. For any other path no single form runs in all of them: a quoted path at the start of a line runs
/// in cmd and not in PowerShell, the call operator of PowerShell fails in cmd, and inside double quotes PowerShell and
/// cmd still read <c>$</c>, the backtick and <c>%</c>. Such a path is written in single quotes for PowerShell, which
/// read nothing in them but the quote. POSIX paths with a backslash or wildcard are quoted for a POSIX shell.
/// <see cref="Shell"/> identifies the required shell. A POSIX shell on Windows, such as Git Bash,
/// reads the backslashes of a Windows path and is not served.
/// </remarks>
internal sealed class RunningProgram
{
    // The file that the .NET host runs: the program itself, in the folder of the application.
    private const string AssemblyFile = "Epic.Mcp.Host.dll";

    private const string PowerShell = "PowerShell";
    private const string PosixShell = "a POSIX shell";

    // The characters that PowerShell, cmd or a POSIX shell reads in a word. Besides these, = ends the name of a program
    // in cmd, and PowerShell reads the typographic quotes as quotes.
    private static readonly SearchValues<char> s_readByAShell =
        SearchValues.Create("&|<>^%\"'`$;(){}[],@#=\u2018\u2019\u201A\u201B\u201C\u201D\u201E");

    private RunningProgram(string typed, string? shell)
    {
        Typed = typed;
        Shell = shell;
    }

    /// <summary>
    /// Gets the words that start the program.
    /// </summary>
    internal string Typed { get; }

    /// <summary>
    /// Gets the shell that the words are written for, or <see langword="null"/> when they run as typed in any terminal.
    /// </summary>
    internal string? Shell { get; }

    /// <summary>
    /// Writes the running program.
    /// </summary>
    /// <param name="processPath">
    /// The executable of the process: the program itself, or the .NET host that runs it. Without one, the .NET host is
    /// assumed, because the file it runs is part of every package.
    /// </param>
    /// <param name="baseDirectory">The folder of the application.</param>
    /// <returns>The program as a person types it.</returns>
    internal static RunningProgram Of(string? processPath, string baseDirectory)
    {
        if (string.IsNullOrEmpty(processPath) || IsDotnet(processPath))
        {
            string assembly = Path.Combine(baseDirectory, AssemblyFile);
            if (NeedsPosixQuoting(assembly))
            {
                return new($"dotnet {QuotedForPosix(assembly)}", PosixShell);
            }

            return IsPlain(assembly)
                ? new($"dotnet {assembly}", null)
                : new($"dotnet '{QuotedForPowerShell(assembly)}'", PowerShell);
        }

        if (NeedsPosixQuoting(processPath))
        {
            return new(QuotedForPosix(processPath), PosixShell);
        }

        return IsPlain(processPath) ? new(processPath, null) : new($"& '{QuotedForPowerShell(processPath)}'", PowerShell);
    }

    private static bool IsDotnet(string processPath)
    {
        string name = Path.GetFileName(processPath);
        return name.Equals("dotnet", StringComparison.OrdinalIgnoreCase) || name.Equals("dotnet.exe", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsPlain(string path) => !path.AsSpan().ContainsAny(s_readByAShell) && !path.Any(char.IsWhiteSpace);

    // A rooted POSIX path can contain characters that Windows paths use differently or reject.
    private static bool NeedsPosixQuoting(string path) => path[0] == '/' && path.AsSpan().ContainsAny("\\*?[]");

    private static string QuotedForPosix(string path) => $"'{path.Replace("'", "'\\''", StringComparison.Ordinal)}'";

    // Inside single quotes PowerShell reads only a single quote, typographic ones included, and reads two as one.
    private static string QuotedForPowerShell(string path)
    {
        var quoted = new StringBuilder(path.Length + 2);
        foreach (char character in path)
        {
            quoted.Append(character);
            if (character is '\'' or '\u2018' or '\u2019' or '\u201A' or '\u201B')
            {
                quoted.Append(character);
            }
        }

        return quoted.ToString();
    }
}
