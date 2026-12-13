# Setting up CS2 Chaos

This guide takes you from the download to chat voting on your game, step by step. It takes about ten
minutes. You only do it once: the app remembers everything.

**You need:** Windows 10 or 11, Counter-Strike 2, a Twitch channel, and OBS (or another streaming app
that can show a web page).

> [!WARNING]
> **Use at your own risk.** As of now CS2 Chaos is fine to use in game, but Valve can change VAC at any
> time, and a future update might flag some effects. **Using it in Premier is discouraged**, so other
> players can play for their rating in peace. Competitive, Casual and Deathmatch are fine.

## 1. Download and unzip

1. Go to the [releases page](https://github.com/Arsynator/CS2-Chaos/releases/latest) and download
   `CS2Chaos-…-win-x64.zip`.
2. Right-click the zip, choose **Extract All**, and extract it to a folder of your own, for example
   `Documents\CS2Chaos`.

   Don't put it in Program Files or keep running it from inside the zip: the app saves its settings next
   to `CS2Chaos.exe`, so it needs a folder it can write to.

## 2. Start the app

1. Double-click `CS2Chaos.exe`.
2. If Windows shows "Windows protected your PC", click **More info**, then **Run anyway**. This appears
   because the app is new and unsigned, not because something is wrong.
3. A CS2 Chaos icon appears in the tray (bottom right, you may need to click the ^ arrow), and the
   control panel opens in your browser.

Lost the panel? Double-click the tray icon, or go to `http://127.0.0.1:8787/panel.html`.

At the top of the panel are four lights: **Twitch chat**, **Game state**, **Keyboard hook** and **CS2 in
focus**. The steps below turn them on one by one.

## 3. Connect your Twitch chat

1. In the panel, open **Settings** (click it if it's folded up).
2. Type your channel name in **Twitch channel**, just the name, like `yourname`, not the full link.
3. Click **Save settings**.

The **Twitch chat** light turns on within a few seconds. The app only reads your chat: it never asks
for your Twitch password and never posts anything.

## 4. Connect CS2

This lets the app see when a round starts, when you die and what you're holding, so effects only hit
you while you're actually playing.

1. Under **Game state**, click **Set up game state**. The app adds one small file to your CS2 folder.
2. **Restart CS2** if it's open. CS2 only reads that file when it starts.
3. Make sure CS2 runs in **windowed** or **fullscreen windowed** (borderless) mode, not exclusive
   fullscreen: CS2 → Settings → Video → Display mode. Otherwise the screen effects can't be drawn over
   the game.

The **Game state** light turns on once you're in the CS2 menu or a match.

## 5. Set up the command key

Some effects change your CS2 settings for a short time, such as your sensitivity, crosshair or what your
mouse buttons do. The app does that through CS2's console, so it needs one key bound in CS2. You only
do this once.

1. Turn on the console in CS2: Settings → Game → **Enable Developer Console (~)** → Yes.
2. In the panel, under **Command key**, click **Install**, then **Copy**. You've copied a line like
   `bind F13 "exec cs2chaos/cmd"`.
3. In CS2, press the **~** key (left of 1) to open the console, paste the line with Ctrl+V and press
   Enter. Close the console again.

   F13 isn't a key on your keyboard, so this can't clash with your own binds. The app presses it for you.
4. Join a match or a practice map (Play → Practice → any map), then click **Test** in the panel and
   switch back to CS2. Your crosshair turns **red for 2 seconds**.
5. If it did, click **It worked**.

If the crosshair didn't change, check that you pasted the whole line and pressed Enter, then click Test
again with CS2 in front.

## 6. Add the overlay to OBS

The overlay shows the vote, the timer, the case openings and the running effects to your viewers.

1. In the panel, under **OBS overlay**, click **Copy** next to the address.
2. In OBS, click **+** under Sources → **Browser** → name it "CS2 Chaos" → OK.
3. Paste the address into **URL**, set **Width 1920** and **Height 1080**, and click OK.
4. Put the source above your game capture. Its background is see-through.

Too big or too small? Use the **Overlay size** slider in the panel.

You can also keep the panel inside OBS: Docks → **Custom Browser Docks**, name it "Chaos" and paste
`http://127.0.0.1:8787/panel.html`.

## 7. Choose your effects

Open the **Effects** list in the panel. Every effect has:

- a **switch**: turn off anything you don't want chat to pick;
- a **duration** in seconds (leave it empty for the default);
- a **Fire** button, to try it on yourself.

Some are off until you turn them on, because they can kick you out of a match: **Rage Quit** and the
**quick-time events** (like Simon Says and Prove You're Human). In Competitive,
Premier and Wingman the app keeps you from getting a matchmaking cooldown: it disconnects you at most
once per match, never at match point or in overtime, and reminds you to reconnect. You can change that
in Settings under **Disconnects per ranked match**.

## 8. Go live

1. Start a match.
2. Click **Start voting** in the panel.
3. Chat votes by typing **1**, **2**, **3** or **4**. When the timer runs out, the winning effect hits you.

**Pause** stops new votes, **Skip round** throws away the current vote, and **Stop everything** ends every
effect at once.

## Good to know

- **Panic key:** press **Ctrl+Alt+End** at any time to stop every effect and put all your settings back.
  It works even when the panel is closed.
- **Streamer's Shield:** some effects give you a shield. Press **Ctrl+Alt+Home** to use it and end the
  effect that's running.
- **Effects wait for you:** they pause while you're dead, in the buy phase, typing in chat or tabbed out,
  and pick up again when you're back.
- **Your settings are safe:** everything the app changes in CS2 is put back when the effect ends, even if
  the app or your PC crashed. Start the app again with CS2 open and it finishes the job.

## Extras

- **Fake sounds:** effects like Fake Footsteps and Fake Flashbang play sound files you add yourself. Put
  `.wav` or `.mp3` files in the `sounds` folder next to the app. `sounds\README.txt` lists the names each
  effect looks for. Pick which speakers or headphones they play on in Settings under **Fake sounds play
  on**. The case-opening sounds are already included.
- **Ad Break:** put your own short videos (mp4, mov, mkv, webm and more) in the `videos` folder. Ad Break
  plays one in the middle of your screen, with a "Skip ad" button that never works.
- **Overlay style:** the **Theme** button at the top of the panel switches between the loud Chaos style and
  a CS2 menu style.

## Something not working?

| Problem | What to do |
| --- | --- |
| The **Twitch chat** light stays off | Check the channel name in Settings (no `twitch.tv/`), then Save settings. |
| The **Game state** light stays off | Click Set up game state again, then fully close and restart CS2. |
| The **Keyboard hook** light is off | Close the app from the tray icon and start it again. |
| Effects say "command key not set up" | Do step 5 again, with CS2 in front when you click Test. |
| Screen effects don't show over the game | Set CS2 to windowed or fullscreen windowed (step 4). |
| Viewers see screen effects twice | Your OBS captures the whole display. Turn off "Show screen effects on the overlay" under OBS overlay. |
| An effect shows "no sound files" | Add sound files to the `sounds` folder, see Extras. |
| Something feels stuck | Press **Ctrl+Alt+End**. |

Still stuck? [Open an issue](https://github.com/Arsynator/CS2-Chaos/issues) and say what you tried.
