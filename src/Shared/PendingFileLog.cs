using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace Nrfw;

internal sealed class PendingFileLog
{
    private readonly Queue<string> _file = new();
    private readonly Queue<string> _console;
    private readonly Action<string> _echo;
    private readonly int _capacity, _batch;
    private readonly Func<string, TextWriter> _open;
    private long _dropped, _retryAt;
    private int _delay, _flushing;

    internal PendingFileLog(int capacity = 512, int batch = 512, Action<string> echo = null, Func<string, TextWriter> open = null)
    {
        _capacity = capacity;
        _batch = batch;
        _echo = echo;
        if (echo != null) _console = new();
        _open = open ?? (path => new StreamWriter(path, append: true));
    }

    internal void Enqueue(string line)
    {
        lock (_file)
        {
            if (_file.Count == _capacity) { _file.Dequeue(); ++_dropped; }
            _file.Enqueue(line);
            if (_console == null) return;
            if (_console.Count == _capacity) _console.Dequeue();
            _console.Enqueue(line);
        }
    }

    internal void Flush(string path) => Flush(path, Environment.TickCount64);

    internal void Flush(string path, long now) => Drain(path, now, _batch, false);
    internal void FlushBatch(string path, int limit) => Drain(path, Environment.TickCount64, limit, false);
    internal bool FlushChecked(string path, long? now = null) => Drain(path, now ?? Environment.TickCount64, _batch, true);

    internal void Clear() { lock (_file) { _file.Clear(); _console?.Clear(); _dropped = 0; } }

    private bool Drain(string path, long now, int limit, bool propagate)
    {
        if (Interlocked.Exchange(ref _flushing, 1) != 0) return false;
        try
        {
            // Console diagnostics remain available even if the private file stays locked.
            if (_echo != null)
                for (int i = 0; i < limit; ++i)
                {
                    string line;
                    lock (_file) if (!_console.TryDequeue(out line)) break;
                    _echo(line);
                }
            if (string.IsNullOrEmpty(path) || now < _retryAt) return false;
            lock (_file) if (_file.Count == 0 && _dropped == 0) return false;
            int taken = 0;
            long dropped = 0;
            try
            {
                using (var writer = _open(path))
                {
                    lock (_file) { dropped = _dropped; _dropped = 0; }
                    if (_delay != 0 || dropped != 0) writer.WriteLine($"log queue: 丢弃了 {dropped} 行 capacity={_capacity}");
                    while (taken < limit)
                    {
                        string line;
                        lock (_file) if (!_file.TryDequeue(out line)) break;
                        ++taken;
                        writer.WriteLine(line);
                    }
                }
                _delay = 0;
                return true;
            }
            catch (Exception)
            {
                // Open failure consumes nothing. On write/close failure delivery is unknown;
                // account for the unconfirmed batch rather than replaying duplicate diagnostics.
                lock (_file) _dropped += dropped + taken;
                _delay = _delay == 0 ? 250 : Math.Min(30000, 2 * _delay);
                _retryAt = now + _delay;
                if (propagate) throw;
                return false;
            }
        }
        finally { Volatile.Write(ref _flushing, 0); }
    }
}
