#!/usr/bin/env -S dotnet run --file
#:property TargetFramework=net11.0
#:property PublishAot=false

// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Globalization;
using System.Text.Json;

return await Program.RunAsync(args).ConfigureAwait(false);

/// <summary>Boots an iOS simulator, runs a test project on it with dotnet test, then shuts the simulator down.</summary>
internal static partial class Program
{
    /// <summary>The exit code for missing or invalid arguments.</summary>
    private const int UsageError = 2;

    /// <summary>The exit code for a failed setup step.</summary>
    private const int SetupFailed = 1;

    /// <summary>The prefix of an iOS runtime identifier in simctl's device list.</summary>
    private const string IosRuntimePrefix = "com.apple.CoreSimulator.SimRuntime.iOS-";

    /// <summary>The device name prefix chosen when no device name is given.</summary>
    private const string DefaultDevicePrefix = "iPhone";

    /// <summary>The variable that tells the test project which simulator it runs on.</summary>
    private const string SimulatorVariable = "IOS_SIMULATOR_UDID";

    /// <summary>The simctl state of a running simulator.</summary>
    private const string BootedState = "Booted";

    /// <summary>The seconds the simulator gets to shut down.</summary>
    private const int ShutdownSeconds = 60;

    /// <summary>Runs the tests on a booted simulator.</summary>
    /// <param name="args">The test project, target framework, configuration, device name and boot timeout in seconds.</param>
    /// <returns>The process exit code.</returns>
    internal static async Task<int> RunAsync(string[] args)
    {
        if (args is not [var project, var framework, var configuration, var deviceName, var bootTimeout]
            || !int.TryParse(bootTimeout, NumberStyles.None, CultureInfo.InvariantCulture, out var bootSeconds))
        {
            Console.WriteLine("::error::Expected the project, framework, configuration, device name and boot timeout arguments.");
            return UsageError;
        }

        if (!OperatingSystem.IsMacOS())
        {
            Console.WriteLine("::error::The iOS simulator test needs a macOS runner.");
            return UsageError;
        }

        using var cancellation = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            cancellation.Cancel();
        };

        if (await FindSimulatorAsync(deviceName, cancellation.Token).ConfigureAwait(false) is not { } simulator)
        {
            Console.WriteLine($"::error::No available iOS simulator matches '{(deviceName is "" ? DefaultDevicePrefix : deviceName)}'.");
            return SetupFailed;
        }

