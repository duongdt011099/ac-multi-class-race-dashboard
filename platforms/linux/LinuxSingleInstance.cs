using System.Net.Sockets;
using MulticlassRace.Platform;

namespace MulticlassRace.Platforms.Linux;

/// <summary>
/// Keeps a second copy from running next to the first one. The claim is a locked file, which the kernel unlocks
/// when the process ends, however it ends. A copy that finds it locked connects to the first one's socket, which
/// is how that one learns that it should show the dashboard, and exits.
/// </summary>
internal sealed class LinuxSingleInstance : ISingleInstance
{
    private readonly FileStream _lock;
    private readonly Socket _socket;
    private readonly string _socketPath;

    private LinuxSingleInstance(FileStream claim, Socket socket, string socketPath)
    {
        _lock = claim;
        _socket = socket;
        _socketPath = socketPath;
    }

    public static LinuxSingleInstance? TryClaimOrHandOver(string directory)
    {
        var socketPath = Path.Combine(directory, "show.sock");
        FileStream claim;

        try
        {
            claim = new FileStream(Path.Combine(directory, "instance.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (IOException)
        {
            AskToShow(socketPath);
            return null;
        }

        // Left behind by a copy that was killed. Nobody else can be using it: the lock is ours.
        File.Delete(socketPath);

        var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        socket.Bind(new UnixDomainSocketEndPoint(socketPath));

        // From here on a request waits in line until someone listens for it.
        socket.Listen();

        return new LinuxSingleInstance(claim, socket, socketPath);
    }

    public void ListenForShowRequests(Action onShowRequested) => _ = Task.Run(async () =>
    {
        try
        {
            while (true)
            {
                using var request = await _socket.AcceptAsync();
                onShowRequested();
            }
        }
        catch (Exception ex) when (ex is SocketException or ObjectDisposedException)
        {
            // The app is closing.
        }
    });

    public void Dispose()
    {
        _socket.Dispose();
        File.Delete(_socketPath);
        _lock.Dispose();
    }

    private static void AskToShow(string socketPath)
    {
        try
        {
            using var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            socket.Connect(new UnixDomainSocketEndPoint(socketPath));
        }
        catch (SocketException)
        {
            Console.Error.WriteLine("The dashboard is already running, but did not answer.");
        }
    }
}
