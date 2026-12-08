using System.Text.Json;
using EdgeLight.Core.Camera;

namespace EdgeLight.CameraSpike.Logging;

/// <summary>
/// Пише людський .log і машинний .jsonl одночасно: перший — для ока,
/// другий — щоб потім порахувати латентність і хибні спрацювання.
/// </summary>
public sealed class SpikeLog : IDisposable
{
    private readonly StreamWriter _text;
    private readonly StreamWriter _json;
    private readonly object _gate = new();

    public string TextPath { get; }
    public string JsonPath { get; }

    public SpikeLog(string directory, string prefix = "camera")
    {
        Directory.CreateDirectory(directory);
        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
        TextPath = Path.Combine(directory, $"{prefix}-{stamp}.log");
        JsonPath = Path.Combine(directory, $"{prefix}-{stamp}.jsonl");
        _text = new StreamWriter(TextPath, append: false) { AutoFlush = true };
        _json = new StreamWriter(JsonPath, append: false) { AutoFlush = true };
    }

    public void Info(string message) => Write("INFO ", message);

    public void Warn(string message) => Write("WARN ", message);

    /// <summary>Сира зміна стану в реєстрі — до дебаунсу.</summary>
    public void Raw(string message) => Write("RAW  ", message);

    public void Event(CameraActivityEvent e)
    {
        var apps = e.Apps.Select(a => a.DisplayName).Distinct().OrderBy(x => x).ToArray();
        var kind = e.IsActive ? "START" : "STOP ";

        Write(kind, $"{string.Join(" + ", apps)} | debounce {e.Debounce.TotalMilliseconds:0} ms");

        lock (_gate)
        {
            _json.WriteLine(JsonSerializer.Serialize(new
            {
                ts = e.At.ToString("O"),
                type = e.IsActive ? "start" : "stop",
                debounceMs = (int)e.Debounce.TotalMilliseconds,
                apps = e.Apps.Select(a => new
                {
                    name = a.DisplayName,
                    appId = a.AppId,
                    packaged = a.IsPackaged,
                    key = a.KeyName,
                }),
            }));
        }
    }

    private void Write(string level, string message)
    {
        var line = $"{DateTime.Now:HH:mm:ss.fff} {level} {message}";
        lock (_gate)
        {
            Console.WriteLine(line);
            _text.WriteLine(line);
        }
    }

    public void Dispose()
    {
        _text.Dispose();
        _json.Dispose();
    }
}
