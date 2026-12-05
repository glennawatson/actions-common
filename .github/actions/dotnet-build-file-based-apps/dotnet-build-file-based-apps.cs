// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

#:package Microsoft.Extensions.FileSystemGlobbing

using System.Diagnostics;
using Microsoft.Extensions.FileSystemGlobbing;

if (args is not [var root, var apps, var configuration, .. var optional] || optional.Length > 1)
{
    Console.WriteLine("::error::Expected the repository root, app globs and configuration arguments, and optionally the SonarQube temp path.");
    return Program.UsageError;
}

// SonarScanner finds its analysis folder from the directory a build starts in, and this app runs outside the
// repository, so an analysis passes the folder to each build explicitly.
var sonarQubeTempPath = optional.Length == 1 ? optional[0] : string.Empty;

var files = Program.FindApps(root, apps);

if (files.Count == 0)
{
    Console.WriteLine($"::error::No file-based apps match: {apps.ReplaceLineEndings(", ")}");
    return 1;
}

List<string> failed = [];

foreach (var file in files)
{
    var relative = Path.GetRelativePath(root, file);
    Console.WriteLine($"::group::{relative}");
    var exitCode = Process.Run("dotnet", ["build", file, "--configuration", configuration, .. Program.SonarQubeSwitch(sonarQubeTempPath)]).ExitCode;
    Console.WriteLine("::endgroup::");
    if (exitCode != 0)
    {
        failed.Add(relative);
    }
}

foreach (var relative in failed)
{
    Console.WriteLine($"::error file={relative}::{relative} does not build");
}

Console.WriteLine($"Built {files.Count - failed.Count} of {files.Count} file-based apps.");

return failed.Count == 0 ? 0 : 1;

/// <summary>Builds every C# file-based app that matches a set of globs.</summary>
internal static partial class Program
{
    /// <summary>The exit code for missing arguments.</summary>
    internal const int UsageError = 2;

    /// <summary>Builds the MSBuild switch that points a build at a SonarScanner analysis folder.</summary>
    /// <param name="sonarQubeTempPath">The analysis folder, or empty when no analysis is running.</param>
    /// <returns>The switch, or nothing.</returns>
    internal static string[] SonarQubeSwitch(string sonarQubeTempPath) =>
        sonarQubeTempPath.Length == 0 ? [] : [$"-p:SonarQubeTempPath={sonarQubeTempPath}"];

    /// <summary>Finds the apps that match the globs.</summary>
    /// <param name="root">The repository root the globs are relative to.</param>
    /// <param name="apps">Newline-separated globs; a line starting with "!" excludes matches.</param>
    /// <returns>The full paths of the matching .cs files, in ordinal order.</returns>
    internal static List<string> FindApps(string root, string apps)
    {
        Matcher matcher = new(StringComparison.Ordinal);
        foreach (var line in apps.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            _ = line.StartsWith('!') ? matcher.AddExclude(line[1..]) : matcher.AddInclude(line);
        }

        List<string> files = [];
        foreach (var file in matcher.GetResultsInFullPath(root))
        {
            if (file.EndsWith(".cs", StringComparison.Ordinal))
            {
                files.Add(file);
            }
        }

        files.Sort(StringComparer.Ordinal);
        return files;
    }
}
