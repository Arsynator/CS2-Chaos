namespace CS2Chaos.Effects;

public enum EffectPhase { Live, BuyTime }

/// <summary>
/// Meta: rules about other effects (they start or stretch real effects, which are gated on their own).
/// Challenge: a task for the streamer, shown on the overlay; nothing happens in the game.
/// Screen: drawn over the game (and on the overlay); gated like the input effects.
/// Qte: a quick-time event; the keyboard goes to it, and failing it disconnects. Gated.
/// </summary>
public enum EffectCategory { Block, Force, Mouse, Audio, Meta, Challenge, Screen, Qte }

public static class EffectCategoryExtensions
{
    /// <summary>Gated effects only run while the game accepts input (not freezetime, dead, chat open, alt-tabbed).</summary>
    public static bool IsGated(this EffectCategory c) => c is not (EffectCategory.Audio or EffectCategory.Meta or EffectCategory.Challenge);
}

public interface IEffect
{
    string Id { get; }
    string Name { get; }
    /// <summary>When the effect may run: Live (input accepted) or BuyTime (freezetime, alive).</summary>
    EffectPhase Phase => EffectPhase.Live;
    /// <summary>Whether the effect is enabled when the streamer has no explicit setting for it.</summary>
    bool EnabledByDefault => true;
    /// <summary>Only started by another effect (Chat Picks the Gun's buys): not in the panel, never in a normal vote.</summary>
    bool Hidden => false;
    EffectCategory Category { get; }
    /// <summary>Zero means one-shot: Start, then Stop in the same call.</summary>
    TimeSpan DefaultDuration { get; }
    /// <summary>Null when the effect can run; otherwise a human-readable reason.</summary>
    string? WhyUnavailable(EffectContext ctx);
    void Start(EffectContext ctx);
    void Tick(EffectContext ctx, TimeSpan dt);
    void Stop(EffectContext ctx);
}

/// <summary>
/// Implemented by effects whose single shared instance keeps per-activation state. The engine calls
/// <see cref="ResetActivation"/> when a NEW activation begins (not on pause/resume or re-activation of a live entry).
/// </summary>
public interface IPerActivation
{
    void ResetActivation();
}

/// <summary>
/// Implemented by effects that act from the moment they are decided, before their phase gate opens (Mystery Buy rolls
/// its case right after the vote and buys at the next freezetime). The engine calls <see cref="Decided"/> once per new
/// activation (after <see cref="IPerActivation.ResetActivation"/>), <see cref="TickDecided"/> on every engine tick
/// whether the entry is running or still waiting, and removes the entry as soon as <see cref="Finished"/> says so.
/// </summary>
public interface IDecidedEffect
{
    void Decided(EffectContext ctx);
    void TickDecided(EffectContext ctx, TimeSpan dt);
    bool Finished(EffectContext ctx);
}

/// <summary>
/// Implemented by effects that need something only one effect can have at a time (a quick-time event needs the
/// keyboard). While <see cref="CanStartNow"/> is false the engine keeps the entry waiting, gate open or not, and its
/// time does not run down.
/// </summary>
public interface IWaitsForTurn
{
    bool CanStartNow(EffectContext ctx);
}
