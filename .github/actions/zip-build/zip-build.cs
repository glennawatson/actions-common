#!/usr/bin/env -S dotnet run --file
#:include ../GitHubActions.cs

// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.IO.Compression;
using ActionsCommon;

if (args is not [var source, var output])
{
    GitHubActions.Error("Expected the source folder and output zip arguments.");
    return Program.UsageError;
}

if (!Directory.Exists(source))
{
    GitHubActions.Error($"Source folder not found: {source}");
    return 1;
}

if (Path.GetDirectoryName(Path.GetFullPath(output)) is { Length: > 0 } folder)
{
    _ = Directory.CreateDirectory(folder);
}

File.Delete(output);

GitHubActions.Step($"Creating zip archive {output} from {source}...");

await ZipFile.CreateFromDirectoryAsync(source, output, CompressionLevel.SmallestSize, includeBaseDirectory: true).ConfigureAwait(false);

GitHubActions.Success($"Wrote {output} ({new FileInfo(output).Length} bytes).");

return 0;

/// <summary>Zips a folder, keeping the folder itself as the top-level entry.</summary>
internal static partial class Program
{
    /// <summary>The exit code for missing arguments.</summary>
    internal const int UsageError = 2;
}
