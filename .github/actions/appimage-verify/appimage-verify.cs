#!/usr/bin/env -S dotnet run --file
#:property TargetFramework=net11.0
#:property PublishAot=false
#:include ../GitHubActions.cs

// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using ActionsCommon;

return await Program.RunAsync(args).ConfigureAwait(false);

/// <summary>Extracts an AppImage with its own runtime, checks AppRun and the desktop file, runs a smoke check, then cleans up.</summary>
internal static partial class Program
{
    /// <summary>The exit code for missing arguments.</summary>
    private const int UsageError = 2;

    /// <summary>The exit code for a failed check.</summary>
    private const int CheckFailed = 1;

    /// <summary>The folder the AppImage runtime extracts into.</summary>
    private const string ExtractFolder = "squashfs-root";

    /// <summary>The execute bits for owner, group and others.</summary>
    private const UnixFileMode Executable = UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute;

    /// <summary>Runs the verification.</summary>
    /// <param name="args">The AppImage path and the smoke arguments.</param>
    /// <returns>The process exit code.</returns>
    internal static async Task<int> RunAsync(string[] args)
    {
        if (args is not [var package, var smokeArguments])
        {
            GitHubActions.Error("Expected the AppImage and smoke arguments.");
            return UsageError;
        }

        if (!OperatingSystem.IsLinux())
        {
            GitHubActions.Error("AppImage verification runs on Linux only.");
            return UsageError;
        }

        using var cancellation = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            cancellation.Cancel();
        };

        var workspace = Environment.GetEnvironmentVariable("GITHUB_WORKSPACE") ?? Directory.GetCurrentDirectory();
        var folder = Path.Combine(Environment.GetEnvironmentVariable("RUNNER_TEMP") ?? Path.GetTempPath(), "appimage-verify");
        try
        {
            // The copy leaves the caller's file untouched and gives the extract a fixed path.
            GitHubActions.Step($"Verifying AppImage {package}...");
            _ = Directory.CreateDirectory(folder);
            var image = Path.Combine(folder, "verify.AppImage");
            File.Copy(Path.GetFullPath(package, workspace), image, overwrite: true);
            File.SetUnixFileMode(image, File.GetUnixFileMode(image) | Executable);
            if (!await VerifyAsync(folder, image, smokeArguments, cancellation.Token).ConfigureAwait(false))
            {
                return CheckFailed;
            }

            GitHubActions.Success($"Verified AppImage {package}.");
            return 0;
        }
        finally
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }
        }
    }

    /// <summary>Extracts the image and checks its contents and smoke run.</summary>
    /// <param name="folder">The working folder.</param>
    /// <param name="image">The executable copy of the AppImage.</param>
    /// <param name="smokeArguments">Arguments for the smoke run, or empty to skip it.</param>
    /// <param name="cancellationToken">Cancels the commands.</param>
    /// <returns>Whether every check passed.</returns>
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    private static async Task<bool> VerifyAsync(string folder, string image, string smokeArguments, CancellationToken cancellationToken)
    {
        // The runtime extracts the image itself, so FUSE is not needed.
        if (!await GitHubActions.TryRunGroupAsync("Extract the AppImage", new(image, ["--appimage-extract"]) { WorkingDirectory = folder }, cancellationToken).ConfigureAwait(false))
        {
            return false;
        }

        var appRun = Path.Combine(folder, ExtractFolder, "AppRun");
        if (!File.Exists(appRun) || (File.GetUnixFileMode(appRun) & UnixFileMode.UserExecute) == 0)
        {
            GitHubActions.Error("The AppImage has no executable AppRun.");
            return false;
        }

        var desktopFiles = Directory.GetFiles(Path.Combine(folder, ExtractFolder), "*.desktop");
        if (desktopFiles.Length == 0)
        {
            GitHubActions.Error("The AppImage has no .desktop file at its root.");
            return false;
        }

        GitHubActions.Info($"Found {appRun} and {Path.GetFileName(desktopFiles[0])}.");
        if (smokeArguments is "")
        {
            return true;
        }

        var arguments = smokeArguments.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return await GitHubActions.TryRunGroupAsync("Run the smoke check", new(appRun, arguments) { WorkingDirectory = folder }, cancellationToken).ConfigureAwait(false);
    }
}
