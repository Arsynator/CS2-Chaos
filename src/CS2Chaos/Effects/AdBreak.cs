namespace CS2Chaos.Effects;

/// <summary>An ad playing: which showing (<see cref="Serial"/>), the video's name, time played and length, newest frame.</summary>
public sealed record AdView(int Serial, string Title, double Elapsed, double Duration, int Frame)
{
    /// <summary>The "Skip ad" countdown: it reaches 0 and the button still does nothing.</summary>
    public int SkipIn => Math.Max(0, 5 - (int)Elapsed);
}

/// <summary>The Ad Break video player.</summary>
public interface IAdPlayer
{
    /// <summary>Null when there is a video to play; else why not.</summary>
    string? WhyUnavailable();
    /// <summary>Starts a random video; false when there is none.</summary>
    bool Play();
    void Pause();
    void Resume();
    void Stop();
    /// <summary>The video (and its sound) has finished, or nothing is playing.</summary>
    bool Ended { get; }
    /// <summary>
    /// Called on every engine tick while the effect exists (running or paused). An ad that stops getting these (its
    /// effect was ended, Stop all, panic) is stopped by the player after a moment.
    /// </summary>
    void KeepAlive();
}

public sealed class NoAdPlayer : IAdPlayer
{
    public static readonly NoAdPlayer Instance = new();
    public string? WhyUnavailable() => "no videos";
    public bool Play() => false;
    public void Pause() { }
    public void Resume() { }
    public void Stop() { }
    public bool Ended => true;
    public void KeepAlive() { }
}

/// <summary>
/// Ad Break: one of the streamer's own videos plays over the middle of the game (and on the overlay) with a "skip ad"
/// countdown that never lets you skip. Ends with the video, at most the duration. A pause (death, alt-tab) pauses the
/// video and its sound.
/// </summary>
public sealed class AdBreakEffect : IEffect, IPerActivation, IDecidedEffect
{
    private bool _started, _done;

    public string Id => "ad_break";
    public string Name => "Ad Break";
    public EffectCategory Category => EffectCategory.Screen;
    /// <summary>Only a cap: the effect ends with the video.</summary>
    public TimeSpan DefaultDuration => TimeSpan.FromSeconds(60);

    public string? WhyUnavailable(EffectContext ctx) => ctx.Ads.WhyUnavailable();

    public void ResetActivation() { _started = _done = false; }

    public void Start(EffectContext ctx)
    {
        if (_done) return;
        if (_started) { ctx.Ads.Resume(); return; }
        _started = true;
        if (!ctx.Ads.Play()) _done = true;
    }

    public void Tick(EffectContext ctx, TimeSpan dt) { }

    public void Stop(EffectContext ctx)
    {
        if (_done || ctx.Ads.Ended) { ctx.Ads.Stop(); _done = true; }
        else ctx.Ads.Pause();
    }

    public void Decided(EffectContext ctx) { }
    public void TickDecided(EffectContext ctx, TimeSpan dt)
    {
        if (!_started || _done) return;
        if (ctx.Ads.Ended) { _done = true; ctx.Ads.Stop(); return; }
        ctx.Ads.KeepAlive();
    }

    public bool Finished(EffectContext ctx) => _done;
}
