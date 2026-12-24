using System;
using System.Collections.Generic;

namespace CatModManager.Core.Services.Downloads;

/// <summary>
/// Runs queued notifications one at a time and in order, on whichever thread finds none running.
/// </summary>
internal sealed class EventRelay(ILogService log)
{
    private readonly Queue<Action> _pending = new();
    private bool _running;

    public void Add(Action notify)
    {
        lock (_pending) _pending.Enqueue(notify);
    }

    /// <summary>Must not be called while holding a lock a handler may take.</summary>
    public void Run()
    {
        lock (_pending)
        {
            if (_running) return;
            _running = true;
        }

        while (true)
        {
            Action next;
            lock (_pending)
            {
                if (!_pending.TryDequeue(out next!))
                {
                    _running = false;
                    return;
                }
            }

            try { next(); }
            catch (Exception ex) { log.LogError("A download notification failed", ex); }
        }
    }
}
