namespace CS2Chaos.Console;

/// <summary>What GSI says the streamer is doing, as far as the console channel cares.</summary>
public enum GameActivity
{
    /// <summary>GSI not connected (or stale): nothing is known.</summary>
    Unknown,
    /// <summary>GSI connected, activity "playing": binds fire, a sent restore can be trusted.</summary>
    Playing,
    /// <summary>GSI connected, any other activity (ESC menu, main menu, console, chat): binds may not fire.</summary>
    NotPlaying,
}
