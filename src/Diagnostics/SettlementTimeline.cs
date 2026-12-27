using System;
using IfYouGazeLongIntoAbyss3.Sl.Core;

namespace IfYouGazeLongIntoAbyss3.Diagnostics;

public readonly record struct SettlementFrame(
    string Scene, int TransitionId, int TransitionCount, int Loading, int MaskCalls,
    bool ErrorVisible, bool ErrorClosing, float TimeScale);

public enum SettlementEvent { None, Changed, Stalled }

public sealed class SettlementTimeline
{
    private SettlementFrame? _previous;
    private bool _afterTimeout;
    private float _waitingSeconds;

    public void OnTimeout()
    {
        _afterTimeout = true;
        _waitingSeconds = 0;
    }

    public SettlementEvent Observe(SettlementFrame frame, float unscaledSeconds)
    {
        var previous = _previous;
        _previous = frame;
        bool changed = frame != previous;

        if (!AbyssSlCoordinator.IsNetherResultScene(frame.Scene) || frame.TransitionCount == 0)
            _afterTimeout = false;

        if (!_afterTimeout || frame.TransitionCount < 1 || frame.ErrorVisible || frame.Loading != 0 ||
            previous?.TransitionId != frame.TransitionId || previous?.Loading != 0 ||
            previous?.ErrorVisible != false)
        {
            _waitingSeconds = 0;
        }
        else
        {
            _waitingSeconds += Math.Max(0, unscaledSeconds);
            if (_waitingSeconds >= 15)
            {
                _afterTimeout = false;
                return SettlementEvent.Stalled;
            }
        }

        return changed ? SettlementEvent.Changed : SettlementEvent.None;
    }
}
