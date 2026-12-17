# GameTranslatorOverlay

[![CI](https://github.com/KubaZx/Game_Translator/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/KubaZx/Game_Translator/actions/workflows/ci.yml)

Tłumacz EN→PL dla gier na Windows. Czyta tekst z ekranu (Windows OCR), tłumaczy go
i pokazuje polską wersję w przezroczystej nakładce nad grą. Klikanie przez nakładkę działa normalnie.
W trybie live z położeniem **Na oryginale (zakrywa)** polski napis zastępuje angielski w stylu
gry, bez żadnej zmiany w plikach gry.

[Pobierz](https://github.com/KubaZx/Game_Translator/releases) ·
[Instrukcja](docs/USER_GUIDE.md) · [Zmiany](CHANGELOG.md) ·
[CI](https://github.com/KubaZx/Game_Translator/actions/workflows/ci.yml)

**Kod źródłowy 0.11.0** · Windows 10 2004+ / 11 · portable · MIT

**Nowe w 0.11.0** (wersja rozwojowa, [opublikowane paczki](https://github.com/KubaZx/Game_Translator/releases))

- **Gra → Dopasuj do gry** pokazuje lokalny podgląd. Oznacz dialog, stały interfejs, menu lub napis w świecie. Obszar chroniony pozwala ominąć np. ikonę albo przycisk.
- **Live tylko z okna gry** zatrzymuje odczyt, jeśli dostępny jest wyłącznie obraz pulpitu. Przy zmianie gry aplikacja dobiera profil albo wraca do ustawień ogólnych. Możesz zachować wybór ręcznie.
- Nakładka sprawdza, czy odczytany ponownie napis nadal znaczy to samo. Zachowuje osobno czytelne daty i wartości w wierszach menu. Znane bloki mogą pojawić się, gdy oba miejsca w kolejce dostawcy są zajęte.
- **Przygotuj grę** pozwala odczytać teksty obsługiwanej gry offline, poznać zakres i koszt oraz zatwierdzić tłumaczenie. Pierwszą obsługiwaną grą jest Escape Academy. Do zwykłego OCR nie potrzeba plików gry.

[Pełna lista zmian](CHANGELOG.md) · [Instrukcja](docs/USER_GUIDE.md)

## Funkcje

| Funkcja | Jak |
|---|---|
| Tłumaczenie fragmentu | `Ctrl+Shift+T` (domyślnie) → zaznacz obszar |
| Okno aplikacji | ciemne okno z sekcjami Pulpit, Gra, Tłumaczenie, Wygląd nakładki, Dane i słownik, O programie; minimalizacja do zasobnika, okno wykluczone z przechwytywania obrazu |
| Profile i skróty w oknie | **Gra → Profil tej gry**: własny profil gry z okna (zapis w folderze danych, bez restartu; potem włącza się sam po wybraniu okna gry), **Dostosuj profil** — procesy, tytuły okien, język, słownik, powiększenie OCR, wykrywanie zmian, krój, pomijane obszary; profil z zestawu → **Utwórz własną kopię** (z tym samym cache, poprawkami i korpusem); **O programie → Skróty klawiszowe**: zmiana trzech skrótów globalnych od razu, z odrzucaniem kolizji (inna czynność, AltGr, skrót zajęty przez inny program) |
| Tryb live | skrót live w grze (domyślnie `Ctrl+Shift+L`, start/stop) albo okno gry w sekcji **Gra** → **Start live** na **Pulpicie** |
| Ukrycie nakładki | `Ctrl+Shift+H` (domyślnie) |
| Komunikaty w grze | brak klucza, limit, brak sieci, Cache-only, start/stop live, gra na pełnym ekranie — krótki pasek u góry okna gry |
| Wygląd | bloki przy oryginale (pod tekstem albo zakrywające go) albo napisy na dole |
| Wygląd jak w grze | **Na oryginale (zakrywa)** w trybie live: z obrazu znikają same litery oryginału (ich piksele są wypełniane tłem z otoczenia, reszta obrazu gry zostaje nietknięta), a polski tekst dostaje kolor, kontur, cień, wysokość liter i linię bazową napisu gry; ikony klawiszy ze środka zdania stoją w polskim zdaniu (obraz ikony z gry), a imię mówiącego nad dialogiem jest osobnym napisem; krój **Jak w grze (krój z profilu)** — w profilu Escape Academy dołączony Lexend Deca, a dla imion i tytułów Zilla Slab |
| Ruch kamery | tłumaczenie jedzie razem z napisem (śledzenie kształtu liter między odczytami OCR) we wszystkich trybach, a w trybie zakrywania tło pod nim jest odświeżane do ~30 razy na sekundę z Windows Graphics Capture; HUD przy obrotach i panoramach zwykle zostaje (na nagraniach Escape Academy tłumaczenie przez ok. 75–80% czasu ruchu kamery, wcześniej ok. 4%); napis na ścianie jest śledzony także, gdy rośnie albo maleje; napis zgubiony przez śledzenie (przysłonięty, rozmyty) jest odczytywany lokalnie w przewidywanym miejscu i zostaje, jeśli to ten sam tekst |
| Aktualność napisów | tłumaczenie znika razem z napisem w grze, także na teksturowanym tle (porównanie pikseli pola z ostatnim odczytem); przygaszony napis, który OCR nadal czyta, zostaje |
| Korpus gry | **Przygotuj grę** uruchamia osobny czytnik `CorpusTool` przy zamkniętej grze. Wymaga obsługiwanego profilu offline. Przygotowane tłumaczenia trafiają do lokalnej bazy. |
| Dopasowanie do korpusu | odczyt OCR z błędami („Ihspect”, „11m”), innym zawinięciem albo WIELKIMI LITERAMI trafia w znany tekst gry i jego tłumaczenie; początek kwestii dialogu dostaje tłumaczenie całej kwestii; śmieci OCR z ikon i tekstur nie idą do dostawcy |
| Kwestia pisana literami | z korpusem, w trybie zakrywania: zostaje po angielsku, dopóki gra ją dopisuje; całe tłumaczenie kwestii pojawia się po ostatniej literze |
| Dostawcy | DeepL, Azure AI Translator, Google, Claude, serwer zgodny z OpenAI (gotowe adresy: OpenAI, DeepSeek bez rozumowania, lokalne Ollama i LM Studio — np. polski Bielik 11B w LM Studio: na korpusie testowym jakość między DeepL a DeepSeekiem, ok. 0,45 s na linię, ok. 8 GB pamięci karty, bez wysyłania tekstu z komputera), Mock |
| Pierwsze linie od razu | Claude i serwer zgodny z OpenAI odsyłają odpowiedź strumieniem — w trybie live gotowe linie trafiają nad grę, zanim model skończy (w scenie testowej z symulowanym dostawcą pierwsza linia po ok. połowie czasu całej odpowiedzi); wynik końcowy rozstrzyga |
| Słownik | własne terminy i poprawki, import/eksport; w DeepL jako glosariusz (terminy odmieniane także w środku zdań); liczba mnoga („Waystones”); zakres „Etykieta” dla przycisków i nagłówków |
| Kontekst | do 6 poprzednich linii dialogu + nazwa gry + terminy słownika |
| Pamięć dialogu (LLM) | Claude i serwer zgodny z OpenAI widzą swoje poprzednie tłumaczenia; **Postać gracza** (kobieta/mężczyzna) dla form „zrobiłaś”/„zrobiłeś” |
| Kontrola jakości | pusty wynik nie trafia do cache; zgubione liczby, brak tłumaczenia i „rozgadany” wynik są oznaczane, modele językowe dostają jedno ponowienie; ostrzeżenia widać na Pulpicie, w liście „Ostatnie ostrzeżenia”, w panelu wyniku i jako rożek w dymkach i na pasku napisów (w dymkach nigdy w trybie zakrywania); **Popraw** zmienia napis nad grą od razu |
| Cache | SQLite z pamięcią w RAM; ten sam tekst nie idzie drugi raz do API; błąd bazy nie zatrzymuje tłumaczenia |
| Offline | Cache-only (bez API), lokalny model LLM, Mock (test bez klucza) |

Kolejność wyboru tłumaczenia: **ręczna poprawka → słownik → cache → dostawca**. Z korpusem gry
cache jest szukany pod tekstem z korpusu, więc różne odczyty tego samego zdania dzielą jeden wpis.

## Jak szybko reaguje

Poniższe pomiary pochodzą z wcześniejszych wersji, do 0.10.1 włącznie. [Testy zmian 0.11.0](docs/TESTING.md) obejmują powtórki scen, a rzeczywisty czas zależy też od gry i dostawcy.

| Sytuacja | Czas |
|---|---:|
| Przechwycenie klatki gry (PrintWindow, PoE2) | 25–48 ms |
| Przechwycenie w ruchu kamery (Windows Graphics Capture, 4K) | ~18 ms pełna klatka (PrintWindow ~51 ms), <1 ms wycinek pod napisem |
| Odświeżenie położenia napisu w ruchu (tło — w trybie zakrywania) | do ~30× na sekundę |
| Sprawdzanie zmian na ekranie w live | 6× na sekundę (co ~167 ms); w ruchu kamery przy śledzeniu napisów 10× na sekundę |
| Znany tekst (cache / słownik): od pojawienia się do gotowego napisu | ~0,15–0,3 s (było ~0,3–0,45 s; w powtórce 151 ms zamiast 380 ms) |
| Odczyt 20 napisów z cache | ~0,25 ms na klatkę (było 10–13 ms) |
| Nowy tekst (pierwszy raz) | ~0,25–0,5 s + czas odpowiedzi dostawcy (w powtórce po chwili spokoju 240 ms zamiast 375–382 ms) |
| Nowy tekst z DeepL (Mock opóźniony o zmierzony czas DeepL) | ~0,50–0,59 s; model językowy bez rozumowania ~1,0–1,3 s |
| Nowy tekst przy dostawcy odpowiadającym 2 s | ~2,3–2,5 s (było do 4,1 s) |
| Pierwsza linia przy strumieniu modelu (5 linii; symulowany model: 0,9 s do pierwszej linii, potem 0,35 s na linię) | ~1,5 s, bez strumienia ~2,9 s |
| Zniknięcie napisu, gdy tekst w grze się zmienił | ~12–170 ms |
| Zniknięcie napisu przykrytego w grze panelem | ~14–18 ms (było ~0,3 s) |
| Zniknięcie tłumaczenia, gdy napis zniknął z teksturowanego tła | 0,29–0,55 s (było ~0,9 s, ~6 s albo wcale) |
| To samo, gdy w miejscu napisu zostaje coś jasnego (brak dowodu w pikselach) | 0,19–0,28 s (w 0.5.0 było ~0,87–3,2 s) |
| Kwestia pisana literami (tryb zakrywania): pełne tłumaczenie po ostatniej literze | ok. 0,1–0,3 s |
| Najdłuższa pauza OCR przy ciągłym ruchu kamery | 0,9 s przy śledzeniu napisów, poza tym (zapasowy zrzut ekranu) 2,5 s |
| Pełne ponowne sprawdzenie ekranu | co 4 s, także gdy w innym miejscu ekranu coś się rusza (było: w takiej scenie ponad 10 s bez pełnego odczytu) |
| Dopasowanie odczytu do korpusu Escape Academy | p95 ~1,1–1,2 ms na blok |
| Łatka liter w trybie zakrywania (klatka 4K z samymi nowymi napisami) | 2–16 ms, liczona równolegle z tłumaczeniem; ponowne użycie 0,03–0,11 ms |

Pomiary z lokalnych sond: SceneReplay (własne okno testowe, prawdziwy Windows OCR albo OCR ze
skryptu, Mock zamiast prawdziwego dostawcy), CorpusEval (korpus Escape Academy) i OverlayPreview
(zapisane klatki 4K). Wiersze o Windows Graphics Capture, odświeżaniu w ruchu i pauzie OCR w ruchu
pochodzą z wydania 0.6.0 i z MotionLab (nagrania Escape Academy 4K, 10 kl./s, odtwarzane przez
prawdziwą sesję live z Mockiem); „do ~30×” to górny limit w kodzie — na nagraniach 10 kl./s łatka
odświeżała się najwyżej ok. 10 razy na sekundę. Mierzą moment gotowości napisu w aplikacji, nie rysowanie na ekranie.
Wiersz DeepL to SceneReplay z Mockiem opóźnionym o czasy odpowiedzi zmierzone 2026-10-05
u prawdziwych dostawców (DeepL i DeepSeek bez rozumowania, mediana–p90;
[ADR-014](docs/TECHNOLOGY_DECISIONS.md)); w grze czas odpowiedzi zależy od sieci i długości
tekstu. Wiersz o strumieniu to SceneReplay z wydania 0.8.0 (Claude i serwer zgodny z OpenAI na
symulowanych odpowiedziach; na prawdziwym API jeszcze niezmierzony). Szczegóły:
[ROADMAP.md](docs/ROADMAP.md).

Własne czasy z gry pokazuje panel **Szybkość** w oknie aplikacji: mediana i p90 dla
**Zmiana → napis** (od zauważonej zmiany obrazu do gotowych napisów — czas, który widzi gracz),
nowego i znanego tekstu, odpowiedzi dostawcy (przy strumieniu także pierwszej linii), OCR
i przechwycenia. **Kopiuj raport** kopiuje je
do schowka.

Od 0.4.0 okno stabilności liczy się od zauważonej zmiany (do ~250 ms mniej czekania), a znany
ekran nie czeka w kolejce za wolnym tłumaczeniem starszej klatki. Zysk wynika z logiki
harmonogramu i testów; wiersze o znanym tekście, nowym tekście (pierwszy raz) i dostawcy
odpowiadającym 2 s pochodzą sprzed tych zmian. Wiersz DeepL zmierzono przed zmianami trybu
live z 0.5.0, a wiersze o znikaniu napisów, pełnym sprawdzeniu ekranu, kwestii pisanej literami,
korpusie i łatce — w rundach wydania 0.5.0 (ROADMAP: rundy 2026-10-05 i 2026-10-06; „było”
w tych wierszach to kod sprzed tych rund). Żadnego z tych czasów nie zmierzono jeszcze w grze
na żywo.

## Szybki start

1. Pobierz zip z [Releases](https://github.com/KubaZx/Game_Translator/releases), rozpakuj,
   uruchom `GameTranslatorOverlay.exe`.
2. W sekcji **Tłumaczenie** wybierz dostawcę, wklej klucz API → **Zapisz klucz** → **Testuj**.
3. Uruchom grę w oknie bez ramki (borderless) albo w oknie i kliknij jej okno w sekcji **Gra**.
   Opcjonalnie w karcie **Profil tej gry**: **Utwórz profil dla tej gry** → **Utwórz profil** —
   przy następnych uruchomieniach profil włączy się sam
   ([Instrukcja → Własne profile gier](docs/USER_GUIDE.md#własne-profile-gier)).
4. **Start live** na **Pulpicie** (albo `Ctrl+Shift+L` w grze; skróty zmienisz w **O programie**).
5. Opcjonalnie, dla napisów w stylu gry: **Położenie dymków → Na oryginale (zakrywa)**
   (krój **Jak w grze (krój z profilu)** jest domyślny) —
   [Instrukcja → Tryb „Na oryginale (zakrywa)”](docs/USER_GUIDE.md#tryb-na-oryginale-zakrywa--napis-jak-w-grze).
6. Opcjonalnie dostosuj strefy w **Gra → Dopasuj do gry**. Dla Escape Academy możesz też wcześniej
   zamknąć grę i wybrać [Przygotuj grę](docs/USER_GUIDE.md#przygotuj-grę-w-aplikacji).

Aktualizacja: rozpakuj nową wersję w miejsce starej. Ustawienia (także skróty), klucze, cache,
własne profile gier i korpus gry są w `%LOCALAPPDATA%\GameTranslatorOverlay`, więc zostają. Ustawiony krój Segoe UI (dotychczas
domyślny) przechodzi raz na **Jak w grze (krój z profilu)**; inny wybrany krój zostaje.

## Wymagania

- Windows 10 (2004+) lub 11, x64.
- Pakiet językowy OCR dla języka gry (np. angielski).
- Klucz API wybranego dostawcy. Bez klucza działają: lokalny LLM, Mock i Cache-only.
- Gra w oknie bez ramki (zalecane) albo w oknie. **Wyłączny pełny ekran (exclusive fullscreen)
  nie działa** — gdy gra zajmuje cały monitor i nie daje się przechwycić jako okno, aplikacja
  ostrzega: „⚠ Pełny ekran utrudnia nakładkę — przełącz na okno bez ramki”.
- Od 0.11.0 zostaw podkatalog `CorpusTool` obok pliku EXE, jeśli chcesz przygotowywać gry offline.

.NET jest w paczce. Nie trzeba Pythona, CUDA ani modeli AI.

## Prywatność

- OCR i podgląd obrazu działają lokalnie. Do dostawcy mogą trafić tekst, kontekst i terminy ze słownika.
  Poza trybem prywatnym DeepL może zapisać glosariusz na Twoim koncie. Cache-only blokuje także test dostawcy.
- Klucze API są szyfrowane DPAPI i wysyłane tylko do wybranego dostawcy.
- Przy lokalnym LLM sprawdź, czy wybrany serwer sam nie przekazuje danych dalej.
- Tryb prywatny: tłumaczenia i tekst z ekranu nie trafiają na dysk (cache i pamięć dialogu tylko
  w RAM), a własnych profili gier nie da się tworzyć ani przemianowywać (zapisałyby nazwę gry).
  Lista ostrzeżeń jakości jest zawsze tylko w pamięci, a log nie zawiera nazw własnych profili.
- Nakładka nie modyfikuje gry, nie czyta jej pamięci ani plików i nie wysyła do niej klawiszy.
- Teksty z plików gry czyta wyłącznie osobne narzędzie `CorpusTool`, uruchamiane przez Ciebie
  przy wyłączonej grze (tylko odczyt, odmowa dla gier z anti-cheatem i online); korpus zostaje
  lokalnie. Przy dopasowaniu do korpusu do dostawcy może trafić pełne zdanie z korpusu, którego
  część dopiero pojawia się na ekranie ([ADR-014](docs/TECHNOLOGY_DECISIONS.md)).

Więcej: [PRIVACY.md](docs/PRIVACY.md), [SECURITY.md](docs/SECURITY.md).

## Ograniczenia

- Ozdobne lub małe czcionki, słaby kontrast i animowane tło pogarszają OCR.
- Przy ruchu kamery napis, którego nie da się śledzić (zasłonięty, w perspektywie, przy
  zapasowym zrzucie ekranu), znika i wraca po kolejnym odczycie OCR; także śledzony HUD bywa
  gubiony przy szybkim obrocie z krokiem (na nagraniach ok. 20% czasu ruchu bez tłumaczenia HUD).
  Działanie w ruchu zmierzono na nagraniach Escape Academy (MotionLab), nie w grze na żywo.
- Napis przygaszony poniżej ćwierci dawnej jasności może raz zniknąć z nakładki na ok. 0,6 s,
  jeśli pierwszy odczyt OCR po przygaszeniu go nie zobaczy.
- Czas tłumaczenia zależy od sieci i dostawcy.
- Przechwytywanie przez PrintWindow/GDI; czasem potrzebny jest zrzut ekranu i wtedy
  okna nad grą mogą trafić do odczytu (aplikacja ostrzega), a na teksturowanym tle tłumaczenie
  znika dopiero po kilku odczytach OCR bez napisu (sonda pikseli działa tylko przy
  przechwytywaniu okna).
- Zaznaczanie regionu działa na monitorze z kursorem.
- `Ctrl+Shift+L` uruchamia live na **dowolnym** aktywnym oknie (także przeglądarce) — to jawna
  akcja użytkownika. Gry UWP / Microsoft Store / Game Pass nie są wybierane jako aktywne okno:
  wybierz je raz w sekcji **Gra** i kliknij **Start live**.
- Wygląd **Na oryginale (zakrywa)** sprawdzono na zapisanych klatkach Escape Academy
  (OverlayPreview), w SceneReplay i na nagraniach (MotionLab), nie w grze na żywo. Przy szybkim
  ruchu tło łatki zostaje o ułamek sekundy za obrazem; kursywa i szerokość kroju gry nie są
  odwzorowane.
- Korpus: jedna rodzina formatów (Unity TextAsset) i jeden profil z receptą (Escape Academy). Po
  nowym `extract`/`translate` uruchom aplikację ponownie. W trybie prywatnym tłumaczenia
  z wyprzedzeniem nie są czytane z dysku.
- Wstrzymanie kwestii pisanej literami działa tylko w trybie zakrywania; w pozostałych trybach
  tłumaczenie całej kwestii może pojawić się, zanim gra ją dopisze.
- Komunikat o pełnym ekranie nie odróżnia wyłącznego pełnego ekranu od okna bez ramki, którego
  nie da się przechwycić jako okna (liczy się zajęcie całego monitora).
- **Pierwsze linie od razu** działa w trybie live przy przechwytywaniu okna (przy zapasowym
  zrzucie ekranu linie czekają na całą odpowiedź); sprawdzone na serwerze lokalnym (LM Studio
  z Bielikiem), na płatnych API (Claude, DeepSeek) i w Ollamie jeszcze nie.
- Edytor profilu nie zmienia reguł kroju (`overlay.fontRules`) — tylko ręcznie w `profile.json`
  (zapis z edytora usuwa komentarze dopisane ręcznie w pliku); język, zalecany tryb, minimalna
  wysokość tekstu i tytuły okien z profilu są na razie tylko zapisywane (aplikacja rozpoznaje grę
  po procesie, a język bierze z ustawień).
- Zmiana profilu, języka źródłowego, prywatności, sposobu wyświetlania lub ograniczenia do okna gry wznawia sesję live z nowymi ustawieniami. Inne zmiany mogą czekać na kolejny odczyt.
- Skrót zajęty przez inny program Windows bywa połykany bez komunikatu — wtedy pole edytora się
  nie zmienia i trzeba wybrać inną kombinację.
- Zapisane poprawki widocznych bloków są sprawdzane także w czasie oczekiwania na dostawcę. Wynik częściowy modelu może wymagać potwierdzenia.
- Napis zgubiony w ruchu kamery czeka na lokalny odczyt w miejscu, gdzie był (zwykle ok. 0,1 s),
  więc przy szybkim obrocie może przez chwilę stać za napisem gry; zmieniona etykieta HUD w ruchu
  znika przez to o ułamek sekundy później niż w 0.8.
- Edytory profilu i skrótów oraz ostrzeżenia z 0.8–0.9 sprawdzono na renderach okna (UiPreview)
  i w SceneReplay, nie w grze na żywo.

## Budowanie

Windows + .NET 10 SDK:

```powershell
dotnet build GameTranslatorOverlay.slnx -c Release
dotnet test GameTranslatorOverlay.slnx -c Release --no-build
dotnet run --project src/GameTranslatorOverlay.App
```

- Linux: dodaj `-p:EnableWindowsTargeting=true` (testy DPAPI i OCR wymagają Windows).
- Paczka portable: `./tools/package.ps1` → `dist/`.
- Wydanie: tag `v*` zgodny z wersją w `Directory.Build.props` → CI buduje zip i dodaje go do Releases.
- Testy xUnit obejmują Core, Infrastructure i CorpusTool (testy DPAPI wymagają Windows), bez kluczy API i bez gry — wyłącznie dane syntetyczne. CI sprawdza pokrycie kodu
  (Core ≥ 91%, Infrastructure ≥ 80%). Szczegóły: [TESTING.md](docs/TESTING.md).
- Benchmarki BenchmarkDotNet: `benchmarks/` — [BENCHMARKS.md](docs/BENCHMARKS.md).

Narzędzia w `tools/` uruchamia się ze źródeł
(`dotnet run --project tools/GameTranslatorOverlay.<Narzędzie> -c Release -- …`). W paczce jest też gotowy `CorpusTool`. Tam, gdzie zaznaczono Windows, potrzebny jest systemowy OCR albo WPF.

| Narzędzie | Do czego |
|---|---|
| [CorpusTool](tools/GameTranslatorOverlay.CorpusTool/README.md) | `extract` — korpus tekstów gry z jej plików według recepty w profilu (ADR-014: gra wyłączona, tylko odczyt, bez sieci); `translate` — tłumaczenie korpusu z wyprzedzeniem do lokalnej bazy (`--dry-run`: liczby i szacunek kosztu) |
| [CorpusEval](tools/GameTranslatorOverlay.CorpusEval/README.md) | precyzja i czas dopasowania OCR do korpusu: `render`, `evaluate`, `bench`, `replay`, `session`, `prefixes`, `typing` (Windows) |
| [OverlayPreview](tools/GameTranslatorOverlay.OverlayPreview/README.md) | prawdziwa nakładka „Na oryginale (zakrywa)” na zapisanych klatkach gry → PNG i galeria do porównań przed/po, bez sieci (Windows) |
| [MotionLab](tools/GameTranslatorOverlay.MotionLab/README.md) | nagrania gry (klatki) odtwarzane przez prawdziwą sesję live i nakładkę z Mockiem; pokrycie, dziury, opóźnienia i położenie napisów w ruchu kamery względem offline OCR każdej klatki; serie przebiegów z przesuniętą fazą i porównanie serii testem rangowym (Windows) |
| [UiPreview](tools/GameTranslatorOverlay.UiPreview/README.md) | prawdziwe okno aplikacji renderowane poza ekranem (tymczasowe dane, Mock, bez sieci) → PNG sekcji i wariantów oraz kontrole uciętych napisów i klikalności (Windows) |
| [SceneReplay](tools/GameTranslatorOverlay.SceneReplay/README.md) | powtarzalne sceny trybu live we własnym oknie (m.in. `stale-*`, `typing`, `pan-cut`, `quality-mark`, `stream`, `settings-change`, `manual-correction`, `motion-occlusion`) z Mockiem albo symulowanym strumieniem modelu, także pomiar strumienia na serwerze modelu na tym komputerze (`openai-local`); czasy callbacków sesji (Windows) |
| [LiveDiag](tools/GameTranslatorOverlay.LiveDiag/README.md) | diagnostyka sesji live na scenie testowej albo oknie gry: capture, Windows OCR, Mock (Windows) |
| [ProviderEval](tools/GameTranslatorOverlay.ProviderEval/README.md) | porównanie dostawców i promptów: chrF, czasy, kontrole EN→PL, opcje serwera LLM |
| `GameTranslatorOverlay.OcrLab` | warianty wstępnej obróbki obrazu dla Windows OCR na klatce wskazanego okna (Windows) |
| `GameTranslatorOverlay.SmokeTest` | smoke test: syntetyczny obraz → Windows OCR → pipeline ze słownikiem, SQLite i Mockiem (Windows) |

## Struktura

| Katalog | Zawartość |
|---|---|
| `src/GameTranslatorOverlay.Core` | tekst, tłumaczenia, cache, stabilizacja live, dopasowanie do korpusu (`Corpus`), łatka liter (`Vision`), skróty (`Windows`), ostrzeżenia jakości (`Usage`) |
| `src/GameTranslatorOverlay.Infrastructure` | dostawcy API (także strumień), SQLite, DPAPI, wczytywanie korpusu, własne profile gier |
| `src/GameTranslatorOverlay.App` | WPF, przechwytywanie, OCR, nakładka, dołączone kroje (`Fonts`) |
| `tests/` | testy xUnit: Core, Infrastructure, CorpusTool |
| `tools/` | CorpusTool, CorpusEval, OverlayPreview, MotionLab, UiPreview, SceneReplay, LiveDiag, ProviderEval, OcrLab, SmokeTest |
| `benchmarks/` | benchmarki BenchmarkDotNet (poza `dotnet test`) |
| `eval/` | korpus EN→PL do ProviderEval |
| `profiles/`, `glossaries/` | profile gier (ogólny, PoE2, Escape Academy z receptą korpusu i krojami napisów; własne — w folderze danych `profiles\`) i słowniki |

Dokumenty: [Instrukcja](docs/USER_GUIDE.md) · [Dostawcy API](docs/API_PROVIDERS.md) ·
[Architektura](docs/ARCHITECTURE.md) · [Decyzje](docs/TECHNOLOGY_DECISIONS.md) ·
[Plan](docs/ROADMAP.md) · [Wizja](docs/PRODUCT_VISION.md) · [Testy ręczne](docs/MANUAL_TESTING.md) ·
[Checklista wydania](docs/QUALITY_CHECK.md) · [Testy](docs/TESTING.md) ·
[Benchmarki](docs/BENCHMARKS.md) · [Prywatność](docs/PRIVACY.md) · [Bezpieczeństwo](docs/SECURITY.md)

## Licencja

Projekt jest na licencji MIT — treść w pliku [LICENSE](LICENSE). Licencje użytych bibliotek: [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md); ich pełne teksty są w folderze `licenses` w paczce z programem.
