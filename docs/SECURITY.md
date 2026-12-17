# SECURITY.md — model bezpieczeństwa i granice działania

Ten dokument definiuje twarde granice bezpieczeństwa GameTranslatorOverlay. Zasady opisane
poniżej są nadrzędne wobec wszystkich funkcji produktu — żadna funkcjonalność (obecna ani
przyszła) nie może ich naruszyć. Priorytet nr 1 projektu to brak jakiejkolwiek ingerencji w grę.

## Zasada nadrzędna: działanie w pełni pasywne

W wersji przedpremierowej 0.11.0 nakładka podczas rozgrywki korzysta z obrazu oraz
opcjonalnych danych przygotowanych lokalnie. Odczyt plików wybranej gry offline odbywa
się osobno, na wyraźne polecenie użytkownika. W trakcie gry program

1. przechwytuje obraz wybranego okna lub regionu mechanizmami Windows. Dla okna korzysta
   z `PrintWindow` z `PW_RENDERFULLCONTENT`, w live również z Windows Graphics Capture.
   Domyślnie dopuszcza zastępczy zrzut prostokąta gry przez `CopyFromScreen`. Zaznaczony
   ręcznie region zawsze obejmuje widoczne w nim okna,
2. rozpoznaje tekst lokalnie systemowym OCR (`Windows.Media.Ocr`),
3. tłumaczy rozpoznany tekst (przy lokalnym korpusie gry z ADR-014 — dopasowany do niego tekst
   z korpusu),
4. wyświetla wynik we **własnym, osobnym oknie** nad grą.

