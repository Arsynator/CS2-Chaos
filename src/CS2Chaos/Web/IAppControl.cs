using CS2Chaos.Core;
using CS2Chaos.Effects;

namespace CS2Chaos.Web;

/// <summary>Everything the web server needs from the running app. Implementations may throw; the server turns that into 500 { error }.</summary>
public interface IAppControl
{
    StateDto GetState();
    void StartVoting();
    void PauseVoting();
    void SkipRound();
    ActivationResult Fire(string id);
    void StopAll();
    AppSettings GetSettings();
    void SaveSettings(AppSettings s);
    void OnGsi(string json);
    IReadOnlyList<AudioDeviceDto> AudioDevices();
    /// <summary>Writes the CS2 GSI config file and returns its path.</summary>
    string InstallGsi();
    BindsDto Binds();
    /// <summary>Creates <c>cfg\cs2chaos\cmd.cfg</c> and returns the console line to paste into CS2.</summary>
    ConsoleInstallDto ConsoleInstall();
    /// <summary>Turns the crosshair red for 2 s through the command key (works before the setup is confirmed).</summary>
    void ConsoleTest();
    /// <summary>The streamer saw the test work: effects that need the console become available.</summary>
    void ConsoleConfirm();

    /// <summary>Ad Break's newest picture as a JPEG with its frame number, or null when no ad is playing.</summary>
    (byte[] Jpeg, int Frame)? AdJpeg() => null;

    /// <summary>Uses a Streamer's Shield (the panel's button); the id of the effect it ended, or null.</summary>
    string? UseShield() => null;
}
