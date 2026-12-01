using System.Diagnostics;
using MulticlassRace.Builders;
using MulticlassRace.Services.AssettoCorsa;

namespace MulticlassRace.Services.Online;

/// <summary>Assetto Corsa's own race server, run on the host's PC for a race from the lobby.</summary>
public interface IOnlineRaceServer
{
    bool IsRunning { get; }

    /// <summary>Raised when the server stops by itself (the race is over, or it crashed): null, or what went wrong.</summary>
    event Action<string?>? Exited;

    /// <summary>
    /// Raised with the path of each result file the server writes while it runs (one per session, when the session
    /// ends), and of any written but not reported yet when it stops.
    /// </summary>
    event Action<string>? ResultWritten;

    /// <summary>Writes the race's config, starts acServer.exe and waits until drivers can connect. Throws with a reason it can show.</summary>
    Task StartAsync(AcServerRace race, CancellationToken cancellationToken = default);

    Task StopAsync();
}

/// <summary>
/// Runs acServer.exe from the game's "server" folder with config files of its own (the server takes their paths on
/// the command line), so the host's own server setup there is left alone. The server only reads the cars' and track's
/// physics files, from its own "content" folder; the ones this race needs are copied there first, as the game's
/// server manager does.
/// </summary>
public sealed class OnlineRaceServer(AssettoCorsaPathResolver resolver, ILogger<OnlineRaceServer> logger) : IOnlineRaceServer, IDisposable
{
    private static readonly TimeSpan StartTimeout = TimeSpan.FromSeconds(30);

    private readonly SemaphoreSlim _gate = new(1, 1);
    private Process? _process;
    private bool _stopping;
    private string? _logPath;
    private readonly object _resultsGate = new();
    private readonly HashSet<string> _reported = new(StringComparer.OrdinalIgnoreCase);
    private FileSystemWatcher? _watcher;
    private string? _resultsFolder;
    private DateTime _resultsSinceUtc;

    /// <summary>Where the config files and the server's log go.</summary>
    public string WorkFolder { get; init; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "EnduranceRaceDashboard",
        $"online-server{MulticlassRace.Infrastructure.AppInstance.FileSuffix}");

    public bool IsRunning => _process is { HasExited: false };

    public event Action<string?>? Exited;

    public event Action<string>? ResultWritten;

    public async Task StartAsync(AcServerRace race, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);

