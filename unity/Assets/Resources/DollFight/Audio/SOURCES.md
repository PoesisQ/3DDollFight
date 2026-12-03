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
