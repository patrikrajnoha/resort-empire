# Tutoriál Resort Empire

V scéne **Resort** sa tutoriál začína privítaním od kapitánky Summer. Pokračuje pri spustení prvej vlny, na tablete s potrebami hostí, vo výsledkoch a medzi vlnami. Rio vysvetľuje aj ukazovatele na ostrove. Príručka **How to Play** je dostupná cez pauzu.

## 1. Úvod na ostrove a spustenie Wave 1

Na novom profile sa v spodnej časti ostrova otvorí dialóg **Captain Summer Introduction**. Počas prvých dvoch obrazoviek je ostrov jemne stmavený a HUD je skrytý. Po prehliadke sa HUD vráti a hráč môže vlnu kedykoľvek spustiť.

| Obrazovka | Text v hre | Čo hráč vidí a robí |
| --- | --- | --- |
| 1. Privítanie | “Congratulations on buying the island! I'm Summer, your ship captain. Welcome to your new resort!” | Summer privíta hráča na novom ostrove. Hráč ťukne na **Next**. |
| 2. Prehliadka | “We've got a reception, a restaurant, and a beach bar. Let's give our guests a stay they'll remember and turn this island into a resort empire!” | Kamera postupne ukáže **Reception → Restaurant → Beach Bar** a vráti sa na prehľad ostrova. Šípka je vždy nad práve predstavovanou budovou. **Next** sa sprístupní po prehliadke. |
| 3. Predpoveď | “Tap the NEXT indicator to see what your guests will need in the upcoming wave.” | Ruka ukazuje na **NEXT**. Po otvorení a zatvorení **Wave Forecast** sa kamera presunie k budove na nácvik. **Next** umožní prejsť na nácvik aj priamo. |
| 4. Príprava Workerov | “Let's prepare for the next wave. Tap this building and try moving a Worker.” | Kamera priblíži vhodnú obsadenú budovu. Jedno ťuknutie otvorí **Worker Allocation** a ruka označí **Move from here**. Po zatvorení bez presunu môže hráč skúsiť tú istú budovu znova. **Skip** a **Start Wave** sú dostupné bez presunu. |
| 5. Účinok presunu | “Moving Workers changes how quickly your buildings serve guests.” | Summer krátko vysvetlí výsledok úspešného presunu z ľubovoľnej platnej budovy. Kamera sa plynulo vráti na prehľad. |
| 6. Prví hostia | “Our first guests are ready to board. Tap Start Wave to give me the signal, and I'll bring them ashore.” | Ruka príde zdola a približne 5 sekúnd ukazuje pulzujúce tlačidlo **Start Wave 1**. Vlnu spustí hráč ťuknutím. |

Pri zapnutom obmedzení pohybu zostáva kamera počas prehliadky na mieste. Šípky sa stále vystriedajú v uvedenom poradí a ukazovacia ruka je statická. Jedno ťuknutie na budovu alebo jej značku otvorí **Worker Allocation**. Medzi vlnami ho hra rozlíši od druhého ťuknutia v okne 0,3 sekundy. Presun je voliteľný. Nácvik vyberá náhodne medzi najvhodnejšími obsadenými budovami podľa predpovedaných potrieb na jedno miesto. Zdroj smie mať nanajvýš rovnakú záťaž na miesto ako voľný cieľ. Ak vhodný zdroj neexistuje, tutoriál prejde k štartu vlny.

## 2. Wave 1 a tablet Wave Needs

| Miesto a spúšťač | Obsah nápovedy |
| --- | --- |
| **Viditeľný okraj zatvoreného tabletu**, hneď po **Start Wave 1** | Ruka predvedie potiahnutie od okraja dovnútra. Text je **Swipe left to open**, **Swipe right to open** alebo **Swipe up to open** podľa umiestnenia okraja. Tablet sa dá otvoriť aj ťuknutím na okraj. Ukážka beží počas príchodu lode a najviac 4,5 sekundy viditeľného času po pristátí. Ak ju prekryje pauza alebo panel, môže pokračovať po návrate. Po úplnom otvorení tabletu sa ukážka skončí. |
| **Spodný text v otvorenom tablete**, pri prvom úplnom otvorení v relácii | **Served counts completed needs.** Po troch sekundách nasleduje **Waiting shows the line. Long lines signal overload.** Čas plynie len pri úplne otvorenom a neprekrytom tablete. Rady sú celý čas viditeľné v kartách. Až po vysvetleniach môže Rio komentovať konkrétny rad. |
| **Pri okraji zatvoreného tabletu**, po skončení ukážky potiahnutia | Rio zobrazí pripomienku **Wave needs**, keď hostia čakajú pri službe bez Workera alebo sa vytvorí skutočné úzke miesto (**BOTTLENECK**). Pripomienka trvá najviac 5 sekúnd, kým podmienka platí. Je naviazaná na získanie míľnika `Queues`. |
| **Riadok služby a bublina vedľa otvoreného tabletu**, keď hostia čakajú pri službe bez Workera | V riadku je počet čakajúcich a **Tap to move a Worker**. Rio ukáže **Tap [potreba] to move a Worker.** Spodný text môže vysvetliť **Workers speed up service.** Ťuknutie na riadok otvorí **Worker Allocation** pre danú službu. |
| **Riadok služby a bublina vedľa otvoreného tabletu**, keď hostia čakajú pri službe s Workerom | V riadku je počet čakajúcich a **Seats full [obsadené]/[kapacita]**. Rio ukáže **Wait for a seat to open at [budova].** Spodný text môže vysvetliť **Guests wait until a seat opens.** |
| **Worker Allocation** a návrat do tabletu, po úspešnom presune | **Move from here** vyberá obsadenú zdrojovú budovu. Potvrdenie uvedie, ktorá budova sa zrýchli a ktorá spomalí. Tablet ukáže obnovu služby alebo novú situáciu na zdroji podľa stavu radu. |

