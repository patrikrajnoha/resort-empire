# Súlad Prototype s pôvodnými požiadavkami

Porovnanie k 14. decembru 2026 vychádza z tímového PDF *Resort Empire: Paradise Tycoon — Funkčné a nefunkčné požiadavky – návrh na prezentáciu* (55 funkčných a 26 nefunkčných požiadaviek), z [Build Document IV §4–5](https://docs.google.com/document/d/10X2j8p_AwRmr4103MdLnX0faVNob0-8Sy5otXSyd6QA/edit), [UI handoffu](https://docs.google.com/document/d/15Fl0n6qk64ITsSY-o66Ppj-vO_J84USLn_hisbE7i3U/edit), zdrojového kódu a úloh [SCRUM-125](https://kamaratisbenefitmi.atlassian.net/browse/SCRUM-125) a [SCRUM-126](https://kamaratisbenefitmi.atlassian.net/browse/SCRUM-126). PDF na strane 1 opisuje plánovanú hru bez fáz. Tabuľka na strane 8 potvrdzuje počet **definovaných požiadaviek**. Akceptácia konkrétneho buildu vyžaduje samostatné dôkazy.

V tabuľkách stav **V kóde** označuje funkcionalitu doloženú implementáciou. **Čiastočne** označuje obmedzený rozsah alebo zmenené správanie. **Rozpor** označuje odlišné pravidlo. **MVP** označuje funkcionalitu odloženú podľa Build IV. **Chýba** označuje konkrétnu chýbajúcu funkcionalitu. **Na overenie** označuje chýbajúce meranie alebo akceptačný dôkaz pre výsledný APK.

## Funkčné požiadavky

| PDF ID | Stav | Zistenie |
| --- | --- | --- |
| F01, F02 | V kóde | Počiatočný ostrov obsahuje Reception, Restaurant a Beach Bar a parcely pre Pool a Bungalows. Každá z piatich budov má vlastný typ potreby. |
| F03 | V kóde | Medzi vlnami sa platí Coins. Nákup sa zapíše hneď a sprevádza ho krátka vizuálna animácia výstavby. |
| F04 | Čiastočne | Kapacita rastie z 3 na 5 a 7 miest, základná doba obsluhy je rovnaká. Maximum Prototype je Lv3. Lv4–Lv5 patria do MVP. |
| F05, F08 | MVP | Ďalšie Worker sloty, kvalita, Materials a odomykanie obsahu cez Reputation. |
| F06 | V kóde | Building Info zobrazuje level, zmenu kapacity, cenu, chýbajúce Coins a dostupnosť upgradu. Po dosiahnutí maxima ďalší upgrade neponúka. |
| F07, F09, F10, F11 | V kóde | Odmena za vlnu 3 alebo 6 sprístupní parcelu. Kúpa pridá službu a jedného Workera. Pred kúpou je dopyt z tejto služby vynechaný aj vo forecaste. **Later** ponechá ponuku cez **+**. |
| F12, F13 | V kóde | Ručný štart jednej vlny bez poplatku. Forecast uvádza typy a plánované objemy potrieb vlastnených služieb. |
| F14 | Rozpor | Príchod lode sa animuje. Živý tablet hráč otvorí ručne, pri tutoriáli sa ukáže gesto. PDF výslovne žiada automatické otvorenie. |
| F15, F16 | V kóde | Hráč sleduje súhrny požiadaviek a NPC sa pohybujú automaticky. Po uplynutí príchodu sa čaká na dokončenie všetkých návštev. |
| F17, F18 | V kóde | Presun a Energy boost fungujú v aktívnej vlne aj pri dobehu. Výstavba a upgradovanie sú dostupné medzi vlnami. Tablet ukazuje rady a príčiny preťaženia. Číselná spokojnosť sa ukáže po vlne. |
| F19 | V kóde | Výsledok uvádza rating, spokojnosť, odmeny vrátane Resort Value a spätnú väzbu. |
| F20 | Čiastočne | Jednorazový claim funguje. Pri nedostatku personálu výsledok odporúča presun. Samostatná ponuka upgradu sa od druhej odmeny vytvára pri kapacitnom probléme a dostupnom upgrade. Voľba **Later** platí pre ponúknutý upgrade. Build IV AC6 určuje najdlhšie trvajúci bottleneck. Kód vyberá najvyšší súčet čakania pre jednu príčinu v budove. |
| F21 | V kóde | Nával vo vlne 2 sa vo forecaste nezobrazuje a zasiahne práve neobsadenú budovu. Ani zobrazenie, ani skrytie upozornenia nemení čas simulácie. |
| F22 | Čiastočne | Odmena vychádza z obslúžených jednotiek vrátane návalu a násobiča ratingu. Konfigurácia pridáva osobitné dorovnanie na 200 Coins pri 5★ vo vlne 1 a jeho odpočet vo vlne 7. |
| F23, F24, F26, F27, F28 | V kóde | Počet miest obmedzuje súbežné služby. Budova obsluhuje aj bez Workera, pomalšie. Presun je bezplatný a okamžitý aj pre rozbehnutú obsluhu. UI odlišuje obsadenosť a chýbajúci personál. |
| F25 | Čiastočne | Dvaja Workeri na začiatku, po jednom v balíkoch Pool a Bungalows. Dodatočný nábor patrí do MVP. |
| F29, F30 | MVP | Najímanie Workerov, klesajúci prínos ďalších slotov a špecializovaný personál. |
| F31 | Čiastočne | Coins za bežné vlny sa míňajú na nákup a upgrade budov. Nábor a príjem z VIP patria do MVP. |
| F32 | V kóde | Dočasné zrýchlenie obsluhy bez zmeny kapacity. Jedno použitie na budovu za vlnu. |
| F33 | Čiastočne | Energy pochádza z riadnych vĺn a dobrovoľnej lokálnej simulácie videa. Časom sa neregeneruje. Produkčná reklamná integrácia je v PDF podmienená rozhodnutím a príjem z VIP je súčasťou MVP. |
| F34, F35 | MVP | Gems, Materials a ich prémiové alebo pokročilé použitie. |
| F36, F37, F38, F39, F40, F41, F42, F43 | MVP | Typy VIP, náhľad, rozhodnutie o návšteve, Request Board, náprava nesplnených požiadaviek, Spa, zrýchlenie a výsledok. Prítomnosť prezentačných prefabov sama o sebe neposkytuje hrateľnú VIP návštevu. |
| F44 | Rozpor | PDF str. 4 a O03 požadujú interval do dokončenia služby. Build IV §4.4 a AC1b používajú čakanie na pridelenie miesta. V `eb7ea9a` končilo meranie pri fyzickom usadení. Oprava SCRUM-143 v lokálnom `develop` na `0c7d61f` ho končí pri rezervácii miesta, takže chôdza k stolu neznižuje spokojnosť. |
| F45, F46, F47 | V kóde | Rating 1–5★ a Perfect, vyššia váha Ocean View, nenulová odmena aj pri minime a spätná väzba bez straty získaného progresu. Dosiahnuteľnosť 5★ v každej vlne bez Energy sa overuje samostatne. |
| F48 | Čiastočne | Resort Value je viditeľné a rastie po vyzdvihnutí odmeny. Nákup budovy ani upgrade samy o sebe hodnotu nepridávajú. |
| F49 | MVP | Kumulatívna Reputation na odomykanie obsahu. |
| F50, F53 | V kóde | Pozastavenie a lokálny checkpoint zachovajú progres, obsluhu, boost a stav návalu. Na finálnom APK treba overiť pozadie aj úplné zatvorenie počas aktívnej vlny. |
| F51 | V kóde | Lokálny profil a voliteľný anonymný Firebase účet. Obnova po strate identity je otvorený bod O08. |
| F52, F54 | V kóde | Lokálne offline hranie, následná Firebase synchronizácia a kontrola revízií. Nasadený backend a reconnect treba overiť s výsledným APK. |
| F55 | Chýba | Parametre prichádzajú z lokálneho `DemoEconomy.asset`. Vzdialená úprava ekonomiky bez novej verzie aplikácie nie je v aktuálnej implementácii. |

Podklady k funkčnej časti tvoria [konfigurácia ekonomiky](../../Assets/_ResortEmpire/Data/Progression/DemoEconomy.asset), [WaveManager](../../Assets/_ResortEmpire/Scripts/Waves/WaveManager.cs), [runtime progresie](../../Assets/_ResortEmpire/Scripts/Progression/ResortProgressionRuntime.cs), [výpočet odmeny](../../Assets/_ResortEmpire/Scripts/Progression/WaveRewardCalculator.cs), [navigácia a tablet](../../Assets/_ResortEmpire/Scripts/Integration/ResortUiStateCoordinator.cs) a [SCRUM-143](https://kamaratisbenefitmi.atlassian.net/browse/SCRUM-143).

## Nefunkčné požiadavky

| PDF ID | Stav | Zistenie alebo potrebný dôkaz |
| --- | --- | --- |
| N01, N02 | V kóde | Unity 6000.4.0f1, Android ARM64, minimum API 25, orientácia na šírku. Inštalácia a štart finálneho APK na fyzickom zariadení sú súčasťou SCRUM-126. |
| N03 | Čiastočne | Projekt má 2D izometrické vizuály a evidenciu licencií zvukov. Úplná evidencia zdrojov a licencií všetkých prevzatých grafických assetov sa v auditovaných podkladoch nepotvrdila. |
| N04 | V kóde | Firebase Authentication a Cloud Firestore. Nasadenie pravidiel sa overuje samostatne. |
| N05 | Na overenie | Cieľ 3–7 minút na bežnú session s jednou až dvoma vlnami. Historická simulácia nie je meranie správania hráčov. |
| N06, N07 | V kóde | Hra nepoužíva tvrdý stav prehry ani offline penalizáciu. Základné príkazy sú dostupné ťuknutím, vrátane ovládania tabletu cez indikátor. Tutoriál ukazuje aj gesto na otvorenie tabletu. |
| N08 | Na overenie | Cieľ dvoch minút pre pochopenie forecastu, štartu a presunu. Chýba protokol externého testu s najmenej piatimi novými hráčmi a úspešnosťou aspoň 4 z 5. |
| N09, N10, N11 | V kóde | Tablet podporuje tri až päť služieb, zobrazuje textové a vizuálne indikátory a rozlišuje obsadené miesta a chýbajúceho Workera. Čitateľnosť na zariadeniach patrí do UI akceptácie. |
| N12, N13, N14 | V kóde | Anglické hráčske UI, jednotný štýl výsledkov a odomykania, spätná väzba s príčinou a ďalším krokom. |
| N15, N16 | Na overenie | Cold start približne do 10 s a aspoň 30 FPS pri piatich aktívnych potrebách na referenčnom zariadení. |
| N17 | Na overenie | Orientačný cieľ 150 MB prekročil kontrolovaný APK `5491684` (159 705 377 B). Výsledný APK treba zmerať. |
| N18 | V kóde | Presun Workera a boost sa spracujú lokálne bez čakania na server. |
| N19, N20 | V kóde | Lokálne transakcie a checkpointy chránia potvrdený progres. Výpadok siete alebo Firebase neblokuje lokálnu hru. Na výslednom APK treba overiť aj vynútené ukončenie a návrat offline. |
| N21, N22 | Čiastočne | Nárok na odmenu riadnej vlny je jednorazový. Nákup, upgrade a boost používajú kontrolu prostriedkov a transakčný zápis. Požiadavky na nábor a VIP platia pre MVP. |
| N23 | V kóde | Pravidlá Firestore viažu dáta na UID. Verzie a kontroly konfliktu chránia lokálny slot. Akceptácia na produkčnom backende ostáva otvorená. |
| N24, N25 | Na overenie | Staršie editorové testy pokrývajú vybrané pomery strán. Na výslednom APK overiť hlavné ovládanie a čitateľnosť vrátane výrezov displeja a zmerať prvú odozvu do 200 ms. |
| N26 | Na overenie | Vyžaduje sa zdokumentovaný priechod vlnami 1–8 bez pádu alebo trvalého zamrznutia na výslednej revízii. Staršie simulácie a jednotlivé scény slúžia ako čiastkové dôkazy. |

Podklady k nefunkčnej časti tvoria [nastavenia platformy](../../ProjectSettings/ProjectSettings.asset), [pravidlá Firestore](../../firestore.rules), [testovací základ](../qa/TEST_BASELINE.md), [licencie zvukov](../gameplay/Audio.md#credits-and-licenses) a [doklady o overení vydania](PrototypeRelease.md#overenie-a-otvorené-body).

## Otvorené body z PDF

| PDF ID | Stav pre prvé vydanie |
| --- | --- |
| O01 | Parametre sú v `DemoEconomy.asset`. Schválenie ekonomického balansu sleduje [SCRUM-124](https://kamaratisbenefitmi.atlassian.net/browse/SCRUM-124). |
| O02 | V Prototype debutový dopyt závisí od kúpy budovy, dobeh končí obsluhou všetkých jednotiek a po vlne 8 ďalšia vlna nie je dostupná. |
| O03 | Zostáva zosúladiť text F44 s Build IV. Akceptácia opravy a 5★ bez boostu patrí pod [SCRUM-143](https://kamaratisbenefitmi.atlassian.net/browse/SCRUM-143). |
| O04–O06 | Aktuálna Energy slúži na zrýchlenie. Alternatívna kvalita, VIP balík a produkčná monetizácia zostávajú otvorené pre ďalšiu fázu. |
| O07 | Android profil buildu a Firebase služby sú známe. Chýbajú výsledky finálnych meraní na dohodnutom zariadení. |
| O08 | Lokálne sloty a synchronizácia majú definované správanie pri konflikte. Obnova anonymného účtu po strate identity ostáva otvorená. |
| O09 | Rozsah Prototype je určený v Build IV a SCRUM-126. Úplný register licencií grafiky a formálny súlad návrhového PDF zostávajú otvorené. |
