# Contact audio

Five unmodified Ogg Vorbis files from **Kenney — Impact Sounds 1.0** (2019-12-19).
Downloaded from the official asset page on 2026-11-06. The remaining 125 pack assets
are not included. The five samples total 40,397 bytes.

- Asset page and CC0 declaration: https://kenney.nl/assets/impact-sounds
- Official usage and attribution guidance: https://kenney.nl/support
- License: https://creativecommons.org/publicdomain/zero/1.0/
- Original pack license: `Kenney-Impact-Sounds-LICENSE.txt` (included unchanged)
- Creator: Kenney, https://kenney.nl/

The asset page's normal download action requests a short-lived signed link from
`https://kenney.nl/download-link/6173736574732f696d706163742d736f756e6473`.
The downloaded ZIP SHA-256 was
`029D734AF1582474EDF3A694D1B0CEBC97C1C152F2F39FA34D4C2BAFC5DE77F8`.
The ZIP is not distributed with the project. Kenney's official support page
confirms CC0 use, including commercial projects; attribution is optional.
No Kenney logo is used.

| Local file (same path under original `Audio/`) | Use | SHA-256 |
| --- | --- | --- |
| `impactPunch_medium_000.ogg` | Light contact | `486988AA2D6440FFC4C62A0E8CCF3C23673BA84424BD4723378D451B7255EB5C` |
| `impactPunch_heavy_001.ogg` | Heavy contact | `F92F5CB6BA4FF2766497292FFD90865654317EECA976F5652E0708DBDCDC0DD9` |
| `impactMetal_light_002.ogg` | Guard | `25A96F90A9A1F88A531E824E126F0519504625E5635E65A72E4F31611428DB29` |
| `impactBell_heavy_004.ogg` | Parry | `49FE4FAFA2001BD0D312976796824571CA8429851F285997E1327D17BB34FD00` |
| `impactGlass_heavy_000.ogg` | Guard break | `B44B39A940E8948E74B9BD3776BFF980DF43CF220ABDAF0D467DC4C43C0244A5` |

`DuelFeedback` loads these packaged Resources assets once. There are no runtime
downloads. Each sample has a quiet synthesized impact underneath; missing samples
fall back to the complete synthesized sound. Feedback owns and destroys only its
generated clips, never the shared Resources clips.

## Live ultimate sound effects

`ultimate-ember.wav` and `ultimate-stone.wav` are original stereo effects
synthesized by `tools/generate_ultimate_audio.py`. The impact peaks land at
2.76 and 2.96 seconds after cinematic entry.

## Original combat soundscape

The following fourteen files are original procedural audio synthesized by
`tools/generate_combat_soundscape.py`. They use only deterministic oscillators,
envelopes, seeded filtered noise, delay taps and layered drum/bass/harmonic
synthesis. No external samples, recordings or third-party audio are used.
All use 16-bit PCM at 22,050 Hz. The three `-combat.wav` stems are stereo.
The base loops and short cues are mono. Regenerate and verify them from the
repository root with this command.

```sh
python tools/generate_combat_soundscape.py
```

| File | Use |
| --- | --- |
| `bgm-underground.wav` | 16-second, 120 BPM underground electronic drums and bass loop |
| `bgm-saint-maurice.wav` | 16-second church pad, sparse bells and reverb loop |
| `bgm-cloud.wav` | 16-second wind, airy strings and pad loop |
| `bgm-underground-combat.wav` | Syncopated FM synth, alternating stereo answers and metallic percussion |
| `bgm-saint-maurice-combat.wav` | Low mallet procession, deep drums and delayed bell counterpoint |
| `bgm-cloud-combat.wav` | Plucked high arpeggios, soft kick and an offbeat shaker |
| `whoosh-light.wav` | Light attack whoosh |
| `whoosh-heavy.wav` | Heavy attack whoosh |
| `ui-move.wav` | Short UI navigation cue |
| `ui-confirm.wav` | Rising UI confirmation cue |
| `ready.wav` | Three-beat countdown drum cue |
| `fight.wav` | Fight-start impact and stronger drum cue |
| `power-full.wav` | Rising power-ready notification |
| `ko-sub.wav` | KO sub-bass impact |

Each combat stem shares the downbeat, chord progression and 352,800 sample frames
of its stage bed. The game starts both loops on the same DSP clock tick and
brings up the stereo part during exchanges, low health and overtime. Strong
impacts briefly duck both parts. The generator checks channel count, duration,
peak level, DC offset and zero-valued file boundaries after writing.

## Arcade announcer

The six `announcer-*.wav` clips are English speech synthesized offline with
Microsoft Zira Desktop. `python tools/generate_announcer.py` regenerates them
on Windows with the English desktop voice installed. It trims silence, applies
light saturation and a short echo, then writes mono 22,050 Hz PCM.

READY and FIGHT follow the countdown. COUNTER marks a counterhit and GUARD
CRUSH marks a broken guard. PERFECT marks a parry, perfect dodge or a round
won at full health. On a flawless knockout, K.O. plays before PERFECT.

## Gale and Frost performance scores

The two stereo cues come from the supplied screen recordings. Their 48 kHz audio is trimmed at 1,600 samples per source frame with a 5 ms fade at each boundary. The clips retain the voices, music and hit transients from the references.

| In-game cue | Supplied recording | Source frame interval at 30 fps |
| --- | --- | --- |
| performance-gale.wav | 屏幕录制 2026-12-09 113904.mp4 | 28 through 269 |
| performance-frost.wav | 屏幕录制 2026-12-09 113957.mp4 | 23 through 326 |
