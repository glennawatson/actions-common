#!/usr/bin/env -S dotnet run --file
#:property TargetFramework=net11.0
#:property PublishAot=false
#:package Refit

// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Text.RegularExpressions;
using Refit;

return await Program.RunAsync(args).ConfigureAwait(false);

/// <summary>Installs the Windows App SDK runtime that WinUI test hosts need, unless it is already registered.</summary>
internal static partial class Program
{
    /// <summary>The exit code for invalid arguments.</summary>
    private const int UsageError = 2;

    /// <summary>The exit code for a failed install.</summary>
    private const int InstallFailed = 1;

    /// <summary>The longest to wait for the download and install.</summary>
    private const int TimeoutMinutes = 15;

    /// <summary>The environment variable that carries the package name pattern into PowerShell.</summary>
    private const string PackageNameVariable = "WINDOWS_APP_RUNTIME_PACKAGE";

    /// <summary>The package name prefix every Windows App Runtime version registers.</summary>
    private const string PackagePrefix = "Microsoft.WindowsAppRuntime.";

    /// <summary>Downloads the Windows App Runtime installer.</summary>
    [Headers("User-Agent: glennawatson-actions-common")]
    internal interface IDownloadApi
    {
        /// <summary>Opens a download as a stream.</summary>
        /// <param name="url">The absolute URL.</param>
        /// <param name="cancellationToken">The operation cancellation token.</param>
        /// <returns>The response body.</returns>
        [Get("")]
        Task<Stream> StreamAsync([Url] Uri url, CancellationToken cancellationToken);
    }

    /// <summary>Runs the install.</summary>
    /// <param name="args">The Windows App SDK major.minor version.</param>
    /// <returns>The process exit code.</returns>
    internal static async Task<int> RunAsync(string[] args)
    {
        if (args is not [var version] || !MajorMinor().IsMatch(version))
        {
            Console.WriteLine($"::error::The Windows App Runtime version must be <major>.<minor>, got '{string.Join(' ', args)}'.");
            return UsageError;
        }

        if (!OperatingSystem.IsWindows())
        {
            Console.WriteLine("::error::The Windows App Runtime installs on Windows only.");
            return UsageError;
        }

        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(TimeoutMinutes));
        var requested = Version.Parse(version);
        if (await IsRegisteredAsync(requested, timeout.Token).ConfigureAwait(false))
        {
            Console.WriteLine($"Windows App Runtime {version} is already registered.");
            return 0;
        }

        var installer = Path.Combine(Environment.GetEnvironmentVariable("RUNNER_TEMP") ?? Path.GetTempPath(), "windowsappruntimeinstall-x64.exe");
        await DownloadAsync(new($"https://aka.ms/windowsappsdk/{version}/latest/windowsappruntimeinstall-x64.exe"), installer, timeout.Token).ConfigureAwait(false);

        Console.WriteLine($"::group::Install Windows App Runtime {version}");
        var install = await Process.RunAsync(new(installer, ["--quiet"]), timeout.Token).ConfigureAwait(false);
        Console.WriteLine("::endgroup::");
        if (install.ExitCode != 0)
        {
            Console.WriteLine($"::error::The Windows App Runtime installer failed with exit code {install.ExitCode}.");
            return InstallFailed;
        }

        await ListRuntimesAsync(timeout.Token).ConfigureAwait(false);
        if (!await IsRegisteredAsync(requested, timeout.Token).ConfigureAwait(false))
        {
            Console.WriteLine($"::error::Windows App Runtime {version} install reported success but no runtime package is registered.");
            return InstallFailed;
        }

        return 0;
    }

    /// <summary>Checks whether a runtime that serves the requested version is registered.</summary>
    /// <param name="requested">The requested Windows App SDK major.minor version.</param>
    /// <param name="cancellationToken">Cancels the lookup.</param>
    /// <returns>Whether a matching runtime package is registered.</returns>
    /// <remarks>
    /// Windows App SDK 1.x registers one package per major.minor, such as Microsoft.WindowsAppRuntime.1.6.
    /// From 2.0 it registers one package per major, such as Microsoft.WindowsAppRuntime.2, whose version is the
    /// installed major.minor, so a newer minor also serves the requested one.
    /// </remarks>
    private static async Task<bool> IsRegisteredAsync(Version requested, CancellationToken cancellationToken)
    {
        var lookup = PowerShell($"Get-AppxPackage -Name $env:{PackageNameVariable} | ForEach-Object {{ \"$($_.Name)|$($_.Version)\" }}");
        lookup.Environment[PackageNameVariable] = $"{PackagePrefix}*";
        lookup.RedirectStandardOutput = true;
        lookup.RedirectStandardError = true;
        var result = await Process.RunAndCaptureTextAsync(lookup, cancellationToken).ConfigureAwait(false);
        if (result.ExitStatus.ExitCode != 0)
        {
            return false;
        }

        var minorName = $"{PackagePrefix}{requested.Major}.{requested.Minor}";
        var majorName = $"{PackagePrefix}{requested.Major}";
        foreach (var line in result.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (line.Split('|') is not [var name, var versionText] || !Version.TryParse(versionText, out var installed))
            {
                continue;
            }

            var serves = name == minorName
                || (name == majorName && installed.Major == requested.Major && installed.Minor >= requested.Minor);
            if (!serves)
            {
                continue;
            }

            Console.WriteLine($"Found {name} {installed}.");
            return true;
        }

        return false;
    }

    /// <summary>Prints every registered Windows App Runtime package.</summary>
    /// <param name="cancellationToken">Cancels the listing.</param>
    /// <returns>The asynchronous operation.</returns>
    private static async Task ListRuntimesAsync(CancellationToken cancellationToken)
    {
        Console.WriteLine("::group::Registered Windows App Runtime packages");
        _ = await Process.RunAsync(PowerShell($"Get-AppxPackage -Name '{PackagePrefix}*' | Format-Table Name, Version, Architecture"), cancellationToken).ConfigureAwait(false);
        Console.WriteLine("::endgroup::");
    }

    /// <summary>Downloads a file.</summary>
    /// <param name="source">The address to download.</param>
    /// <param name="destination">The file to write.</param>
    /// <param name="cancellationToken">Cancels the download.</param>
    /// <returns>The asynchronous operation.</returns>
    private static async Task DownloadAsync(Uri source, string destination, CancellationToken cancellationToken)
    {
        Console.WriteLine($"Downloading {source}");
        var downloads = RestService.ForGenerated<IDownloadApi>(
            source.GetLeftPart(UriPartial.Authority),
            new RefitSettings { HttpMessageHandlerFactory = static () => new HttpRetryHandler(new()) { InnerHandler = new HttpClientHandler() } });
        var download = await downloads.StreamAsync(source, cancellationToken).ConfigureAwait(false);
        await using (download.ConfigureAwait(false))
        {
            var file = File.Create(destination);
            await using (file.ConfigureAwait(false))
            {
                await download.CopyToAsync(file, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    /// <summary>Creates a pwsh command that stops on the first error.</summary>
    /// <param name="command">The PowerShell command.</param>
    /// <returns>The start information.</returns>
    private static ProcessStartInfo PowerShell(string command) =>
        new("pwsh", ["-NoProfile", "-NonInteractive", "-Command", $"$ErrorActionPreference = 'Stop'; {command}"]);

    /// <summary>Matches a major.minor version.</summary>
    /// <returns>The regular expression.</returns>
    [GeneratedRegex(@"^\d+\.\d+$", RegexOptions.CultureInvariant)]
    private static partial Regex MajorMinor();
}
