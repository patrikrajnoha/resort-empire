# Resort Empire: Paradise Tycoon — dokumentácia prvého vydania

**Rozsah:** Prototype podľa Build Document IV §4 a SCRUM-126. **Plánovaný termín:** 15. decembra 2026. **Zdokumentovaná revízia:** lokálny `develop` na `0c7d61f` k 15. decembru 2026, vrátane opravy SCRUM-143. V nastaveniach projektu je verzia `1.0`, Android version code `1`. Finálny commit, APK a tag sa potvrdia pri odovzdaní. [Build Document IV](https://docs.google.com/document/d/10X2j8p_AwRmr4103MdLnX0faVNob0-8Sy5otXSyd6QA/edit) · [SCRUM-126](https://kamaratisbenefitmi.atlassian.net/browse/SCRUM-126)

## Obsah Prototype

| Budova | Potreba | Dostupnosť |
| --- | --- | --- |
| Reception | Rooms | Od začiatku, s Workerom |
| Restaurant | Food | Od začiatku, s Workerom |
| Beach Bar | Drinks | Od začiatku, bez Workera |
| Pool | Relax | Po odmene za vlnu 3, následná kúpa za 40 Coins pridá Workera |
| Bungalows | Ocean View | Po odmene za vlnu 6, následná kúpa za 40 Coins pridá Workera |

- **Osem vĺn.** Forecast zobrazuje požiadavky na služby vlastnených budov. Jeden hosť môže mať viac požiadaviek. Vlna sa spúšťa ručne. Po 90-sekundovom príchode riadny dopyt ďalej nepribúda a obsluha pokračuje, kým sa nedokončia všetky návštevy. Po poslednej odmene už ďalšia vlna nie je k dispozícii.
- **Kapacita a Workeri.** Budovy na Lv1–Lv3 majú 3, 5 a 7 miest. Jedno miesto obsluhuje jednu požiadavku naraz. Každá budova má jeden Worker slot. Bez Workera funguje približne na tretinový výkon. Bezplatný presun je možný medzi vlnami aj počas nich a mení rýchlosť už rozbehnutých služieb. Nákup a upgrade sa vykonávajú medzi vlnami.
- **Tablet a Sudden Rush.** Počas vlny tablet zobrazuje vybavené a čakajúce požiadavky, obsadenosť a príčinu preťaženia. Vo vlne 2 pridá nával šesť požiadaviek počas desiatich sekúnd, od 45. sekundy aktívnej vlny, do práve neobsadenej budovy. **Ignore** zavrie upozornenie a nával pokračuje.
- **Výsledok a ekonomika.** Hodnotenie 1–5★ vychádza z váženej spokojnosti, s dvojnásobnou váhou Ocean View. Päť hviezdičiek začína od 90 %, Perfect znamená 100 %. Suma Coins závisí od počtu vybavených požiadaviek a ratingu. Päťhviezdičková vlna 1 má osobitné dorovnanie na 200 Coins, ktoré sa odpočíta z odmeny za vlnu 7. Výsledok udeľuje aj Resort Value a pri vyššom ratingu Energy. Odmena sa pripíše raz cez **Claim Rewards**. Odporúčanie upgradu závisí od príčiny radu a dostupnosti upgradu. Bežné ceny sú 200 Coins za Lv2 a 400 za Lv3. Prvý oprávnený tutoriálový upgrade je jednorazovo bezplatný.
- **Energy.** Hráč môže použiť za 3 Energy jeden boost na budovu za vlnu. Na 15 sekúnd skráti čas obsluhy na polovicu. Pri nedostatku Energy ponúka Prototype dobrovoľnú lokálnu simuláciu odmeneného videa. Vlna sa pri nej pozastaví. Energy sa časom nedopĺňa.
- **Uloženie a offline.** Progres sa zapisuje lokálne do JSON checkpointov. Uložená rozbehnutá vlna sa načíta v pozastavenom stave a hráč ju obnoví cez **Resume Wave**. Čas a obsluha mimo aplikácie nepostupujú. Firebase Authentication a Cloud Firestore poskytujú voliteľnú anonymnú identitu a synchronizáciu uložených dát. Pri konflikte sa lokálny progres zachová. Obnova na novom zariadení po strate anonymnej identity nie je overená.

Zdroj parametrov je [DemoEconomy.asset](../../Assets/_ResortEmpire/Data/Progression/DemoEconomy.asset). VIP návštevy, Spa, Manageri a Specialisti, dodatočný nábor, úrovne Lv4–Lv5, Reputation, Materials a Gems patria do širšieho návrhu. [Matica pôvodných požiadaviek](RequirementsTraceability.md)

## Technická architektúra

| Modul | Zodpovednosť |
| --- | --- |
| [Scény](../../Assets/_ResortEmpire/Scenes) a [UI](../../Assets/_ResortEmpire/Scripts/UI) | `MainMenu` je vstupná scéna a `Resort` obsahuje ostrov. Presentery zobrazujú stav a posielajú príkazy. `ResortUiStateCoordinator` prepína herné obrazovky podľa fázy. |
| [Core](../../Assets/_ResortEmpire/Scripts/Core) a [Waves](../../Assets/_ResortEmpire/Scripts/Waves) | Herné fázy, simulačný čas, dopyt, FIFO rady, rezervácia miest, obsluha, Sudden Rush a checkpoint aktívnej vlny. |
| [Staff](../../Assets/_ResortEmpire/Scripts/Staff) a [Progression](../../Assets/_ResortEmpire/Scripts/Progression) | `WorkerManager` spravuje pridelenie Workerov. `ResortProgressionRuntime` spravuje budovy, zdroje a odmeny a potvrdzuje príkazy po úspešnom zápise uloženia. |
| [Integration](../../Assets/_ResortEmpire/Scripts/Integration) | `ResortGameplayBootstrap` zapája simuláciu, perzistenciu a UI fasádu. Úložisko používa `Application.persistentDataPath`. Firebase outbox odosiela zmeny pri dostupnej sieti a kontroluje revízie. [Pravidlá Firestore](../../firestore.rules) |
| [Tutorial](../../Assets/_ResortEmpire/Scripts/Tutorial) a [telemetria](../qa/GameplayMetrics.md) | Tutoriál ukladá dosiahnuté míľniky. Lokálne herné metriky umožňujú analyzovať výsledky vĺn. Export diagnostiky je dostupný v Editor/Development Build. |

### Uloženia

**Continue** vyberá posledné platné lokálne uloženie. **New Game** pri nahradení obsadeného slotu vyžiada potvrdenie. Správca podporuje tri sloty v priečinku `save-slots`. Obnova z cloudu vyžaduje dostupnú anonymnú identitu a potvrdenie hráča, pričom existujúci lokálny súbor sa zálohuje. Pri spore revízií sa cloudový zápis daného slotu zastaví. [Manuálny test ukladania](../qa/SaveSlotManualTestPlan.md) · [Firebase testy](../../Tests/Firebase/README.md)

## Android APK

Postup predpokladá [pripravené Unity prostredie](../../README.md#spustenie-v-unity). V **File → Build Profiles** zvoľte Android. Poradie povolených scén je `MainMenu`, `Resort`. Vypnite **Development Build**, **Build App Bundle** a export Gradle projektu. Zostavte APK. Projektový build handler nastaví kompresiu **LZ4HC**. [Zostavovací skript](../../Assets/Editor/ResortApkBuild.cs)

Alternatívne spustite v PowerShelli z koreňa projektu. Cestu k Unity prispôsobte inštalácii.

```powershell
$unityEditor = 'C:\Program Files\Unity\Hub\Editor\6000.4.0f1\Editor\Unity.exe'
$projectRoot = (Get-Location).Path
$env:RESORT_EMPIRE_APK_PATH = Join-Path $projectRoot 'Builds/Android/ResortEmpire-Prototype.apk'
New-Item -ItemType Directory -Force -Path (Join-Path $projectRoot 'Logs') | Out-Null
$buildLog = Join-Path $projectRoot 'Logs/prototype-android-build.log'
$build = Start-Process -FilePath $unityEditor -ArgumentList "-batchmode -quit -projectPath `"$projectRoot`" -buildTarget Android -executeMethod ResortApkBuild.Build -logFile `"$buildLog`"" -WindowStyle Hidden -Wait -PassThru
if ($build.ExitCode -ne 0 -or !(Test-Path -LiteralPath $env:RESORT_EMPIRE_APK_PATH)) {
    throw "Android build failed. See $buildLog"
}
```

Batch postup používa bežný build bez Development príznaku. Projekt je nastavený na **ARM64**, **Android API 25+** a landscape. Pre konkrétne APK zaznamenajte skutočnú veľkosť, SHA-256, verziu, zdrojový commit a podpis. Pomocou `aapt dump badging <apk>` skontrolujte balík `com.resortempire.game`, SDK, ABI a neprítomnosť príznaku `application-debuggable`. Na fyzickom zariadení overte inštaláciu, štart, ovládanie a neprítomnosť **Developer Mode** v nastaveniach. Potom priraďte k schválenej revízii tag a sprístupnite APK tímu. [SCRUM-107](https://kamaratisbenefitmi.atlassian.net/browse/SCRUM-107) · [SCRUM-126](https://kamaratisbenefitmi.atlassian.net/browse/SCRUM-126)

## Overenie a otvorené body

Automatické testy sa spúšťajú cez **Window → General → Test Runner** v režimoch EditMode a PlayMode. Balíky testov sú v [Tests/Gameplay](../../Assets/_ResortEmpire/Tests/Gameplay). Pre Firebase sa používa [samostatný opt-in postup s emulátormi](../../Tests/Firebase/README.md).

| Dôkaz | Výsledok a hranice overenia |
| --- | --- |
| [Overenie hernej slučky z 10. novembra](../qa/PrototypeLoopVerification.md) | Staršia revízia v Play Mode cez herné ovládanie dokončila vlny 1–2. |
| [Regresný základ](../qa/TEST_BASELINE.md) a [vyvažovanie](../qa/GameplayMetrics.md) | Historické merania. Osem simulovaných vĺn používalo starší dopyt a odmeny, napríklad 36 požiadaviek vo vlne 1 oproti súčasným 22. Hodnotenia z týchto meraní preto neplatia pre aktuálnu konfiguráciu. |
| [SCRUM-143](https://kamaratisbenefitmi.atlassian.net/browse/SCRUM-143) | V `eb7ea9a` skóre zahŕňalo aj chôdzu od rezervácie miesta po usadenie. Oprava `ece0029`, zlúčená do lokálneho `develop`, končí meranie pri rezervácii a ukladá tento čas do checkpointu. Cielený EditMode beh na pracovnej oprave z 14. decembra vykázal 63 úspešných testov. Samostatný automatizovaný test vyvažovania našiel zostavu s 5★ pre každú z ôsmich vĺn. |
| Android | Kandidát `ResortEmpire-Android-Release-4211b14.apk` bol úspešne zostavený cez `ResortApkBuild.Build` v Unity 6000.4.0f1. Výsledok kontroly balíka je uvedený nižšie. |

### Kontrola kandidáta Android z 15. decembra 2026

| Kontrola | Výsledok |
| --- | --- |
| Zdroj | Zostavovacia kópia bola na commite `4211b1439d4ce3752794d4a0b3c3f17546d4fd89`. Po zostavení mala lokálne zmeny v atlasoch troch dynamických fontov Rubik a v nastaveniach VS Code. |
| Balík | `com.resortempire.game`, verzia `1.0` (version code `1`), ARM64, minimum API 25, target API 36. Príznak `application-debuggable` v manifeste chýba. |
| Integrita a veľkosť | CRC všetkých 639 položiek archívu je v poriadku. APK má 159 706 997 B (159,7 MB / 152,3 MiB), čo prekračuje orientačný cieľ N17. |
| Podpis | `apksigner` potvrdil platný podpis v2. APK používa certifikát `Android Debug`. Distribučný podpis tímu nebol použitý. |
| SHA-256 | `a7b7a51bc50a2025e97e70eba8f435696ae9eb4af3b6a6b311974ed4d9676133` |
| Kontrola na telefóne | Na Google Pixel 9 (Android 17, 2424 × 1080 na šírku) sa APK úspešne nainštaloval cez ADB ako aktualizácia. Hra sa spustila a **Continue** otvorilo existujúci progres. Hlavné menu, výsledok vlny 1, ostrov a nastavenia pauzy mali čitateľný text. **Developer Mode** nebol v nastaveniach pauzy dostupný. |

### Vyvažovanie na pracovnej oprave SCRUM-143

Lokálny EditMode test `QueueWaitCampaignProbe` zo 14. decembra 2026 vybral najlepší výsledok z testovaných rozmiestnení pre každú vlnu. Medzi vlnami sa kupovali dostupné budovy a upgrady. Zostava sa nastavila pred štartom a počas vlny sa Workeri nepresúvali. Hodnoty v stĺpci „Pred opravou“ pochádzajú z rovnakého experimentu pri pôvodnom meraní.

| Vlna | Spokojnosť pred opravou | Spokojnosť po oprave | Rating po oprave | Budova bez Workera | Úrovne budov v poradí Reception, Restaurant, Beach Bar, Pool, Bungalows |
| ---: | ---: | ---: | :---: | --- | --- |
| 1 | 87,18 % | 100,00 % | 5★ | Reception | 1 / 1 / 1 |
| 2 | 80,25 % | 92,57 % | 5★ | Reception | 2 / 2 / 1 |
| 3 | 83,02 % | 99,44 % | 5★ | Reception | 2 / 2 / 2 |
| 4 | 85,75 % | 98,27 % | 5★ | Pool | 2 / 2 / 2 / 2 |
| 5 | 85,36 % | 98,21 % | 5★ | Reception | 3 / 2 / 2 / 2 |
| 6 | 86,72 % | 99,42 % | 5★ | Pool | 3 / 3 / 2 / 3 |
| 7 | 86,96 % | 97,12 % | 5★ | Reception | 3 / 3 / 3 / 3 / 2 |
| 8 | 89,74 % | 100,00 % | 5★ | Bungalows | 3 / 3 / 3 / 3 / 3 |

Výber najlepších zostáv ukazuje dosiahnuteľnosť v automatickom teste. S inými rozmiestneniami vyšli niektoré pokusy na 4★. Manuálny priechod vlnami 1–8, odložený nákup oboch budov, uloženie počas aktívnej vlny a návrat offline, ďalšie rozlíšenia a externý používateľský test zostávajú v akceptácii výsledného APK. Čas do načítania hlavného menu, FPS a odozva ostávajú nezmerané. Finálny tag zatiaľ nevznikol. [SCRUM-125](https://kamaratisbenefitmi.atlassian.net/browse/SCRUM-125)

V pôvodnom PDF vyžaduje **F44/O03** meranie vrátane obsluhy, zatiaľ čo **Build IV §4.4 a AC1b** definujú skóre podľa radu. **F14** očakáva automatické otvorenie tabletu. Aktuálne sa tablet otvára manuálne. **F55** vyžaduje zmenu konfigurácie bez novej verzie, pričom ekonomika momentálne používa asset pribalený do APK. Podrobnosti vrátane ďalších odchýlok sú v [matici požiadaviek](RequirementsTraceability.md).
