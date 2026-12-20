#!/usr/bin/env -S dotnet run --file
#:property TargetFramework=net11.0
#:property PublishAot=false
#:include ../GitHubActions.cs

// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using ActionsCommon;

return await Program.RunAsync(args).ConfigureAwait(false);

/// <summary>Verifies and mounts a .dmg, checks the app, its signature and a smoke command, then detaches it.</summary>
internal static partial class Program
{
    /// <summary>The exit code for missing arguments.</summary>
    private const int UsageError = 2;

    /// <summary>The exit code for a failed check.</summary>
    private const int CheckFailed = 1;

    /// <summary>The macOS disk image tool.</summary>
    private const string Hdiutil = "hdiutil";

    /// <summary>Runs the verification.</summary>
    /// <param name="args">The image path, app name, whether it is signed and the smoke command.</param>
    /// <returns>The process exit code.</returns>
    internal static async Task<int> RunAsync(string[] args)
    {
        if (args is not [var package, var app, var signedInput, var smokeCommand] || !bool.TryParse(signedInput, out var signed))
        {
            GitHubActions.Error("Expected the image, app name, a true or false signed flag and the smoke command.");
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
        var image = Path.GetFullPath(package);
        var mountPoint = Path.Combine(Environment.GetEnvironmentVariable("RUNNER_TEMP") ?? Path.GetTempPath(), "dmg-verify");
        _ = Directory.CreateDirectory(mountPoint);

        GitHubActions.Step($"Verifying DMG image {package} ({app})...");

        if (!await GitHubActions.TryRunGroupAsync("Verify the image", new(Hdiutil, ["verify", image]), cancellation.Token).ConfigureAwait(false)
            || !await GitHubActions.TryRunGroupAsync(
                "Mount the image",
                new(Hdiutil, ["attach", "-readonly", "-nobrowse", "-noautoopen", "-mountpoint", mountPoint, image]),
                cancellation.Token).ConfigureAwait(false))
        {
            return CheckFailed;
        }

        try
        {
            if (!await VerifyAsync(Path.Combine(mountPoint, app), signed, smokeCommand, cancellation.Token).ConfigureAwait(false))
            {
                return CheckFailed;
            }

            GitHubActions.Success($"Verified DMG image {package}.");
            return 0;
        }
        finally
        {
            _ = await GitHubActions.TryRunGroupAsync("Detach the image", new(Hdiutil, ["detach", mountPoint]), CancellationToken.None).ConfigureAwait(false);
        }
    }

    /// <summary>Checks the mounted app, its signature and the smoke command.</summary>
    /// <param name="appPath">The app bundle inside the mounted image.</param>
    /// <param name="signed">Whether to check the signature.</param>
    /// <param name="smokeCommand">A bash command to run with APP_PATH set, or empty.</param>
    /// <param name="cancellationToken">Cancels the checks.</param>
    /// <returns>Whether every check passed.</returns>
    private static async Task<bool> VerifyAsync(string appPath, bool signed, string smokeCommand, CancellationToken cancellationToken)
    {
        if (!Directory.Exists(appPath))
        {
            GitHubActions.Error($"The image has no {Path.GetFileName(appPath)}.");
            return false;
        }

        GitHubActions.Success($"Found {appPath}");
        if (signed
            && !await GitHubActions.TryRunGroupAsync("Check the signature", new("codesign", ["--verify", "--deep", "--strict", "--verbose=2", appPath]), cancellationToken).ConfigureAwait(false))
        {
            return false;
        }

        if (smokeCommand is "")
        {
            return true;
        }

        var smoke = new ProcessStartInfo("bash", ["-euo", "pipefail", "-c", smokeCommand]);
        smoke.Environment["APP_PATH"] = appPath;
        return await GitHubActions.TryRunGroupAsync("Run the smoke command", smoke, cancellationToken).ConfigureAwait(false);
    }
}
