# Smart haptics

Smart haptics makes haptics for games that know nothing of the DualSense. It works in compatibility mode with HD haptics on, over USB or Bluetooth. It has one switch, shown on its own page and in the title bar, and is off until you use it.

The model is the PS5: the trigger is stiff where a real one is, a shot is one push in the hands, and most of what goes on in a scene is not felt at all. It reacts to what you do. It makes no sound on the controller's speaker.

## What it does

| Heard, seen or pressed | Felt |
| --- | --- |
| Your own shot | One clean push: short for a pistol, deep and long for a shotgun, even in automatic fire |
| Explosion or impact | One deep thump, then the lows of the explosion's own sound until it fades. If the game sends vibration of its own, that is played instead |
| Drawing a bow (R2) | Resistance that grows with the pull, small jerks of the string, and a snap when you let go |
| Heartbeat | Two deep beats in the game's rhythm |
| Rain | Small scattered taps on both sides |
| Wind | A soft push that wanders between the hands and follows the gusts |
| Road | An even hum on asphalt, irregular knocks on dirt |
| Engine and gears | A hum that follows the engine speed, one hit per gear |
| Red picture edge (optional) | A heartbeat, faster the redder it gets |

The shooter profile uses only the first two. Other people's shots, heartbeat, rain and the rest are at zero until you raise them; the driving and adventure profiles turn on what belongs to them.

## One shot, one push

A shot counts as yours only if it follows from pressing the fire button. Most games also vibrate with a shot, and that arrives before the sound of it can be recognised:

- While the app does not know the game yet, such a shot is left to the game's vibration and nothing is added.
- Once vibration and sound have come together twice, the vibration gives the moment and the weapon's own push takes its place. The rest of that vibration is held back, so it does not knock again.
- One pull is one shot, unless the gun fires on by itself. Another vibration within a pull counts as a round only if it is as strong as the gun's and comes in its rhythm; any other, such as a hit you take, is played as the game sent it.
- Other people's shots while your trigger is down are told apart by where they come from (your own gun is in the middle), how loud they are, and whether they fit your gun's rhythm. How deep a shot sounds is no help: that varies as much from shot to shot as between guns.
- In a game that does not vibrate, the sound gives the moment.
- In automatic fire the app keeps the gun's rhythm, so a round that drowns in noise is still felt. It stops when you let go, or after at most two rounds of silence.

## The trigger and your weapon

The gun trigger has free travel, then a short stiff stretch, and breaks at its end. The depth and rhythm of your own shots tell what you are holding. After about three shots:

| Weapon | R2 | L2 |
| --- | --- | --- |
| Light, like a pistol | Breaks early, light | Light |
| Automatic | Breaks earliest, light | Medium |
| Heavy, like a shotgun or sniper rifle | Breaks late, heavy | Heavy |
| Not known yet | In between | Light |

It changes only while the trigger is let go, and stays the same while the shot goes off: the recoil is in the hands. **Soft trigger tremble in automatic fire** makes R2 tremble gently at the gun's rate. It is off at first, because the trigger's motor can be heard.

**Fire exactly on the trigger's click** hides the pull from the game until the click, so the shot falls on it. It starts once two of your shots have been heard and stops when R2 is held for long without one, as a throttle is; until then the trigger works as usual. The page also says so when R2 behaves like a throttle.

## Told apart from music

A drum has the shape of a shot, so shape alone does not settle it. Each sudden sound gets a confidence, a light calculation from eight clues: how much of it lies in the middle band and in the highs, how far it stands out from the loudest and from the usual sound just before, whether it falls where the beat of the music is expected, whether it has a tone, and whether the sound around it is music. Then:

- A sound that is not sure enough is left out, and counted as left out.
- At your gun's own moment after the pull, or in the rhythm of its automatic fire, a quarter of that is enough. Together with the game's own vibration none is needed.
- A deep sound that is not sure is looked at once more 60 ms later. If its lows are still there, it was an explosion. Such an explosion is felt about 60 ms later than others.

**This game, and diagnosis** on the page has a strictness for each game, says what was learned about it (how long after the pull its bang comes, whether it vibrates with each shot), and can forget that again. All of it stays in this PC's game list. The same section shows, apart from each other, when the last sound arrived, how long recognising took, how long sending took, how many sudden sounds were heard, and how many knocks were played.

**Pitch of a shot** and **Length of a shot** under *Accuracy and strength* change your own shot and nothing else. In automatic fire no push reaches into the next round, however long it is set.

There is no neural network. The eight clues were enough to cut the mistakes by more than half, they cost next to nothing in the loop that has to be on time, and a model trained on real game sound with a licence that allows it was not at hand.

## How it works

1. [`GameAudioCapture`](../src/DualSenseStudio.App/Services/GameAudioHaptics.cs) takes the sound of the game in front, and of nothing else (Windows 10 2004 or later).
2. [`SoundSense`](../src/DualSenseStudio.App/Services/SoundSense.cs) splits it into five bands every 5 ms and looks for the shape of each event: how fast it rises, in which bands, how it fades, and whether it keeps the beat of music. Nothing is sent anywhere.
3. [`SmartHaptics`](../src/DualSenseStudio.App/Services/SmartHaptics.cs) joins this with your buttons, the game's vibration and, if you allow them, Forza's Data Out and the edge of the picture.
4. [`RecoilClock`](../src/DualSenseStudio.App/Services/RecoilClock.cs) decides which shots are yours and when each is felt, and [`WeaponSense`](../src/DualSenseStudio.App/Services/WeaponSense.cs) learns the weapon.
5. [`SmartVoice`](../src/DualSenseStudio.App/Services/SmartVoice.cs) draws the haptics, and [`ControllerAudio`](../src/DualSenseStudio.App/Services/ControllerAudio.cs) plays them together with the game's own rumble.

