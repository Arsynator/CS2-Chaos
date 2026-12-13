namespace CS2Chaos.Core;

public sealed class AppSettings
{
    public string Channel { get; set; } = "";
    public int Port { get; set; } = 8787;
    public int VoteSeconds { get; set; } = 30;
    public int CooldownSeconds { get; set; } = 5;
    public bool WaitUntilAlive { get; set; } = true;
    /// <summary>The next vote waits until the voted effect has ended. Off: effects chain (a new vote after the break).</summary>
    public bool WaitForEffects { get; set; }
    public string PanicKey { get; set; } = "Ctrl+Alt+End";
    public string? SoundDeviceId { get; set; }
    public float SoundVolume { get; set; } = 0.8f;
    public string? BindFileOverride { get; set; }
    /// <summary>The keyboard key CS2 has bound to <c>exec cs2chaos/cmd</c> (see the panel's "Command key" setup).</summary>
    public string CommandKey { get; set; } = "F13";
    /// <summary>The streamer confirmed the test worked. Reset whenever <see cref="CommandKey"/> changes; only the confirm endpoint sets it.</summary>
    public bool CommandKeyConfirmed { get; set; }
    /// <summary>Look of the control panel and tray menu: "chaos" (default) or "cs2" (CS2 main-menu style).</summary>
    public string Theme { get; set; } = Themes.Default;
    /// <summary>Look of the OBS overlay ("chaos" | "cs2"), separate from the panel theme because viewers see it.</summary>
    public string OverlayTheme { get; set; } = Themes.Default;
    /// <summary>
    /// Screen effects also drawn on the OBS overlay, so viewers see them (OBS game capture doesn't capture the window
    /// the app draws over the game). Off when OBS captures the whole display: they would show twice.
    /// </summary>
    public bool ScreenOnOverlay { get; set; } = true;
    /// <summary>Size of the overlay's vote, case and effect list in percent (screen effects always fill the screen).</summary>
    public int OverlayScale { get; set; } = 100;
    public const int MinOverlayScale = 50, MaxOverlayScale = 150;
    /// <summary>
    /// Disconnect safeguard: most disconnects per competitive, Premier or Wingman match (0-3; 0 = never in those modes;
    /// <see cref="NoDisconnectLimit"/> = the safeguard is off). Unranked modes have no limit.
    /// </summary>
    public int MaxDisconnectsPerMatch { get; set; } = 1;
    public const int NoDisconnectLimit = -1;
    /// <summary>Where Ad Break finds the videos (null: the "videos" folder next to the app).</summary>
    public string? AdVideosFolder { get; set; }
    /// <summary>The chord that uses a Streamer's Shield ("" = none).</summary>
    public string ShieldKey { get; set; } = "Ctrl+Alt+Home";
    public Dictionary<string, EffectSetting> Effects { get; set; } = new();
}

public sealed class EffectSetting
{
    public bool Enabled { get; set; } = true;
    public double? DurationSeconds { get; set; }
}
