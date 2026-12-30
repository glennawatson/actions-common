#!/usr/bin/env -S dotnet run --file
#:property TargetFramework=net11.0
#:package Microsoft.Extensions.FileSystemGlobbing
#:include ../GitHubActions.cs

// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Globalization;
using ActionsCommon;
using Microsoft.Extensions.FileSystemGlobbing;

if (args is not [var root, var apps, var configuration, .. var optional] || optional.Length > 1)
{
    GitHubActions.Error("Expected the repository root, app globs and configuration arguments, and optionally the SonarQube temp path.");
    return Program.UsageError;
}

// The Windows CodeQL tracer can drop an empty SonarQube path and shift any argument after it.
var limit = Environment.GetEnvironmentVariable("FILE_BASED_APPS_MAX_PARALLEL") ?? "1";

if (!int.TryParse(limit, NumberStyles.None, CultureInfo.InvariantCulture, out var maxParallel) || maxParallel < 1)
{
    GitHubActions.Error("max-parallel must be a positive integer.");
    return Program.UsageError;
}

using var cancellation = new CancellationTokenSource();

Console.CancelKeyPress += (_, eventArgs) =>
{
    eventArgs.Cancel = true;
    cancellation.Cancel();
};

// SonarScanner finds its analysis folder from the directory a build starts in, and this app runs outside the
// repository. Each build writes to the same folder, so run those builds one at a time.
var sonarQubeTempPath = optional.Length == 1 ? optional[0] : string.Empty;

var sonarSwitch = Program.SonarQubeSwitch(sonarQubeTempPath);

var parallelism = sonarQubeTempPath.Length == 0 ? Math.Min(maxParallel, Environment.ProcessorCount) : 1;

var files = Program.FindApps(root, apps, cancellation.Token);

if (files.Count == 0)
{
    GitHubActions.Error($"No file-based apps match: {apps.ReplaceLineEndings(", ")}");
    return 1;
}

GitHubActions.Step($"Building {files.Count} file-based apps ({configuration}), up to {parallelism} at a time...");

List<string> failed = [];

using var log = new SemaphoreSlim(1, 1);

var started = Stopwatch.GetTimestamp();

await Parallel.ForEachAsync(
    files,
    new ParallelOptions { MaxDegreeOfParallelism = parallelism, CancellationToken = cancellation.Token },
    async (file, token) =>
    {
        var relative = GitHubActions.NormalizeFilePath(Path.GetRelativePath(root, file), root);
        var buildStarted = Stopwatch.GetTimestamp();
        var build = await Process.RunAndCaptureTextAsync(
            "dotnet",
            ["build", file, "--configuration", configuration, .. sonarSwitch],
            token).ConfigureAwait(false);
        var elapsed = Stopwatch.GetElapsedTime(buildStarted);

        // GitHub log groups cannot overlap. Flush a completed build before another takes the log.
        await log.WaitAsync(token).ConfigureAwait(false);
        try
        {
            using var group = GitHubActions.Group($"{relative} ({elapsed.TotalSeconds:F1}s)");
            await Console.Out.WriteAsync(build.StandardOutput.AsMemory(), token).ConfigureAwait(false);
            await Console.Out.WriteAsync(build.StandardError.AsMemory(), token).ConfigureAwait(false);
            if (build.ExitStatus.ExitCode != 0)
            {
                failed.Add(relative);
            }
        }
        finally
        {
            _ = log.Release();
        }
    }).ConfigureAwait(false);

foreach (var relative in failed.Order(StringComparer.Ordinal))
{
    GitHubActions.Error($"{relative} does not build", file: relative);
}

var summary = $"Built {files.Count - failed.Count} of {files.Count} file-based apps in {Stopwatch.GetElapsedTime(started).TotalSeconds:F1}s.";

await GitHubActions.AppendSummaryAsync($"### File-based apps\n\n{summary}\n", cancellation.Token).ConfigureAwait(false);

if (failed.Count == 0)
{
    GitHubActions.Success(summary);
    return 0;
}

GitHubActions.Info(summary);

return 1;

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
    /// <param name="cancellationToken">Cancels app discovery.</param>
    /// <returns>The full paths of the matching .cs files, in ordinal order.</returns>
    internal static List<string> FindApps(string root, string apps, CancellationToken cancellationToken)
    {
        Matcher matcher = new(StringComparison.Ordinal);
        foreach (var line in apps.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            cancellationToken.ThrowIfCancellationRequested();
            _ = line.StartsWith('!') ? matcher.AddExclude(line[1..]) : matcher.AddInclude(line);
        }

        List<string> files = [];
        foreach (var file in matcher.GetResultsInFullPath(root))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (file.EndsWith(".cs", StringComparison.Ordinal))
            {
                files.Add(file);
            }
        }

        files.Sort(StringComparer.Ordinal);
        return files;
    }
}
