#:property PublishAot=false
// .NET 10 file-based development launcher. No additional packages or shell are required.
using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;

if (args.Length != 8)
{
    Console.Error.WriteLine("Use make run [PROFILE=http] [OPEN_BROWSER=0] [CHROME_PATH=path-to-chrome] [URLS=http://localhost:5094].");
    return 1;
}

try
{
    return await RunAsync(args);
}
catch (Exception exception) when (exception is IOException or JsonException or InvalidOperationException or Win32Exception)
{
    Console.Error.WriteLine($"Cannot launch the API: {exception.Message}");
    return 1;
}

static async Task<int> RunAsync(string[] arguments)
{
    string project = Path.GetFullPath(arguments[1]);
    string profileName = arguments[3];
    bool openBrowser = arguments[5] switch
    {
        "1" or "true" => true,
        "0" or "false" => false,
        _ => throw new InvalidOperationException("OPEN_BROWSER must be 1 or 0.")
    };
    string settingsPath = Path.Combine(Path.GetDirectoryName(project)!, "Properties", "launchSettings.json");
    using JsonDocument settings = JsonDocument.Parse(File.ReadAllText(settingsPath), new JsonDocumentOptions
    {
        AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip
    });
    var matches = settings.RootElement.GetProperty("profiles").EnumerateObject()
        .Where(profile => profile.Name.Equals(profileName, StringComparison.OrdinalIgnoreCase)).ToArray();
    if (matches.Length != 1 || matches[0].Value.GetProperty("commandName").GetString() != "Project")
        throw new InvalidOperationException($"Launch profile '{profileName}' must identify one Project profile in {settingsPath}.");

    JsonElement profile = matches[0].Value;
    string urls = !string.IsNullOrWhiteSpace(arguments[7]) ? arguments[7] : profile.GetProperty("applicationUrl").GetString() ?? "";
    string[] addresses = urls
        .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    string address = addresses.FirstOrDefault(value => value.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        ?? addresses.FirstOrDefault() ?? throw new InvalidOperationException("The launch profile needs an applicationUrl.");
    if (!Uri.TryCreate(address, UriKind.Absolute, out Uri? baseUri) || !baseUri.IsLoopback ||
        baseUri.Scheme is not ("http" or "https"))
        throw new InvalidOperationException("The Swagger launcher requires a local HTTP or HTTPS applicationUrl.");
    string launchPath = profile.TryGetProperty("launchUrl", out var launchUrl) ? launchUrl.GetString() ?? "swagger" : "swagger";
    var swagger = new Uri(baseUri, launchPath);

    var start = new ProcessStartInfo(arguments[0])
    {
        UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true,
        WorkingDirectory = Path.GetDirectoryName(project)!
    };
    if (profile.TryGetProperty("environmentVariables", out var variables))
        foreach (var variable in variables.EnumerateObject())
            start.Environment[variable.Name] = Environment.ExpandEnvironmentVariables(variable.Value.GetString() ?? "");
    start.Environment["DOTNET_LAUNCH_PROFILE"] = profileName;
    start.Environment["Serilog__MinimumLevel__Override__Microsoft.Hosting.Lifetime"] = "Information";
    // Run the built API directly so the supervised child is the server, not a dotnet-run proxy.
    // Ask MSBuild for the output path instead of hardcoding a framework or assembly name.
    string assembly = await GetAssemblyPathAsync(arguments[0], project, arguments[2]);
    foreach (string argument in new[] { assembly, "--environment", arguments[4], "--urls", urls })
        start.ArgumentList.Add(argument);

    var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    using var stopping = new CancellationTokenSource();
    using var api = new Process { StartInfo = start };
    ConsoleCancelEventHandler cancel = (_, eventArgs) =>
    {
        // The API also receives Ctrl+C. Give it time to shut down and flush logs.
        eventArgs.Cancel = true;
        stopping.Cancel();
    };
    api.Start();
    Console.WriteLine($"API process ID: {api.Id} ({Path.GetFileName(assembly)})");
    Console.CancelKeyPress += cancel;
    Task stdout = ForwardAsync(api.StandardOutput, Console.Out);
    Task stderr = ForwardAsync(api.StandardError, Console.Error);
    Task exited = api.WaitForExitAsync();
    try
    {
        if (openBrowser)
        {
            Task first = await Task.WhenAny(ready.Task, exited).WaitAsync(stopping.Token);
            if (first == ready.Task && !api.HasExited && !stopping.IsCancellationRequested)
            {
                try { await OpenChromeAsync(swagger, arguments[6]); }
                catch (Exception exception) when (exception is Win32Exception or InvalidOperationException or IOException)
                {
                    Console.Error.WriteLine($"Chrome could not be opened: {exception.Message}");
                    Console.Error.WriteLine($"The API is still running. Open {swagger} manually, or set CHROME_PATH to the Chrome executable.");
                }
            }
        }
        await exited.WaitAsync(stopping.Token);
        return api.ExitCode;
    }
    catch (OperationCanceledException) when (stopping.IsCancellationRequested)
    {
        try { await exited.WaitAsync(TimeSpan.FromSeconds(5)); }
        catch (TimeoutException) { /* Finally stops any process still alive. */ }
        return 0;
    }
    finally
    {
        if (!api.HasExited) api.Kill(entireProcessTree: true);
        await exited;
        await Task.WhenAll(stdout, stderr);
        Console.CancelKeyPress -= cancel;
    }

    async Task ForwardAsync(StreamReader source, TextWriter destination)
    {
        while (await source.ReadLineAsync() is { } line)
        {
            await destination.WriteLineAsync(line);
            // Follow this child process's readiness, not an unrelated server on the same port.
            if (line.Contains("Now listening on:", StringComparison.Ordinal) && line.Contains(address, StringComparison.Ordinal))
                ready.TrySetResult();
        }
    }
}

static async Task<string> GetAssemblyPathAsync(string dotnet, string project, string configuration)
{
    var start = new ProcessStartInfo(dotnet) { UseShellExecute = false, RedirectStandardOutput = true };
    foreach (string argument in new[] { "msbuild", project, "-getProperty:TargetPath", $"-property:Configuration={configuration}", "-verbosity:quiet" })
        start.ArgumentList.Add(argument);
    using var query = Process.Start(start) ?? throw new InvalidOperationException("Could not read the project's output path.");
    string path = (await query.StandardOutput.ReadToEndAsync()).Trim();
    await query.WaitForExitAsync();
    if (query.ExitCode != 0 || !File.Exists(path))
        throw new InvalidOperationException("The API assembly could not be found. Run make build first.");
    return path;
}

static async Task OpenChromeAsync(Uri url, string configuredPath)
{
    var start = new ProcessStartInfo { UseShellExecute = false };
    bool useMacLauncher = string.IsNullOrWhiteSpace(configuredPath) && OperatingSystem.IsMacOS();
    if (!string.IsNullOrWhiteSpace(configuredPath)) start.FileName = configuredPath;
    else if (useMacLauncher)
    {
        start.FileName = "/usr/bin/open";
        start.ArgumentList.Add("-a");
        start.ArgumentList.Add("Google Chrome");
    }
    else if (OperatingSystem.IsWindows())
    {
        start.FileName = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)
        }.Select(folder => Path.Combine(folder, "Google", "Chrome", "Application", "chrome.exe"))
            .FirstOrDefault(File.Exists) ?? throw new InvalidOperationException("Google Chrome is not installed in a standard location.");
    }
    else
    {
        start.FileName = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)
            .SelectMany(folder => new[] { Path.Combine(folder, "google-chrome"), Path.Combine(folder, "google-chrome-stable") })
            .FirstOrDefault(File.Exists) ?? throw new InvalidOperationException("Google Chrome was not found on PATH.");
    }
    start.ArgumentList.Add(url.AbsoluteUri);
    using var browser = Process.Start(start) ?? throw new InvalidOperationException("Chrome did not start.");
    // 'open' hands the URL to macOS and exits; Chrome itself may stay open indefinitely.
    if (useMacLauncher)
    {
        await browser.WaitForExitAsync();
        if (browser.ExitCode != 0) throw new InvalidOperationException("macOS could not open Google Chrome.");
    }
    Console.WriteLine($"Opening Swagger in Chrome: {url}");
}
