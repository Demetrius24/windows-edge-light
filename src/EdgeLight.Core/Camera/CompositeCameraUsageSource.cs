namespace EdgeLight.Core.Camera;

/// <summary>
/// Об'єднує кілька джерел. Активність будь-якого запису означає «камера в роботі».
/// </summary>
public sealed class CompositeCameraUsageSource : ICameraUsageSource, IDisposable
{
    private readonly ICameraUsageSource[] _sources;

    public CompositeCameraUsageSource(params ICameraUsageSource[] sources) => _sources = sources;

    public CameraUsageSnapshot Read()
    {
        var entries = new List<CameraUsageEntry>();
        foreach (var source in _sources)
        {
            try
            {
                entries.AddRange(source.Read().Entries);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                Console.Error.WriteLine($"[warn] source {source.GetType().Name} failed: {ex.GetType().Name}: {ex.Message}");
            }
        }

        return new CameraUsageSnapshot(DateTimeOffset.UtcNow, entries);
    }

    public void Dispose()
    {
        foreach (var source in _sources)
        {
            if (source is IDisposable disposable) disposable.Dispose();
        }
    }
}
