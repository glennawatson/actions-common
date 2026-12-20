#!/usr/bin/env -S dotnet run --file
#:include ../GitHubActions.cs

// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Security.Cryptography;
using System.Text;
using ActionsCommon;
using static System.Environment;

if (args is not [var timestampUrl, var authenticodeGlob, var nugetGlob, var rpmGlob, var checksumsGlob])
{
    GitHubActions.Error("Expected the timestamp URL, authenticode glob, NuGet glob, RPM glob and checksums glob arguments.");
    return Program.UsageError;
}

if ((authenticodeGlob, nugetGlob, rpmGlob, checksumsGlob) is ("", "", "", ""))
{
    nugetGlob = "signed/*.nupkg";
}

Directory.SetCurrentDirectory(GetEnvironmentVariable("GITHUB_WORKSPACE")!);

if (!Program.TryMatch(authenticodeGlob, excludeChecksums: false, out var authenticode)
    || !Program.TryMatch(nugetGlob, excludeChecksums: false, out var nuget)
    || !Program.TryMatch(rpmGlob, excludeChecksums: false, out var rpm)
    || !Program.TryMatch(checksumsGlob, excludeChecksums: true, out var checksumFiles))
{
    return 1;
}

string[] toSign = [.. authenticode, .. nuget, .. rpm];

if (toSign.Length > 0)
{
    // One run signs every file, so SafeSign logs in to SimplySign once. It reads the credentials from the environment.
    var signExit = await GitHubActions.RunGroupAsync(
        $"Sign {toSign.Length} file(s) with SafeSign",
        Path.Combine(GetEnvironmentVariable("RUNNER_TEMP")!, "dotnet-tools", OperatingSystem.IsWindows() ? "safesign.exe" : "safesign"),
        ["sign", .. toSign, "--provider", "certum", "--hash", "SHA256", "--timestamp-url", timestampUrl],
        cancellationToken: CancellationToken.None).ConfigureAwait(false);
    if (signExit is not 0)
    {
        return signExit;
    }

    GitHubActions.Success($"Signed {toSign.Length} file(s).");
}

foreach (var package in nuget)
{
    var verifyExit = await GitHubActions.RunGroupAsync(
        $"Verify {package}",
        "dotnet",
        ["nuget", "verify", package, "--all", "--verbosity", "detailed"],
        cancellationToken: CancellationToken.None).ConfigureAwait(false);
    if (verifyExit is not 0)
    {
        return verifyExit;
    }
}

if (checksumsGlob is { Length: > 0 })
{
    var folder = Path.GetDirectoryName(checksumsGlob) is { Length: > 0 } directory ? directory : ".";
    var content = Program.Checksums(checksumFiles);
    await File.WriteAllBytesAsync(Path.Combine(folder, Program.ChecksumsName), content, CancellationToken.None).ConfigureAwait(false);
    GitHubActions.Success($"Wrote {Program.ChecksumsName} for {checksumFiles.Length} files.");
}

return 0;

/// <summary>Signs files with SafeSign, verifies signed NuGet packages, and writes SHA256SUMS.</summary>
internal static partial class Program
{
    /// <summary>The exit code for bad arguments.</summary>
    internal const int UsageError = 2;

    /// <summary>The file name written for release checksums.</summary>
    internal const string ChecksumsName = "SHA256SUMS";

    /// <summary>The two spaces sha256sum puts between the hash and the file name.</summary>
    private static readonly byte[] Separator = "  "u8.ToArray();

    /// <summary>Matches files for an optional glob and logs an error when a non-empty glob matches nothing.</summary>
    /// <param name="glob">The file glob, or empty to skip.</param>
    /// <param name="excludeChecksums">True to exclude existing SHA256SUMS files.</param>
    /// <param name="files">Receives the matched files sorted ordinally.</param>
    /// <returns>False when a non-empty glob matched no files.</returns>
    internal static bool TryMatch(string glob, bool excludeChecksums, out string[] files)
    {
        if (glob is "")
        {
            files = [];
            return true;
        }

        var folder = Path.GetDirectoryName(glob) is { Length: > 0 } directory ? directory : ".";
        if (!Directory.Exists(folder))
        {
            GitHubActions.Error($"No files matched: {glob}");
            files = [];
            return false;
        }

        List<string> matched = [];
        foreach (var file in Directory.EnumerateFiles(folder, Path.GetFileName(glob)))
        {
            if (!excludeChecksums || !Path.GetFileName(file.AsSpan()).StartsWith(ChecksumsName, StringComparison.Ordinal))
            {
                matched.Add(file);
            }
        }

        if (matched is [])
        {
            GitHubActions.Error($"No files matched: {glob}");
            files = [];
            return false;
        }

        matched.Sort(StringComparer.Ordinal);
        files = [.. matched];
        return true;
    }

    /// <summary>Writes SHA256SUMS in the format sha256sum -c reads: hash, two spaces, file name, newline.</summary>
    /// <param name="files">The files.</param>
    /// <returns>The SHA256SUMS bytes.</returns>
    internal static ReadOnlyMemory<byte> Checksums(string[] files)
    {
        const int HexLength = SHA256.HashSizeInBytes * 2;
        var sums = new ArrayBufferWriter<byte>();
        Span<byte> hash = stackalloc byte[SHA256.HashSizeInBytes];
        foreach (var file in files)
        {
            using (var stream = new FileStream(file, new FileStreamOptions { Options = FileOptions.SequentialScan }))
            {
                _ = SHA256.HashData(stream, hash);
            }

            _ = Convert.TryToHexStringLower(hash, sums.GetSpan(HexLength), out var written);
            sums.Advance(written);
            sums.Write(Separator);
            var name = Path.GetFileName(file);
            sums.Advance(Encoding.UTF8.GetBytes(name, sums.GetSpan(Encoding.UTF8.GetByteCount(name) + 1)));
            sums.Write("\n"u8);
        }

        return sums.WrittenMemory;
    }
}
