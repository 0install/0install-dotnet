// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

using System.Diagnostics;
using System.Runtime.Versioning;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using NanoByte.Common.Native;

namespace ZeroInstall;

/// <summary>
/// Helper methods for testing EXEs that launch other EXEs.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class LauncherTestUtils
{
    /// <summary>
    /// Compiles a .NET Framework console application.
    /// </summary>
    public static void Compile(SyntaxTree code, string path)
    {
        string netFxDirectory = WindowsUtils.GetNetFxDirectory(WindowsUtils.NetFx40);
        CSharpCompilation.Create(
            "Test",
            [code],
            new[] {"mscorlib.dll", "System.dll", "System.Core.dll"}.Select(x => MetadataReference.CreateFromFile(Path.Combine(netFxDirectory, x))),
            new(OutputKind.ConsoleApplication)).Emit(path).Success.Should().BeTrue();
    }

    /// <summary>
    /// Compiles a console application that prints each of its command-line arguments surrounded by brackets.
    /// </summary>
    public static void CompileEcho(string path)
        => Compile(CSharpSyntaxTree.ParseText("""class Echo { static void Main(string[] args) { foreach (string arg in args) System.Console.Write("[" + arg + "]"); } }"""), path);

    /// <summary>
    /// Runs an executable and returns its output.
    /// </summary>
    public static string Run(string path, string[] args, IReadOnlyDictionary<string, string>? environmentVariables = null)
    {
        var startInfo = new ProcessStartInfo(path, args.JoinEscapeArguments()) {RedirectStandardOutput = true, UseShellExecute = false};
        foreach (var pair in environmentVariables ?? new Dictionary<string, string>())
            startInfo.EnvironmentVariables[pair.Key] = pair.Value;

        using var process = Process.Start(startInfo)!;
        string output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        process.ExitCode.Should().Be(0);
        return output;
    }

    /// <summary>
    /// Command-line arguments that require special care when escaping.
    /// </summary>
    public static TheoryData<string[]> TrickyArguments => new()
    {
        new[] {"plain", "with space"},
        new[] {@"C:\My Folder\", "--out", "x"},
        new[] {@"C:\Folder\", "x"},
        new[] {"-m", "", "file"},
        new[] {""},
        new[] {@"a ""b\"" c", @"d\""e"}
    };
}
