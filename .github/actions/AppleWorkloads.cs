// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;

namespace ActionsCommon;

/// <summary>Reads the Xcode version that .NET Apple SDK packs require from their names.</summary>
internal static class AppleWorkloads
{
    /// <summary>The text every SDK pack name starts with.</summary>
    private const string PackPrefix = "Microsoft.";

    /// <summary>The text between the platform and the target framework version in an SDK pack name.</summary>
    private const string SdkFrameworkMarker = ".Sdk.net";

    /// <summary>The variable that names the Xcode the Apple tools use.</summary>
    private const string DeveloperDirectoryVariable = "DEVELOPER_DIR";

    /// <summary>The variable MSBuild reads as the property that names a file to import once the target framework is known.</summary>
    private const string TargetPlatformFileVariable = "AfterTargetFrameworkInferenceTargets";

    /// <summary>Finds the highest Xcode version a set of SDK packs requires.</summary>
    /// <param name="packNames">Pack names, such as Microsoft.iOS.Sdk.net11.0_27.3. Other names are skipped.</param>
    /// <returns>The version as major.minor text, or null when no pack names an Xcode version.</returns>
    internal static string? HighestXcodeVersion(List<string> packNames)
    {
        ApplePack? highest = null;
        foreach (var name in packNames)
        {
            if (ParsePack(name) is { } pack && (highest is null || pack.CompareXcode(highest.Value) > 0))
            {
                highest = pack;
            }
        }

        return highest?.Xcode;
    }

    /// <summary>
    /// Points this process, what it starts and the job's later steps at the Xcode the installed Apple workloads require, when the
    /// runner has it. An Apple workload builds only with the Xcode it was made for.
    /// </summary>
    /// <param name="dotnetRoot">The .NET installation folder, or null when it is unknown.</param>
    internal static void SelectInstalledXcode(string? dotnetRoot)
    {
        if (!OperatingSystem.IsMacOS() || dotnetRoot is not { Length: > 0 })
        {
            return;
        }

        var packs = Path.Combine(dotnetRoot, "packs");
        if (!Directory.Exists(packs))
        {
            return;
        }

        // An Apple SDK pack folder is named for the Xcode it needs, such as Microsoft.iOS.Sdk.net11.0_27.3.
        List<string> names = [];
        foreach (var pack in Directory.EnumerateDirectories(packs))
        {
            names.Add(Path.GetFileName(pack));
        }

        if (HighestXcodeVersion(names) is not { } version)
        {
            return;
        }

        var developer = $"/Applications/Xcode_{version}.app/Contents/Developer";
        if (!Directory.Exists(developer))
        {
            GitHubActions.Warning($"The installed Apple workloads require Xcode {version}, which this runner does not have.");
            return;
        }

        // MSBuild reads the environment variable as a property and imports the file before the workload chooses an SDK pack.
        var temp = Environment.GetEnvironmentVariable("RUNNER_TEMP") is { Length: > 0 } runnerTemp ? runnerTemp : Path.GetTempPath();
        var props = Path.Combine(temp, "actions-common-apple-target-platform.props");
        File.WriteAllText(props, TargetPlatformProps(names, version));

        // DEVELOPER_DIR wins over xcode-select and over a value the job set earlier.
        Environment.SetEnvironmentVariable(DeveloperDirectoryVariable, developer);
        Environment.SetEnvironmentVariable(TargetPlatformFileVariable, props);
        GitHubActions.ExportVariables((DeveloperDirectoryVariable, developer), (TargetPlatformFileVariable, props));
        GitHubActions.Success($"Selected Xcode {version}, which the installed Apple workloads require, for every target framework.");
    }

