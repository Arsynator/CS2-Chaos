namespace CS2Chaos.Effects;

public static class AudioEffects
{
    public static IEnumerable<IEffect> All()
    {
        yield return new FakeSoundEffect("fake_plant", "Fake Bomb Plant");
        yield return new FakeSoundEffect("fake_flash", "Fake Flashbang");
        yield return new FakeSoundEffect("fake_steps", "Fake Footsteps");
        yield return new FakeSoundEffect("fake_planted_vo", "\"Bomb Has Been Planted\"");
        yield return new FakeSoundEffect("fake_defuse", "Fake Defuse");
        yield return new FakeSoundEffect("fake_awp", "Fake AWP Shot");
        yield return new FakeSoundEffect("fake_headshot", "Fake Headshot");
        yield return new FakeSoundEffect("fake_empty", "Fake Empty Click");
        yield return new FakeSoundEffect("fake_spotted", "Fake \"Enemy Spotted\"");
        yield return new DeafEffect();
    }
}

/// <summary>One-shot: plays a random file whose name starts with the effect id.</summary>
public sealed class FakeSoundEffect : IEffect
{
    public FakeSoundEffect(string id, string name)
    {
        Id = id;
        Name = name;
    }

    public string Id { get; }
    public string Name { get; }
    public EffectCategory Category => EffectCategory.Audio;
    public TimeSpan DefaultDuration => TimeSpan.Zero;

    public string? WhyUnavailable(EffectContext ctx) => ctx.Sounds.HasSounds(Id) ? null : "no sound files";
    public void Start(EffectContext ctx) => ctx.Sounds.Play(Id);
    public void Tick(EffectContext ctx, TimeSpan dt) { }
    public void Stop(EffectContext ctx) { }
}

/// <summary>Mutes CS2's own audio sessions for the duration.</summary>
public sealed class DeafEffect : IEffect
{
    public string Id => "deaf";
    public string Name => "Deaf";
    public EffectCategory Category => EffectCategory.Audio;
    public TimeSpan DefaultDuration => TimeSpan.FromSeconds(8);

    public string? WhyUnavailable(EffectContext ctx) => null;
    public void Start(EffectContext ctx) => ctx.Mute.Mute();
    public void Tick(EffectContext ctx, TimeSpan dt) { }
    public void Stop(EffectContext ctx) => ctx.Mute.Unmute();
}
