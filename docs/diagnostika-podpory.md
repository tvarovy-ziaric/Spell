# Diagnostika štartu hry a kamery

Na počítači s domácim serverom Spell otvor priečinok repozitára. Operátorský nástroj číta údaje priamo z lokálneho kontajnera PostgreSQL pod oprávnením správcu Dockeru. Telefón môže začať odosielať diagnostiku aj pred vytvorením alebo naskenovaním QR.

1. Ak telefón ukáže kód zariadenia, spusti `python tools/support_events.py --device 012345abcdef` a nahraď príklad jeho kódom.
2. Keď hráč kód nepozná alebo sa kamera nespustila už na prvej obrazovke, spusti `python tools/support_events.py --recent`. Nájdi správny čas, model, build a úroveň Android API (`sdk`, hodnota 0 znamená neznámu verziu). Každý riadok obsahuje poslednú nahlásenú udalosť daného spustenia.
3. Na porovnanie oboch hráčov spusti `python tools/support_events.py --room <32-znakový-kód-z-výpisu>`. Výstup zahŕňa udalosti miestnosti a skoršie kroky bez miestnosti z tých istých spustení. Ak jedno zariadenie zlyhalo pred prijatím vstupenky, nájdi ho cez `--device` alebo `--recent` a porovnaj oba výpisy. Použi `--limit 500` pre dlhší priebeh.
4. Sleduj `seq` a `ms` v rámci jedného `run` na jednom zariadení. `ms` je čas od spustenia. `received_at` je UTC čas prijatia na serveri, pri odoslaní z frontu môže byť neskorší. Posledná udalosť ukazuje posledný zaznamenaný krok. Napríklad po `camera_wait_frame` môže prísť `camera_first_frame` alebo `camera_frame_timeout`. Chýbajúci riadok sám osebe neurčuje príčinu.

Dáta sa zobrazujú za posledných sedem dní. Údržba odstraňuje staršie riadky pri štarte a každú hodinu. Pri zálohovaní musí prevádzkovateľ dodržať rovnaké dohodnuté pravidlá uchovávania. Databáza uchováva SHA-256 odtlačok náhodného tajomstva inštalácie. Telefón a operátorský výpis ukazujú prvých dvanásť hexadecimálnych znakov tohto odtlačku. Číslo miestnosti slúži na spojenie nahlásených udalostí a je oddelené od vstupeniek, QR pozvánky aj kľúča opakovaného vytvorenia hry. Model a rolu hlási aplikácia.

Verejné rozhranie prijíma iba POST na `/v1/diagnostics/support`. Zoznam povolených udalostí je v `contracts/support-events-v1.txt`. Server prijíma najviac 12 položiek na dávku. Zopakovaná zhodná dávka dostane 204, rozdielny obsah na tom istom poradovom čísle spôsobí 409 a celá dávka ostane nezmenená. Pri 429 alebo prechodnej nedostupnosti aplikácia môže odoslanie zopakovať. Verejné čítanie záznamov je vypnuté. V súkromnom výpise nenájdeš obraz kamery, súradnice, texty výnimiek ani poverenia.

Na kontrolu oboch rolí a retencie použi samostatnú databázu QA a príkaz `python qa/test_support.py "$env:LOCALAPPDATA/Spell/qa/admin/admin.config.json"` po zostavení servera v režime Release.
