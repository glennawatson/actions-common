#!/usr/bin/env -S dotnet run --file
#:property TargetFramework=net11.0
#:property PublishAot=false
#:include ../GitHubActions.cs

// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using ActionsCommon;

return await Program.RunAsync(args).ConfigureAwait(false);

/// <summary>Installs an .rpm, verifies its files, expected paths and a smoke command, then removes it.</summary>
internal static partial class Program
{
    /// <summary>The exit code for missing arguments.</summary>
    private const int UsageError = 2;

    /// <summary>The exit code for a failed check.</summary>
    private const int CheckFailed = 1;

    /// <summary>Runs the verification.</summary>
    /// <param name="args">The package path, package name, expected paths and smoke command.</param>
    /// <returns>The process exit code.</returns>
    internal static async Task<int> RunAsync(string[] args)
    {
        if (args is not [var package, var name, var expectFiles, var smokeCommand])
        {
            GitHubActions.Error("Expected the package, package name, expected paths and smoke command arguments.");
            return UsageError;
        }

        using var cancellation = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            cancellation.Cancel();
        };

        // The app runs from the runner's temp folder, so relative inputs and the smoke command use the workspace.
        var workspace = Environment.GetEnvironmentVariable("GITHUB_WORKSPACE") ?? Directory.GetCurrentDirectory();
        Directory.SetCurrentDirectory(workspace);

        GitHubActions.Step($"Verifying RPM package {package} ({name})...");

        // Fedora images set tsflags=nodocs; clearing it stops rpm -V reporting missing docs.
        if (!await GitHubActions.TryRunGroupAsync("Install the package", new("dnf", ["install", "-y", "--setopt=tsflags=", Path.GetFullPath(package)]), cancellation.Token).ConfigureAwait(false))
        {
            return CheckFailed;
        }

        try
        {
            if (!await VerifyAsync(name, expectFiles, smokeCommand, cancellation.Token).ConfigureAwait(false))
            {
                return CheckFailed;
            }

            GitHubActions.Success($"Verified RPM package {name}.");
            return 0;
        }
        finally
        {
            _ = await GitHubActions.TryRunGroupAsync("Remove the package", new("dnf", ["remove", "-y", name]), CancellationToken.None).ConfigureAwait(false);
        }
    }

    /// <summary>Checks the installed files, the expected paths and the smoke command.</summary>
    /// <param name="name">The package name.</param>
    /// <param name="expectFiles">Paths that must exist, one per line.</param>
    /// <param name="smokeCommand">A bash command to run while installed, or empty.</param>
    /// <param name="cancellationToken">Cancels the checks.</param>
    /// <returns>Whether every check passed.</returns>
    private static async Task<bool> VerifyAsync(string name, string expectFiles, string smokeCommand, CancellationToken cancellationToken) =>
        await GitHubActions.TryRunGroupAsync("List the installed files", new("rpm", ["-ql", name]), cancellationToken).ConfigureAwait(false)
        && await GitHubActions.TryRunGroupAsync("Verify the installed files", new("rpm", ["-V", name]), cancellationToken).ConfigureAwait(false)
        && CheckExpectedPaths(expectFiles)
        && (smokeCommand is "" || await GitHubActions.TryRunGroupAsync("Run the smoke command", new("bash", ["-euo", "pipefail", "-c", smokeCommand]), cancellationToken).ConfigureAwait(false));

    /// <summary>Checks that every expected path exists.</summary>
    /// <param name="expectFiles">Paths that must exist, one per line.</param>
    /// <returns>Whether every path exists.</returns>
    private static bool CheckExpectedPaths(string expectFiles)
    {
        var allFound = true;
        foreach (var path in expectFiles.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (File.Exists(path) || Directory.Exists(path))
            {
                GitHubActions.Success($"Found {path}");
                continue;
            }

            GitHubActions.Error($"Expected path is missing: {path}");
            allFound = false;
        }

        return allFound;
    }
}
