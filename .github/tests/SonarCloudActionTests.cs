#:property TargetFramework=net11.0
#:property PublishAot=false
#:property TUnitImplicitUsings=true
#:property TUnitAssertionsImplicitUsings=true
#:package TUnit
#:package Microsoft.Testing.Extensions.CodeCoverage

// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Xml.Linq;

namespace ActionsCommon.Tests;

/// <summary>Verifies Cobertura report path rewriting in the SonarCloud composite action script.</summary>
public sealed class SonarCloudActionTests
{
    /// <summary>The sample project subfolder used inside temporary workspaces.</summary>
    private const string SampleFolder = "Sample";

    /// <summary>The line that ends one source file's part of an LCOV report.</summary>
    private const string LcovEnd = "end_of_record";

    /// <summary>The relative path of the SonarCloud action script inside the repository.</summary>
    private static readonly string ActionScriptRelativePath = Path.Combine(".github", "actions", "sonarcloud", "sonarcloud.cs");

    /// <summary>The file End gathers the LCOV reports into, from the workspace's root.</summary>
    private static readonly string GatheredLcov = Path.Combine("src", ".sonarqube", "javascript.lcov");

    /// <summary>Holds the compiled action output folder for this test class.</summary>
    private static string? _buildDirectory;

    /// <summary>Gets the compiled sonarcloud.dll path.</summary>
    private static string ActionDll => Path.Combine(_buildDirectory!, "sonarcloud.dll");

    /// <summary>Compiles sonarcloud.cs once with embedded symbols so child runs report coverage.</summary>
    /// <param name="cancellationToken">Cancels the build.</param>
    /// <returns>A task representing the asynchronous setup.</returns>
    [Before(Class)]
    public static async Task BuildActionAsync(CancellationToken cancellationToken)
    {
        var directory = Directory.CreateTempSubdirectory("sonarcloud-action-bin-").FullName;
        _buildDirectory = directory;
        var scriptPath = Path.Combine(FindRepositoryRoot(), ActionScriptRelativePath);
        var result = await Process.RunAsync(
            "dotnet",
            ["build", scriptPath, "-p:PublishAot=false", "-p:DeterministicSourcePaths=false", "-o", directory, "-v", "q", "--nologo"],
            cancellationToken: cancellationToken).ConfigureAwait(false);
        await Assert.That(result.ExitCode).IsEqualTo(0);
    }

