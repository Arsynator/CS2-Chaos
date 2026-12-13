using CS2Chaos.Effects;
using CS2Chaos.Voting;

namespace CS2Chaos.Web;

public sealed record StatusDto(
    bool TwitchConnected,
    bool GsiConnected,
    bool HooksActive,
    bool Cs2Foreground,
    string? BindFile,
    string? BindError,
    string? SoundWarning,
    string? LastError,
    /// <summary>The console channel works: installed, command key valid and confirmed, journal readable.</summary>
    bool CommandKeyReady,
    /// <summary>Console lines queued and not yet sent to CS2.</summary>
    int PendingCommands,
    /// <summary>What to paste into CS2's console (null when the configured key is not a valid key).</summary>
    string? CommandKeyLine,
    bool CommandKeyInstalled,
    bool CommandKeyConfirmed,
    /// <summary>Why the console is not ready (see <c>IGameConsole.UnavailableReason</c>); null when ready.</summary>
    string? CommandKeyReason,
    /// <summary>The setup test's lines were sent to CS2 in this session (and the key unchanged since): "It worked" may be pressed.</summary>
    bool CommandKeyTested,
    /// <summary>Active theme id ("chaos" | "cs2"), so the panel follows a change made from the tray.</summary>
    string Theme = "chaos",
    /// <summary>OBS overlay theme id ("chaos" | "cs2"); the overlay switches live when it changes.</summary>
    string OverlayTheme = "chaos",
    /// <summary>Overlay size in percent (50 to 150), for everything but the screen effects.</summary>
    int OverlayScale = 100);

/// <summary>Category is one of "Block" | "Force" | "Mouse" | "Audio".</summary>
public sealed record EffectInfoDto(
    string Id,
    string Name,
    string Category,
    bool Enabled,
    double DurationSeconds,
    string? UnavailableReason);

public sealed record StateDto(
    VoteView Vote,
    IReadOnlyList<ActiveEffectView> Active,
    StatusDto Status,
    IReadOnlyList<EffectInfoDto> Effects,
    CaseDto? Case = null,
    IReadOnlyList<ScreenDto>? Screen = null,
    QteView? Qte = null)
{
    /// <summary>Ad Break playing now (the overlay shows /ad.mjpg while it is set).</summary>
    public CS2Chaos.Effects.AdView? Ad { get; init; }
    /// <summary>Streamer's Shields held, and the key that uses one.</summary>
    public int Shields { get; init; }
    public string? ShieldKey { get; init; }
}

/// <summary>Result of the console install: the cfg file written and the line the streamer pastes into CS2's console.</summary>
public sealed record ConsoleInstallDto(string Path, string Line);

public sealed record AudioDeviceDto(string Id, string Name);

public sealed record BindsDto(string? File, IReadOnlyDictionary<string, IReadOnlyList<string>> Actions);
