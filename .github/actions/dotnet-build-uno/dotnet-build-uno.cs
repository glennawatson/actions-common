// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using static System.Environment;

return Program.Run(args);

/// <summary>Restores an UNO solution with the .NET CLI, then builds and packs it with Visual Studio's MSBuild.</summary>
internal static partial class Program
{
    /// <summary>The exit code for missing arguments.</summary>
    private const int UsageError = 2;

    /// <summary>Runs the restore or build command in the source folder.</summary>
    /// <param name="args">restore with the source folder, configuration and solution file; or build with those and the package output folder. Empty values are left out.</param>
    /// <returns>The exit code of dotnet restore or MSBuild.</returns>
    internal static int Run(string[] args)
    {
        if (args is ["restore", var restoreFolder, var restoreConfiguration, var restoreSolution])
        {
            return TryEnterWorkspaceFolder(restoreFolder)
                ? Process.Run("dotnet", ["restore", $"-p:Configuration={restoreConfiguration}", .. Option(string.Empty, restoreSolution)]).ExitCode
                : UsageError;
        }

        if (args is not ["build", var srcFolder, var configuration, var solutionFile, var packageOutput])
        {
            Console.WriteLine("::error::Expected restore with the source folder, configuration and solution file, or build with those and the package output folder.");
            return UsageError;
        }

        return TryEnterWorkspaceFolder(srcFolder)
            ? Process.Run(
                "msbuild",
                [
                    "/t:build,pack", "/nowarn:MSB4011", "/maxcpucount", "/p:NoPackageAnalysis=true", "/verbosity:minimal",
                    $"/p:Configuration={configuration}",
                    .. Option("/p:PackageOutputPath=", packageOutput),
                    .. Option(string.Empty, solutionFile),
                ]).ExitCode
            : UsageError;
    }

    /// <summary>Builds an argument, leaving it out when the value is empty.</summary>
    /// <param name="prefix">The text before the value.</param>
    /// <param name="value">The value.</param>
    /// <returns>The argument, or nothing.</returns>
    private static string[] Option(string prefix, string value) => value is "" ? [] : [prefix + value];

    /// <summary>Makes a folder inside the workspace the current directory.</summary>
    /// <param name="relative">The folder, relative to GITHUB_WORKSPACE.</param>
    /// <returns>Whether the folder is inside the workspace.</returns>
    private static bool TryEnterWorkspaceFolder(string relative)
    {
        var workspace = Path.GetFullPath(GetEnvironmentVariable("GITHUB_WORKSPACE")!);
        var folder = Path.GetFullPath(relative, workspace);
        var inside = Path.GetRelativePath(workspace, folder);
        if (inside == ".." || inside.StartsWith($"..{Path.DirectorySeparatorChar}", StringComparison.Ordinal) || Path.IsPathRooted(inside))
        {
            Console.WriteLine($"::error::The folder '{relative}' is outside the workspace.");
            return false;
        }

        Directory.SetCurrentDirectory(folder);
        return true;
    }
}
