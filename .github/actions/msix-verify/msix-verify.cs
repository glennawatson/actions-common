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

/// <summary>Installs a signed .msix, checks the executable and a smoke run, then removes it.</summary>
internal static partial class Program
{
    /// <summary>The exit code for missing arguments.</summary>
    private const int UsageError = 2;

    /// <summary>The exit code for a failed check.</summary>
    private const int CheckFailed = 1;

    /// <summary>The environment variable that carries the package path into PowerShell.</summary>
    private const string PackageVariable = "MSIX_PACKAGE";

    /// <summary>The environment variable that carries the identity name into PowerShell.</summary>
    private const string IdentityVariable = "MSIX_IDENTITY";

    /// <summary>Runs the verification.</summary>
    /// <param name="args">The package path, identity name, executable path and smoke arguments.</param>
    /// <returns>The process exit code.</returns>
    internal static async Task<int> RunAsync(string[] args)
    {
        if (args is not [var package, var identity, var executable, var smokeArguments])
        {
            GitHubActions.Error("Expected the package, identity name, executable and smoke arguments.");
            return UsageError;
        }

        if (!OperatingSystem.IsWindows())
        {
            GitHubActions.Error("MSIX verification runs on Windows only.");
            return UsageError;
        }

        using var cancellation = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            cancellation.Cancel();
        };

        var workspace = Environment.GetEnvironmentVariable("GITHUB_WORKSPACE") ?? Directory.GetCurrentDirectory();
        Directory.SetCurrentDirectory(workspace);

        GitHubActions.Step($"Verifying MSIX package {package} ({identity})...");

        // Add-AppxPackage rejects a package whose signature is bad or does not chain to a trusted root.
        var install = WindowsPowerShell($"Add-AppxPackage -Path $env:{PackageVariable}");
        install.Environment[PackageVariable] = Path.GetFullPath(package);
        if (!await GitHubActions.TryRunGroupAsync("Install the package", install, cancellation.Token).ConfigureAwait(false))
        {
            return CheckFailed;
        }

        try
        {
            if (!await VerifyAsync(identity, executable, smokeArguments, cancellation.Token).ConfigureAwait(false))
            {
                return CheckFailed;
            }

            GitHubActions.Success($"Verified MSIX package {identity}.");
            return 0;
        }
        finally
        {
            var remove = WindowsPowerShell($"Remove-AppxPackage -Package (Get-AppxPackage -Name $env:{IdentityVariable}).PackageFullName");
            remove.Environment[IdentityVariable] = identity;
            _ = await GitHubActions.TryRunGroupAsync("Remove the package", remove, CancellationToken.None).ConfigureAwait(false);
        }
    }

    /// <summary>Checks the installed executable and runs the smoke check.</summary>
    /// <param name="identity">The package identity name.</param>
    /// <param name="executable">The executable path relative to the package root.</param>
    /// <param name="smokeArguments">The smoke run's command-line arguments, or empty to skip it.</param>
    /// <param name="cancellationToken">Cancels the commands.</param>
    /// <returns>Whether every check passed.</returns>
    private static async Task<bool> VerifyAsync(string identity, string executable, string smokeArguments, CancellationToken cancellationToken)
    {
        var lookup = WindowsPowerShell($"(Get-AppxPackage -Name $env:{IdentityVariable}).InstallLocation");
        lookup.Environment[IdentityVariable] = identity;
        lookup.RedirectStandardOutput = true;
        lookup.RedirectStandardError = true;
        var location = await Process.RunAndCaptureTextAsync(lookup, cancellationToken).ConfigureAwait(false);
        var installLocation = location.StandardOutput.Trim();
        if (location.ExitStatus.ExitCode != 0 || installLocation is "")
        {
            await Console.Error.WriteAsync(location.StandardError.AsMemory(), cancellationToken).ConfigureAwait(false);
            GitHubActions.Error($"No installed package has the identity name {identity}.");
            return false;
        }

        var app = Path.Combine(installLocation, executable);
        if (!File.Exists(app))
        {
            GitHubActions.Error($"The installed package has no {executable}.");
            return false;
        }

        GitHubActions.Success($"Found {app}");

        // The arguments go to the app as one command line, as Start-Process -ArgumentList passed them.
        return smokeArguments is "" || await GitHubActions.TryRunGroupAsync("Run the smoke check", new(app, smokeArguments), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Creates a Windows PowerShell command, which has the Appx module that pwsh only reaches through a compatibility session.</summary>
    /// <param name="command">The PowerShell command.</param>
    /// <returns>The start information.</returns>
    private static ProcessStartInfo WindowsPowerShell(string command) =>
        new("powershell", ["-NoProfile", "-NonInteractive", "-Command", $"$ErrorActionPreference = 'Stop'; {command}"]);
}
