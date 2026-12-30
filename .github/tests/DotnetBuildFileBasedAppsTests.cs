#!/usr/bin/env -S dotnet run --file
#:property TargetFramework=net11.0
#:property TUnitImplicitUsings=true
#:property TUnitAssertionsImplicitUsings=true
#:package TUnit

// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace ActionsCommon.Tests;

/// <summary>Checks the result and GitHub annotations of the file-based app builder.</summary>
public sealed class DotnetBuildFileBasedAppsTests
{
    /// <summary>Verifies that a failed build leaves the other apps running and reports every failure once.</summary>
    /// <param name="cancellationToken">Cancels the build and file operations.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task ParallelBuildReportsAllFailedApps(CancellationToken cancellationToken)
    {
        const int failedApps = 2;
        var root = Directory.CreateTempSubdirectory("file-based-apps-").FullName;
        try
        {
            await File.WriteAllTextAsync(Path.Combine(root, "MissingInput.cs"), "#error Missing input", cancellationToken).ConfigureAwait(false);
            await File.WriteAllTextAsync(Path.Combine(root, "MissingOutput.cs"), "#error Missing output", cancellationToken).ConfigureAwait(false);
            await File.WriteAllTextAsync(Path.Combine(root, "Valid.cs"), "return 0;", cancellationToken).ConfigureAwait(false);
            await File.WriteAllTextAsync(Path.Combine(root, "Excluded.cs"), "#error Excluded app", cancellationToken).ConfigureAwait(false);

            var summary = Path.Combine(root, "summary.md");
            var action = ActionPath();
            await Assert.That(File.Exists(action)).IsTrue().Because(action);
            var start = new ProcessStartInfo("dotnet", ["run", "--file", action, "--", root, "*.cs\n!Excluded.cs", "Release"]) { RedirectStandardOutput = true, RedirectStandardError = true };
            start.Environment["FILE_BASED_APPS_MAX_PARALLEL"] = "2";
            start.Environment["GITHUB_STEP_SUMMARY"] = summary;
            var build = await Process.RunAndCaptureTextAsync(start, cancellationToken).ConfigureAwait(false);

            await Assert.That(build.ExitStatus.ExitCode).IsEqualTo(1);
            List<string> errors = [];
            foreach (var line in build.StandardOutput.Split('\n', StringSplitOptions.TrimEntries))
            {
                if (line.StartsWith("::error file=", StringComparison.Ordinal))
                {
                    errors.Add(line);
                }
            }

            await Assert.That(errors.Count).IsEqualTo(failedApps).Because(build.StandardOutput + build.StandardError);
            await Assert.That(errors[0]).IsEqualTo("::error file=MissingInput.cs::MissingInput.cs does not build");
            await Assert.That(errors[1]).IsEqualTo("::error file=MissingOutput.cs::MissingOutput.cs does not build");
            await Assert.That(await File.ReadAllTextAsync(summary, cancellationToken).ConfigureAwait(false)).Contains("Built 1 of 3 file-based apps");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>Locates the builder when the test runner changes the working directory.</summary>
    /// <param name="testFile">The source file of this test.</param>
    /// <returns>The full path of the action entry point.</returns>
    /// <exception cref="DirectoryNotFoundException">Neither the workspace nor the test path identifies the checkout.</exception>
    private static string ActionPath([CallerFilePath] string testFile = "")
    {
        var checkout = Environment.GetEnvironmentVariable("GITHUB_WORKSPACE")
            ?? new FileInfo(testFile).Directory?.Parent?.Parent?.FullName
            ?? throw new DirectoryNotFoundException("Could not find the actions-common checkout.");
        return Path.Combine(checkout, ".github", "actions", "dotnet-build-file-based-apps", "dotnet-build-file-based-apps.cs");
    }
}