## What was measured

### Shots in music, before and after

On 25 December 2026, version 2.3.0 and what became 2.4.1 heard the same made-up sounds. The rules were set with one set of sounds, checked with a second, and then measured **once** with a third that had not been used before; these are its numbers. A mistake is a hit that would be acted on although there was no shot. **These are not recordings of real games.**

| Sound | Mistakes a minute, 2.3.0 → 2.4.1 | Recognised, 2.3.0 → 2.4.1 | Slowest twentieth |
| --- | --- | --- | --- |
| Music alone | 45.8 → 14.5 | | |
| Steady beat | 12.0 → 2.0 | | |
| Speech | 31.0 → 22.5 | | |
| Single shots in music | 51.8 → 12.8 | 256 → 254 of 279 | 16.2 ms → 16.2 ms |
| Automatic fire in music | 26.7 → 3.3 | 326 → 326 of 391 | 19.7 ms → 19.7 ms |
| Explosions in music | 33.0 → 5.3 | 69 → 69 of 86 | 28.4 ms → 74.7 ms |
| Shots with speech and noise | 3.5 → 1.0 | 101 → 100 of 103 | 15.7 ms → 16.1 ms |
| Single shots alone | 0 → 0 | 66 → 66 of 66 | 12.7 ms → 12.7 ms |
| Automatic fire alone | 0 → 0 | 371 → 371 of 406 | 18.7 ms → 18.7 ms |
| Explosions alone | 2.7 → 2.7 | 17 → 17 of 21 | 23.6 ms → 23.6 ms |
| Silence, noise, rain, engine | 0 → 0 | | |

- All sounds with music together: 1,116 mistakes became 291, 74 % fewer.
- What it costs: of single shots in music 2 of 279 more are missed, and an explosion that needs the second look comes about 60 ms late.
- With a trigger that is tapped to music while no shot falls, 534 knocks for 1,521 pulls became 178.
- The tests keep these limits: at most half of 2.3.0's mistakes in every group with music, and at most one shot in a hundred fewer.
- Not measured: recordings of real games, and how it feels in the hands.

### Version 2.3.0

On 24 December 2026, on one PC, with sounds made for the test. **These are not recordings of real games**, so expect other numbers in yours.

| Sound | Recognised | Delay added by recognition |
| --- | --- | --- |
| Gunshots alone | 57 of 57 | 11–12 ms typical, 17 ms for the slowest tenth |
| Gunshots with speech and noise | 92 of 98 | same |
| Gunshots in a very dense mix | 51 of 84 | same |
| Automatic fire, 500 / 700 / 900 a minute | 137 of 137, 152 of 153, 164 of 176 | |
| The same with speech and noise | 124 of 129, 148 of 163, 124 of 177 | |
| Explosions | 16 of 18 | 28 ms |
| Heartbeats, 62 / 85 / 118 a minute | 46 of 50, 62 of 68, 92 of 96 | |
| Heartbeats under speech | 51 of 60 | |
| Gear changes, 4 and 8 cylinders | 21 of 25, 24 of 25 | about 220 ms |

- Through Windows' real per-program capture, a gunshot was recognised about 54 ms after the test program handed it to Windows. That includes Windows' own playback queue of roughly 20 ms.
- False alarms: 3–4 in 25 s of computer speech and 14–15 in 60 s of mixed music. Hits that keep a steady beat are cut to a fifth. Beeps, wind and quiet gave none.
- One drum-heavy song gave 26 false shots in 40 s, the worst case so far.
- One push per shot, counted in the waveform that goes to the actuators, with a made-up game that vibrates with each shot and one that does not: 6 of 6 for a pistol, 16 of 16 for an automatic at 600 a minute, 4 of 4 for a shotgun, in both. At most 1.2 % of the power lies above 250 Hz, where an actuator is heard as a rattle.
- Three-minute made-up fights with 3 shots a second from others, random in place and loudness, counted per 100 of your own shots. Knocks that belonged to nobody's trigger: 3 for a tapped pistol in a game without vibration and none with it; none for a held pistol; less than 1 for an automatic. Your own shots without a knock: at most 1 (the first two in a game that vibrates are the game's own). If the others stood in the very place of your gun and were as loud, a tapped pistol without vibration got 22, everything else at most 5.
- In the same fights with 91–105 hits taken: at most 4 were taken for a shot, those between the pull and the bang. The rest were left to the game.
- Weapon, after each of 35 pistol and 33 shotgun shots without other sounds: light 28 times and never heavy; heavy 27 times, light 3. Rifle shots one by one fall on either side of the middle. In automatic fire the rate was right to within one round a second in most cases.
- Wind was found in all six made-up winds, also under talk and gunfire, and not in music, speech, rain or road noise.
- Long music can pass for road noise. The road effect is therefore off except in the driving profile.
- All of it together takes about 2–3 % of one processor core.
- Not measured: how the haptics and the trigger feel on a controller, and whether games send their vibration at the moment of the shot. That needs real games and hands.

## Data Out for Forza

Turn on **Use official Data Out from Forza games** on the page, then in the game's HUD settings turn on Data Out with address `127.0.0.1` and port `5657`. Gears, engine speed, surface, puddles and crashes then come from the game instead of its sound. If another program holds the port, it is tried again every five seconds. The packet reader is tested with packets built from the published layout, not yet with a running game.

## Sharing profiles

**Save to share** writes a `.dshaptic` file: JSON with a name and the numbers on the page. Files over 16 KiB, with unknown fields or with values out of range are refused. A profile cannot switch smart haptics, the picture helper or the data helper on.
