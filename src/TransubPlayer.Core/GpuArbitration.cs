namespace TransubPlayer.Core;

/// <summary>
/// Coordinates exclusive GPU epochs between ASR and MT (and LAN share).
/// Hosts demote llama / pause translate before Whisper needs VRAM.
/// </summary>
public sealed class GpuArbitration
{
    private readonly object _gate = new();
    private int _asrEpoch;
    private int _lanExclusive;
    private bool _translateDemoted;

    public int AsrEpoch
    {
        get { lock (_gate) return _asrEpoch; }
    }

    public bool TranslateShouldRunOnCpu
    {
        get { lock (_gate) return _translateDemoted || _lanExclusive > 0 || _asrEpoch > 0; }
    }

    public IDisposable BeginAsrEpoch()
    {
        lock (_gate)
        {
            _asrEpoch++;
            _translateDemoted = true;
        }

        return new Releaser(() =>
        {
            lock (_gate)
            {
                _asrEpoch = Math.Max(0, _asrEpoch - 1);
                if (_asrEpoch == 0 && _lanExclusive == 0)
                    _translateDemoted = false;
            }
        });
    }

    public IDisposable BeginLanExclusive()
    {
        lock (_gate)
        {
            _lanExclusive++;
            _translateDemoted = true;
        }

        return new Releaser(() =>
        {
            lock (_gate)
            {
                _lanExclusive = Math.Max(0, _lanExclusive - 1);
                if (_asrEpoch == 0 && _lanExclusive == 0)
                    _translateDemoted = false;
            }
        });
    }

    public void MarkTranslateDemoted(bool demoted)
    {
        lock (_gate) _translateDemoted = demoted;
    }

    private sealed class Releaser(Action dispose) : IDisposable
    {
        private int _done;
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _done, 1) != 0) return;
            dispose();
        }
    }
}
