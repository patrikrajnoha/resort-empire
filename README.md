# Resort Empire: Paradise Tycoon

Resort Empire je študentská 2D izometrická manažérska hra pre Android. Hráč pripravuje tropický rezort, ručne spúšťa vlny hostí a podľa dopytu presúva Workerov. Odmeny použije na rozšírenie kapacity a výstavbu.

Prvé vydanie plánované na **15. decembra 2026** má rozsah **Prototype**. Zahŕňa osem vĺn, päť budov, tutoriál, lokálne hranie a ukladanie. Prehľad zhody s pôvodnými požiadavkami a stav akceptácie sú v [dokumentácii vydania](docs/release/PrototypeRelease.md).

## Spustenie v Unity

1. Nainštalujte Git a Git LFS. Po klonovaní spustite v koreňovom priečinku projektu `git lfs pull`.
2. Pridajte koreň projektu v Unity Hub a otvorte ho v **Unity 6000.4.0f1**. Na zostavenie APK doinštalujte **Android Build Support**, **Android SDK & NDK Tools** a **OpenJDK**.
3. Otvorte [MainMenu.unity](Assets/_ResortEmpire/Scenes/MainMenu.unity), spustite Play Mode a zvoľte **New Game** alebo **Continue**. Herná scéna je [Resort.unity](Assets/_ResortEmpire/Scenes/Resort.unity). Hra používa anglické rozhranie a orientáciu na šírku.

## Prvá hra

1. Otvorte **Wave Forecast** a porovnajte dopyt pri jednotlivých službách. Na začiatku máte tri budovy a dvoch Workerov.
2. Stlačte **Start Wave**. Počas vlny otvorte tablet **Wave Needs** ťuknutím na jeho indikátor alebo potiahnutím z okraja. Pri rade môžete presunúť Workera na neobsadenú budovu. Tým zrýchlite cieľovú službu a spomalíte zdrojovú.
3. Po obsluhe všetkých potrieb vyzdvihnite odmenu cez **Claim Rewards**. Medzi vlnami môžete zvyšovať kapacitu budov alebo sa vrátiť k dostupnej stavebnej parcele cez **+**. Pool sa sprístupní po vyzdvihnutí odmeny za vlnu 3, Bungalows po vlne 6.
4. Pokračujte do vlny 8. Pomoc kedykoľvek otvoríte cez **Pause → Settings → How to Play**. Podrobnosti sú v [sprievodcovi tutoriálom](docs/gameplay/Tutorial.md).

## Zostavenie a testy

- [Technická dokumentácia a postup zostavenia Android APK](docs/release/PrototypeRelease.md)
- [Súlad s funkčnými a nefunkčnými požiadavkami](docs/release/RequirementsTraceability.md)
- [Výsledky starších regresných testov](docs/qa/TEST_BASELINE.md) a [merania vyvažovania](docs/qa/GameplayMetrics.md)
- [Zvukové zdroje a licencie](docs/gameplay/Audio.md#credits-and-licenses)
