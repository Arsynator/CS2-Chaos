CS2 Chaos - fake sounds
=======================

Drop .wav or .mp3 files in this folder (next to the app). The app re-scans the folder each time,
so you can add files while it is running. An effect with no files is shown as "no sound files"
and is never picked.

File names must start with one of these prefixes. Several files per prefix are allowed
(add a number, e.g. fake_flash2.wav or fake_flash_2.wav); one is picked at random each play.

  fake_plant       Fake Bomb Plant
  fake_flash       Fake Flashbang
  fake_steps       Fake Footsteps
  fake_planted_vo  "Bomb Has Been Planted" voice line
  fake_defuse      Fake Defuse
  fake_awp         Fake AWP Shot
  fake_headshot    Fake Headshot (the hit sound)
  fake_empty       Fake Empty Click (out of ammo)
  fake_spotted     Fake "Enemy Spotted" (a teammate's radio line)

Case-opening sounds for Cursed Crosshair, Sens Roulette and Mystery Buy (included with the app; they
run silently without them):

  case_spin            the reel spinning: unlock sound, then one click per item passing the marker
  case_reveal_blue     the item landing, one per rarity
  case_reveal_purple
  case_reveal_pink
  case_reveal_red
  case_reveal_gold

Note: "fake_plant" does not match "fake_planted_vo.wav"; the character after the prefix must be
end of name, a digit, or "_"/"-" followed by a digit.

Getting the game's own sounds
-----------------------------
1. Open Source 2 Viewer (https://valveresourceformat.github.io/) and load
   <CS2 install>\game\csgo\pak01_dir.vpk
2. Search under these folders (exact paths: confirm in Source 2 Viewer, they can change with updates):
     sounds/weapons/c4/          bomb plant, defuse
     sounds/weapons/flashbang/   flashbang explosion
     sounds/player/footsteps/    footsteps
     sounds/vo/                  "bomb has been planted" announcer line, "enemy spotted" radio lines
     sounds/weapons/awp/         AWP shot
     sounds/player/              headshot hit sounds
     sounds/weapons/             clipempty_rifle / clipempty_pistol (dry fire)
3. Export the sounds as WAV and rename them to the prefixes above.

Output device: choose it in the app's settings (route it to your mixer, e.g. ArsyMix).
