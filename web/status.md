# Stav vývoja

## Príprava pred M2

Zakladateľ vytvorí hru, druhý hráč naskenuje QR kód. Oba telefóny dostávajú tú istú verziu ihriska a pravidiel. Verejný pilot používa malý syntetický kopec.

Dva testovacie klienty sa cez verejný server pripojili do rovnakej hry. Po výpadku sa spojenie obnovilo a opakované zoslanie toho istého Fireballu odpočítalo HP iba raz. Lokálne skúšky rozhodcu preverili aj zákryt terénom, auru a hranice ihriska. Na verejnom serveri prešlo uloženie presetov zakladateľa a opätovné doručenie diagnostických udalostí do vlastného PostgreSQL.

Ten istý podpísaný build 5 prešiel párovaním na dvoch emulátoroch Androidu 15. Hosť prečítal QR kód z displeja zakladateľa. Na oboch sa zobrazilo pripravené ihrisko, 100/100 HP a čakanie na kalibráciu. Po ukončení hry dorazila diagnostika z oboch. V aplikácii prešlo aj uloženie pravidiel, výber z histórie a odhlásenie zakladateľa.

## Ručne kreslené terčíky

Pred zapnutím kamery možno vybrať ručné terčíky s čiernym štvorcom 16 × 16 cm alebo pôvodnú tlačenú sadu. Ručná sada je predvolená. Na oboch telefónoch vyberte rovnakú sadu. Pri odmietnutí spoločného rámca diagnostika zobrazí odhadnutý vodorovný rozostup a výšku B voči A. Na dodaných fotografiách sa potvrdili oba vzory. Presnosť ich polôh čaká na opakovanie skúšky na ihrisku.

## Diagnostika telefónov

Tlačidlo na spustenie AR kamery je na úvodnej obrazovke. Aplikácia žiada povolenie ku kamere samostatne. Ak Android ďalšiu otázku zablokoval, tlačidlo otvorí nastavenia aplikácie. Prístup k polohe si hráč môže zapnúť po zobrazení obrazu.

Na čistej inštalácii buildu 7 na emulátore Androidu 15 sa zobrazila systémová žiadosť o kameru aj s vypnutou polohou. Súkromný server dostal prvý záznam s modelom a verziou telefónu už z úvodnej obrazovky. Pri dvoch zamietnutiach vedela podpora sledovať opakovanú žiadosť, otvorenie nastavení Spell, udelenie povolenia aj hlásenie o chýbajúcej službe ARCore. Pri skúške obrazu po nainštalovaní služby natívne AR spadlo pred prvou snímkou. Emulátor používal x86_64 a Spell knižnice ARM64. Živý obraz tohto buildu treba overiť na fyzickom telefóne.

Po výpadku siete a vynútenom ukončení aplikácie dorazili pri opätovnom pripojení oba skúšobné pokusy. Server ich priradil k správnej inštalácii.

Podpora vie za posledných sedem dní vyhľadať krok, pri ktorom sa každý telefón zastavil. Zaznamenáva sa aj pokus pred načítaním QR alebo vstupom do hry. Tento záznam obsahuje stavy kamery, terčíkov a spojenia. Súradnice ani snímky kamery sa doň neukladajú.

## Grafika a diagnostika

V Unity prešla výmena vykresľovačov Fireballu aj tém terčíkov Inferno a Necro. Pri nedôveryhodnom sledovaní sa dekorácia skryje. Samostatné skúšky overili zameriavač, terénnu sieť, stratu opory, syntetické merania GNSS a prevod výšky do Bpv.

## Čo čaká na ihrisko

**M2 zostáva otvorený.** Dvaja ľudia na rozdielnych Androidoch odmerajú polohu spoločného objektu, presnosť po chôdzi a otočení, reakciu na stratu značky a prenos terénu po štarte. Absolútna chyba voči DMR vyžaduje vybraný výrez a nezávislé kontrolné body. Na skutočných telefónoch treba zvlášť overiť čitateľnosť efektov, odozvu, plynulosť a zahrievanie.

## Posledné APK

**0.2.2-dev · build 7**. Diagnostická verzia pre skúšku kamery na druhom telefóne. Podpora dohľadá stav oboch telefónov podľa času pokusu. M2 čaká na spoločnú fyzickú skúšku.
