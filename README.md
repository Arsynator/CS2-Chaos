# CS2 Chaos

**Let your Twitch chat ruin your Counter-Strike 2 games.** Chat votes on a chaos effect, and the winner
hits you while you play: no jumping, drunk aim, a fake flashbang, a Windows update in the
middle of a clutch, or an ad break you can't skip.

Free and open source. Windows only. Runs on your own PC, with an OBS overlay so viewers see the vote and
the effects.

**[Download the latest version](https://github.com/Arsynator/CS2-Chaos/releases/latest)** ·
**[Setup tutorial](SETUP.md)**: from download to your first vote, step by step.

> [!WARNING]
> **Use at your own risk.** CS2 Chaos doesn't modify the game or read its memory: it uses CS2's own game
> state feature, two config files, console binds, a keyboard hook and windows drawn over the game. As of
> now that's fine to use in game, but Valve can change VAC at any time, and a future update might flag
> some effects.
>
> **Using CS2 Chaos in Premier is discouraged.** Your teammates and opponents are playing for their
> rating, and a chat-controlled teammate ruins that for them. Competitive, Casual, Deathmatch and private
> matches with friends are fine.

<p align="center">
  <img src="screenshots/overlay-vote.png" alt="The stream overlay: chat voting between four effects, with three effects running" width="380">
  <img src="screenshots/quick-time-event.png" alt="Simon Says quick-time event: repeat the arrows or get disconnected" width="440">
</p>

## Features

- **Over 90 effects**, each switchable on or off and with its own duration:
  - **Movement and keys:** No Jumping, No Moving, W Key Stuck, Bunny Time, Pogo, Moonwalk, Reverse
    Controls, Input Lag, Strafe Only, Sticky Key and more.
  - **Aim and mouse:** Drunk Aim, Inverted Mouse, Mouse Swap, Turbo Sens, Sloth Sens, Spin Cycle, Recoil
    Kick, Who's Behind Me and more.
  - **Weapons and economy:** Knife Only, Pistol Only, Mystery Buy (opens a case for your gun), Weapon
    Roulette, Butterfingers, Yeet, Eco Round, Grenade Party, Hot Potato.
  - **Screen:** Tunnel Vision, Cracked Screen, Mud Splats, Night Vision, Pop-up Ads, Windows Update,
    Cinema Mode, Snowstorm, Rain, Low Battery, and Ad Break, which plays your own videos.
  - **Crosshair and HUD:** Cursed Crosshair, Giant Crosshair, Rainbow Crosshair, Rainbow HUD, No HUD,
    No Crosshair.
  - **Fake sounds:** footsteps, bomb plant, defuse, flashbang, AWP shots and more (you add the sound
    files).
  - **Quick-time events:** press the button, Simon Says, Quick Maths, Typing Test, Prove You're Human and
    more. Fail one and you're disconnected (off by default).
  - **Challenges:** Don't Get Hit, Headshots Only, Pacifist, Bounty, Kill to Cleanse.
  - **Chat rules:** Double Trouble, Hydra (the top two both win), Chat Picks the Gun, Instant Replay,
    Double It and Give It to the Next Person, and Streamer's Shield (a key that cancels an effect).
- **OBS overlay** with the vote, a case-opening animation and the running effects, in two styles.
- **Control panel** in your browser, also usable as an OBS dock.
- **Safe by design:**
  - A panic key (Ctrl+Alt+End) stops everything at once.
  - Every bind and setting the app changes is put back, even after a crash.
  - A disconnect safeguard keeps you from getting a matchmaking cooldown.
- **No login needed:** the app reads your Twitch chat without your password or a bot account.

## Screenshots

The control panel, where you start voting, pick which effects chat can get and set everything up:

![The control panel: the live vote, the running effects and the effects list](screenshots/panel.png)

Mystery Buy and Sens Roulette open a case on stream. The overlay also comes in a CS2 menu style:

<p>
  <img src="screenshots/overlay-case.png" alt="A case opening on the overlay landing on 0.4× sensitivity" width="440">
  <img src="screenshots/overlay-cs2-style.png" alt="The overlay in the CS2 menu style" width="340">
</p>

Windows Update covers your screen at the worst possible moment, and fades away now and then so you get a
glimpse of the game:

![The fake Windows Update screen with the vote overlay on top](screenshots/windows-update.png)

## Getting started

The short version is below. The [setup tutorial](SETUP.md) walks through every step in detail, with a
fix for each common problem.

1. **Download** the zip from the [releases page](https://github.com/Arsynator/CS2-Chaos/releases/latest) and
   unzip it somewhere you can write to, for example `Documents\CS2Chaos`. Not Program Files: the app saves
   its settings next to `CS2Chaos.exe`.
2. **Run `CS2Chaos.exe`.** A tray icon appears and the control panel opens in your browser. If Windows
   SmartScreen warns about an unknown app, click "More info", then "Run anyway".
3. **Type your Twitch channel** in Settings and press Save.
4. **Connect CS2:** press "Set up game state", then restart CS2.
5. **Set up the command key** (needed for the effects that change your binds and settings):
   1. Press Install and copy the line it shows.
   2. Paste the line into the CS2 console (turn the console on in CS2's game settings if needed).
   3. In a match or practice map, press Test. Your crosshair should turn red for 2 seconds.
   4. If it did, press "It worked".
6. **Add the overlay to OBS:** copy the overlay address from the panel and add it as a Browser Source,
   1920 × 1080.
7. **Press "Start voting".** Chat votes by typing 1 to 4.

### Optional

- **Fake sounds:** put `.wav` or `.mp3` files in the `sounds` folder. `sounds\README.txt` lists the file
  names each effect looks for. The case-opening sounds are included.
- **Ad Break:** put your own videos (mp4, mov, mkv, webm and more) in the `videos` folder.
- **Quick-time events and Rage Quit** are off until you switch them on in the effects list, because they
  can disconnect you from the match. See "Disconnect safeguard" below for how the app avoids cooldowns.

### If something goes wrong

- Press **Ctrl+Alt+End** (the panic key) or "Stop everything" in the panel. Every effect stops, held keys
  are released, and your binds and settings are put back.
- If the app crashed or was closed hard, start it again with CS2 open. It finishes putting your settings
  back.
- Right-click the tray icon for the panel, the theme, panic and exit.

---

# Advanced

Everything below is for when you want to know exactly how the app works, or build it yourself.

## What the app touches

Everything runs locally. The app reads Twitch chat anonymously (no login) and listens on
`127.0.0.1` only. It writes exactly two things into your CS2 folder, both only when you press the
button for them in the panel: the game state config (`gamestate_integration_cs2chaos.cfg`) and the
command file (`game\csgo\cfg\cs2chaos\cmd.cfg`, see "Command key"). It never writes your binds
or any other config file directly.

## Setup in detail

1. Start `CS2Chaos.exe`. A tray icon appears with a balloon showing the panel URL, and the control
   panel opens in your browser (`http://127.0.0.1:8787/panel.html`). Only one copy runs at a time;
   starting it again just opens the panel.
2. **Twitch channel**: enter your channel name in Settings and save. The Twitch light goes green
   once the app has joined the chat.
3. **Game state**: press "Set up game state" in the panel. It writes
   `gamestate_integration_cs2chaos.cfg` into `<CS2>\game\csgo\cfg`. **Restart CS2** afterwards
   (CS2 reads these configs only at startup). The game state light goes green as soon as CS2 sends data.
4. **Binds**: the app finds your CS2 key binds (`cs2_user_keys_0_slot0.vcfg` in your Steam
   userdata) and reloads them when they change. Check the Binds view. If it picks the wrong
   Steam account, set the bind file path in Settings.
5. **Command key**: needed for the effects that change binds and settings (No Shooting, No
   Scoping, sensitivity and crosshair effects and more). Set it up once, see the next section.
6. Press **Start voting**.

Tray menu: Open panel, Copy overlay URL, Panic (stop all), Exit. Double-click the icon to open
the panel.

## Command key

Some effects can't work from outside the game. CS2 reads the mouse below anything this app can
intercept, so blocking mouse buttons or changing sensitivity is done through CS2's own console
instead. The app writes console commands into `cmd.cfg` and presses one key, the **command key**
(default `F13`), which you bind once to `exec cs2chaos/cmd`.

Setup, in the panel's "Command key" section:

1. **Install** creates the `cs2chaos` folder and an empty `cmd.cfg` in `<CS2>\game\csgo\cfg` and
   shows the line `bind F13 "exec cs2chaos/cmd"`. **Copy** it.
2. Open CS2's developer console (enable it in the game settings if needed), paste the line and
   press Enter. CS2 saves the bind itself. The command key must be one of `F13` to `F24`: they
   don't exist on normal keyboards, so they never clash with your binds (the app presses the key
   itself, you never need to). The app never changes or unbinds the command key, and the same key
   is pressed for every command. To use another one, change it in Settings, then Install and bind
   again.
3. **Test** (with CS2 in front) turns your crosshair red for 2 seconds, then puts it back. The 2
   seconds start once the app has actually pressed the key.
4. If it worked, press **It worked** (it stays disabled until a test has really been sent to CS2).
   Until then the effects that need the console show "command key not set up" and are never put
   up for a vote. Before the confirmation the app sends nothing to CS2 except the test itself; a
   leftover restore from an earlier run waits (it stays in the journal) until you confirm.

Changing the command key in Settings resets the confirmation, so you test the new key. The app
refuses the change while an effect is running or restores are still being sent (press Panic with
CS2 in front first), and refuses a key outside `F13` to `F24`, a key that is bound to something
in CS2, or the panic key.

The key is only pressed while CS2 is in front and you are not typing in chat; commands wait
otherwise. The app presses it at most about 8 times a second and batches commands into one file
write. With GSI connected, a restore only counts as done once it has been sent while you are
playing (not in a menu); until then it is sent again when you get back into the game.

If the panel keeps showing commands waiting to be sent, redo the command key setup, with CS2 in
front.

## What the app temporarily changes, and how it comes back

While an effect runs, the app may change, through the console:

- **binds**: e.g. unbinding MOUSE1 or MOUSE2, swapping or reversing the movement and mouse binds;
- **cvars**: e.g. `sensitivity`, `m_yaw`, `m_pitch`, crosshair and HUD settings, `cl_prefer_lefthanded`;
- **held actions**: e.g. `+duck` or `+forward`, released with `-duck` / `-forward`.

CS2 saves binds and cvars to your config, so a change that is not undone would still be there next
game. Therefore:

1. **Before** a change is sent, the original value is written to `restore-journal.json` next to the
   exe (temp file, then move, so it is never half-written). If it can't be journaled, it is not sent.
2. When the effect ends, on Panic, and on exit, the originals are sent back. Restores are sent more
   than once (right away, after about 1 s, and again after about 5 s or when you come back from
   chat/alt-tab), because a single key press can be lost. They are safe to repeat.
3. Original values come from your CS2 config files (`cs2_user_keys_0_slot0.vcfg`,
   `cs2_user_convars_0_slot0.vcfg`, `cs2_machine_convars.vcfg` in your Steam userdata folder). A
   setting whose original can't be determined is not changed, and its effect says so (for example
   "sensitivity unknown").
4. If CS2 saved a changed bind and the app re-read it, the journal still knows the true original.

If the journal can't be read at start, the app turns the console effects off ("restore journal
unreadable") rather than change things it could not undo.

### Crash recovery

If the app is killed (Task Manager, crash, power loss) while an effect is active, your binds or
cvars may still be changed in CS2. To fix it, **start the app again with CS2 open** (the journal is
replayed as soon as CS2 is in front and you are not typing). Or press **Panic** (hotkey or tray),
which restores everything it has journaled. Check your binds in CS2 afterwards if you want to be
sure. Deleting `restore-journal.json` removes the app's memory of what to restore: don't, unless
your binds and settings are already correct.

## OBS

- **Overlay**: add a Browser Source with URL `http://127.0.0.1:8787/overlay.html`, size
  **1920×1080**. The background is transparent. It shows the vote and the active effect.
- **Control panel as a dock**: Docks → Custom Browser Docks, URL `http://127.0.0.1:8787/panel.html`.

To use another port than 8787, close the app, edit `"port"` in `settings.json` (1024-65535), start the app, run "Set up game state" again, restart CS2 and
update both URLs.

## Fake sounds

The case-opening sounds come with the app. The fake sound effects are not shipped: drop your own
`.wav` or `.mp3` files into the `sounds\` folder next to the exe. The exact file names are in [`sounds/README.txt`](src/CS2Chaos/sounds/README.txt).
An effect without files shows "no sound files" and is never put up for a vote.

## Ad Break videos

Ad Break plays one of your own videos (mp4, m4v, mov, wmv, avi, mkv or webm) in the middle of the
screen and on the overlay, with a "Skip ad" button that never works. Put them in the `videos\` folder
next to the exe, or pick another folder in Settings. The sound plays on the fake-sound device. With no
videos, Ad Break is never put up for a vote.

## Disconnect safeguard

Rage Quit and the quick-time events (fail one and you are disconnected) are off by default.
Leaving a Competitive, Premier or Wingman match without reconnecting within a few minutes gives a
matchmaking cooldown (30 minutes, then 2 hours, 24 hours, 7 days). So in those modes the app, by default:

- disconnects you at most once per match (0 to 3, or "No limit" in Settings);
- never disconnects at match point, in overtime, or when a team is two rounds from winning;
- shows a "RECONNECT NOW" countdown until you are back in the match.

Casual, Deathmatch and the other unranked modes have no limit. A disconnect never gets you banned.

## Streamer's Shield

When chat votes for Streamer's Shield you get a shield (up to two). Press **Ctrl+Alt+Home** (change it in
Settings) to use one: it ends the newest running effect.

**Output device**: choose it in Settings, with a volume slider. The app does no routing: pick a
device that your mixer (ArsyMix or similar) sends to both your headset and the stream, so you and
viewers hear the same fake sound. If the device disappears the app falls back to the default
device and shows a warning.

"Deaf" mutes CS2's own audio session and restores it afterwards. Whether viewers also lose game
sound depends on how your mixer captures CS2.

## Panic key

**Ctrl+Alt+End** (change it in Settings) pauses voting, stops every effect, releases every key the
app holds and unmutes CS2. It works even while keys are being blocked. If the hotkey does not
respond, use "Panic (stop all)" in the tray menu: it does the same.

Panic also sends back every bind and setting the console changed (see above). The same cleanup
runs when the app exits normally (tray Exit) and when it hits an unhandled .NET exception; on exit
the app gets the restore press out while CS2 is in front (waiting up to 1 s), otherwise the next
start sends it. It can **not** run if the process is killed from Task Manager, fail-fasts, or the
PC loses power. Then a key the app was pressing can stay logically held, CS2 can stay muted, and
binds or cvars can stay changed. To recover:

- Start the app again with CS2 open, or press Panic: binds and settings come back from the journal.
- Tap the stuck key once.
- Unmute CS2 in the Windows volume mixer (right-click the speaker icon, "Open volume mixer").

Without the keyboard hook (the panel's "keyboard hook" light is off, e.g. after an install
failure) there is no panic hotkey, so Block, Force and Mouse effects never run; audio effects
still do.

## What pauses effects

Input effects (Block, Force, Mouse) only run while all of these hold; otherwise their timer
pauses and they resume when it is safe again:

- GSI is connected (CS2 sent data in the last 15 s). Without GSI these effects can't be fired
  and the panel says "GSI not connected".
- CS2 is the foreground window: alt-tab, OBS or Discord in front pauses everything.
- You are playing, not typing: chat open, console or Esc menu (`player.activity` is not
  `playing`) pauses.
- With "wait until alive" on (default): the round is live and you are alive, so freezetime, the
  buy period at round start, warmup, halftime, round end and being dead all pause.

A voted effect that can't run yet is queued and starts when it can. Voting waits for it. A queued
effect is dropped when the match ends, on Stop all, or when CS2 has sent no GSI data for 60 s
(you left the match early or closed CS2). Audio effects (fake sounds, Deaf) run
immediately in any phase.

## Known limits

- Windows only. Needs a low-level **keyboard** hook (there is no mouse hook; CS2 reads the mouse
  below it); some anti-cheat software, or running CS2 elevated while the app isn't, can stop the
  hook from seeing or blocking keys. The "keyboard hook" light shows whether it is installed.
- Keyboard keys are blocked by the hook. Mouse buttons are blocked by unbinding them through the
  command key, so those effects need the command key set up.
- Force effects send simulated key presses and mouse moves (with human-like timing). If CS2
  ignores them on your system, disable the Force and Mouse effects in the panel.
- **Not verified in game yet.** The command-key channel, the restore flow and the console-driven
  effects are covered by automated tests with fakes, but have not been run against a real CS2
  session. In particular unchecked: that CS2 accepts a simulated `F13` press, that `exec` of `cmd.cfg` picks up a rewritten file every time,
  how CS2 handles several restore presses in a row, and the exact console commands some effects
  use (for example `use weapon_...` and `slotN`). Test with the streamer-safe effects first, in an
  offline match with bots, and check your binds afterwards.
- While you hold a key, an effect that releases the same action through the console (for example
  a forced `-duck`) can release it for you; the app presses the key again, mouse buttons included
  (not while an effect has that button unbound or swapped).
- When an effect rebinds or unbinds a key (No Shooting, Mouse Swap, Reverse Controls), it also
  releases the key's old action through the console, so a key you were holding never leaves the
  action stuck. Press the key again to use its new meaning.
- Effects use the keys bound in your CS2 config; an action with no key bound makes its effect
  unavailable ("... is not bound").
- The port is changed only in `settings.json`, with the app closed (see OBS above).
- Only the most recently used Steam account's bind file is picked automatically.
- The app keeps no log file; the last error is shown in the panel status.

## Themes

The panel has two looks: **Chaos** (the default, matching the overlay) and **CS2 menu** (styled after
the game's main menu). Switch with the Theme button at the top of the panel or from the tray icon's
right-click menu; the choice is saved and both follow it.

The OBS overlay has its own choice, because viewers see it: **Look on stream** in the panel's OBS overlay
section (Chaos or CS2 menu). The overlay switches live, without refreshing the Browser Source. To pin a
look on one Browser Source regardless of that setting, add `?theme=cs2` or `?theme=chaos` to its
address (it combines with `?pos=`, e.g. `overlay.html?pos=bl&theme=cs2`).

## Building from source

Needs the .NET 8 SDK on Windows (x64).

```
dotnet publish src/CS2Chaos -c Release -r win-x64 --self-contained false -o publish
```

Run `publish\CS2Chaos.exe`. Keep the folder together: `wwwroot\` (overlay and panel pages),
`sounds\` and `videos\` must stay next to the exe. `settings.json` is created next to the exe.

## License

MIT. See `LICENSE`.

---

Made by Arsynator.
