namespace CS2Chaos.Gsi;

public sealed record WeaponInfo(string Name, string Type, string State);

public sealed record GameState(
    string? MapPhase,
    string? RoundPhase,
    bool IsSelfAlive,
    string? Activity,
    IReadOnlyList<WeaponInfo> Weapons,
    DateTime ReceivedUtc,
    string? Team = null,
    WeaponInfo? ActiveWeapon = null,
    int? RoundKills = null)
{
    public static GameState Unknown { get; } =
        new(null, null, false, null, Array.Empty<WeaponInfo>(), DateTime.MinValue);

    /// <summary>Any grenade in inventory; only meaningful when the local player is alive.</summary>
    public bool HasGrenade => Weapons.Any(w => w.Type == "Grenade");

    /// <summary>The streamer's health (null when not known: spectating, no player data).</summary>
    public int? Health { get; init; }

    /// <summary>Headshot kills this round (GSI round_killhs).</summary>
    public int? RoundHeadshots { get; init; }

    /// <summary>The map's name ("de_mirage"); null in the main menu.</summary>
    public string? MapName { get; init; }

    /// <summary>The game mode as GSI names it ("competitive", "casual", "scrimcomp2v2", "deathmatch", ...).</summary>
    public string? Mode { get; init; }

    public int? ScoreCt { get; init; }
    public int? ScoreT { get; init; }
}
