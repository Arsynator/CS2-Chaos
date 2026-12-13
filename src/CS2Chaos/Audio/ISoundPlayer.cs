namespace CS2Chaos.Audio;

public interface ISoundPlayer
{
    void Play(string effectId);
    bool HasSounds(string effectId);
}
