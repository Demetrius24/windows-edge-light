namespace EdgeLight.Core.Camera;

public sealed class CameraMonitorOptions
{
    /// <summary>Скільки «камера ввімкнена» має триматися, щоб показати рамку.</summary>
    public TimeSpan StartDebounce { get; init; } = TimeSpan.FromMilliseconds(300);

    /// <summary>
    /// Скільки «камера вимкнена» має триматися, щоб прибрати рамку.
    /// Довше за старт: застосунки часто відпускають камеру на мить між вікнами.
    /// </summary>
    public TimeSpan StopDebounce { get; init; } = TimeSpan.FromMilliseconds(800);
}

public sealed record CameraActivityEvent(
    DateTimeOffset At,
    bool IsActive,
    TimeSpan Debounce,
    IReadOnlyList<CameraUsageEntry> Apps);

/// <summary>
/// Перетворює сирі знімки реєстру на стабільні події старт/стоп.
/// Не має власного таймера: хост викликає <see cref="Tick()"/>, час береться з <see cref="TimeProvider"/>.
/// Саме тому логіку можна перевірити без жодного реального дзвінка.
/// </summary>
public sealed class CameraActivityMonitor
{
    private readonly ICameraUsageSource _source;
    private readonly TimeProvider _time;
    private readonly CameraMonitorOptions _options;
    private readonly Action<CameraActivityEvent> _sink;

    private bool _reported;
    private bool? _candidate;
    private DateTimeOffset _candidateSince;
    private IReadOnlyList<CameraUsageEntry> _lastActive = Array.Empty<CameraUsageEntry>();

    public CameraActivityMonitor(
        ICameraUsageSource source,
        TimeProvider time,
        CameraMonitorOptions options,
        Action<CameraActivityEvent> sink)
    {
        _source = source;
        _time = time;
        _options = options;
        _sink = sink;
    }

    /// <summary>Стан, який уже підтверджено дебаунсом (те, що бачить рамка).</summary>
    public bool IsActive => _reported;

    public CameraActivityMonitor Tick() => Tick(_source.Read());

    /// <summary>Один крок: прочитати знімок і, можливо, видати подію.</summary>
    public CameraActivityMonitor Tick(CameraUsageSnapshot snapshot)
    {
        var now = _time.GetUtcNow();
        var active = snapshot.Active;

        if (active.Count > 0) _lastActive = active;
        var raw = snapshot.HasActive;

        if (_candidate != raw)
        {
            _candidate = raw;
            _candidateSince = now;
        }

        if (_candidate != _reported)
        {
            var debounce = raw ? _options.StartDebounce : _options.StopDebounce;
            if (now - _candidateSince >= debounce)
            {
                _reported = raw;
                var apps = raw ? active : _lastActive;
                _sink(new CameraActivityEvent(now, raw, debounce, apps));
            }
        }

        return this;
    }
}
