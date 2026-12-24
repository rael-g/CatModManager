using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace CatModManager.Core.Services.Downloads;

/// <summary>The transfers that may run at once. A claimed link waits ahead of the queue.</summary>
internal sealed class TransferSlots(int size)
{
    private readonly LinkedList<TaskCompletionSource> _claims = new();
    private int _taken;

    public bool TryTake()
    {
        lock (_claims)
        {
            if (_taken == size) return false;
            _taken++;
            return true;
        }
    }

    public async Task TakeAsync(CancellationToken ct)
    {
        var turn = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        LinkedListNode<TaskCompletionSource> node;
        lock (_claims)
        {
            if (_taken < size)
            {
                _taken++;
                return;
            }

            node = _claims.AddLast(turn);
        }

        await using (ct.Register(() =>
        {
            lock (_claims)
            {
                if (node.List == null) return;
                _claims.Remove(node);
            }

            turn.SetCanceled(ct);
        }))
        {
            await turn.Task;
        }
    }

    public void Return()
    {
        lock (_claims)
        {
            if (_claims.First is not { } next)
            {
                _taken--;
                return;
            }

            _claims.RemoveFirst();
            next.Value.SetResult();
        }
    }
}