Program działa jak osoba patrząca na ekran: czyta obraz i wyświetla osobne okno. Nie komunikuje
się z procesem gry w żaden sposób i nie zmienia jej plików ani pamięci. Nie jest przy tym
niewidoczny — to zwykły proces Windows z własnym oknem nad grą, a przechwytywanie i nakładka
zużywają trochę mocy komputera. Zabezpieczenia gier online oceniają takie programy według
własnych zasad ([Uwaga o grach online](USER_GUIDE.md#uwaga-o-grach-online)).

### Przechwytywanie i układy

**Pulpit → Live tylko z okna gry** wyłącza w live zarówno zastępcze zrzuty pulpitu,
jak i porównania z pulpitem przy wyborze źródła obrazu. Jeśli brakuje klatki z okna,
aplikacja chowa nakładkę i czeka. Ustawienie nie dotyczy ręcznie zaznaczanego regionu
i nie wyłącza sieci. Domyślne przechwytywanie może objąć treść innych okien nad grą.

**Gra → Dopasuj do gry** pobiera pojedynczy obraz okna przez PrintWindow i wykonuje
lokalne OCR. Dla nazwy procesu zapisuje rodzaje i współrzędne obszarów. Obraz pozostaje
w pamięci. Zmiany układu w trybie prywatnym są ulotne. Obszary chronione filtrują
rozpoznane wiersze po OCR. Nie gwarantują wykluczenia prywatnego tekstu z odczytu.

Automatyczne dopasowanie profilu korzysta z nazwy procesu. Przypięcie wyboru może pozostawić
poprzedni słownik i korpus aktywne także w innej grze. Samo rozpoznanie profilu nie uruchamia
czytnika plików ani nie nadaje uprawnień do ich odczytu.

### Odczyt tekstów przed rozgrywką

[ADR-014](TECHNOLOGY_DECISIONS.md) dopuszcza odczyt plików gry przez osobny proces
`CorpusTool extract`, gdy gra jest wyłączona. Kreator **Przygotuj grę** uruchamia go
po wskazaniu lokalnego folderu przez użytkownika. Korzysta wyłącznie z recepty
`unity-textasset` w dostarczonym profilu offline, również dla kopii takiego profilu.
Proces dostaje ścieżki jako osobne argumenty, bez powłoki i bez zmiennych `GTO_*`.
Wybranie zapisanej listy pomija uruchomienie czytnika. W trakcie gry aplikacja wczytuje
lokalny plik `<folder danych>\corpus\<id>.corpus.jsonl` i korzysta z pamięci tłumaczeń.

Warunki ADR-014 są w kodzie `tools/GameTranslatorOverlay.CorpusTool` jako twarde straże z testami,
bez opcji obejścia: proces gry jest sprawdzany przed odczytem jakiegokolwiek pliku w folderze
gry, także nagłówków `.pak`/`.utoc` (`RunningGameGuard`); znaczniki anti-cheata (EasyAntiCheat,
BattlEye), pliki `.sig` i zaszyfrowane kontenery są szukane w całym katalogu głównym gry, także
gdy wskazano podfolder
(`GameFolderGuard`); profile oznaczone jako online i lista wykluczeń (Path of Exile 1/2) dają
odmowę; pliki gry są otwierane tylko do odczytu, bez blokowania (`FileShare.ReadWrite |
FileShare.Delete`); wynik nie może leżeć w folderze gry, pod `steamapps\common` (ani
w bibliotekach Epic/GOG) ani w repozytorium poza `eval/private/` (`OutputLocationGuard`).
Pusty wynik ekstrakcji nie zastępuje wcześniejszej listy.

### Granice wysyłania tekstów

- Odczyt plików i wycena w kreatorze są lokalne. Zlecenie tłumaczenia wymaga osobnej
  zgody dla wybranego planu i odbiorcy. Program sprawdza aktualność ustawień oraz limit
  sesji przed startem. **Cache-only** blokuje wysyłanie, a **tryb prywatny** blokuje
  kreator. Tłumaczenie w czasie gry ma osobne zasady opisane w [PRIVACY.md](PRIVACY.md).
- Tłumaczenie z wyprzedzeniem wykonuje aplikacja przez DeepL lub skonfigurowany serwer
  zgodny z OpenAI. Używa ustawień dostawcy z aplikacji. Kreator nie zakłada glosariusza
  na koncie DeepL. Zdalne tłumaczenie, ponowienia i podział partii mogą generować opłaty.
  Limit znaków źródłowych w sesji nie wyznacza kwoty na rachunku.
- Samodzielne polecenie `CorpusTool translate --provider deepl|llm` może komunikować się
  z dostawcą, jeśli użytkownik zlecił właściwy przebieg. Sprawdza tryb prywatny w ustawieniach
  wskazanego katalogu danych. W tym trybie odmawia zapisu tłumaczeń. Nie przejmuje limitu
  sesji ani Cache-only aplikacji. `--dry-run` pozostaje lokalny. Samodzielny `extract`
  zapisuje plik niezależnie od trybu prywatnego aplikacji.

## Techniki ZABRONIONE

Poniższe techniki są bezwzględnie zakazane w całym kodzie projektu — w rdzeniu, w profilach gier,
w rozszerzeniach i w pull requestach:

- **wstrzykiwanie DLL** do procesu gry (ani żadnego innego procesu),
- **hookowanie** funkcji API, wiadomości okien czy wywołań gry (SetWindowsHookEx wobec gry,
  hooki graficzne, detours itp.),
- **czytanie pamięci procesu gry** (ReadProcessMemory i odpowiedniki),
- **modyfikacja pamięci procesu gry** (WriteProcessMemory i odpowiedniki),
- **modyfikacja plików gry** — binariów, zasobów, konfiguracji, zapisów stanu,
- **przechwytywanie, analiza lub modyfikacja pakietów sieciowych** gry,
- **automatyzacja rozgrywki** — boty, makra, auto-klikanie, farmienie,
- **wysyłanie inputu do gry** — symulowanie klawiszy, myszy ani żadnych zdarzeń wejścia
  skierowanych do okna gry (SendInput/PostMessage/SendMessage do okna gry itp.),
- omijanie systemów anty-cheat lub jakakolwiek interakcja z nimi,
- ukrywanie obecności programu przed grą lub systemem.

Lista jest zamknięta co do intencji, nie co do litery: jeżeli jakaś technika ingeruje w proces,
pliki, ruch sieciowy lub sterowanie grą — jest zabroniona, nawet jeśli nie została tu wymieniona
z nazwy.

## Globalny skrót klawiszowy

Program rejestruje globalny skrót (domyślnie `Ctrl+Shift+T`), który **steruje wyłącznie
tłumaczem** — uruchamia zaznaczenie regionu i tłumaczenie. Skrót:

- nigdy nie wysyła żadnych zdarzeń do okna gry,
- nigdy nie przejmuje ani nie modyfikuje inputu skierowanego do gry,
- służy tylko do obsługi funkcji GameTranslatorOverlay.

## Nakładka: osobne okno systemowe

Nakładka (overlay) to zwykłe okno WPF należące do procesu GameTranslatorOverlay — **nie** jest
częścią okna gry ani nie jest w nie „wstrzyknięta". Style okna:
`WS_EX_TRANSPARENT | WS_EX_LAYERED | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW`, Topmost,
per-monitor DPI (manifest PerMonitorV2). W praktyce oznacza to:

- **click-through** — kliknięcia przechodzą przez nakładkę do gry, jakby jej nie było,
- **bez fokusu** — nakładka nigdy nie zabiera grze fokusu ani sterowania,
- nakładka jedynie rysuje nad grą tekst, korzystając ze standardowej kompozycji okien Windows.
  W trybie „Na oryginale (zakrywa)” rysuje też łatkę zakrywającą oryginalny napis — wycinek
  przechwyconej klatki z literami wypełnionymi kolorami tła, policzony w pamięci procesu
  GameTranslatorOverlay. Obraz gry nie jest zmieniany: łatka i tłumaczenie leżą we własnym
  oknie nakładki. Dołączone kroje Lexend Deca i Zilla Slab są zasobami aplikacji (pozostałe to
  kroje zainstalowane w Windows) — nakładka niczego nie pobiera i nie korzysta z plików gry.

Ograniczenie: exclusive fullscreen nie jest obsługiwany (nakładka nie jest wtedy widoczna);
obsługiwane są okna i borderless fullscreen. To ograniczenie jest udokumentowane celowo —
alternatywą byłyby techniki ingerujące w grę, których nie stosujemy. Gdy okno gry zajmuje cały
monitor i nie daje się przechwycić jako okno (`PrintWindow`), nakładka pokazuje komunikat
„⚠ Pełny ekran utrudnia nakładkę — przełącz na okno bez ramki”.

## Obowiązkowy disclaimer w aplikacji

Aplikacja musi wyświetlać użytkownikowi poniższy disclaimer (przy pierwszym uruchomieniu oraz
dostępny stale w ustawieniach/oknie „O programie"). Dokładna treść:

> **Zastrzeżenie:** GameTranslatorOverlay jest zewnętrzną nakładką tłumaczącą tekst widoczny
> na ekranie. Program w żaden sposób nie modyfikuje gry — nie ingeruje w jej proces, pamięć,
> pliki ani ruch sieciowy i nie automatyzuje rozgrywki. Mimo to nie gwarantujemy zgodności
> z regulaminem każdej gry — zasady poszczególnych gier i ich systemów anty-cheat różnią się
> i mogą się zmieniać. Przed użyciem sprawdź regulamin gry, w której chcesz korzystać
> z nakładki. Używasz programu na własną odpowiedzialność. Projekt nie jest powiązany
> z twórcami ani wydawcami żadnej gry.

## Przechowywanie kluczy API

Klucze API (DeepL, Azure, Google, Anthropic, serwer LLM — każdy w osobnym pliku) są
szyfrowane przez **Windows DPAPI** (`ProtectedData`, zakres `CurrentUser`) i zapisywane
w `%LOCALAPPDATA%\GameTranslatorOverlay`. Odszyfrować je może wyłącznie ten sam użytkownik
Windows na tej samej maszynie.

Klucze trafiają wyłącznie do nagłówków zapytań (`DeepL-Auth-Key`, `Ocp-Apim-Subscription-Key`,
`X-goog-api-key`, `x-api-key`, `Authorization: Bearer`) — nigdy do adresu URL. Adres serwera
zgodnego z OpenAI musi używać **HTTPS**; zwykłe HTTP jest dozwolone tylko dla serwera na tym
komputerze (loopback), a adres z loginem lub parametrami jest odrzucany. Dzięki temu klucz
i tekst z ekranu nie przechodzą przez sieć otwartym tekstem. Klucz serwera LLM jest przypisany
do adresu, dla którego go zapisano, i nie jest wysyłany do innego serwera. Tak samo opcje
serwera LLM (`llmServerOptions`: `thinking`, `reasoning_effort`, `max_tokens`,
`response_format`) trafiają do zapytania tylko pod host, dla którego je zapisano; wartości spoza
liter i cyfr ASCII, `_`, `-` i `.` (albo dłuższe niż 32 znaki) są pomijane. Klient Claude ma jawnie
ustawiony adres API, więc zmienne środowiskowe SDK nie przekierują klucza.

Czego **NIGDY** nie robimy z kluczami API:

- nie umieszczamy ich w repozytorium (ani w kodzie, ani w plikach konfiguracyjnych w repo),
- nie wpisujemy ich na sztywno w kodzie źródłowym,
- nie zapisujemy ich w logach (Serilog ma zakaz logowania kluczy — dotyczy też poziomu Debug),
- nie dołączamy ich do komunikatów o błędach ani treści wyjątków,
- nie wysyłamy ich w żadnej telemetrii (projekt zresztą żadnej telemetrii nie ma),
- nie przechowujemy ich w postaci jawnej na dysku.

W środowisku deweloperskim klucze podaje się przez zmienne środowiskowe lub User Secrets —
nigdy przez pliki commitowane do repo. Narzędzia `ProviderEval` i `CorpusTool translate` biorą
klucze wyłącznie ze zmiennych środowiskowych (`GTO_DEEPL_KEY`, `GTO_LLM_ENDPOINT` +
`GTO_LLM_MODEL` + opcjonalnie `GTO_LLM_KEY` i inne), nigdy z DPAPI aplikacji; `GTO_LLM_KEY` jest
wysyłany tylko pod adres z `GTO_LLM_ENDPOINT`. Narzędzia bez prawdziwych dostawców
(`OverlayPreview`, `SceneReplay`, `LiveDiag`) mają HTTP zablokowane i nie używają kluczy;
`CorpusEval` w ogóle nie tworzy klienta HTTP.
CI buduje i testuje wyłącznie z `MockTranslationProvider`, zero sekretów w pipeline.

## Zasady dla kontrybutorów

Każdy pull request musi respektować ten dokument. Konkretnie:

1. **Żadnych zabronionych technik** — PR zawierający wstrzykiwanie, hooki, dostęp do pamięci
   procesu gry, wysyłanie inputu do gry itd. zostanie odrzucony bez względu na to, jaką
   funkcję realizuje.
2. **Żadnych sekretów w repo** — klucze API, tokeny i dane dostępowe nie mogą trafić do kodu,
   testów, fixture'ów ani historii gita. Testy używają `MockTranslationProvider`. To samo
   dotyczy tekstów i obrazów z gier (korpusy, kopie baz tłumaczeń, klatki, galerie
   OverlayPreview) — zostają lokalnie, poza repozytorium albo w `eval/private/`; testy korpusu
   i łatki używają wyłącznie danych syntetycznych.
3. **Nowe funkcje = pasywne funkcje** — jeżeli funkcja wymaga interakcji z procesem gry,
   nie pasuje do tego projektu. Specyfika gry może żyć wyłącznie w opcjonalnych profilach JSON
   (`profiles/`, w tym recepta korpusu ADR-014 w sekcji `corpus` i krój nakładki
   `overlay.fontFamily`) i słownikach (`glossaries/`) — czyli w danych, nie w kodzie
   ingerującym w grę.
4. **Zależności pod lupą** — nie dodajemy bibliotek, których działanie opiera się na technikach
   z listy zabronionych (np. biblioteki overlayowe oparte na hookach graficznych).
5. **Wątpliwość = pytanie** — jeśli nie masz pewności, czy technika jest dozwolona, opisz ją
   w issue przed napisaniem kodu.

## Zgłaszanie problemów bezpieczeństwa

Jeżeli znajdziesz w projekcie kod naruszający powyższe zasady albo podatność (np. wyciek klucza
API do logu), zgłoś to jako issue z etykietą `security` — a w przypadku podatności wrażliwej
opisz ją bez publikowania szczegółów umożliwiających nadużycie.
