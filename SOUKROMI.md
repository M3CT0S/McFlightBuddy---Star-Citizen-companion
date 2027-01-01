# MEKTOS: zásady soukromí

Platí od 1. 1. 2027. [English version below](#mektos-privacy-policy)

MEKTOS je bezplatný neoficiální pomocník do hry Star Citizen. Nemá účty, reklamy ani měření návštěvnosti a jeho autor (M3CT0S) od programu nedostává žádná data.

## Co program čte a proč

- **Telemetrie hry:** rychlost, výška, stav lodi a postavy, místo a zůstatek peněz. Posílá ji sama hra, jen uvnitř počítače a jen po zadání hesla telemetrie.
- **Soubor `Game.log`:** kontrakty, zranění, konec hry, blueprinty a rafinerie. Soubor obsahuje i jména a IP adresy jiných hráčů. Ty program neukládá ani neposílá. Čtení jde vypnout.
- **Nastavení ovládání hry:** aby uměl zobrazit a stisknout správné klávesy. Uloží nanejvýš vlastní profil „MEKTOS“.
- **Mikrofon:** jen pro hlasové povely a rádio, obojí je nepovinné.
- **Panel, joysticky a tlačítko pro mluvení:** aby poznal, co jsi stiskl.

## Hlas

- **Hlasové povely** se zpracují jen v počítači. Místo nahrávky se ukládá číselný vzor naučeného povelu.
- **Rádio** posílá hlas, jen když se připojíš k serveru z pozvánky a držíš tlačítko pro mluvení. Přenos je šifrovaný. MEKTOS hlas neukládá. Server Mumble ho ale cestou rozšifruje, takže jeho provozovatel by ho mohl slyšet. Vidí i tvou IP adresu a jméno, které sis zadal. Ostatní na serveru vidí to jméno a slyší tě. Servery neprovozuje autor MEKTOSu, zeptej se na pravidla toho, kdo ti dal pozvánku.

## S čím se program spojuje

| Služba | Proč | Co dostane |
|---|---|---|
| UEX (`api.uexcorp.uk`) | ceny a místa ve hře | verzi MEKTOSu a IP adresu |
| Star Citizen Wiki (`api.star-citizen.wiki`) | blueprinty, kontrakty, vlastnosti lodí | totéž a druh lodi, kontraktu nebo blueprintu |
| GitHub (`raw.githubusercontent.com`) | čas hangáru, u verze mimo Microsoft Store i aktualizace, hlasy a knihovna rádia | IP adresu |
| Server rádia z pozvánky | rádio | viz Hlas |

IP adresu vidí každá služba na internetu, bez ní by nemohla odpovědět. Jméno ze hry, polohu ani peníze program žádné z nich neposílá.

**Druhá obrazovka** je stránka, kterou MEKTOS ukazuje přímo z tvého počítače. Otevře ji jen ten, kdo má celou adresu s klíčem. Pro jiná zařízení v domácí síti ji musíš sám povolit. Spojení v domácí síti není šifrované.

## Kde jsou data a jak je smazat

Všechno zůstává ve tvém počítači. Heslo telemetrie a pozvánka do rádia jsou zašifrované pomocí Windows.

- **Verze z Microsoft Store:** `%LOCALAPPDATA%\Packages\<balíček MEKTOSu>\LocalState\MEKTOS`. Odinstalováním se smažou.
- **Verze z GitHubu:** `%APPDATA%\MEKTOS` a soubory `denik.csv`, `rozlozeni.ini` a `prubeh.txt` vedle programu. Smažeš je ručně.

Soubory si můžeš kdykoli prohlédnout nebo smazat. Přístup k mikrofonu vypneš v nastavení Windows, jednotlivé funkce v MEKTOSu. U autora není co mazat, žádná data nemá.

## Děti, změny a kontakt

Program není určený dětem a vědomě o nich nic nesbírá. Změny těchto zásad najdeš na této stránce i s datem.

Dotazy piš do [Issues na GitHubu](https://github.com/M3CT0S/McFlightBuddy---Star-Citizen-companion/issues). Jsou veřejné, nedávej tam osobní údaje ani heslo ze hry.

---

# MEKTOS: privacy policy

Effective January 1, 2027.

MEKTOS is a free, unofficial companion app for the game Star Citizen. It has no accounts, ads or analytics, and its author (M3CT0S) receives no data from the app.

## What the app reads and why

- **Game telemetry:** speed, altitude, ship and character status, location and account balance in the game. The game itself provides it, only inside your computer and only after you enter the telemetry passphrase.
- **The `Game.log` file:** contracts, injuries, how the session ended, blueprints and refinery jobs. The file also contains names and IP addresses of other players. The app does not store or send those. You can turn this reading off.
- **The game's control settings:** to show and press the right keys. At most, it saves its own profile named "MEKTOS".
- **Microphone:** only for voice commands and the radio, both optional.
- **Panel, joysticks and the push-to-talk button:** to know what you pressed.

## Voice

- **Voice commands** are processed only on your computer. The app stores a numeric pattern of each learned command, not a recording.
- **The radio** sends your voice only when you connect to a server from an invitation and hold the push-to-talk button. The transfer is encrypted. MEKTOS does not store voice. A Mumble server decrypts it on the way, so its operator could listen. The operator also sees your IP address and the name you entered. Others on the server see that name and hear you. The author of MEKTOS does not run these servers; ask whoever invited you about their rules.

## What the app connects to

| Service | Why | What it receives |
|---|---|---|
| UEX (`api.uexcorp.uk`) | in-game prices and places | MEKTOS version and IP address |
| Star Citizen Wiki (`api.star-citizen.wiki`) | blueprints, contracts, ship data | the same, plus the type of ship, contract or blueprint |
| GitHub (`raw.githubusercontent.com`) | hangar timer; outside Microsoft Store also updates, voices and the radio library | IP address |
| Radio server from your invitation | radio | see Voice |

Every internet service sees your IP address, because it could not reply without it. The app does not send your in-game name, location or money to any of them.

**The second screen** is a page that MEKTOS serves directly from your computer. Only someone with the full address, including its key, can open it. You have to allow other devices on your home network yourself. The connection inside the home network is not encrypted.

## Where the data is and how to delete it

Everything stays on your computer. The telemetry passphrase and the radio invitation are encrypted using Windows.

- **Microsoft Store version:** `%LOCALAPPDATA%\Packages\<MEKTOS package>\LocalState\MEKTOS`. Uninstalling the app deletes it.
- **GitHub version:** `%APPDATA%\MEKTOS` and the files `denik.csv`, `rozlozeni.ini` and `prubeh.txt` next to the program. Delete them by hand.

You can view or delete the files at any time. Turn off microphone access in Windows settings and individual features in MEKTOS. The author holds no data, so there is nothing to delete on that side.

## Children, changes and contact

The app is not aimed at children and does not knowingly collect anything about them. Changes to this policy are posted on this page with their date.

Send questions to [GitHub Issues](https://github.com/M3CT0S/McFlightBuddy---Star-Citizen-companion/issues). They are public, so do not post personal data or your game passphrase there.