    /// <summary>Writes MSBuild properties that give an app the platform version of one Xcode on every target framework that has an SDK pack for it.</summary>
    /// <param name="packNames">The installed pack names.</param>
    /// <param name="xcode">The Xcode version, as major.minor.</param>
    /// <returns>The MSBuild file text.</returns>
    internal static string TargetPlatformProps(List<string> packNames, string xcode)
    {
        // An app with no platform version in its target framework gets the workload's default SDK pack for that .NET version.
        // The default for an older .NET version needs an older Xcode, so the app is given the platform version of the selected Xcode.
        // A library keeps the workload's choice, which is the oldest platform version, so the packages it ships do not change.
        var props = new StringBuilder("<Project>\n");
        foreach (var name in packNames)
        {
            if (ParsePack(name) is not { } pack || pack.Xcode != xcode)
            {
                continue;
            }

            _ = props.Append(CultureInfo.InvariantCulture, $"  <PropertyGroup Condition=\"'$(TargetPlatformIdentifier)' == '{pack.Platform}'")
                .Append(CultureInfo.InvariantCulture, $" and '$(TargetFrameworkVersion)' == 'v{pack.FrameworkVersion}'")
                .Append(" and '$(TargetPlatformVersion)' == '' and '$(OutputType)' != 'Library'\">\n")
                .Append(CultureInfo.InvariantCulture, $"    <TargetPlatformVersion>{xcode}</TargetPlatformVersion>\n")
                .Append("  </PropertyGroup>\n");
        }

        return props.Append("</Project>\n").ToString();
    }

    /// <summary>Reads the platform, target framework version and Xcode version from an SDK pack name.</summary>
    /// <param name="packName">The pack name, such as Microsoft.iOS.Sdk.net11.0_27.3.</param>
    /// <returns>The parts, or null when the name does not have that shape.</returns>
    private static ApplePack? ParsePack(string packName)
    {
        var name = packName.AsSpan();
        var marker = name.IndexOf(SdkFrameworkMarker, StringComparison.Ordinal);
        var underscore = name.LastIndexOf('_');
        if (!name.StartsWith(PackPrefix, StringComparison.Ordinal) || marker <= PackPrefix.Length || underscore < marker)
        {
            return null;
        }

        var platform = name[PackPrefix.Length..marker];
        var framework = name[(marker + SdkFrameworkMarker.Length)..underscore];
        return IsLetters(platform) && ParseVersion(framework) is not null && ParseVersion(name[(underscore + 1)..]) is var (major, minor)
            ? new(platform.ToString(), framework.ToString(), major, minor)
            : null;
    }

    /// <summary>Reads a major.minor version.</summary>
    /// <param name="text">The version text.</param>
    /// <returns>The version, or null when the text is not two numbers.</returns>
    private static (int Major, int Minor)? ParseVersion(ReadOnlySpan<char> text)
    {
        var dot = text.IndexOf('.');
        return dot > 0
            && int.TryParse(text[..dot], NumberStyles.None, CultureInfo.InvariantCulture, out var major)
            && int.TryParse(text[(dot + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out var minor)
            ? (major, minor)
            : null;
    }

    /// <summary>Checks that text holds only ASCII letters, as a platform name does.</summary>
    /// <param name="text">The text.</param>
    /// <returns>Whether every character is a letter and there is at least one.</returns>
    private static bool IsLetters(ReadOnlySpan<char> text)
    {
        foreach (var character in text)
        {
            if (!char.IsAsciiLetter(character))
            {
                return false;
            }
        }

        return !text.IsEmpty;
    }

    /// <summary>The parts of an Apple SDK pack name.</summary>
    /// <param name="Platform">The platform, such as iOS or MacCatalyst.</param>
    /// <param name="FrameworkVersion">The .NET version, such as 10.0.</param>
    /// <param name="XcodeMajor">The major Xcode version.</param>
    /// <param name="XcodeMinor">The minor Xcode version.</param>
    private readonly record struct ApplePack(string Platform, string FrameworkVersion, int XcodeMajor, int XcodeMinor)
    {
        /// <summary>Gets the Xcode version as major.minor text.</summary>
        public string Xcode => string.Create(CultureInfo.InvariantCulture, $"{XcodeMajor}.{XcodeMinor}");

        /// <summary>Orders two packs by the Xcode version they require.</summary>
        /// <param name="other">The pack to compare with.</param>
        /// <returns>A negative, zero or positive number when this pack's Xcode is older, the same or newer.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int CompareXcode(ApplePack other) => (XcodeMajor, XcodeMinor).CompareTo((other.XcodeMajor, other.XcodeMinor));
    }
}
