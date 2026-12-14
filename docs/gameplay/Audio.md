# Audio

`ResortAudio` (Integration) is the game's only audio player. It is created automatically at startup
from `Assets/_ResortEmpire/Resources/ResortAudioLibrary.asset` and survives scene loads, so no scene
needs an audio object. It only listens to existing events and never changes gameplay.

## Music

| Scene | Track |
| --- | --- |
| Main Menu | `Audio/Music/menu-happy-ukulele-island.mp3` |
| Resort (gameplay) | `Audio/Music/gameplay-peaceful-vacation.mp3` |

- Moving between the menu and gameplay crossfades the two tracks (1.2 s). Reloading a scene keeps
  the current track playing. With a single player, music never doubles.
- While a wave is paused (pause menu, or a restored wave waiting for Resume), music drops to 40%.
- When the app goes to the background (Android), the music pauses where it is and no effects play.
  It continues on return.
- The Resort camera has no `AudioListener`, so the audio player provides one when a scene has none
  and removes it when the scene has its own. There is always exactly one.
- Music is normalized to about −20 LUFS and imported as Streaming / Vorbis, so long tracks are not
  held decoded in Android memory.

## Sound effects

| Event | Trigger | File |
| --- | --- | --- |
| Button tap | Every `Button` in loaded scenes | `Sfx/ui-click.ogg` |
| Ship arrival | `BoatArrivalSignal.Arrived` | `Sfx/ship-arrival-bell.ogg` |
| Guests come ashore | 0.45 s after the ship arrives | `Sfx/guests-arrive-footsteps.ogg` |
| Wave start | Phase → `WAVE_INCOMING` | `Sfx/wave-start-steel.ogg` |
| Wave complete | Phase → `WAVE_COMPLETE` | `Sfx/wave-complete-steel.ogg` |
| Building purchase | `TransactionCommitted` (BuildingPurchased) | `Sfx/building-purchase.ogg` |
| Building upgrade | `TransactionCommitted` (BuildingUpgraded) | `Sfx/building-upgrade.ogg` |
| Reward claim | `TransactionCommitted` (WaveRewardClaimed) | `Sfx/reward-claim-coins.ogg` |
| Energy Boost | `TransactionCommitted` (EnergyBoostUsed) | `Sfx/energy-boost.ogg` |

Economy sounds follow committed transactions only. A rejected purchase or a repeated claim plays
nothing. The same sound is never repeated within 80 ms, so double taps do not double it.

To change a sound or its level, edit **ResortAudioLibrary** in the Inspector. No code changes are needed.

## Settings

The Music and Sound Effects sliders in the pause menu's Settings save to PlayerPrefs (`MusicVolume`,
`SfxVolume`) and apply immediately through `ResortAudio.SetMusicVolume` / `SetSfxVolume`. The levels
are restored on the next launch.

## Credits and licenses

Every audio file is CC0 (public domain): free for personal, educational and commercial use, with
no attribution required. Credit is given here anyway.

| File | Source | Author | License |
| --- | --- | --- | --- |
| `menu-happy-ukulele-island.mp3` | [Happy Ukelele Island Surfing Theme](https://opengameart.org/content/happy-ukelele-island-surfing-theme) | Tarush Singhal | CC0 |
| `gameplay-peaceful-vacation.mp3` | [Autism Island II - Peaceful Vacation](https://opengameart.org/content/autism-island-ii-peaceful-vacation) | Spring Spring | CC0 |
| `ui-click.ogg` (click_002) | [Interface Sounds](https://kenney.nl/assets/interface-sounds) | Kenney | CC0 |
| `building-upgrade.ogg` (maximize_006) | [Interface Sounds](https://kenney.nl/assets/interface-sounds) | Kenney | CC0 |
| `energy-boost.ogg` (maximize_008) | [Interface Sounds](https://kenney.nl/assets/interface-sounds) | Kenney | CC0 |
| `ship-arrival-bell.ogg` (impactBell_heavy_000) | [Impact Sounds](https://kenney.nl/assets/impact-sounds) | Kenney | CC0 |
| `guests-arrive-footsteps.ogg` (footstep_wood_001) | [Impact Sounds](https://kenney.nl/assets/impact-sounds) | Kenney | CC0 |
| `building-purchase.ogg` (impactPlank_medium_000) | [Impact Sounds](https://kenney.nl/assets/impact-sounds) | Kenney | CC0 |
| `wave-start-steel.ogg` (jingles_STEEL04) | [Music Jingles](https://kenney.nl/assets/music-jingles) | Kenney | CC0 |
| `wave-complete-steel.ogg` (jingles_STEEL07) | [Music Jingles](https://kenney.nl/assets/music-jingles) | Kenney | CC0 |
| `reward-claim-coins.ogg` (handleCoins2) | [RPG Audio](https://kenney.nl/assets/rpg-audio) | Kenney | CC0 |

The music tracks were loudness-normalized and re-encoded. The sound effects are unmodified.

## Manual check (Play Mode and Android)

1. Launch: the menu music starts once. Tap buttons: each tap clicks once.
2. Continue: the menu music crossfades to the gameplay track, with no overlap and no restart.
3. Start a wave: a steel-drum jingle plays. When the boat docks, a bell rings, then footsteps.
4. Open the pause menu during a wave: the music softens. Resume: it returns to full level.
5. Move both Settings sliders: music and effects follow immediately and keep their levels after a restart.
6. Use Energy Boost, finish the wave (jingle), and collect the rewards (coins, once only).
7. Upgrade or buy a building between waves: one sound each. A locked or unaffordable building is silent.
8. On Android, press Home during a wave: audio stops. Return: the music continues, with no burst of effects.
9. Return to the Main Menu: the menu music comes back, never two tracks at once.
