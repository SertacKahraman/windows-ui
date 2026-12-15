using System.Media;
using System.Windows.Threading;

namespace HarmonyShell.Services;

internal sealed record TimerActivitySnapshot(
    bool IsActive,
    bool IsPaused,
    bool IsFinished,
    double TotalSeconds,
    double RemainingSeconds,
    string Label);

/// <summary>
/// Event-driven Dynamic Island countdown / Pomodoro timer service.
/// Runs a lightweight 250ms tick ONLY while actively counting down (0% idle CPU when idle or paused).
/// </summary>
internal sealed class IslandTimerService : IDisposable
{
    private readonly DispatcherTimer _tickTimer;
    private readonly DispatcherTimer _finishedAutoClearTimer;

    private DateTime _targetEndUtc;
    private double _totalSeconds;
    private double _pausedRemainingSeconds;
    private string _label = string.Empty;
    private bool _isActive;
    private bool _isPaused;
    private bool _isFinished;
    private bool _disposed;

    public event Action<TimerActivitySnapshot>? TimerChanged;

    public TimerActivitySnapshot Current { get; private set; } =
        new(false, false, false, 0, 0, string.Empty);

    public IslandTimerService(Dispatcher dispatcher)
    {
        _tickTimer = new DispatcherTimer(DispatcherPriority.Input, dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(250),
        };
        _tickTimer.Tick += (_, _) => OnTick();

        _finishedAutoClearTimer = new DispatcherTimer(DispatcherPriority.Background, dispatcher)
        {
            Interval = TimeSpan.FromSeconds(14),
        };
        _finishedAutoClearTimer.Tick += (_, _) =>
        {
            _finishedAutoClearTimer.Stop();
            DismissFinishedAlert();
        };
    }

    public void Start(TimeSpan duration, string? label = null)
    {
        if (_disposed || duration.TotalSeconds <= 0) return;

        _finishedAutoClearTimer.Stop();
        _totalSeconds = Math.Max(1, duration.TotalSeconds);
        _pausedRemainingSeconds = _totalSeconds;
        _targetEndUtc = DateTime.UtcNow.AddSeconds(_totalSeconds);
        _label = string.IsNullOrWhiteSpace(label) ? Loc.T("timer.title") : label.Trim();
        _isActive = true;
        _isPaused = false;
        _isFinished = false;

        _tickTimer.Start();
        Publish(new TimerActivitySnapshot(true, false, false, _totalSeconds, _totalSeconds, _label));
    }

    public void TogglePause()
    {
        if (_disposed || !_isActive || _isFinished) return;

        if (_isPaused)
        {
            _isPaused = false;
            _targetEndUtc = DateTime.UtcNow.AddSeconds(Math.Max(0.2, _pausedRemainingSeconds));
            _tickTimer.Start();
            Publish(new TimerActivitySnapshot(true, false, false, _totalSeconds, _pausedRemainingSeconds, _label));
        }
        else
        {
            _isPaused = true;
            _pausedRemainingSeconds = Math.Max(0, (_targetEndUtc - DateTime.UtcNow).TotalSeconds);
            _tickTimer.Stop();
            Publish(new TimerActivitySnapshot(true, true, false, _totalSeconds, _pausedRemainingSeconds, _label));
        }
    }

    public void AddMinutes(int minutes)
    {
        if (_disposed || minutes == 0) return;
        double deltaSec = minutes * 60.0;

        if (!_isActive || _isFinished)
        {
            Start(TimeSpan.FromMinutes(Math.Max(1, minutes)), string.IsNullOrWhiteSpace(_label) ? null : _label);
            return;
        }

        if (_isPaused)
        {
            _pausedRemainingSeconds = Math.Max(1, _pausedRemainingSeconds + deltaSec);
            _totalSeconds = Math.Max(_totalSeconds, _pausedRemainingSeconds);
            Publish(new TimerActivitySnapshot(true, true, false, _totalSeconds, _pausedRemainingSeconds, _label));
        }
        else
        {
            double rem = Math.Max(0, (_targetEndUtc - DateTime.UtcNow).TotalSeconds) + deltaSec;
            rem = Math.Max(1, rem);
            _targetEndUtc = DateTime.UtcNow.AddSeconds(rem);
            _totalSeconds = Math.Max(_totalSeconds, rem);
            Publish(new TimerActivitySnapshot(true, false, false, _totalSeconds, rem, _label));
        }
    }

    public void Cancel()
    {
        if (_disposed) return;
        _tickTimer.Stop();
        _finishedAutoClearTimer.Stop();
        _isActive = false;
        _isPaused = false;
        _isFinished = false;
        _totalSeconds = 0;
        _pausedRemainingSeconds = 0;
        _label = string.Empty;
        Publish(new TimerActivitySnapshot(false, false, false, 0, 0, string.Empty));
    }

    public void DismissFinishedAlert()
    {
        if (_disposed || !_isFinished) return;
        Cancel();
    }

    private void OnTick()
    {
        if (_disposed || !_isActive || _isPaused || _isFinished)
        {
            _tickTimer.Stop();
            return;
        }

        double rem = Math.Max(0, (_targetEndUtc - DateTime.UtcNow).TotalSeconds);
        if (rem <= 0.05)
        {
            _tickTimer.Stop();
            _isFinished = true;
            _pausedRemainingSeconds = 0;
            try { SystemSounds.Asterisk.Play(); } catch { /* ignore */ }
            Publish(new TimerActivitySnapshot(true, false, true, _totalSeconds, 0, _label));
            _finishedAutoClearTimer.Stop();
            _finishedAutoClearTimer.Start();
            return;
        }

        Publish(new TimerActivitySnapshot(true, false, false, _totalSeconds, rem, _label));
    }

    private void Publish(TimerActivitySnapshot next)
    {
        Current = next;
        TimerChanged?.Invoke(next);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _tickTimer.Stop();
        _finishedAutoClearTimer.Stop();
    }
}
