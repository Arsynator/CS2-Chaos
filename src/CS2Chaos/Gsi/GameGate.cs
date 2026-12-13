using CS2Chaos.Effects;

namespace CS2Chaos.Gsi;

public static class GameGate
{
    public static readonly TimeSpan Stale = TimeSpan.FromSeconds(15);

    public static bool GsiConnected(GameState s, DateTime nowUtc) =>
        s.ReceivedUtc != DateTime.MinValue && nowUtc - s.ReceivedUtc <= Stale;

    public static bool InputEffectsMayRun(GameState s, bool cs2Foreground, bool waitUntilAlive, DateTime nowUtc,
        EffectPhase phase)
    {
        if (!GsiConnected(s, nowUtc) || !cs2Foreground || s.Activity != "playing") return false;
        if (phase == EffectPhase.BuyTime) return s.RoundPhase == "freezetime" && s.IsSelfAlive;
        if (waitUntilAlive)
            return s.MapPhase is "live" && s.RoundPhase == "live" && s.IsSelfAlive;
        return true;
    }
}
