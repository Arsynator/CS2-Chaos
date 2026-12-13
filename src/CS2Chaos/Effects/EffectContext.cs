using CS2Chaos.Audio;
using CS2Chaos.Binds;
using CS2Chaos.Console;
using CS2Chaos.Gsi;
using CS2Chaos.Input;

namespace CS2Chaos.Effects;

public sealed class EffectContext
{
    public required Func<BindMap> Binds { get; init; }
    public required InputFilter Filter { get; init; }
    public required IInjector Injector { get; init; }
    public required Func<GameState> Game { get; init; }
    public required ISoundPlayer Sounds { get; init; }
    public required IGameMute Mute { get; init; }
    public required Random Rng { get; init; }
    public required IGameConsole Console { get; init; }

    /// <summary>
    /// True when injected input reaches the game (CS2 is the foreground window). Effects that only restore
    /// the user's own state (a block re-pressing a still-held key) skip that when it is false, so the key
    /// is not pressed into another window. Defaults to always true.
    /// </summary>
    public Func<bool> InputTargetFocused { get; init; } = () => true;

    /// <summary>The overlay's case-opening reel (Sens Roulette, Mystery Buy). Defaults to nothing shown.</summary>
    public ICaseHud Case { get; init; } = NoCaseHud.Instance;

    /// <summary>
    /// Whether a mouse button (<see cref="InputKey.Mouse"/>) is physically held: CS2 reads the mouse through raw input,
    /// so effects that react to clicks poll this. Defaults to never.
    /// </summary>
    public Func<InputKey, bool> MouseDown { get; init; } = _ => false;

    /// <summary>Layers drawn over the game and on the overlay (screen effects). Defaults to nothing shown.</summary>
    public IScreenHud Screen { get; init; } = NoScreenHud.Instance;

    /// <summary>The quick-time event drawn over the game and on the overlay. Defaults to nothing shown.</summary>
    public IQteHud Qte { get; init; } = NoQteHud.Instance;

    /// <summary>Whether a disconnect effect may leave the match now. Defaults to always.</summary>
    public IDisconnectGuard Guard { get; init; } = NoDisconnectGuard.Instance;

    /// <summary>The Ad Break video player. Defaults to no videos.</summary>
    public IAdPlayer Ads { get; init; } = NoAdPlayer.Instance;

    /// <summary>Changes to the next vote (Hydra, Double Down, Chat Picks the Gun) and the Shield. Defaults to a fresh set.</summary>
    public VoteModifiers Votes { get; init; } = new();

    /// <summary>Starts and stretches other effects, for the meta effects. Defaults to doing nothing.</summary>
    public IChaosDirector Director { get; init; } = NoDirector.Instance;
}
