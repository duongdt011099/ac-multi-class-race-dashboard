using System.Net;
using System.Net.Http.Json;

namespace MulticlassRace.Services.Online;

/// <summary>
/// Brings a joined driver's game folder in line with the host's for everything the race needs (the track and
/// the cars on the grid): it asks the host's lobby for each item's list of files, compares it with what is on
/// this PC (path and size), and downloads only the files that are missing or different. Files are written next
/// to their final place first and only moved in once complete, so a dropped download never leaves a
/// half-written file where the game would read it.
/// </summary>
public sealed class LobbyContentDownloader : IDisposable
{
    public const string TokenHeader = "X-Lobby-Token";

    /// <summary>Suffix of files that are still downloading.</summary>
    public const string PartialSuffix = ".mcr-download";

    private static readonly TimeSpan ReportInterval = TimeSpan.FromMilliseconds(700);

    private readonly IGameContentFolders _folders;
    private readonly ILogger<LobbyContentDownloader> _logger;
    private readonly HttpClient _http;

    public LobbyContentDownloader(IGameContentFolders folders, ILogger<LobbyContentDownloader> logger, HttpMessageHandler? handler = null)
    {
        _folders = folders;
        _logger = logger;

        // No overall timeout: a big track over a slow link takes as long as it takes; each call is cancelled on its own.
        _http = new HttpClient(handler ?? new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(10) })
        {
            Timeout = Timeout.InfiniteTimeSpan
        };
    }

    public static string ManifestPath(string kind, string id) => $"/content/{kind}/manifest?id={Uri.EscapeDataString(id)}";

    public static string FilePath(string kind, string id, string path) =>
        $"/content/{kind}/file?id={Uri.EscapeDataString(id)}&path={Uri.EscapeDataString(path)}";

    /// <summary>
    /// Makes sure every item is on this PC. Progress goes to <paramref name="report"/> as it happens; the final
    /// report is Ready or Failed (nothing is reported after a cancel).
    /// </summary>
    public async Task SyncAsync(Uri lobby, string token, IReadOnlyList<LobbyContentItem> items, Func<LobbyContentReport, Task> report, CancellationToken cancel)
    {
        var key = LobbyContentItem.KeyOf(items);

        Task Report(ContentSyncState state, long done = 0, long total = 0, string? error = null) =>
            report(new LobbyContentReport(key, state, done, total, error));

        if (items.Count == 0)
        {
            // No track picked and no cars yet: nothing to fetch.
            await Report(ContentSyncState.Ready);
            return;
        }

        LobbyContentItem? current = null;

        try
        {
            await Report(ContentSyncState.Checking);

            var contentRoot = await _folders.GetContentRootAsync();

            if (contentRoot is null)
            {
                await Report(ContentSyncState.Failed, error: "The Assetto Corsa folder is not set up on this PC.");
                return;
            }

            var needed = new List<(LobbyContentItem Item, LobbyContentFile File, string FullPath)>();

            foreach (var item in items)
            {
                current = item;

                if (!LobbyContentRules.IsKnownKind(item.Kind) || !LobbyContentRules.IsSafeId(item.Id))
                {
                    await Report(ContentSyncState.Failed, error: $"{Describe(item)} has a name this dashboard cannot use as a folder.");
                    return;
                }

                var manifest = await GetManifestAsync(lobby, token, item, cancel);

                if (manifest is null)
                {
                    await Report(ContentSyncState.Failed, error: $"The host does not have the files of {Describe(item)}.");
                    return;
                }

                var folder = Path.Combine(contentRoot, item.Kind, item.Id);

                foreach (var file in manifest.Files)
                {
                    if (!LobbyContentRules.IsAllowedFile(file.Path) || !LobbyContentRules.TryResolve(folder, file.Path, out var fullPath)
                        || file.Size < 0 || LobbyContentRules.PassesThroughLink(folder, fullPath))
                    {
                        // A host that sends a file it should not is skipped over, never trusted.
                        _logger.LogWarning("Skipped unsafe file {Path} of {Kind}/{Id} offered by the lobby host", file.Path, item.Kind, item.Id);
                        continue;
                    }

                    var local = new FileInfo(fullPath);

                    if (!local.Exists || local.Length != file.Size)
                    {
                        needed.Add((item, file, fullPath));
                    }
                }
            }

            current = null;
            var total = needed.Sum(n => n.File.Size);

            if (needed.Count == 0)
            {
                await Report(ContentSyncState.Ready);
                return;
            }

            long done = 0;
            var lastReport = DateTime.MinValue;
            await Report(ContentSyncState.Downloading, 0, total);

            foreach (var (item, file, fullPath) in needed)
            {
                current = item;
                await DownloadFileAsync(lobby, token, item, file, fullPath, async chunk =>
                {
                    done += chunk;

                    if (DateTime.UtcNow - lastReport >= ReportInterval)
                    {
                        lastReport = DateTime.UtcNow;
                        await Report(ContentSyncState.Downloading, done, total);
                    }
                }, cancel);
            }

            await Report(ContentSyncState.Ready, total, total);
            _logger.LogInformation("Downloaded {Count} files ({Bytes} bytes) from the lobby host for {Key}", needed.Count, total, key);
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Downloading {Kind}/{Id} from the lobby host failed", current?.Kind, current?.Id);
            await Report(ContentSyncState.Failed, error: Describe(ex));
        }
    }

    private static string Describe(LobbyContentItem item) =>
        $"{(item.Kind == LobbyContentRules.CarsFolder ? "the car" : "the track")} {item.Name ?? item.Id}";

    private async Task<LobbyContentManifest?> GetManifestAsync(Uri lobby, string token, LobbyContentItem item, CancellationToken cancel)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(lobby, ManifestPath(item.Kind, item.Id)));
        request.Headers.Add(TokenHeader, token);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));

        using var response = await _http.SendAsync(request, timeout.Token);

        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<LobbyContentManifest>(timeout.Token);
    }

    private async Task DownloadFileAsync(Uri lobby, string token, LobbyContentItem item, LobbyContentFile file, string fullPath,
        Func<int, Task> progress, CancellationToken cancel)
    {
        var partial = fullPath + PartialSuffix;
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(lobby, FilePath(item.Kind, item.Id, file.Path)));
            request.Headers.Add(TokenHeader, token);
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancel);
            response.EnsureSuccessStatusCode();

            long written = 0;

            await using (var source = await response.Content.ReadAsStreamAsync(cancel))
            await using (var target = new FileStream(partial, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                var buffer = new byte[81920];
                int read;

                while ((read = await source.ReadAsync(buffer, cancel)) > 0)
                {
                    written += read;

                    if (written > file.Size)
                    {
                        throw new InvalidDataException($"The host sent more of {file.Path} than it said it would.");
                    }

                    await target.WriteAsync(buffer.AsMemory(0, read), cancel);
                    await progress(read);
                }
            }

            if (written != file.Size)
            {
                throw new InvalidDataException($"{file.Path} arrived incomplete.");
            }

            File.Move(partial, fullPath, overwrite: true);
        }
        finally
        {
            TryDelete(partial);
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private static string Describe(Exception ex) => ex switch
    {
        HttpRequestException => "Lost the connection to the host while downloading.",
        IOException io when io.HResult == unchecked((int)0x80070070) => "There is not enough disk space for the race's files.",
        UnauthorizedAccessException => "Windows did not allow writing into the Assetto Corsa folder.",
        InvalidDataException => ex.Message,
        OperationCanceledException => "The host stopped answering.",
        _ => $"The download failed: {ex.Message}"
    };

    public void Dispose() => _http.Dispose();
}