Rio pri otvorenom tablete vysvetlí každú z dvoch príčin čakania najviac raz za reláciu, maximálne na 6 sekúnd. Služba bez Workera má prednosť. Po zmene problému alebo prekrytí tabletu môže bublina zmiznúť skôr. Jantárové pozadie karty označuje čakanie a červené stav **BOTTLENECK**. Karta po vyprázdnení radu obnoví základnú farbu. Textové stavy a farby kariet sú súčasťou tabletu aj v ďalších vlnách.

## 3. Výsledky vlny a vysvetlenie radu

Na obrazovke **Wave Complete** sa pri **Claim Rewards** môže zobraziť Rio, ak hráča čaká ďalšia vlna a lekcia ešte nebola dokončená. Bublina je pod tlačidlom, prípadne nad ním podľa dostupného miesta. Výber vychádza z hlavného radu vo výsledku odohranej vlny.

| Príčina | Text v hre |
| --- | --- |
| Prevládalo čakanie v službe bez Workera | “[Building] had a queue without a Worker. Move a Worker there before the next wave.” |
| Prevládalo čakanie na miesto a budova má ďalšiu úroveň | “Guests waited for seats at [Building].” V ďalších vlnách môže Rio pripomenúť, že vylepšenie pridá miesta. |

Vyzdvihnutie prvej odmeny cez **Claim Rewards** uzavrie prvovlnové nápovedy. Pri vhodnom kapacitnom probléme sa po odmene otvorí štandardný panel **Upgrade Suggestion**, ktorý ukáže zmenu kapacity a cenu. Hráč môže vykonať dostupný upgrade alebo zvoliť **Later** a vrátiť sa na ostrov. Pri chýbajúcom Workerovi alebo bez vhodnej budovy na upgrade sa tento panel preskočí.

## 4. Ostrov medzi vlnami a tlačidlo Upgrade

1. **Ostrov po prvej odmene.** Summer po vyzdvihnutí odmeny plynulo priblíži budovu s ďalšou úrovňou. Povie “Double-tap a building to open its details. Upgrading buildings improves their capabilities.” Ruka predvedie dvojité ťuknutie. Hráč môže lekciu ukončiť tlačidlom **Continue** alebo si otvoriť detail.
2. **Detail budovy.** Dvojité ťuknutie na budovu alebo jej písmenovú značku otvorí **Building Info**. Panel porovnáva súčasný a ďalší vzhľad budovy, kapacitu a cenu. Summer vysvetlí aktuálny a nasledujúci počet miest z dát vybratej budovy. Počas lekcie ruka **Tutorial Upgrade Hand** ukazuje zhora priamo na horný okraj aktívneho tlačidla **Upgrade**. Zobrazí sa pri budove v rámci prvého tipu o vylepšení alebo pri konkrétnej budove odporúčanej pre kapacitný problém. Tlačidlo musí mať dostupnú ďalšiu úroveň a hráč musí mať dosť Coins.
3. **Po zatvorení alebo vylepšení.** Po zatvorení detailu ruka zmizne a kamera sa vráti na prehľad ostrova. Nákup je voliteľný. Po nákupe sa na ostrove odhalí nový vzhľad budovy s obláčikom dymu, ukazovateľom priebehu a krátkou animáciou zmeny mierky.
4. **Pri ďalšom kapacitnom probléme.** Po neskoršej odmene sa môže na ostrove objaviť samostatná ruka na odporúčanej budove, približne na 6 sekúnd. Vyžaduje dostupný a zaplatiteľný upgrade a ďalšiu vlnu. Otvorením odporúčaného detailu sa nápoveda presunie na tlačidlo **Upgrade**. Výsledková lekcia sa po úspešnom vylepšení v danej relácii ďalej neponúka.

