namespace Maxy.Networking;

/// <summary>
/// Per-owner, fixed-step prediction. Attach to a replica or keep in a local controller.
/// Implement a pure step function. Only the send callback may write to the transport.
/// </summary>
public sealed class ClientPrediction<TInput, TState> : Component
    where TInput : unmanaged where TState : unmanaged
{
    private TInput[] inputs = [];
    private Func<TState, TInput, TState>? simulate;
    private Func<int, TInput, bool>? send;

    public TState State { get; private set; }
    public int Sequence { get; private set; }
    public int Acknowledged { get; private set; }
    public int ServerTick { get; private set; } = -1;
    public int Pending => Sequence - Acknowledged;
    public int LastReplaySteps { get; private set; }
    public int Corrections { get; private set; }

    /// <summary>Use the server's current acknowledged sequence when attaching or changing owner.</summary>
    public void Configure(TState initial, Func<TState, TInput, TState> step,
        Func<int, TInput, bool> sendInput, int acknowledged = 0, int capacity = 256)
    {
        ArgumentNullException.ThrowIfNull(step);
        ArgumentNullException.ThrowIfNull(sendInput);
        ArgumentOutOfRangeException.ThrowIfNegative(acknowledged);
        if (capacity is < 1 or > 4096) throw new ArgumentOutOfRangeException(nameof(capacity));
        if (inputs.Length != capacity) inputs = new TInput[capacity];
        simulate = step;
        send = sendInput;
        Sequence = Acknowledged = acknowledged;
        State = initial;
        LastReplaySteps = Corrections = 0;
        ServerTick = -1;
    }

    /// <summary>Advance once if the input was queued. Backpressure preserves the full unacknowledged window.</summary>
    public bool TryPredict(TInput input)
    {
        if (simulate == null || send == null) throw new InvalidOperationException("Configure prediction first.");
        if (!Enabled || Pending == inputs.Length) return false;
        int next = checked(Sequence + 1);
        var predicted = simulate(State, input);
        if (!send(next, input)) return false;
        inputs[next % inputs.Length] = input;
        Sequence = next;
        State = predicted;
        return true;
    }

    /// <summary>Reject stale snapshots and impossible acknowledgements. Replay never resends inputs.</summary>
    public bool Reconcile(int serverTick, int acknowledged, TState authoritative)
    {
        if (simulate == null) throw new InvalidOperationException("Configure prediction first.");
        if (serverTick <= ServerTick || acknowledged < Acknowledged || acknowledged > Sequence) return false;
        int count = Sequence - acknowledged;
        var result = authoritative;
        for (int i = 1; i <= count; i++)
            result = simulate(result, inputs[(acknowledged + i) % inputs.Length]);
        if (!EqualityComparer<TState>.Default.Equals(State, result)) Corrections++;
        State = result;
        ServerTick = serverTick;
        Acknowledged = acknowledged;
        LastReplaySteps = count;
        return true;
    }

    public override void OnDestroy()
    {
        simulate = null;
        send = null;
        inputs = [];
    }
}
