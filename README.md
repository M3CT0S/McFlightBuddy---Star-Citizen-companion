<img src="ikona.png" width="128" alt="MEKTOS">

# MEKTOS

Bezplatný pomocník do **Star Citizenu** pro Windows. Vytvořil **M3CT0S**. Dřív se jmenoval McFlightBuddy.

**[Stáhnout MEKTOS.exe](https://github.com/M3CT0S/McFlightBuddy---Star-Citizen-companion/raw/main/MEKTOS.exe)** – jediný soubor, nic se neinstaluje. Kdo chce rádio, stáhne si k němu jedním kliknutím v programu knihovnu `opus.dll`.

## Co umí

- **Logitech/Saitek Switch Panel:** páčky, otočný knoflík i kontrolky podvozku propojené s lodí
- **Živý obrázek panelu:** poloha každého prvku a co právě dělá
- **Hlasová varování:** raketa, zaměření, štíty, trup, „Too low, terrain“, „Pull up“, palivo, kyslík a další
- **Druhá obrazovka** v prohlížeči tabletu nebo telefonu: stav lodi, energie, MFD, vlastní rozložení
- **Overlay přes hru:** kvantový skok, časovače, výška a klesání, zranění, alarm bez helmy, co je v cíli skoku, kontrolky. Rozvržení si naskládáš myší.
- **Klávesy ve hře:** přehled a úpravy ovládání, uložené jako profil pro hru
- **Domovská obrazovka:** jak a kde jsi naposledy skončil, kde se nejspíš objevíš a co mezitím doběhlo
- **Časovače přes hru:** rafinerie, tisk karet a cyklus Executive Hangaru, přežijí i vypnutí programu
- **Tipy k lodi:** letové vlastnosti, srovnání a rady, jak s ní bojovat
- **Kontrakty a lov blueprintů:** přehled přijatých kontraktů, co lovíš, kolik materiálu chybí a které mise blueprint dávají
- **Komodity a blueprinty:** ceny z [UEX](https://uexcorp.space), přehled získaných blueprintů podle [Star Citizen Wiki](https://star-citizen.wiki)
- **Hlasové povely** s tlačítkem pro mluvení, zpracované jen na tvém PC
- **Rádio** s frekvencemi: každá má vlastní tlačítko, hlasitost i ucho. Připojíš se pozvánkou od toho, kdo má server, i na běžný server Mumble (1.4 a novější).

Bez panelu fungují varování, druhá obrazovka, klávesy i povely.

## První spuštění

1. Dej `MEKTOS.exe` do vlastní složky.
2. Ve hře: *Options → Comms, FOIP, VR & Head Tracking* → **Game Telemetry = Yes**, **Game Telemetry Actions = Yes**, **Local Services Access = Local Only**.
3. Tamtéž klikni na **Game Telemetry Passphrase**, tím se heslo zkopíruje.
4. V programu klikni na **Vložit heslo ze hry**. Heslo nikomu neposílej.

Podrobný návod je v [NAVOD.txt](NAVOD.txt).

Program není digitálně podepsaný, takže Windows můžou před spuštěním varovat. Kdo chce, sestaví si ho ze zdrojového kódu dvojklikem na `sestavit.bat`.

## Aktualizace

Program sám pozná novou verzi a nabídne ji žlutým tlačítkem. Stáhne ji až po kliknutí.

Soubor `McFlightBuddy.exe` je tu jen pro aktualizaci starších verzí. Je stejný jako `MEKTOS.exe`.

## Soukromí

Používá oficiální telemetrii hry, nečte její paměť. Data ze hry nikam neposílá. Zvuk z mikrofonu odchází jen v rádiu: když se k němu sám připojíš a držíš tlačítko pro mluvení. Jde šifrovaně na server z pozvánky, který ho přepošle ostatním na frekvenci, a program ho neukládá. Server Mumble hlas cestou rozšifruje, takže jeho provozovatel by ho technicky mohl slyšet a vidí i tvou IP adresu. Hlasové povely zůstávají jen na tvém PC. Pro domovskou obrazovku a blueprinty čte soubor `Game.log`, jen na tvém PC a jde to vypnout. Na internet se připojuje kvůli nové verzi, času hangáru a knihovně pro rádio (GitHub), po připojení rádia k jeho serveru a stahuje veřejná data: z UEX ceny, stanice a zboží (pro záložku Komodity a prvek overlaye Co je v cíli skoku), ze Star Citizen Wiki blueprinty, odměny kontraktů a vlastnosti lodí (pošle se jí jen druh kontraktu, blueprintu nebo lodi, nic o tobě).

## Kontakt

Chyby, nápady i dotazy k soukromí piš do [Issues](https://github.com/M3CT0S/McFlightBuddy---Star-Citizen-companion/issues). Jsou veřejné, takže tam nikdy nedávej heslo ze hry, adresu druhé obrazovky ani jiné osobní údaje.

---

Neoficiální fanouškovský projekt, není spojený s Cloud Imperium Games ani se společností Logitech. Star Citizen® je ochranná známka Cloud Imperium Rights LLC. Použité součásti třetích stran: [LICENCE-TRETICH-STRAN.txt](LICENCE-TRETICH-STRAN.txt).
