using System.IO;
using System.Threading;

namespace EdgeLight.App;

/// <summary>
/// Один екземпляр програми. Другий запуск не створює другу іконку в треї:
/// він подає сигнал першому, той показує панель, а сам процес виходить.
/// </summary>
public sealed class SingleInstance : IDisposable
{
    private const string MutexName = @"Local\EdgeLight.SingleInstance";
    private const string SignalName = @"Local\EdgeLight.ShowPanel";

    private Mutex? _mutex;
    private EventWaitHandle? _signal;
    private RegisteredWaitHandle? _wait;

    private SingleInstance()
    {
    }

    /// <summary>
    /// Повертає <c>null</c>, якщо програма вже працює: тоді вона отримує сигнал
    /// показати панель. Якщо об'єкти не вдалося створити, копія працює сама.
    /// </summary>
    public static SingleInstance? TryAcquire()
    {
        var instance = new SingleInstance();

        try
        {
            // Сигнал створюємо раніше за м'ютекс: якщо другий запуск уже бачить
            // м'ютекс, сигнал теж існує, і подія не губиться.
            instance._signal = new EventWaitHandle(false, EventResetMode.AutoReset, SignalName);

            var mutex = new Mutex(initiallyOwned: true, MutexName, out var createdNew);
            if (createdNew)
            {
                instance._mutex = mutex;
                return instance;
            }

            mutex.Dispose();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Write("один екземпляр: об'єкти недоступні", ex);
            return instance;
        }

        // Програма вже працює: просимо показати панель і виходимо.
        instance._signal?.Set();
        instance.Dispose();
        return null;
    }

    /// <summary>Перший екземпляр слухає сигнал другого й показує панель.</summary>
    public void Listen(Action onActivated)
    {
        if (_signal is null) return;

        _wait = ThreadPool.RegisterWaitForSingleObject(
            _signal,
            (_, _) => onActivated(),
            state: null,
            millisecondsTimeOutInterval: Timeout.Infinite,
            executeOnlyOnce: false);
    }

    public void Dispose()
    {
        _wait?.Unregister(null);
        _wait = null;

        _signal?.Dispose();
        _signal = null;

        if (_mutex is null) return;

        try
        {
            _mutex.ReleaseMutex();
        }
        catch (ApplicationException)
        {
            // М'ютекс уже не наш — нічого звільняти.
        }

        _mutex.Dispose();
        _mutex = null;
    }
}