        try
        {
            await StopLockedAsync();

            var location = await resolver.GetAsync();

            if (!location.IsConfigured)
            {
                throw new InvalidOperationException("The Assetto Corsa folder is not configured. Reinstall the dashboard and point it at the game.");
            }

            var serverFolder = Path.Combine(location.Path!, "server");
            var executable = Path.Combine(serverFolder, "acServer.exe");

            if (!File.Exists(executable))
            {
                throw new InvalidOperationException(
                    "Assetto Corsa's race server (server\\acServer.exe in the game folder) is missing. Verify the game files in Steam.");
            }

            CopyServerContent(Path.Combine(location.Path!, "content"), Path.Combine(serverFolder, "content"), race);

            Directory.CreateDirectory(WorkFolder);
            var configPath = Path.Combine(WorkFolder, "server_cfg.ini");
            var entryListPath = Path.Combine(WorkFolder, "entry_list.ini");
            await File.WriteAllTextAsync(configPath, AcServerConfigBuilder.BuildServerConfig(race), cancellationToken);
            await File.WriteAllTextAsync(entryListPath, AcServerConfigBuilder.BuildEntryList(race.Entries), cancellationToken);
            _logPath = Path.Combine(WorkFolder, "server.log");
            WatchResults(Path.Combine(serverFolder, "results"));

            var info = new ProcessStartInfo(executable)
            {
                WorkingDirectory = serverFolder,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            info.ArgumentList.Add("-c");
            info.ArgumentList.Add(configPath);
            info.ArgumentList.Add("-e");
            info.ArgumentList.Add(entryListPath);

            var log = new StreamWriter(_logPath, append: false) { AutoFlush = true };
            var process = new Process { StartInfo = info, EnableRaisingEvents = true };
            process.OutputDataReceived += (_, e) => WriteLog(log, e.Data);
            process.ErrorDataReceived += (_, e) => WriteLog(log, e.Data);
            process.Exited += (_, _) => OnExited(process, log);

            if (!process.Start())
            {
                log.Dispose();
                StopWatchingResults(sweep: false);
                throw new InvalidOperationException("Windows did not start Assetto Corsa's race server.");
            }

            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            _stopping = false;
            _process = process;
            logger.LogInformation("Started acServer (pid {Pid}) on TCP {Tcp}, HTTP {Http}", process.Id, race.TcpPort, race.HttpPort);

            try
            {
                await WaitUntilUpAsync(process, race.HttpPort, cancellationToken);
            }
            catch
            {
                await StopLockedAsync();
                throw;
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task StopAsync()
    {
        await _gate.WaitAsync();

        try
        {
            await StopLockedAsync();
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task StopLockedAsync()
    {
        var process = _process;
        _process = null;

        if (process is null)
        {
            StopWatchingResults(sweep: false);
            return;
        }

        _stopping = true;

        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Stopping acServer failed");
        }
        finally
        {
            process.Dispose();
            StopWatchingResults(sweep: true);
        }
    }

    /// <summary>The server answers on its HTTP port once it has loaded the race; if it exits first, its log says why.</summary>
    private async Task WaitUntilUpAsync(Process process, int httpPort, CancellationToken cancellationToken)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(2) };
        var deadline = DateTime.UtcNow + StartTimeout;

        while (DateTime.UtcNow < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (process.HasExited)
            {
                throw new InvalidOperationException($"The race server stopped while starting. {DescribeFailure()}".Trim());
            }

            try
            {
                using var response = await http.GetAsync($"http://127.0.0.1:{httpPort}/INFO", cancellationToken);

                if (response.IsSuccessStatusCode)
                {
                    return;
                }
            }
            catch (HttpRequestException)
            {
            }
            catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
            }

            await Task.Delay(250, cancellationToken);
        }

        throw new InvalidOperationException($"The race server did not start within {StartTimeout.TotalSeconds:0} seconds. {DescribeFailure()}".Trim());
    }

    /// <summary>The last lines of the server's log that look like an error, to tell the host what went wrong.</summary>
    private string DescribeFailure()
    {
        try
        {
            if (_logPath is null || !File.Exists(_logPath))
            {
                return string.Empty;
            }

            using var stream = new FileStream(_logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var reader = new StreamReader(stream);
            var lines = reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var problem = lines.LastOrDefault(l => l.Contains("error", StringComparison.OrdinalIgnoreCase)
                                                   || l.Contains("not found", StringComparison.OrdinalIgnoreCase)
                                                   || l.Contains("panic", StringComparison.OrdinalIgnoreCase)
                                                   || l.Contains("bind", StringComparison.OrdinalIgnoreCase));
            return problem is null ? $"See {_logPath}." : $"It said: \"{problem}\". See {_logPath}.";
        }
        catch (IOException)
        {
            return string.Empty;
        }
    }

    private void OnExited(Process process, StreamWriter log)
    {
        try
        {
            log.Dispose();
        }
        catch (Exception)
        {
            // Output may still be draining; the log is best effort.
        }

        if (_stopping || !ReferenceEquals(process, _process))
        {
            return;
        }

        _process = null;
        StopWatchingResults(sweep: true);
        var code = SafeExitCode(process);
        logger.LogInformation("acServer exited with code {Code}", code);

        try
        {
            Exited?.Invoke(code == 0 ? null : $"The race server stopped unexpectedly (exit code {code}). {DescribeFailure()}".Trim());
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Handling the race server's exit failed");
        }
    }

    /// <summary>The server writes a result file into its "results" folder each time a session ends.</summary>
    private void WatchResults(string folder)
    {
        lock (_resultsGate)
        {
            StopWatchingResultsLocked();
            Directory.CreateDirectory(folder);
            _resultsFolder = folder;
            _resultsSinceUtc = DateTime.UtcNow.AddSeconds(-2);
            _reported.Clear();

            try
            {
                var watcher = new FileSystemWatcher(folder, "*.json") { NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite };
                watcher.Created += (_, e) => ReportResult(e.FullPath);
                watcher.Changed += (_, e) => ReportResult(e.FullPath);
                watcher.Renamed += (_, e) => ReportResult(e.FullPath);
                watcher.EnableRaisingEvents = true;
                _watcher = watcher;
            }
            catch (Exception ex) when (ex is IOException or ArgumentException or PlatformNotSupportedException)
            {
                // The sweep when the server stops still finds the files.
                logger.LogDebug(ex, "Watching the race server's results failed");
            }
        }
    }

    /// <summary>Stops watching; with <paramref name="sweep"/>, first reports any result written since the start and missed.</summary>
    private void StopWatchingResults(bool sweep)
    {
        List<string> missed = new();

        lock (_resultsGate)
        {
            if (sweep && _resultsFolder is { } folder && Directory.Exists(folder))
            {
                try
                {
                    missed = new DirectoryInfo(folder).EnumerateFiles("*.json")
                        .Where(f => f.LastWriteTimeUtc >= _resultsSinceUtc && !_reported.Contains(f.FullName))
                        .OrderBy(f => f.LastWriteTimeUtc)
                        .Select(f => f.FullName)
                        .ToList();
                }
                catch (IOException ex)
                {
                    logger.LogDebug(ex, "Listing the race server's results failed");
                }
            }

            StopWatchingResultsLocked();
        }

        foreach (var path in missed)
        {
            ReportResult(path, force: true);
        }
    }

    private void StopWatchingResultsLocked()
    {
        _watcher?.Dispose();
        _watcher = null;
    }

    private void ReportResult(string path, bool force = false)
    {
        lock (_resultsGate)
        {
            if ((_watcher is null && !force) || !_reported.Add(path))
            {
                return;
            }
        }

        try
        {
            ResultWritten?.Invoke(path);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Handling a race result failed");
        }
    }

    private static int SafeExitCode(Process process)
    {
        try
        {
            return process.ExitCode;
        }
        catch (InvalidOperationException)
        {
            return -1;
        }
    }

    private static void WriteLog(StreamWriter log, string? line)
    {
        if (line is null)
        {
            return;
        }

        try
        {
            log.WriteLine(line);
        }
        catch (ObjectDisposedException)
        {
        }
    }

    /// <summary>
    /// The files the server checks drivers against: each car's data.acd (or its unpacked data folder) and the track
    /// layout's data folder and models list. Only what is missing or changed is copied.
    /// </summary>
    internal static void CopyServerContent(string gameContent, string serverContent, AcServerRace race)
    {
        foreach (var car in race.Entries.Select(e => e.Car).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!LobbyContentRules.IsSafeId(car))
            {
                continue;
            }

            var source = Path.Combine(gameContent, LobbyContentRules.CarsFolder, car);
            var target = Path.Combine(serverContent, LobbyContentRules.CarsFolder, car);
            var acd = Path.Combine(source, "data.acd");

            if (File.Exists(acd))
            {
                CopyIfChanged(acd, Path.Combine(target, "data.acd"));
            }
            else if (Directory.Exists(Path.Combine(source, "data")))
            {
                CopyFolder(Path.Combine(source, "data"), Path.Combine(target, "data"));
            }
        }

        var track = race.Settings.TrackId;

        if (track is null || !LobbyContentRules.IsSafeId(track))
        {
            return;
        }

        var layout = race.Settings.LayoutId;
        var trackSource = Path.Combine(gameContent, LobbyContentRules.TracksFolder, track);
        var trackTarget = Path.Combine(serverContent, LobbyContentRules.TracksFolder, track);

        if (!string.IsNullOrWhiteSpace(layout) && LobbyContentRules.IsSafeId(layout))
        {
            CopyFolder(Path.Combine(trackSource, layout, "data"), Path.Combine(trackTarget, layout, "data"));
            CopyIfExists(Path.Combine(trackSource, $"models_{layout}.ini"), Path.Combine(trackTarget, $"models_{layout}.ini"));
        }
        else
        {
            CopyFolder(Path.Combine(trackSource, "data"), Path.Combine(trackTarget, "data"));
            CopyIfExists(Path.Combine(trackSource, "models.ini"), Path.Combine(trackTarget, "models.ini"));
        }
    }

    private static void CopyFolder(string source, string target)
    {
        if (!Directory.Exists(source))
        {
            return;
        }

        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            CopyIfChanged(file, Path.Combine(target, Path.GetRelativePath(source, file)));
        }
    }

    private static void CopyIfExists(string source, string target)
    {
        if (File.Exists(source))
        {
            CopyIfChanged(source, target);
        }
    }

    private static void CopyIfChanged(string source, string target)
    {
        var from = new FileInfo(source);
        var to = new FileInfo(target);

        if (to.Exists && to.Length == from.Length && to.LastWriteTimeUtc == from.LastWriteTimeUtc)
        {
            return;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.Copy(source, target, overwrite: true);
        File.SetLastWriteTimeUtc(target, from.LastWriteTimeUtc);
    }

    public void Dispose()
    {
        try
        {
            StopAsync().GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "Stopping the race server on shutdown failed");
        }
    }
}