    /// <summary>Deletes the temporary compiled action output folder.</summary>
    [After(Class)]
    public static void CleanUpBuild()
    {
        if (_buildDirectory is { } directory && Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    /// <summary>Verifies that End rewrites Windows, macOS, Linux and relative Cobertura paths to local workspace files.</summary>
    /// <param name="cancellationToken">Cancels the child process and file operations.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task EndRewritesCrossPlatformAndRelativeCoberturaPaths(CancellationToken cancellationToken)
    {
        using var workspace = new TempWorkspace();
        var widgetPath = await workspace.CreateSourceFileAsync(Path.Combine("src", SampleFolder, "Widget.cs"), cancellationToken).ConfigureAwait(false);
        var gadgetPath = await workspace.CreateSourceFileAsync(Path.Combine("src", SampleFolder, "Gadget.cs"), cancellationToken).ConfigureAwait(false);
        var reportPath = await workspace.WriteReportAsync(
            "cross-platform.cobertura.xml",
            [
                @"D:\a\Repo\Repo\src\Sample\Widget.cs",
                @"D:\a\Repo\Repo\src\Sample\Widget.cs",
                "/Users/runner/work/Repo/Repo/src/Sample/Gadget.cs",
                @"src\Sample\Widget.cs",
                widgetPath,
            ],
            cancellationToken).ConfigureAwait(false);

        await workspace.RunEndAsync(ActionDll, cancellationToken).ConfigureAwait(false);

        var filenames = ReadClassFilenames(reportPath);
        await Assert.That(filenames).IsEquivalentTo([widgetPath, widgetPath, gadgetPath, widgetPath, widgetPath]);
    }

    /// <summary>Verifies that End leaves unmatched external paths and outside-workspace paths unchanged.</summary>
    /// <param name="cancellationToken">Cancels the child process and file operations.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task EndLeavesOutsideWorkspaceOrMissingFilesUnchanged(CancellationToken cancellationToken)
    {
        using var outside = new TempWorkspace();
        var outsideFile = await outside.CreateSourceFileAsync("Outside.cs", cancellationToken).ConfigureAwait(false);
        using var workspace = new TempWorkspace();
        var traversal = Path.Combine("..", Path.GetFileName(outside.Root), "Outside.cs");
        const string externalNuGet = @"C:\Users\runneradmin\.nuget\packages\Example\1.0.0\Example.cs";
        var reportPath = await workspace.WriteReportAsync(
            "unchanged.cobertura.xml",
            [outsideFile, traversal, externalNuGet, string.Empty],
            cancellationToken).ConfigureAwait(false);

        await workspace.RunEndAsync(ActionDll, cancellationToken).ConfigureAwait(false);

        var filenames = ReadClassFilenames(reportPath);
        await Assert.That(filenames).IsEquivalentTo([outsideFile, traversal, externalNuGet, string.Empty]);
    }

    /// <summary>
    /// Verifies that End gathers the LCOV reports of every runner into the one file Sonar is told of, with each source file's path
    /// rewritten to the local workspace, and leaves out what an earlier end gathered.
    /// </summary>
    /// <param name="cancellationToken">Cancels the child process and file operations.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task EndGathersLcovReportsWithLocalPaths(CancellationToken cancellationToken)
    {
        using var workspace = new TempWorkspace();
        var module = await workspace.CreateSourceFileAsync(Path.Combine("src", SampleFolder, "Module.js"), cancellationToken).ConfigureAwait(false);
        var collected = Path.Combine("src", "TestResults", "collected");
        _ = await workspace.CreateFileAsync(
            Path.Combine(collected, "linux", "browser.lcov"),
            "SF:/home/runner/work/Repo/Repo/src/Sample/Module.js\nDA:1,2\nend_of_record\n"u8.ToArray(),
            cancellationToken).ConfigureAwait(false);
        _ = await workspace.CreateFileAsync(
            Path.Combine(collected, "windows", "browser.lcov"),
            "SF:D:\\a\\Repo\\Repo\\src\\Sample\\Module.js\nDA:1,0\nend_of_record\nSF:/elsewhere/Other.js\nDA:1,1\nend_of_record\n"u8.ToArray(),
            cancellationToken).ConfigureAwait(false);
        var gathered = await workspace.CreateFileAsync(GatheredLcov, "SF:stale.js\n"u8.ToArray(), cancellationToken).ConfigureAwait(false);

        await workspace.RunEndAsync(ActionDll, cancellationToken).ConfigureAwait(false);

        string[] expected =
        [
            $"SF:{module}", "DA:1,2", LcovEnd,
            $"SF:{module}", "DA:1,0", LcovEnd,
            "SF:/elsewhere/Other.js", "DA:1,1", LcovEnd,
        ];
        await Assert.That(await File.ReadAllLinesAsync(gathered, cancellationToken).ConfigureAwait(false)).IsEquivalentTo(expected);
    }

    /// <summary>Verifies that End writes the gathered file even when no test wrote an LCOV report, so Sonar finds the file it was told of.</summary>
    /// <param name="cancellationToken">Cancels the child process and file operations.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task EndWritesAnEmptyGatheredFileWithoutLcovReports(CancellationToken cancellationToken)
    {
        using var workspace = new TempWorkspace();

        await workspace.RunEndAsync(ActionDll, cancellationToken).ConfigureAwait(false);

        var gathered = Path.Combine(workspace.Root, GatheredLcov);
        await Assert.That(File.Exists(gathered)).IsTrue();
        await Assert.That(await File.ReadAllLinesAsync(gathered, cancellationToken).ConfigureAwait(false)).IsEmpty();
    }

    /// <summary>Verifies that End leaves Sonar only the files it can read: text that exists inside the analyzed folder.</summary>
    /// <param name="cancellationToken">Cancels the child process and file operations.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task EndLeavesOutFilesSonarCannotRead(CancellationToken cancellationToken)
    {
        using var workspace = new TempWorkspace();
        var project = Path.Combine("src", SampleFolder);
        var source = await workspace.CreateSourceFileAsync(Path.Combine(project, "Widget.cs"), cancellationToken).ConfigureAwait(false);
        var settings = await workspace.CreateFileAsync(Path.Combine(project, "settings.json"), "{}"u8.ToArray(), cancellationToken).ConfigureAwait(false);
        var utf16 = await workspace.CreateFileAsync(Path.Combine(project, "Legacy.resx"), [0xFF, 0xFE, (byte)'a', 0], cancellationToken).ConfigureAwait(false);
        var legacySource = await workspace.CreateFileAsync(Path.Combine(project, "Legacy.cs"), [0xE9], cancellationToken).ConfigureAwait(false);
        var font = await workspace.CreateFileAsync(Path.Combine(project, "Face.ttf.z"), [0x78, 0xDA, 0xFF], cancellationToken).ConfigureAwait(false);
        var readme = await workspace.CreateFileAsync("README.md", "Sample"u8.ToArray(), cancellationToken).ConfigureAwait(false);
        var missing = Path.Combine(workspace.Root, project, "obj", "NOTICES.md");
        var list = await workspace.WriteProjectAsync(Path.Combine(workspace.Root, project), [source, settings, utf16, legacySource, font, readme, missing], cancellationToken).ConfigureAwait(false);

        await workspace.RunEndAsync(ActionDll, cancellationToken).ConfigureAwait(false);

        await Assert.That(await File.ReadAllLinesAsync(list, cancellationToken).ConfigureAwait(false)).IsEquivalentTo([source, settings, utf16, legacySource]);
    }

    /// <summary>Verifies that files next to the source folder stay when a project is out there too, as the scanner then analyzes both.</summary>
    /// <param name="cancellationToken">Cancels the child process and file operations.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task EndKeepsOutsideFilesWhenAProjectIsOutside(CancellationToken cancellationToken)
    {
        using var workspace = new TempWorkspace();
        var readme = await workspace.CreateFileAsync("README.md", "Sample"u8.ToArray(), cancellationToken).ConfigureAwait(false);
        var list = await workspace.WriteProjectAsync(Path.Combine(workspace.Root, "samples"), [readme], cancellationToken).ConfigureAwait(false);

        await workspace.RunEndAsync(ActionDll, cancellationToken).ConfigureAwait(false);

        await Assert.That(await File.ReadAllLinesAsync(list, cancellationToken).ConfigureAwait(false)).IsEquivalentTo([readme]);
    }

    /// <summary>Finds the actions-common repository root from GITHUB_WORKSPACE, the working directory, or this file's path.</summary>
    /// <param name="sourceFile">Filled in by the compiler with this file's path.</param>
    /// <returns>The repository root path.</returns>
    /// <exception cref="DirectoryNotFoundException">The repository root could not be located.</exception>
    private static string FindRepositoryRoot([CallerFilePath] string sourceFile = "")
    {
        string?[] starts =
        [
            Environment.GetEnvironmentVariable("GITHUB_WORKSPACE"),
            Directory.GetCurrentDirectory(),
            Path.GetDirectoryName(sourceFile),
        ];

        foreach (var start in starts)
        {
            if (string.IsNullOrEmpty(start))
            {
                continue;
            }

            for (var current = new DirectoryInfo(start); current is not null; current = current.Parent)
            {
                if (File.Exists(Path.Combine(current.FullName, ActionScriptRelativePath)))
                {
                    return current.FullName;
                }
            }
        }

        throw new DirectoryNotFoundException("Could not find the actions-common repository root.");
    }

    /// <summary>Reads the filename attributes of every class element in a Cobertura report.</summary>
    /// <param name="reportPath">The Cobertura XML file.</param>
    /// <returns>The recorded filename values in document order.</returns>
    private static List<string> ReadClassFilenames(string reportPath)
    {
        List<string> filenames = [];
        foreach (var element in XDocument.Load(reportPath).Descendants("class"))
        {
            filenames.Add((string?)element.Attribute("filename") ?? string.Empty);
        }

        return filenames;
    }

    /// <summary>Owns a temporary workspace directory for testing Cobertura path rewriting.</summary>
    private sealed class TempWorkspace : IDisposable
    {
        /// <summary>Initializes a new instance of the <see cref="TempWorkspace"/> class.</summary>
        internal TempWorkspace() => Root = Directory.CreateTempSubdirectory("sonarcloud-ws-").FullName;

        /// <summary>Gets the full path of the temporary workspace.</summary>
        internal string Root { get; }

        /// <inheritdoc/>
        public void Dispose()
        {
            if (Directory.Exists(Root))
            {
                Directory.Delete(Root, recursive: true);
            }
        }

        /// <summary>Creates an empty C# file inside the workspace.</summary>
        /// <param name="relativePath">The workspace-relative file path.</param>
        /// <param name="cancellationToken">Cancels the file write.</param>
        /// <returns>The full path of the created file.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal Task<string> CreateSourceFileAsync(string relativePath, CancellationToken cancellationToken) =>
            CreateFileAsync(relativePath, "// sample"u8.ToArray(), cancellationToken);

        /// <summary>Creates a file inside the workspace.</summary>
        /// <param name="relativePath">The workspace-relative file path.</param>
        /// <param name="content">What the file holds.</param>
        /// <param name="cancellationToken">Cancels the file write.</param>
        /// <returns>The full path of the created file.</returns>
        internal async Task<string> CreateFileAsync(string relativePath, byte[] content, CancellationToken cancellationToken)
        {
            var fullPath = Path.Combine(Root, relativePath);
            _ = Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
            await File.WriteAllBytesAsync(fullPath, content, cancellationToken).ConfigureAwait(false);
            return fullPath;
        }

        /// <summary>
        /// Writes what the scanner records for one built project, in the folders its SonarQube.Integration.targets uses: where the
        /// project is, under out, and its files, under conf.
        /// </summary>
        /// <param name="projectFolder">The project's folder.</param>
        /// <param name="files">The project's files.</param>
        /// <param name="cancellationToken">Cancels the file writes.</param>
        /// <returns>The full path of the list of files.</returns>
        internal async Task<string> WriteProjectAsync(string projectFolder, string[] files, CancellationToken cancellationToken)
        {
            XNamespace scanner = "http://www.sonarsource.com/msbuild/integration/2015/1";
            var output = Path.Combine(Root, "src", ".sonarqube", "out", "0");
            _ = Directory.CreateDirectory(output);
            var info = new XDocument(new XElement(scanner + "ProjectInfo", new XElement(scanner + "FullPath", Path.Combine(projectFolder, "Sample.csproj"))));
            await File.WriteAllTextAsync(Path.Combine(output, "ProjectInfo.xml"), info.ToString(), cancellationToken).ConfigureAwait(false);
            var settings = Path.Combine(Root, "src", ".sonarqube", "conf", "0");
            _ = Directory.CreateDirectory(settings);
            var list = Path.Combine(settings, "FilesToAnalyze.txt");
            await File.WriteAllLinesAsync(list, files, cancellationToken).ConfigureAwait(false);
            return list;
        }

        /// <summary>Writes a minimal Cobertura report under TestResults/collected inside the workspace.</summary>
        /// <param name="fileName">The report file name.</param>
        /// <param name="classFiles">The class filename attributes to write.</param>
        /// <param name="cancellationToken">Cancels the file write.</param>
        /// <returns>The full path of the written Cobertura XML file.</returns>
        internal async Task<string> WriteReportAsync(string fileName, string[] classFiles, CancellationToken cancellationToken)
        {
            var directory = Path.Combine(Root, "src", "TestResults", "collected");
            _ = Directory.CreateDirectory(directory);
            var reportPath = Path.Combine(directory, fileName);
            var classes = new XElement("classes");
            foreach (var classFile in classFiles)
            {
                classes.Add(new XElement("class", new XAttribute("name", SampleFolder), new XAttribute("filename", classFile)));
            }

            var document = new XDocument(new XElement("coverage", new XElement("packages", new XElement("package", classes))));
            await File.WriteAllTextAsync(reportPath, document.ToString(), cancellationToken).ConfigureAwait(false);
            return reportPath;
        }

        /// <summary>Runs sonarcloud.dll end against the workspace's src directory.</summary>
        /// <param name="actionDll">The compiled sonarcloud.dll path.</param>
        /// <param name="cancellationToken">Cancels the process.</param>
        /// <returns>A task representing the asynchronous process execution.</returns>
        internal async Task RunEndAsync(string actionDll, CancellationToken cancellationToken)
        {
            _ = Directory.CreateDirectory(Path.Combine(Root, "src"));
            var start = new ProcessStartInfo("dotnet", [actionDll, "end", "src"]) { WorkingDirectory = Root, RedirectStandardOutput = true, RedirectStandardError = true };
            start.Environment["GITHUB_WORKSPACE"] = Root;
            start.Environment["PATH"] = Path.GetDirectoryName(Environment.ProcessPath)!;
            using var process = Process.Start(start)!;
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        }
    }
}
