namespace MulticlassRace.Services.Career;

/// <summary>Tells an open career page that the import worker saved a result. Singleton: the worker has no circuit.</summary>
public sealed class CareerChangeNotifier
{
    public event Action<Models.SessionType>? Imported;

    public void NotifyImported(Models.SessionType sessionType)
    {
        foreach (var handler in Imported?.GetInvocationList().Cast<Action<Models.SessionType>>() ?? [])
        {
            try
            {
                handler(sessionType);
            }
            catch
            {
                // A disconnected UI subscriber must not turn a successful import into a failure.
            }
        }
    }
}