        Console.WriteLine($"Using {simulator.Name} on iOS {simulator.Version} ({simulator.Udid}).");
        var booted = simulator.State != BootedState;
        try
        {
            if (!await BootAsync(simulator.Udid, TimeSpan.FromSeconds(bootSeconds), booted, cancellation.Token).ConfigureAwait(false))
            {
                return SetupFailed;
            }

            var workspace = Environment.GetEnvironmentVariable("GITHUB_WORKSPACE") ?? Directory.GetCurrentDirectory();
            return await TestAsync(Path.GetFullPath(project, workspace), framework, configuration, simulator.Udid, cancellation.Token).ConfigureAwait(false);
        }
        finally
        {
            if (booted)
            {
                using var shutdown = new CancellationTokenSource(TimeSpan.FromSeconds(ShutdownSeconds));
                _ = await RunStepAsync("Shut the simulator down", Simctl("shutdown", simulator.Udid), shutdown.Token).ConfigureAwait(false);
            }
        }
    }

    /// <summary>Finds an available simulator on the newest iOS runtime whose name matches.</summary>
    /// <param name="deviceName">The exact device name, or empty for the first iPhone.</param>
    /// <param name="cancellationToken">Cancels the lookup.</param>
    /// <returns>The simulator, or <see langword="null"/> when none matches.</returns>
    private static async Task<Simulator?> FindSimulatorAsync(string deviceName, CancellationToken cancellationToken)
    {
        using var list = JsonDocument.Parse(await ReadAsync(Simctl("list", "devices", "available", "--json"), cancellationToken).ConfigureAwait(false));
        Simulator? best = null;
        foreach (var runtime in list.RootElement.GetProperty("devices").EnumerateObject())
        {
            if (!TryParseIosVersion(runtime.Name, out var version) || (best is not null && version <= best.Version))
            {
                continue;
            }

            best = FindDevice(runtime.Value, deviceName, version) ?? best;
        }

        return best;
    }

    /// <summary>Finds the first device of one runtime whose name matches.</summary>
    /// <param name="devices">The runtime's devices.</param>
    /// <param name="deviceName">The exact device name, or empty for the first iPhone.</param>
    /// <param name="version">The runtime's iOS version.</param>
    /// <returns>The simulator, or <see langword="null"/> when none matches.</returns>
    private static Simulator? FindDevice(JsonElement devices, string deviceName, Version version)
    {
        foreach (var device in devices.EnumerateArray())
        {
            var name = device.GetProperty("name").GetString() ?? string.Empty;
            if (deviceName is "" ? !name.StartsWith(DefaultDevicePrefix, StringComparison.Ordinal) : name != deviceName)
            {
                continue;
            }

            return new(device.GetProperty("udid").GetString() ?? string.Empty, name, device.GetProperty("state").GetString() ?? string.Empty, version);
        }

        return null;
    }

    /// <summary>Builds a simctl command.</summary>
    /// <param name="arguments">The simctl arguments.</param>
    /// <returns>The command.</returns>
    private static ProcessStartInfo Simctl(params string[] arguments) => new("xcrun", ["simctl", .. arguments]);

    /// <summary>Reads the iOS version from a simctl runtime identifier such as com.apple.CoreSimulator.SimRuntime.iOS-26-0.</summary>
    /// <param name="runtime">The runtime identifier.</param>
    /// <param name="version">The iOS version.</param>
    /// <returns>Whether the runtime is an iOS runtime.</returns>
    private static bool TryParseIosVersion(string runtime, out Version version)
    {
        version = new();
        return runtime.StartsWith(IosRuntimePrefix, StringComparison.Ordinal)
            && Version.TryParse(runtime[IosRuntimePrefix.Length..].Replace('-', '.'), out version!);
    }

    /// <summary>Boots the simulator when it is not running and waits until it has finished booting.</summary>
    /// <param name="udid">The simulator.</param>
    /// <param name="timeout">How long the boot may take.</param>
    /// <param name="boot">Whether the simulator needs booting.</param>
    /// <param name="cancellationToken">Cancels the boot.</param>
    /// <returns>Whether the simulator booted in time.</returns>
    private static async Task<bool> BootAsync(string udid, TimeSpan timeout, bool boot, CancellationToken cancellationToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(timeout);
        try
        {
            return (!boot || await RunStepAsync("Boot the simulator", Simctl("boot", udid), deadline.Token).ConfigureAwait(false))
                && await RunStepAsync("Wait for the simulator to boot", Simctl("bootstatus", udid, "-b"), deadline.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            Console.WriteLine($"::error::The simulator did not boot within {timeout}.");
            return false;
        }
    }

    /// <summary>Runs dotnet test on the project with the simulator as its device.</summary>
    /// <param name="project">The test project.</param>
    /// <param name="framework">The iOS target framework to test.</param>
    /// <param name="configuration">The build configuration.</param>
    /// <param name="udid">The simulator.</param>
    /// <param name="cancellationToken">Cancels the run.</param>
    /// <returns>The dotnet test exit code.</returns>
    private static async Task<int> TestAsync(string project, string framework, string configuration, string udid, CancellationToken cancellationToken)
    {
        // The global.json nearest the working folder picks the test runner, so start beside the project.
        string[] arguments = ["test", "--project", project, "--framework", framework, "--configuration", configuration, "--device", udid];
        var start = new ProcessStartInfo("dotnet", arguments) { WorkingDirectory = Path.GetDirectoryName(project) ?? Directory.GetCurrentDirectory() };
        start.Environment[SimulatorVariable] = udid;
        var status = await Process.RunAsync(start, cancellationToken).ConfigureAwait(false);
        return status.ExitCode;
    }

    /// <summary>Runs a command and reads its output.</summary>
    /// <param name="start">The command to run.</param>
    /// <param name="cancellationToken">Cancels the command.</param>
    /// <returns>The output.</returns>
    /// <exception cref="InvalidOperationException">The command did not start or failed.</exception>
    private static async Task<string> ReadAsync(ProcessStartInfo start, CancellationToken cancellationToken)
    {
        start.RedirectStandardOutput = true;
        using var process = Process.Start(start) ?? throw new InvalidOperationException($"{start.FileName} did not start.");
        var output = await process.StandardOutput.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
        var status = await process.WaitForExitStatusAsync(cancellationToken).ConfigureAwait(false);
        return status.ExitCode == 0 ? output : throw new InvalidOperationException($"{start.FileName} failed with exit code {status.ExitCode}.");
    }

    /// <summary>Runs one command in a log group and reports a failure.</summary>
    /// <param name="title">The log group title.</param>
    /// <param name="start">The command to run.</param>
    /// <param name="cancellationToken">Cancels the command.</param>
    /// <returns>Whether the command exited with 0.</returns>
    private static async Task<bool> RunStepAsync(string title, ProcessStartInfo start, CancellationToken cancellationToken)
    {
        Console.WriteLine($"::group::{title}");
        var status = await Process.RunAsync(start, cancellationToken).ConfigureAwait(false);
        Console.WriteLine("::endgroup::");
        if (status.ExitCode != 0)
        {
            Console.WriteLine($"::error::{title} failed with exit code {status.ExitCode}.");
        }

        return status.ExitCode == 0;
    }

    /// <summary>An available simulator.</summary>
    /// <param name="Udid">The simulator's identifier.</param>
    /// <param name="Name">The device name.</param>
    /// <param name="State">The simctl state, such as Shutdown or Booted.</param>
    /// <param name="Version">The iOS version of its runtime.</param>
    private sealed record Simulator(string Udid, string Name, string State, Version Version);
}
