#!/usr/bin/env -S dotnet run --file
#:property TargetFramework=net11.0
#:property PublishAot=false
#:package Microsoft.Build
#:package Microsoft.Extensions.FileSystemGlobbing

// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.Build.Construction;
using Microsoft.Build.Evaluation;
using Microsoft.Build.Exceptions;
using Microsoft.Extensions.FileSystemGlobbing;
using static System.Environment;

return await Program.RunAsync().ConfigureAwait(false);

/// <summary>Classifies changes between the event's baseline and the checked-out commit.</summary>
internal static partial class Program
{
    /// <summary>The exit code for invalid action inputs.</summary>
    private const int UsageError = 2;

    /// <summary>The longest to wait for Git and project metadata.</summary>
    private const int TimeoutSeconds = 60;

    /// <summary>The folder whose files count as workflow changes.</summary>
    private const string WorkflowFolder = ".github/";

    /// <summary>The ref checked out for the workflow.</summary>
    private const string Head = "HEAD";

    /// <summary>Compares the changed files and writes the actions outputs.</summary>
    /// <returns>The process exit code.</returns>
    internal static async Task<int> RunAsync()
    {
        if (!bool.TryParse(GetEnvironmentVariable("DETECT_MACOS") ?? "false", out var detectMacOs))
        {
            Console.WriteLine("::error::detect-macos must be true or false.");
            return UsageError;
        }

        var eventName = GetEnvironmentVariable("GITHUB_EVENT_NAME") ?? string.Empty;
        var before = GetEnvironmentVariable("BEFORE") ?? string.Empty;
        Directory.SetCurrentDirectory(GetEnvironmentVariable("GITHUB_WORKSPACE")!);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(TimeoutSeconds));
        await DetectAndReportAsync(eventName, before, detectMacOs, timeout.Token).ConfigureAwait(false);
        return 0;
    }

    /// <summary>Writes the change categories for the requested comparison.</summary>
    /// <param name="eventName">The workflow event.</param>
    /// <param name="before">The commit before a push.</param>
    /// <param name="detectMacOs">Whether to classify macOS changes.</param>
    /// <param name="cancellationToken">Cancels Git and output writes.</param>
    /// <returns>The asynchronous operation.</returns>
    private static async Task DetectAndReportAsync(string eventName, string before, bool detectMacOs, CancellationToken cancellationToken)
    {
        var baseline = await BaselineAsync(eventName, before, cancellationToken).ConfigureAwait(false);
        var files = baseline is null
            ? null
            : await GitPathsAsync(["diff", "--name-only", "-z", "--no-renames", "--end-of-options", baseline, Head], cancellationToken).ConfigureAwait(false);
        var code = files is null or [] || Array.Exists(files, static file => !IsWorkflow(file));
        var workflows = files is null or [] || Array.Exists(files, IsWorkflow);
        var macOs = detectMacOs && (files is null || await AffectsMacOsAsync(files, baseline!, cancellationToken).ConfigureAwait(false));

        Console.WriteLine($"Changed files: {files?.Length ?? 0}. Code: {code}. Workflows: {workflows}. macOS: {macOs}.");
        await File.AppendAllLinesAsync(
            GetEnvironmentVariable("GITHUB_OUTPUT")!,
            [$"code={Format(code)}", $"workflows={Format(workflows)}", $"macos={Format(macOs)}"],
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Finds the commit that precedes the changes under test.</summary>
    /// <param name="eventName">The event that started the workflow.</param>
    /// <param name="before">The commit before a push.</param>
    /// <param name="cancellationToken">Cancels Git commands.</param>
    /// <returns>The baseline, or null if it cannot be determined.</returns>
    private static async Task<string?> BaselineAsync(string eventName, string before, CancellationToken cancellationToken)
    {
        // Pull requests check out a test merge commit whose first parent is the tested base.
        if (eventName == "pull_request")
        {
            return "HEAD^1";
        }

        if (eventName != "push" || before.Trim('0') is "")
        {
            return null;
        }

        var result = await Process.RunAsync("git", ["fetch", "--no-tags", "--depth=1", "origin", before], cancellationToken: cancellationToken).ConfigureAwait(false);
        return result.ExitCode == 0 ? before : null;
    }

    /// <summary>Checks the changed paths and their containing projects in both revisions.</summary>
    /// <param name="files">The changed paths.</param>
    /// <param name="baseline">The previous revision.</param>
    /// <param name="cancellationToken">Cancels Git commands and XML reads.</param>
    /// <returns>Whether macOS may be affected.</returns>
    private static async Task<bool> AffectsMacOsAsync(string[] files, string baseline, CancellationToken cancellationToken)
    {
        if (files.Length == 0)
        {
            return false;
        }

        Matcher matcher = new(StringComparison.OrdinalIgnoreCase);
        matcher.AddIncludePatterns(
            [
                "**/Directory.Build.*", "**/Directory.Packages.props", "**/Directory.Solution.*",
                "**/global.json", "**/NuGet.Config", "**/testconfig.json", "**/.editorconfig",
                "**/*.sln", "**/*.slnx", "**/*.slnf", ".github/workflows/**",
                "**/*.entitlements", "**/*.xcodeproj/**", "**/*.xcworkspace/**",
            ]);
        foreach (var platform in new[] { "macos", "maccatalyst", "osx", "darwin", "cocoa", "appkit", "metal" })
        {
            _ = matcher.AddInclude($"**/*{platform}*").AddInclude($"**/*{platform}*/**");
        }

        return matcher.Match(files).HasMatches
            || await RevisionAffectsMacOsAsync(files, Head, cancellationToken).ConfigureAwait(false)
            || await RevisionAffectsMacOsAsync(files, baseline, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Reads the MSBuild files that contain or configure the changed paths in one revision.</summary>
    /// <param name="files">The changed paths.</param>
    /// <param name="revision">The revision containing the build files.</param>
    /// <param name="cancellationToken">Cancels Git commands and XML reads.</param>
    /// <returns>Whether the files may affect a macOS target.</returns>
    private static async Task<bool> RevisionAffectsMacOsAsync(string[] files, string revision, CancellationToken cancellationToken)
    {
        var tree = await GitPathsAsync(["ls-tree", "-r", "--name-only", "-z", revision], cancellationToken).ConfigureAwait(false);
        if (tree is null)
        {
            return true;
        }

        var candidates = ContainingProjects(tree, files);
        if (candidates.Count == 0)
        {
            return false;
        }

        var snapshots = Directory.CreateTempSubdirectory();
        try
        {
            using ProjectCollection collection = new();
            foreach (var path in candidates)
            {
                var snapshot = Path.Combine(snapshots.FullName, Path.GetRandomFileName());
                if (!await CopyGitFileAsync(revision, path, snapshot, cancellationToken).ConfigureAwait(false)
                    || ProjectTargetsMacOs(snapshot, collection))
                {
                    return true;
                }
            }

            return false;
        }
        finally
        {
            snapshots.Delete(true);
        }
    }

    /// <summary>Finds project and build files in the changed paths' ancestor directories.</summary>
    /// <param name="tree">Paths present in the revision.</param>
    /// <param name="files">The changed paths.</param>
    /// <returns>The project files to inspect.</returns>
    private static HashSet<string> ContainingProjects(string[] tree, string[] files)
    {
        Dictionary<string, List<string>> projects = [with(StringComparer.Ordinal)];
        foreach (var path in tree)
        {
            if (!IsProjectMetadata(path))
            {
                continue;
            }

            var directory = Parent(path) ?? string.Empty;
            ref var projectFiles = ref CollectionsMarshal.GetValueRefOrAddDefault(projects, directory, out _);
            (projectFiles ??= []).Add(path);
        }

        HashSet<string> candidates = [with(StringComparer.Ordinal)];
        foreach (var file in files)
        {
            for (var directory = Parent(file); directory is not null; directory = Parent(directory))
            {
                if (projects.TryGetValue(directory, out var projectFiles))
                {
                    candidates.UnionWith(projectFiles);
                }
            }
        }

        return candidates;
    }

    /// <summary>Copies the original project bytes from Git for MSBuild to open.</summary>
    /// <param name="revision">The source revision.</param>
    /// <param name="path">The project or build file relative to the repository.</param>
    /// <param name="snapshot">The private temporary file.</param>
    /// <param name="cancellationToken">Cancels the Git command and file copy.</param>
    /// <returns>Whether Git could read the file.</returns>
    /// <exception cref="InvalidOperationException">Git could not be started.</exception>
    private static async Task<bool> CopyGitFileAsync(string revision, string path, string snapshot, CancellationToken cancellationToken)
    {
        ProcessStartInfo start = new("git") { RedirectStandardOutput = true, UseShellExecute = false };
        start.ArgumentList.Add("cat-file");
        start.ArgumentList.Add("blob");
        start.ArgumentList.Add($"{revision}:{path}");
        using var git = Process.Start(start) ?? throw new InvalidOperationException("Could not start Git.");
        try
        {
            await using FileStream output = new(snapshot, FileMode.CreateNew, FileAccess.Write, FileShare.None, bufferSize: 1, useAsync: true);
            await git.StandardOutput.BaseStream.CopyToAsync(output, cancellationToken).ConfigureAwait(false);
            return await git.WaitForExitStatusAsync(cancellationToken).ConfigureAwait(false) is { ExitCode: 0, Signal: null };
        }
        finally
        {
            if (!git.HasExited)
            {
                git.Kill(true);
            }
        }
    }

    /// <summary>Reads platform declarations through the MSBuild project model.</summary>
    /// <param name="snapshot">The project file snapshot.</param>
    /// <param name="collection">The scoped MSBuild project collection.</param>
    /// <returns>Whether the file targets macOS or could not be read.</returns>
    private static bool ProjectTargetsMacOs(string snapshot, ProjectCollection collection)
    {
        try
        {
            foreach (var property in ProjectRootElement.Open(snapshot, collection).Properties)
            {
                if (DeclaresMacOs(property))
                {
                    return true;
                }
            }

            return false;
        }
        catch (InvalidProjectFileException)
        {
            return true;
        }
    }

    /// <summary>Checks an MSBuild framework, platform or runtime identifier property.</summary>
    /// <param name="property">The property declaration.</param>
    /// <returns>Whether the declaration targets macOS.</returns>
    private static bool DeclaresMacOs(ProjectPropertyElement property) => property.Name switch
    {
        "TargetFramework" or "TargetFrameworks" or "TargetPlatformIdentifier" or "RuntimeIdentifier" or "RuntimeIdentifiers" =>
            Array.Exists(property.Value.Split(';', StringSplitOptions.TrimEntries), static value =>
                value.Contains("-macos", StringComparison.OrdinalIgnoreCase)
                || value.Contains("-maccatalyst", StringComparison.OrdinalIgnoreCase)
                || value.Equals("macos", StringComparison.OrdinalIgnoreCase)
                || value.StartsWith("maccatalyst", StringComparison.OrdinalIgnoreCase)
                || value.StartsWith("osx", StringComparison.OrdinalIgnoreCase)),
        _ => false,
    };

    /// <summary>Lists Git paths without interpreting escapes or whitespace in file names.</summary>
    /// <param name="arguments">The Git arguments for a null-delimited listing.</param>
    /// <param name="cancellationToken">Cancels Git.</param>
    /// <returns>The paths, or null if Git fails.</returns>
    private static async Task<string[]?> GitPathsAsync(string[] arguments, CancellationToken cancellationToken) =>
        await Process.RunAndCaptureTextAsync("git", arguments, cancellationToken).ConfigureAwait(false) switch
        {
            { ExitStatus.ExitCode: 0, StandardOutput: var output } => output.Split('\0', StringSplitOptions.RemoveEmptyEntries),
            _ => null,
        };

    /// <summary>Checks whether a path is a project or an automatically imported build file.</summary>
    /// <param name="path">The Git path.</param>
    /// <returns>Whether to inspect the file for platform declarations.</returns>
    private static bool IsProjectMetadata(string path) =>
        Path.GetExtension(path) is ".csproj" or ".fsproj" or ".vbproj"
        || Path.GetFileName(path) is "Directory.Build.props" or "Directory.Build.targets";

    /// <summary>Gets the parent of a Git path using Git's separator.</summary>
    /// <param name="path">The Git path, or an empty string for the repository root.</param>
    /// <returns>The parent path, or null for the root.</returns>
    private static string? Parent(string path)
    {
        if (path.Length == 0)
        {
            return null;
        }

        var separator = path.LastIndexOf('/');
        return separator >= 0 ? path[..separator] : string.Empty;
    }

    /// <summary>Checks whether a path is under the workflow folder.</summary>
    /// <param name="path">The Git path.</param>
    /// <returns>Whether the path is in the workflow folder.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsWorkflow(string path) => path.StartsWith(WorkflowFolder, StringComparison.Ordinal);

    /// <summary>Formats a boolean for a GitHub Actions output.</summary>
    /// <param name="value">The boolean value.</param>
    /// <returns>The lowercase value.</returns>
    private static string Format(bool value) => value ? "true" : "false";
}
