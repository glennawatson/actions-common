#!/usr/bin/env -S dotnet run --file
#:property TargetFramework=net11.0
#:property PublishAot=false
#:property TUnitImplicitUsings=true
#:property TUnitAssertionsImplicitUsings=true
#:package TUnit
#:include ../actions/GitHubActions.cs
#:include ../actions/AppleWorkloads.cs
#:include ../actions/MacOsRunnerSelection.cs
#:include ../actions/MacOsRunnerNotFoundException.cs

// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace ActionsCommon.Tests;

/// <summary>Verifies that the Xcode version the .NET Apple workloads require is read from their SDK pack names.</summary>
public sealed class AppleWorkloadsTests
{
    /// <summary>An iOS SDK pack for .NET 11 that requires Xcode 27.3.</summary>
    private const string Ios11Pack = "Microsoft.iOS.Sdk.net11.0_27.3";

    /// <summary>An iOS SDK pack for .NET 10 that requires Xcode 27.3.</summary>
    private const string Ios10Pack = "Microsoft.iOS.Sdk.net10.0_27.3";

    /// <summary>The Xcode version both iOS packs require.</summary>
    private const string Xcode = "27.3";

    /// <summary>Verifies that the highest Xcode version wins, with the minor version compared as a number.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task HighestXcodeVersionReturnsTheNewestOfSeveralPacks()
    {
        List<string> packs = ["Microsoft.tvOS.Sdk.net11.0_27.9", "Microsoft.MacCatalyst.Sdk.net11.0_27.10", "Microsoft.macOS.Sdk.net10.0_26.4"];

        await Assert.That(AppleWorkloads.HighestXcodeVersion(packs)).IsEqualTo("27.10");
    }

    /// <summary>Verifies that packs that name no Xcode version give no version.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task HighestXcodeVersionIsNullWithoutAnApplePack()
    {
        List<string> packs = ["Microsoft.NETCore.App.Ref", "Microsoft.Android.Sdk.Linux", "Microsoft.Maui.Sdk", "Other.iOS.Sdk.net11.0_27.3", "Microsoft.iOS.Sdk.net11.0_27"];

        await Assert.That(AppleWorkloads.HighestXcodeVersion(packs)).IsNull();
    }

    /// <summary>Verifies that an app is given the Xcode's platform version on each .NET version with a pack for that Xcode, and on no other.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task TargetPlatformPropsCoversOnlyTheSelectedXcode()
    {
        var props = AppleWorkloads.TargetPlatformProps([Ios11Pack, Ios10Pack, "Microsoft.iOS.Sdk.net9.0_26.0"], Xcode);

        await Assert.That(props).Contains("'$(TargetPlatformIdentifier)' == 'iOS' and '$(TargetFrameworkVersion)' == 'v11.0'");
        await Assert.That(props).Contains("'$(TargetFrameworkVersion)' == 'v10.0'");
        await Assert.That(props).DoesNotContain("v9.0");
        await Assert.That(props).Contains("<TargetPlatformVersion>27.3</TargetPlatformVersion>");
        await Assert.That(props).Contains("'$(OutputType)' != 'Library'");
    }

    /// <summary>Verifies that the required Xcode is read from the pack names in every workload manifest of an SDK folder.</summary>
    /// <param name="cancellationToken">Cancels the file operations.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task RequiredXcodeVersionReadsEveryManifest(CancellationToken cancellationToken)
    {
        var root = Directory.CreateTempSubdirectory("apple-workloads-").FullName;
        try
        {
            var ios = Directory.CreateDirectory(Path.Combine(root, "sdk-manifests", "11.0.100", "microsoft.net.sdk.ios", "27.3.1")).FullName;
            var android = Directory.CreateDirectory(Path.Combine(root, "sdk-manifests", "11.0.100", "microsoft.net.sdk.android", "37.0.0")).FullName;
            await File.WriteAllTextAsync(
                Path.Combine(ios, "WorkloadManifest.json"),
                $$"""{ /* packs */ "packs": { "{{Ios11Pack}}": {}, "Microsoft.iOS.Sdk.net10.0_26.2": {}, }, }""",
                cancellationToken).ConfigureAwait(false);
            await File.WriteAllTextAsync(Path.Combine(android, "WorkloadManifest.json"), """{ "version": "37.0.0" }""", cancellationToken).ConfigureAwait(false);

            await Assert.That(await MacOsRunnerSelection.RequiredXcodeVersionAsync(root, cancellationToken).ConfigureAwait(false)).IsEqualTo(Xcode);
            await Assert.That(await MacOsRunnerSelection.RequiredXcodeVersionAsync(Path.Combine(root, "missing"), cancellationToken).ConfigureAwait(false)).IsNull();
            await Assert.That(await MacOsRunnerSelection.RequiredXcodeVersionAsync(null, cancellationToken).ConfigureAwait(false)).IsNull();
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