## 5. Nové pozemky Pool a Bungalows

| Kedy sa odomknú | Kde Rio ukáže tip |
| --- | --- |
| Po vyzdvihnutí odmeny za **Wave 3** | **Pool** |
| Po vyzdvihnutí odmeny za **Wave 6** | **Bungalows** |

Tip sa medzi vlnami zobrazuje pre práve ponúkaný, dostupný a ešte nekúpený pozemok. Pre každý pozemok sa ukáže najviac raz za profil. Ak je otvorená ponuka **Area Unlock**, Rio vysvetlí **Unlock** alebo neskorší návrat cez značku **+**. Ruka ukáže na **Unlock**, keď má hráč dostatok Coins. Pri nedostatku Coins bublina vysvetlí, ako sa k ponuke vrátiť. Ak sa tip prvýkrát ukáže priamo na ostrove, ruka ukáže na **+** a Rio vysvetlí, kde nájsť cenu. Bublina môže trvať najviac 8 sekúnd. Voľba **Later** ponechá pozemok dostupný cez **+**.

## 6. Pomoc na vyžiadanie v HUD ostrova

| Kam ťuknúť | Čo Rio vysvetlí |
| --- | --- |
| **Coins** | Platí sa nimi za vylepšenia budov a nové oblasti. |
| **Energy** | Počas vlny dočasne zrýchli službu jednej budovy. |
| **Resort Value** | Vyjadruje pokrok rezortu a rastie po vyzdvihnutí odmeny za vlnu. |
| **Predpoveď alebo stav vlny** | Medzi vlnami otvorí **Wave Forecast** s počtom potrieb za každú vlastnenú službu a spolu. **NEXT: X NEEDS** počíta požiadavky na služby. Sudden Rush sa v predpovedi nezobrazuje. Počas príchodu lode alebo aktívnej vlny odkáže na tablet. Pri uloženej vlne vysvetlí **Resume Wave**. Po poslednej vlne oznámi, že všetky vlny sú hotové. |

Bublina sa zobrazí v hornej časti ostrova najviac na 7 sekúnd. Zatvorí sa aj opätovným ťuknutím na rovnaký ukazovateľ, zmenou fázy alebo otvorením prekrývajúceho okna. Táto pomoc ostáva dostupná po dokončení aj po preskočení prvovlnových nápovedí. Ukazovateľ VIP je v prototype skrytý. Príručka spomína VIP návštevy ako plán do budúcnosti.

## 7. Pause → Settings → How to Play

**Captain Summer's Resort Guide** je príručka so Summer a Riom v hlavičke. Pri každom otvorení začne na prvej strane. Má tlačidlá **Previous**, **Next** a **Close** a ukazovateľ aktuálnej strany.

| Strana | Obsah |
| --- | --- |
| **1. Your Resort** | Písmenové značky nad budovami, tri počiatočné služby a dvaja Workeri. |
| **2. Island HUD** | Pomoc po ťuknutí na ukazovateľ, Coins, Energy, Resort Value, predpoveď alebo stav vlny a plánované VIP návštevy. |
| **3. Guest Needs** | Predpoveď potrieb podľa služby a mapovanie **Rooms → Reception**, **Food → Restaurant**, **Drinks → Beach Bar**. |
| **4. Managing Workers** | Otvorenie **Worker Allocation** jedným ťuknutím na budovu alebo značku, bezplatný presun cez **Move from here** a dôsledky pre obe budovy. |
| **5. Running a Wave** | Ručné spustenie vlny, otvorenie tabletu cez okraj a príklad ukazovateľa **SERVED 6 / 12**. |
| **6. Queues and Bottlenecks** | Rozdiel medzi chýbajúcim Workerom a plnou kapacitou. Riešením je presun Workera alebo pridanie miest medzi vlnami. |
| **7. Rewards and Resort Growth** | Vyzdvihnutie odmien, investovanie Coins medzi vlnami, nové oblasti a dočasné zrýchlenie za Energy. |

**Turn Off Hints** je dostupné, kým je prvovlnový tutoriál aktívny. Uloží stav `Skipped` pre daný profil a skryje automatický úvod, prvovlnové nápovedy a neskoršie tipy od Ria k upgradom a pozemkom. Príručku možno ďalej otvárať aj po vypnutí nápovedí alebo po vyzdvihnutí prvej odmeny.

## 8. Priebeh a ukladanie

