#!/usr/bin/env -S dotnet run --file
#:property TargetFramework=net11.0
#:property PublishAot=false

// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;

return await Program.RunAsync(args).ConfigureAwait(false);

/// <summary>Extracts and installs an .msi with msiexec, checks expected paths and a smoke command, then uninstalls it.</summary>
internal static partial class Program
{
    /// <summary>The exit code for missing arguments.</summary>
    private const int UsageError = 2;

    /// <summary>The exit code for a failed check.</summary>
    private const int CheckFailed = 1;

    /// <summary>The Windows Installer tool.</summary>
    private const string MsiExec = "msiexec";

    /// <summary>How many lines of each msiexec log to show after a failure.</summary>
    private const int LogTailLines = 80;

    /// <summary>Runs the verification.</summary>
    /// <param name="args">The package path, expected paths and smoke command.</param>
    /// <returns>The process exit code.</returns>
    internal static async Task<int> RunAsync(string[] args)
    {
        if (args is not [var package, var expectFiles, var smokeCommand])
        {
            Console.WriteLine("::error::Expected the package, expected paths and smoke command arguments.");
            return UsageError;
        }

        if (!OperatingSystem.IsWindows())
        {
            Console.WriteLine("::error::MSI verification runs on Windows only.");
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
        var msi = Path.GetFullPath(package);
        var temp = Environment.GetEnvironmentVariable("RUNNER_TEMP") ?? Path.GetTempPath();
        var logs = new[] { Path.Combine(temp, "msi-verify-admin.log"), Path.Combine(temp, "msi-verify-install.log"), Path.Combine(temp, "msi-verify-uninstall.log") };

        var passed = await VerifyAsync(msi, temp, logs, expectFiles, smokeCommand, cancellation.Token).ConfigureAwait(false);
        if (!passed)
        {
            await ShowLogsAsync(logs, CancellationToken.None).ConfigureAwait(false);
        }

        return passed ? 0 : CheckFailed;
    }

    /// <summary>Extracts and installs the package, runs the checks, then uninstalls it.</summary>
    /// <param name="msi">The package path.</param>
    /// <param name="temp">The runner's temp folder.</param>
    /// <param name="logs">The admin, install and uninstall log paths.</param>
    /// <param name="expectFiles">Paths that must exist, one per line.</param>
    /// <param name="smokeCommand">A PowerShell command to run while installed, or empty.</param>
    /// <param name="cancellationToken">Cancels the commands.</param>
    /// <returns>Whether every step passed.</returns>
    private static async Task<bool> VerifyAsync(string msi, string temp, string[] logs, string expectFiles, string smokeCommand, CancellationToken cancellationToken)
    {
        // An administrative extract reads every file in the package without installing it.
        // Exit code 3010 (success, restart needed) counts as a failure.
        if (!await RunStepAsync(
                "Extract the package",
                new(MsiExec, ["/a", msi, "/qn", $"TARGETDIR={Path.Combine(temp, "msi-verify-admin")}", "/l*v", logs[0]]),
                cancellationToken).ConfigureAwait(false)
            || !await RunStepAsync("Install the package", new(MsiExec, ["/i", msi, "/qn", "/l*v", logs[1]]), cancellationToken).ConfigureAwait(false))
        {
            return false;
        }

        var passed = false;
        try
        {
            passed = CheckExpectedPaths(expectFiles)
                && (smokeCommand is "" || await RunStepAsync(
                    "Run the smoke command",
                    new("pwsh", ["-NoProfile", "-NonInteractive", "-Command", smokeCommand]),
                    cancellationToken).ConfigureAwait(false));
        }
        finally
        {
            var uninstalled = await RunStepAsync("Uninstall the package", new(MsiExec, ["/x", msi, "/qn", "/l*v", logs[2]]), CancellationToken.None).ConfigureAwait(false);
            passed = passed && uninstalled;
        }

        return passed;
    }

    /// <summary>Checks that every expected path exists, expanding %VARIABLE% references first.</summary>
    /// <param name="expectFiles">Paths that must exist, one per line.</param>
    /// <returns>Whether every path exists.</returns>
    private static bool CheckExpectedPaths(string expectFiles)
    {
        var allFound = true;
        foreach (var line in expectFiles.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var path = Environment.ExpandEnvironmentVariables(line);
            if (File.Exists(path) || Directory.Exists(path))
            {
                Console.WriteLine($"Found {path}");
                continue;
            }

            Console.WriteLine($"::error::Expected path is missing: {path}");
            allFound = false;
        }

        return allFound;
    }

    /// <summary>Prints the end of each msiexec log that exists.</summary>
    /// <param name="logs">The log paths.</param>
    /// <param name="cancellationToken">Cancels the reads.</param>
    /// <returns>The asynchronous operation.</returns>
    private static async Task ShowLogsAsync(string[] logs, CancellationToken cancellationToken)
    {
        foreach (var log in logs)
        {
            if (!File.Exists(log))
            {
                continue;
            }

            // msiexec writes its verbose logs as UTF-16, which File.ReadAllLinesAsync detects from the byte order mark.
            var lines = await File.ReadAllLinesAsync(log, cancellationToken).ConfigureAwait(false);
            Console.WriteLine($"::group::{Path.GetFileName(log)}");
            foreach (var line in lines.AsSpan(Math.Max(0, lines.Length - LogTailLines)))
            {
                Console.WriteLine(line);
            }

            Console.WriteLine("::endgroup::");
        }
    }

    /// <summary>Runs one command in a log group and reports a failure.</summary>
    /// <param name="title">The log group title.</param>
    /// <param name="startInfo">The command to run.</param>
    /// <param name="cancellationToken">Cancels the command.</param>
    /// <returns>Whether the command exited with 0.</returns>
    private static async Task<bool> RunStepAsync(string title, ProcessStartInfo startInfo, CancellationToken cancellationToken)
    {
        Console.WriteLine($"::group::{title}");
        var status = await Process.RunAsync(startInfo, cancellationToken).ConfigureAwait(false);
        Console.WriteLine("::endgroup::");
        if (status.ExitCode != 0)
        {
            Console.WriteLine($"::error::{title} failed with exit code {status.ExitCode}.");
        }

        return status.ExitCode == 0;
    }
}
