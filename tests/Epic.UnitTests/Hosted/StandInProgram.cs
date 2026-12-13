using System.Diagnostics;
using System.Reflection;
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Runtime.InteropServices;
using System.Text;
using Epic.Mcp.Host.Hosted;

namespace Epic.UnitTests.Hosted;

/// <summary>
/// A stand-in for local Epic that a shell starts: a program with the file name of local Epic that writes down the words
/// it was started with and does nothing else. It signs in nowhere and opens no browser.
/// </summary>
/// <remarks>
/// A test hands a command line to a shell as a person types it, and reads here which words the shell handed over. The
/// stand-in is run by the .NET host, as a development build of local Epic is, so the line starts with <c>dotnet</c>.
/// Its folder is named relative to the folder of the test, which makes the line the same on every PC.
/// </remarks>
internal sealed class StandInProgram
{
    private const string WordsFile = "words.txt";
    private static readonly Lazy<byte[]> s_image = new(Emit);
    private static readonly string s_dotnetFolder = Path.GetFullPath(Path.Combine(RuntimeEnvironment.GetRuntimeDirectory(), "..", "..", ".."));
    private readonly string _folder;

    /// <summary>
    /// Puts a stand-in into a folder.
    /// </summary>
    /// <param name="root">The folder of the test, in which the shell runs.</param>
    /// <param name="folderName">The name of the folder of the stand-in inside it.</param>
    internal StandInProgram(string root, string folderName)
    {
        _folder = Directory.CreateDirectory(Path.Combine(root, folderName)).FullName;
        File.WriteAllBytes(Path.Combine(_folder, "Epic.Mcp.Host.dll"), s_image.Value);

        // The stand-in runs on the runtime that runs the tests.
        File.Copy(Path.ChangeExtension(typeof(StandInProgram).Assembly.Location, ".runtimeconfig.json"),
            Path.Combine(_folder, "Epic.Mcp.Host.runtimeconfig.json"));
        Typed = RunningProgram.Of(Path.Combine(s_dotnetFolder, "dotnet"), folderName + Path.DirectorySeparatorChar);
    }

    /// <summary>
    /// Gets the stand-in as a person types it at the start of a command line.
    /// </summary>
    internal RunningProgram Typed { get; }

    /// <summary>
    /// Gives the words that the stand-in was started with, or says that it was not started.
    /// </summary>
    internal string Words()
    {
        string file = Path.Combine(_folder, WordsFile);
        return File.Exists(file) ? string.Join(" | ", File.ReadAllLines(file)) : "(the program was not started)";
    }

    /// <summary>
    /// Runs command lines in a shell as a person who types them one after the other.
    /// </summary>
    /// <param name="shell">The shell: <c>pwsh</c>, <c>powershell</c>, <c>cmd</c> or <c>sh</c>.</param>
    /// <param name="root">The folder in which the shell runs.</param>
    /// <param name="lines">The command lines.</param>
    /// <param name="cancellationToken">Stops the shell.</param>
    /// <returns>What the shell wrote as errors, or that it wrote none.</returns>
    internal static async Task<string> TypeAsync(string shell, string root, IReadOnlyList<string> lines, CancellationToken cancellationToken)
    {
        var start = new ProcessStartInfo
        {
            WorkingDirectory = root,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        switch (shell)
        {
            case "pwsh" or "powershell":
                start.FileName = shell;
                start.ArgumentList.Add("-NoLogo");
                start.ArgumentList.Add("-NoProfile");
                start.ArgumentList.Add("-NonInteractive");
                if (shell == "pwsh")
                {
                    // PowerShell 7.5 on Windows puts the home folder in place of a leading ~ only with this feature
                    // turned on. The test turns it on, so the line is read the strictest way. A PowerShell that does
                    // not know the name of a feature ignores it.
                    string settings = Path.Combine(root, "powershell.config.json");
                    await File.WriteAllTextAsync(settings, """{"ExperimentalFeatures":["PSNativeWindowsTildeExpansion"]}""", cancellationToken);
                    start.ArgumentList.Add("-SettingsFile");
                    start.ArgumentList.Add(settings);
                }

                // The encoded form hands the text to PowerShell as it is, without a second reading by this process.
                start.ArgumentList.Add("-EncodedCommand");
                start.ArgumentList.Add(Convert.ToBase64String(Encoding.Unicode.GetBytes(string.Join('\n', lines))));
                break;
            case "cmd":
                // With /s, cmd removes the outer quotes and reads everything between them as it was typed.
                start.FileName = Environment.GetEnvironmentVariable("ComSpec") ?? "cmd.exe";
                start.Arguments = $"/d /s /c \"{string.Join(" & ", lines)}\"";
                break;
            default:
                start.FileName = "/bin/sh";
                start.ArgumentList.Add("-c");
                start.ArgumentList.Add(string.Join('\n', lines));
                break;
        }

        // The line names the .NET host by its bare name, so the shell has to find the one that runs the tests. Each
        // PowerShell works out its own module path: the one of another edition makes it load modules it cannot read.
        start.Environment["PATH"] = s_dotnetFolder + Path.PathSeparator + Environment.GetEnvironmentVariable("PATH");
        start.Environment.Remove("PSModulePath");
        using Process process = Process.Start(start)!;
        process.StandardInput.Close();
        Task<string> errors = process.StandardError.ReadToEndAsync(cancellationToken);
        Task<string> output = process.StandardOutput.ReadToEndAsync(cancellationToken);
        using var bound = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        bound.CancelAfter(TimeSpan.FromMinutes(2));
        try
        {
            await process.WaitForExitAsync(bound.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw;
        }

        await output;
        string written = (await errors).Trim();
        return written.Length == 0 ? $"{shell} wrote no error" : $"{shell} wrote: {written}";
    }

    // The whole program: File.WriteAllLines(Path.Combine(AppContext.BaseDirectory, "words.txt"), args).
    private static byte[] Emit()
    {
        var assembly = new PersistedAssemblyBuilder(new AssemblyName("Epic.Mcp.Host"), typeof(object).Assembly);
        TypeBuilder program = assembly.DefineDynamicModule("Epic.Mcp.Host").DefineType("Program", TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed);
        MethodBuilder main = program.DefineMethod("Main", MethodAttributes.Public | MethodAttributes.Static, typeof(void), [typeof(string[])]);
        ILGenerator code = main.GetILGenerator();
        code.Emit(OpCodes.Call, typeof(AppContext).GetProperty(nameof(AppContext.BaseDirectory))!.GetMethod!);
        code.Emit(OpCodes.Ldstr, WordsFile);
        code.Emit(OpCodes.Call, typeof(Path).GetMethod(nameof(Path.Combine), [typeof(string), typeof(string)])!);
        code.Emit(OpCodes.Ldarg_0);
        code.Emit(OpCodes.Call, typeof(File).GetMethod(nameof(File.WriteAllLines), [typeof(string), typeof(string[])])!);
        code.Emit(OpCodes.Ret);
        program.CreateType();
        MetadataBuilder metadata = assembly.GenerateMetadata(out BlobBuilder instructions, out BlobBuilder fieldData);
        var executable = new ManagedPEBuilder(PEHeaderBuilder.CreateExecutableHeader(), new MetadataRootBuilder(metadata), instructions, fieldData,
            entryPoint: MetadataTokens.MethodDefinitionHandle(main.MetadataToken));
        var image = new BlobBuilder();
        executable.Serialize(image);
        return image.ToArray();
    }
}