| Míľnik | Kedy sa používa |
| --- | --- |
| `Welcome` | Nový profil pred dokončením úvodu. |
| `Forecast` | Hráč dokončil prehliadku ostrova a Summer ukázala, kde nájsť predpoveď. |
| `Workers` | Podporovaný medzistav po `Forecast`. Presun Workera sa eviduje aj samostatne a spustenie vlny ho nevyžaduje. |
| `ReadyToStart` | Dosiahne sa úspešným presunom Workera pred vlnou alebo spustením prvej vlny. |
| `Queues` | Eviduje zobrazenie pripomienky radu pri zatvorenom tablete alebo zachytenie podmienky radu pri otvorenom tablete počas aktívnej vlny. |
| `Completed` | Uloží sa pri vyzdvihnutí prvej odmeny. Ostrovné tipy pre upgrade, Pool a Bungalows používajú vlastné uložené príznaky. |
| `Skipped` | Hráč vypol automatické nápovedy cez **Turn Off Hints**. |

Starší profil s už vyzdvihnutou odmenou sa načíta ako `Completed`, pokiaľ už nemá `Skipped`. Uložená rozbehnutá vlna alebo jej výsledok posunú skorší míľnik minimálne na `ReadyToStart`, takže hra pri návrate nezopakuje privítanie. Postup vysvetlení **Served** a **Waiting**, dve vysvetlenia radu pri otvorenom tablete a dokončenie lekcie s rukou na **Upgrade** sleduje kontrolér v relácii. Príznaky `UpgradeLocation`, `PoolPlot` a `BungalowsPlot` sa ukladajú pri prvom zobrazení príslušného tipu.

V debug paneli je prepínač **Tutorial On/Off**. Na klávesnici sa prepína cez **F6** a panel sa otvorí cez **F9**. V podporovaných zostavách je panel dostupný aj cez nastavenia pauzy. Debug prepínač ovláda automatické nápovedy v aktuálnom behu. Hráčska voľba **Turn Off Hints** sa ukladá do profilu.

## 9. Kde je tutoriál zapojený v Unity

| Súbor | Zodpovednosť |
| --- | --- |
| [Resort.unity](../../Assets/_ResortEmpire/Scenes/Resort.unity) a [ResortLearningUI.prefab](../../Assets/_ResortEmpire/Prefabs/UI/Tutorial/ResortLearningUI.prefab) | Scéna, canvas nápovedy, safe area a pripojené sprity. |
| [TutorialController.cs](../../Assets/_ResortEmpire/Scripts/Tutorial/TutorialController.cs) a [TutorialOverlayView.cs](../../Assets/_ResortEmpire/Scripts/Tutorial/TutorialOverlayView.cs) | Spúšťače, časovanie, vrstvy a pozície rúk, šípok a bublín. |
| [HowToPlayView.cs](../../Assets/_ResortEmpire/Scripts/Tutorial/HowToPlayView.cs) a [PauseMenuController.cs](../../Assets/_ResortEmpire/Scripts/UI/PauseMenuController.cs) | Sedem strán príručky, vstup z pauzy a tlačidlo **Turn Off Hints**. |
| [HomeIslandPresenter.cs](../../Assets/_ResortEmpire/Scripts/UI/HomeIslandPresenter.cs), [WaveNeedsPresenter.cs](../../Assets/_ResortEmpire/Scripts/UI/WaveNeedsPresenter.cs) a [BuildingInfoPanelPresenter.cs](../../Assets/_ResortEmpire/Scripts/UI/BuildingInfoPanelPresenter.cs) | Ukazovatele ostrova, texty tabletu a dostupnosť cieľového tlačidla **Upgrade**. |
| [TutorialMilestone.cs](../../Assets/_ResortEmpire/Scripts/Progression/TutorialMilestone.cs), [ResortProgressionRuntime.cs](../../Assets/_ResortEmpire/Scripts/Progression/ResortProgressionRuntime.cs) a [DemoEconomy.asset](../../Assets/_ResortEmpire/Data/Progression/DemoEconomy.asset) | Uložené míľniky, príznaky ostrovných tipov a vlny odomknutia pozemkov. |
| [Art/UI/Tutorial](../../Assets/_ResortEmpire/Art/UI/Tutorial/) | `TutorialPopupBackground.png`, `TutorialNextButton.png`, `SwipeHand.png`, šípky prehliadky a portréty Summer a Ria. |

Existujúce testy sú v [MainMenuNavigationTests.cs](../../Assets/_ResortEmpire/Tests/Gameplay/PlayMode/MainMenuNavigationTests.cs), [TutorialPresentationTests.cs](../../Assets/_ResortEmpire/Tests/Gameplay/EditMode/TutorialPresentationTests.cs) a [TutorialProgressionTests.cs](../../Assets/_ResortEmpire/Tests/Gameplay/EditMode/TutorialProgressionTests.cs). Play Mode pokrýva aj nácvik presunu, opätovné otvorenie výberu, presun z iného platného zdroja, návrat kamery, lekciu po odmene a funkčné ťuknutie na **Upgrade**.
