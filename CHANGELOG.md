# Changelog APK

## 0.2.2-dev · build 7

- **Dátum vydania** 2026-12-02
- **Zdrojový commit** `e96256cb643be6a63d83d007108af705022653c3`
- **APK** `Spell-0.2.2-dev-7.apk`
- **SHA-256** `853f86a99b9ec5a2e1e072aa754e3b769a651480259916a1cb942456e7f774b3`
- **Zmeny** Samostatná žiadosť o kameru a otvorenie povolení Spell. Súkromný záznam každého telefónu zachytí aj pokusy pred párovaním a neúspešný štart kamery.
- **Overené** Prešli regresie povolení a obrazových snímok, obnovy lokálnej fronty, serverového príjmu pred QR, oboch hráčskych rolí a 43 kontrol Unity. Skontrolované boli aj identifikátor a verzia v manifeste APK.
- **Bez siete** Po ukončení a opätovnom spustení Spell server spätne prijal oba pokusy po návrate internetu. Novú inštaláciu rozlíšil od predchádzajúcej.
- **Na emulátore Androidu 15** Podpísané APK zobrazilo žiadosť o kameru pri vypnutej polohe. Po dvoch zamietnutiach otvorilo nastavenia a po návrate rozpoznalo povolenie. Server zaznamenal postup pred QR aj chýbajúcu službu ARCore. Pri pokuse o živý obraz po inštalácii x86_64 služby natívne AR spadlo pred prvou snímkou. Skúška obrazu na fyzickom ARM64 telefóne zostáva otvorená.

## 0.2.1-dev · build 6

- **Dátum vydania** 2026-12-02
- **Zdrojový commit** `d8a07c09bed002513d0e9df731f52f9686a1cb55`
- **APK** `Spell-0.2.1-dev-6.apk`
- **SHA-256** `9fd92fd9b0a6bcb8b86723c3a4e9af021de46ff9994f465994423b1d4474b994`
- **Zmeny** Ručne kreslené terčíky A a B používajú skutočnú veľkosť čierneho štvorca 16 cm. Pred zapnutím kamery možno vybrať aj pôvodné PDF. Pri nezhode aplikácia ukáže rozostup a výškový rozdiel.
- **Overené** Na fotografiách sa potvrdila identita ručných značiek A a B. Obe nové predlohy získali skóre ARCore 100/100. Prešlo 43 kontrol v Unity vrátane rozmerov oboch sád, 26 kontrol kalibrácie a regresné skúšky ihriska. Skontrolované boli aj identifikátor a verzia v manifeste APK.

- **Skúška nainštalovaného APK** Na čistom emulátore Androidu 15 bola predvolená ručná sada. Prepnutie na tlačenú sadu, jej zachovanie po opätovnom spustení aj návrat na ručnú sadu prešli. Priamo v podpísanom APK sa bajtovo overili obe databázy ARCore. Priestorovú presnosť ručných terčíkov treba zmerať na fyzických telefónoch.

## 0.2.0-dev · build 5

- **Dátum vydania** 2026-11-27
- **Zdrojový commit** `49c78b39e1d3dd9f0d8de9f87b9d215a5acef4ec`
- **APK** `Spell-0.2.0-dev-5.apk`
- **SHA-256** `de108806862247651c05eb87caaa9fa539a4d965f8a453526a7725d307f2a160`
- **Zmeny** Diagnostická verzia pred fyzickou skúškou M2. Pridáva serverový Fireball, auru, pravidlá zakladateľa, vizuálne témy Inferno a Necro, záznam priebehu a meranie spoločného rámca.
- **Overené** Dva testovacie klienty získali zhodný výsledok zásahu. Prešli skúšky siete, kalibrácie, georeferencie, databázy a 33 kontrol grafických kontraktov v Unity. Skontrolované boli aj identifikátor a verzia v manifeste APK.

- **Skúška nainštalovaného APK** Dva emulátory Androidu 15 s rovnakým súborom sa spojili cez verejný server. Hosť nasnímal QR zakladateľa virtuálnou kamerou. Obaja videli pripravené ihrisko, stav 100/100 HP a čakanie na kalibráciu. V aplikácii prešlo prepnutie tém Inferno/Necro a Ember/Rune. Pri prvom pokuse nereagoval náhľad virtuálnej kamery. Opakované skenovanie s udeleným oprávnením prešlo. Po odchode hosťa obaja klienti ukončili hru a ich lokálne dávky sa doručili na server.
- **Administrácia v APK** Zakladateľ odomkol nastavenia, zmenil životy zo 100 na 101, uložil pravidlá, vrátil sa na predvolené a z histórie znova načítal 101 HP. Po odhlásení server zrušil oprávnenie.

## 0.1.1-dev · build 3

- **Dátum vydania** 2026-11-24
- **Zdrojový commit** `0268a3283ca5e0eccc4d86036ec0b5227c9f4681`
- **APK** `Spell-0.1.1-dev-3.apk`
- **SHA-256** `262ed22a82cabde98ac5543f76d719c8bfbca34a4113fc9835879b683349a278`
- **Zmeny** Prvý hráč vytvorí hru a ukáže QR kód. Druhý ho nasníma kamerou v Spell. Aplikácia sa spojí s nastaveným serverom a načíta ihrisko.
- **Overené** Cez verejný server sa z vygenerovaného QR kódu pripojili dve skúšobné relácie hráčov a prevzali zhodné dáta ihriska. Skontrolované boli aj identifikátor a verzia v manifeste APK.
- **Skúška APK** Ten istý podpísaný súbor sme nainštalovali na dva emulátory Android 15. Prvý hráč vytvoril hru, druhý nasnímal zobrazený kód virtuálnou kamerou. Oba Androidy zobrazili „Obaja hráči sú v hre“ a načítali ihrisko do pamäte.

## 0.1.0-dev · build 2

- **Dátum vydania** 2026-11-24
- **Zdrojový commit** `f6c97f316e307e3d2278d5091b22864f7222c296`
- **APK** `Spell-0.1.0-dev-2.apk`
- **SHA-256** `8b24c8f2b8ae4b11da42014148f6178b460a7be71839123c1f569cf930167c38`
- **Zmeny** Prvé diagnostické APK s ihriskom v pamäti, kontrolou AR a GNSS a dvoma kalibračnými terčíkmi.
- **Overené** Prešli hostiteľské skúšky geometrie, kalibrácie a párovania. Podpis APK overil Android apksigner. Skontrolované boli aj identifikátor a verzia v manifeste APK.
- **Skúška APK** Na emulátore Android 15 sa zobrazilo ihrisko s výškou kontrolného bodu 106 m. Build 2 používal ručný testovací formulár. Hráčske párovanie cez kameru v tejto verzii chýbalo.
