# PRIVACY.md — polityka prywatności

Dokument dotyczy wersji przedpremierowej 0.11.0. Przechwytywanie obrazu, zapisywanie
tłumaczeń i wysyłanie tekstu to trzy oddzielne ustawienia.

| Cel | Ustawienie na Pulpicie |
|---|---|
| Wykluczyć obraz pulpitu w live | **Live tylko z okna gry** |
| Nie używać bazy tłumaczeń na dysku | **Tryb prywatny** |
| Nie przekazywać tekstu dostawcy z aplikacji | **Tryb Cache-only** |

## Co program przechwytuje

- Gdy zaznaczasz ręcznie region ekranu, Windows kopiuje widoczny prostokąt przez
  `CopyFromScreen`. Obejmuje on również inne okna i powiadomienia w tym miejscu.
- Live korzysta z `PrintWindow` i Windows Graphics Capture (WGC) dla wskazanego okna.
  **Live tylko z okna gry** wyklucza pobieranie obrazu z pulpitu w tej sesji live,
  w tym klatek porównawczych. Jeśli Windows nie dostarczy klatki z okna, aplikacja chowa
  nakładkę i czeka. Ten przełącznik nie dotyczy zaznaczania regionu ręcznie.
- **Domyślnie przełącznik jest wyłączony.** Live może porównać obraz okna ze zrzutem
  ekranu i w razie problemów z przechwytywaniem okna użyć zrzutu w prostokącie gry.
  Wtedy OCR może rozpoznać treść powiadomień i okien nad grą, a przy włączonym tłumaczeniu
  sieciowym dostawca może otrzymać ten tekst. Żółty znacznik „⚠ Czytam zrzut ekranu…”
  w oknie programu informuje o korzystaniu z tego źródła.
- Gdy okno innego procesu na pierwszym planie zakrywa co najmniej 15% okna gry, live
  po dwóch cyklach wstrzymuje odczyt i chowa napisy. Powiadomienia bez fokusu mogą nie
  wywołać pauzy. Skrót live na nieznanym oknie wymaga drugiego wciśnięcia w ciągu 6 s.
- Funkcja **Gra → Dopasuj do gry** pobiera na żądanie pojedynczą klatkę wybranego okna
  przez PrintWindow. Podgląd i analiza OCR pozostają w pamięci. Układ zapisany w
  `settings.json` zawiera nazwę procesu, typy obszarów i ich względne współrzędne.
  W trybie prywatnym można korzystać z wcześniejszego układu, a zmiany z edytora pozostają
  w pamięci do wyłączenia trybu lub zamknięcia programu. **Chroń obszar** pomija wiersze
  po OCR. Nie jest maską prywatności ani sposobem na wyłączenie wysyłki.
- Program dobiera profil po nazwie procesu okna, jeśli użytkownik nie przypiął wyboru.
  Dla nieznanej gry przechodzi na ustawienia ogólne. Dopasowanie jest lokalne i samo
  nie inicjuje odczytu plików gry ani tłumaczenia.

## OCR działa lokalnie

Rozpoznawanie tekstu wykonuje **systemowy OCR Windows** (`Windows.Media.Ocr`) — w całości
na komputerze użytkownika. Obraz nie jest nigdzie wysyłany w celu rozpoznania tekstu.
Wymagany jest zainstalowany pakiet językowy Windows dla języka źródłowego; rozpoznawanie
tekstu nie korzysta z żadnych modeli AI ani zewnętrznych silników OCR. Model językowy
(LLM) może być użyty wyłącznie do **tłumaczenia**, i tylko gdy użytkownik sam wybierze
takiego dostawcę (patrz niżej).

## Co trafia do API tłumaczeniowego

- Do API tłumaczeniowego trafiają tekst i zależnie od dostawcy kontekst. Podczas gry
  aplikacja sprawdza słownik i cache przed zleceniem tłumaczenia. **Przygotuj grę** może
  przekazać większą liczbę tekstów po osobnej zgodzie opisanej [poniżej](#przygotuj-grę).
  Gdy aktywny profil gry ma
  lokalny korpus (ADR-014), zamiast odczytu może pójść dopasowany do niego **tekst z korpusu**
  — pełne zdanie gry, także wtedy, gdy na ekranie widać dopiero jego część (np. napis
  wypisywany litera po literze albo odczyt ucięty przez OCR). W trybie „Na oryginale (zakrywa)”
  (bez „Napisów na dole”) kwestia wypisywana litera po literze czeka na koniec pisania (0,9 s
  bez nowych liter, najwyżej 8 s), więc zwykle idzie do dostawcy dopiero wtedy, gdy jest cała na
  ekranie; w pozostałych trybach pełne zdanie może pójść już po odczycie samego początku kwestii
  (od 12 liter i 3 słów). W trybie live krótki odczyt rozpoznany przy aktywnym korpusie jako
  śmieci OCR (np. litery z ikon) nie jest wysyłany wcale.
- **Nigdy nie są wysyłane screenshoty** ani żadne inne obrazy.
- Dostawcy oparci na modelach językowych (**Claude** oraz **Model językowy** zgodny z API
  OpenAI) dostają razem z tekstem nazwę gry z aktywnego profilu i te terminy słownika
  (źródło → tłumaczenie), które występują w tłumaczonych zdaniach — również terminy dodane
  przez użytkownika. Azure i Google dostają tylko tekst.
- Gdy w ustawieniu **Postać gracza** wybrano kobietę albo mężczyznę, prompt systemowy modelu
  językowego zawiera jedno zdanie o tym, w jakiej formie gramatycznej zwracać się do gracza.
  To ustawienie nie jest wysyłane do DeepL, Azure ani Google.
- **DeepL** dostaje glosariusz ze słownika (terminy źródło → tłumaczenie, także dodane przez
  użytkownika), gdy tłumaczony tekst zawiera co najmniej jeden termin. Glosariusz jest
  **przechowywany na koncie DeepL** użytkownika pod nazwą `GameTranslatorOverlay …`; po zmianie
  słownika aplikacja usuwa swoje poprzednie wersje. W trybie prywatnym glosariusz nie jest tworzony.
  Terminy dodane w trybie prywatnym **nigdy** nie trafiają do glosariusza DeepL — także po
  wyłączeniu trybu prywatnego w tej samej sesji. Terminy z zakresem „Etykieta” (`scope: label`)
  też nie trafiają do glosariusza.
- Podpowiedzi terminów dla modeli językowych (Claude, model językowy) mogą zawierać także
  terminy prywatne, jeśli występują w tłumaczonym tekście. Idą wyłącznie w tym samym zapytaniu
  co tłumaczony tekst i niczego nie tworzą na koncie dostawcy.
- Dostawcy z kontekstem (DeepL, Claude, model językowy) dostają też do 6 ostatnich linii,
  które **wcześniej wysłano już do tego samego dostawcy** w bieżącej sesji — jako kontekst,
  bez ponownego tłumaczenia. Zmiana dostawcy, profilu lub ustawień tłumaczenia czyści tę
  historię; teksty z cache i słownika do niej nie trafiają.
- **Pamięć dialogu (modele językowe):** Claude i model językowy dostają te linie razem
  z tłumaczeniami, które **ten sam dostawca** już dla nich zwrócił w tej samej sesji
  (ręczna poprawka zastępuje tłumaczenie w pamięci). Pamięć jest tylko w RAM, nigdy na dysku,
  a pary wracają wyłącznie do dostawcy, który je przetłumaczył. DeepL dostaje tylko angielskie
  linie. Logi nie zawierają linii, tłumaczeń ani par.
- **Kontrola jakości** może spowodować dodatkowe zapytanie do tego samego modelu językowego.
  Także ponowienia po błędzie, podział partii lub przejście ze strumienia na zwykłą odpowiedź
  mogą oznaczać ponowne przekazanie tekstu i dodatkową opłatę. Limit sesji obejmuje próby
  wysyłki tekstu źródłowego, wliczając rezerwacje dla równoległych zapytań. Kwota naliczona
  przez dostawcę zależy m.in. od jego cennika oraz rozliczania kontekstu i odpowiedzi.
- Gdy zaczynasz zaznaczać region albo uruchamiasz live, aplikacja może nawiązać połączenie
  z serwerem wybranego dostawcy pustym zapytaniem `HEAD` (bez klucza i bez tekstu), żeby
  pierwsze tłumaczenie było szybsze. W trybie Cache-only nie robi tego nigdy.
- Gdy serwer modelu działa pod adresem zwrotnym, np. `localhost`, aplikacja przekazuje
  mu tekst na tym komputerze. Sprawdź, czy serwer nie przesyła danych dalej. Dla serwera
  zdalnego wymagany jest HTTPS.
- Użycie zewnętrznego API oznacza, że tekst opuszcza komputer i podlega zasadom dostawcy.
  Sprawdź jego politykę dotyczącą przechowywania danych i użycia ich do trenowania modeli.
  **Cache-only** wyłącza w aplikacji wysyłkę do dostawcy, w tym test połączenia i tłumaczenie
  z wyprzedzeniem. Nie kontroluje narzędzi konsolowych uruchamianych osobno.
- **Opcje serwera LLM** (`llmServerOptions`: `thinking`, `reasoning_effort`, `max_tokens`,
  `response_format`) to krótkie stałe słowa i liczby, bez tekstu z ekranu; trafiają tylko pod
  adres serwera, dla którego je zapisano. Zużycie tokenów z odpowiedzi serwera trafia do logu
  jako same liczby.

## Komunikaty w nakładce

Komunikaty w grze (brak klucza, limit, brak sieci, Cache-only, start/stop live, pełny ekran
utrudniający nakładkę) zawierają tylko stały opis problemu i nazwę dostawcy — **nigdy tekst
z ekranu**. Nie są zapisywane na dysk, nie są logowane (pełny ekran log odnotowuje osobnym
stałym zdaniem, bez tytułu okna) i nie wychodzą z komputera. Do liczenia braków Cache-only
służą skróty (hash) tekstów trzymane w pamięci sesji. Gdy wykluczenie nakładki
z przechwytywania nie działa (starszy Windows albo diagnostyczne `GTO_DIAG_CAPTURABLE=1`),
odczyt OCR własnego komunikatu jest odfiltrowywany i nie trafia do dostawcy. Powiadomienie
w zasobniku i podpowiedź ikony mają stały tekst bez tytułów okien.

## Screenshoty i zrzuty debugowe

- Aplikacja **nigdy nie zapisuje żadnych zrzutów ekranu na dysk** i żadnych nie wysyła.
  W aplikacji nie ma żadnej opcji, która by to zmieniała.
- Przechwycony obraz żyje tylko w pamięci. Poza OCR służy do porównań w pikselach (czy napis
  się zmienił albo zniknął; sonda zniknięcia pamięta z ostatniego odczytu tylko kolory i liczbę
  pikseli liter — `KnownTextReference`) oraz do wyglądu nakładki: kolorów i tekstury tła pod
  napisem, a w trybie „Na oryginale (zakrywa)” — łatki, czyli wycinka obrazu spod napisu
  z literami oryginału wypełnionymi kolorami tła (`GlyphCover`). Łatka jest liczona z klatki
  w pamięci, trzymana w pamięci, dopóki napis jest wyświetlany (i do 10 s po jego zniknięciu,
  gdyby wrócił), i rysowana wyłącznie w oknie nakładki — nie jest zapisywana ani wysyłana.
- Wyjątkiem są **narzędzia deweloperskie** z `tools/` (nie wchodzą w skład wydawanej paczki):
  - `LiveDiag` — tylko z jawną opcją `--dump-frames`: gdy pełny przebieg OCR nie widzi niczego,
    choć nakładka pokazuje co najmniej 3 bloki, zapisuje klatkę PNG do katalogu przebiegu
    `%TEMP%\gto-livediag-<identyfikator>\frames` (ścieżkę wypisuje w konsoli). Narzędzie
    niczego nie usuwa — zrzuty zostają do ręcznego usunięcia. Bez tej opcji nie zapisuje obrazów.
    Plik metryk (JSONL) nie zawiera tekstów; `--include-text` wypisuje je tylko w konsoli.
  - `OverlayPreview` — renderuje nakładkę na **klatkach podanych przez dewelopera** (pliki
    PNG/JPG, nie przechwytuje ekranu) i zapisuje galerię PNG z obrazem gry, tekstami
    i tłumaczeniami do katalogu `--out`. Bazę tłumaczeń i korpus czyta tylko przez kopię roboczą
    w `--out`, którą usuwa po przebiegu (gdy plik jest zablokowany, kopia zostaje w `--out`);
    brak tłumaczenia w bazie = atrapa Mock. Nie czyta ustawień ani kluczy, a HTTP jest w nim
    zablokowane.
  - `CorpusEval` — nie łączy się z siecią i nie używa kluczy (tłumaczy tylko Mock), bazę
    tłumaczeń z `--cache` (zalecana kopia) tylko czyta albo kopiuje do katalogu roboczego.
    Polecenia oceny zapisują do `--out` same liczby, a odczyty z tekstami gry do wskazanego
    katalogu prywatnego (`--private`, `--work`). `render` zapisuje próbki OCR z tekstami gry do
    pliku `--out` (trzymaj go w katalogu prywatnym), a z opcją `--examples` — do 24
    przykładowych PNG z tekstem korpusu narysowanym na podanych klatkach.
  - `SceneReplay` — opcje `--assets` / `--texture` czytają lokalnie wycinek etykiety i teksturę,
    bez kopiowania i bez zapisu pikseli; HTTP jest zablokowane.

  Galerie, przykłady i katalogi z tekstami gry trzymaj poza repozytorium albo w `eval/private/`
  (w `.gitignore`).

## Narzędzie deweloperskie ProviderEval

`tools/GameTranslatorOverlay.ProviderEval` (nie wchodzi do paczki aplikacji) porównuje
dostawców na korpusie EN→PL. Wysyła do wybranych dostawców **wyłącznie linie korpusu** —
jak w aplikacji, z terminami słownika i poprzednimi liniami sceny jako kontekstem. Nie robi
zrzutów, nie uruchamia OCR i nie czyta ustawień ani kluczy DPAPI aplikacji: klucze bierze
tylko ze zmiennych środowiskowych i ich nie wypisuje. Cache ma tylko w pamięci, więc baza
tłumaczeń gracza zostaje nietknięta; Mock nic nie wysyła. DeepL z glosariuszem (domyślnie)
tworzy glosariusz na koncie DeepL i zastępuje poprzedni glosariusz aplikacji dla EN→PL
(aplikacja odtworzy swój przy następnym tłumaczeniu); `--no-deepl-glossary` to wyłącza.
Prawdziwe linie z gier trzymaj w `eval/private/`, a wyniki trafiają do `eval/out/` — oba
katalogi są w `.gitignore`.

## Przygotuj grę

Wersja 0.11.0 zawiera osobny program `CorpusTool`. Przycisk **Przygotuj grę** korzysta
z recepty dostarczonej z aplikacją dla obsługiwanej gry offline. Kopia profilu korzysta z recepty
oryginału. Tworzenie listy i zlecenie tłumaczenia to osobne decyzje.

1. Po wybraniu lokalnego folderu instalacji aplikacja uruchamia `CorpusTool extract`
   przy zamkniętej grze. Przekazuje ścieżki do recepty, gry i danych aplikacji. Usuwa z otoczenia
   procesu zmienne zaczynające się od `GTO_`. Narzędzie odczytuje pliki gry lokalnie
   i zapisuje listę w folderze danych. **Użyj zapisanej listy** omija ten krok.
2. **Przelicz** sprawdza lokalny korpus, słowniki i pamięć tłumaczeń. Nie odpytuje dostawcy.
   W trybie Cache-only można zapisać lokalną listę i obejrzeć wycenę. W trybie prywatnym
   kreator jest niedostępny.
3. Po zaznaczeniu zgody i kliknięciu **Przetłumacz i zapisz** aplikacja używa własnej
   konfiguracji DeepL lub serwera zgodnego z OpenAI. Przekazuje wybrane teksty do tłumaczenia,
   także z niewyświetlonych jeszcze scen. DeepL może otrzymać opis sceny i wcześniejsze kwestie.
   Kreator nie tworzy glosariusza na koncie DeepL. Model językowy może dostać też nazwę gry,
   pasujące terminy ze słownika, informacje o mówcach, kluczach i źródłach tekstu, wcześniejsze
   tłumaczenia tej sceny oraz wskazówkę o płci postaci.
4. Wyniki trafiają partiami do lokalnego `cache.db`. Przerwanie pozostawia zapisane partie
   i nie cofa zapytań, które dostawca już otrzymał. Koszt jest orientacyjny. W aplikacji
   obowiązuje wspólny limit znaków sesji dla tłumaczeń zdalnych.

## Narzędzie korpusu CorpusTool (ADR-014)

Poniższe zasady dotyczą poleceń uruchamianych samodzielnie w konsoli. Polecenie `extract`
może zapisać plik także wtedy, gdy w aplikacji włączono tryb prywatny. Konsolowe `translate`
sprawdza tryb prywatny w ustawieniach wskazanego katalogu danych. Nie przejmuje Cache-only
ani limitu znaków sesji z aplikacji. Bez `--dry-run` może od razu zlecić płatne tłumaczenie.

- **`extract`** czyta teksty z plików wybranej gry offline wyłącznie do odczytu, bez sieci,
  i zapisuje korpus (angielskie teksty gry, klucze, kontekst, mówcy) w
  `%LOCALAPPDATA%\GameTranslatorOverlay\corpus\<profil>.corpus.jsonl` albo pod `--out`. Odmawia
  zapisu w folderze gry, pod `steamapps\common` (i w bibliotekach Epic/GOG) oraz w repozytorium
  (poza `eval/private/`).
- **`translate`** to jedyny ruch sieciowy narzędzia: wysyła teksty korpusu do dostawcy
  wskazanego opcją `--provider deepl|llm` (Mock niczego nie wysyła). Model językowy dostaje też
  nazwę gry, pasujące terminy słownika, opis sceny, notatkę do każdego tekstu (mówca, plik
  napisu, klucz, kolumna kontekstu z korpusu), poprzednie linie dialogu z tłumaczeniami i — przy
  znanej płci postaci gracza — regułę formy zwracania się do gracza; DeepL — opis sceny
  i poprzednie linie w parametrze `context` oraz glosariusz ze słownika.
  Klucze bierze tylko ze zmiennych środowiskowych, nigdy z DPAPI aplikacji; `GTO_LLM_KEY` idzie
  wyłącznie pod adres z `GTO_LLM_ENDPOINT`. DeepL domyślnie tworzy glosariusz na koncie DeepL
  i zastępuje poprzedni glosariusz aplikacji dla tej pary języków (jak ProviderEval;
  `--no-deepl-glossary` to wyłącza). Wyniki zapisuje do lokalnej bazy tłumaczeń (`cache.db`)
  z profilem gry i znacznikiem `src=corpus`. Włączony tryb prywatny w `settings.json` albo
  nieczytelny plik ustawień = odmowa, zanim cokolwiek zostanie wysłane. `--dry-run` niczego nie
  wysyła ani nie zapisuje do bazy (przy włączonym trybie prywatnym tylko ostrzega).
- Na konsolę i do pliku `--stats` trafiają liczby i dane techniczne (profil, dostawca, model,
  adres serwera), bez tekstów gry i tłumaczeń.

## Tryb prywatny

Tryb prywatny jest przeznaczony do sytuacji, w których na ekranie może pojawić się wrażliwa
treść (np. czat w grze). Po włączeniu:

- **brak historii** — tłumaczenia nie są zapisywane w historii,
- **brak logowania treści** — logi (Serilog) nie zawierają żadnych tłumaczonych tekstów,
- **cache tylko ulotny** — wpisy cache trzymane są wyłącznie w pamięci, nie w bazie SQLite,
- **czyszczenie po sesji** — po zamknięciu programu ulotne dane sesji są usuwane,
- **bez glosariusza DeepL** — słownik nie jest zapisywany na koncie DeepL, a terminy dodane
  w tym trybie nie trafią do niego także po wyłączeniu trybu prywatnego,
- **bez zapamiętywania ostatniej gry** — nazwa procesu i tytuł okna są trzymane tylko w pamięci
  do zamknięcia programu (wartości zapisane wcześniej zostają w pliku),
- **bez zapisu wyboru profilu** — profil wybrany ręcznie albo automatycznie działa do wyłączenia
  trybu, a w `settings.json` zostaje profil zapisany wcześniej; log nie podaje identyfikatora
  profilu,
- **słownik tylko do odczytu** — edytor słownika niczego nie zapisuje,
- **bez nowych własnych profili** — tworzenie, przemianowywanie i kopiowanie profili gier w oknie
  oraz zapis nazwy, procesów, tytułów okien i opisu w edytorze są zablokowane, bo zapisałyby na
  dysku nazwę gry, procesu albo tekst z tytułu okna (usuwać można; strojenie OCR, kroju, słownika,
  wykrywania zmian i pomijanych obszarów wolno zapisać — to liczby i nazwy wybrane z list, bez tekstu
  z ekranu),
- **lista ostrzeżeń jakości** („Dane i słownik → Ostatnie ostrzeżenia”) jest jak zawsze tylko
  w pamięci i czyści się przy włączeniu i wyłączeniu trybu prywatnego, więc pozycja z sesji
  prywatnej nie może trafić do trwałej bazy przez „Popraw”,
- pamięć dialogu i znaczniki wpisów cache (np. płeć postaci) są wyłącznie w RAM,
- **bez bazy z dysku** — tłumaczenie nie czyta też wcześniejszych wpisów z bazy SQLite, więc
  tłumaczenia korpusu z wyprzedzeniem (`CorpusTool translate`) w tym trybie nie działają;
  lokalny plik korpusu aktywnego profilu jest nadal czytany, a dopasowanie odczytów do niego
  działa w pamięci,
- `CorpusTool translate` odmawia pracy, gdy tryb prywatny jest włączony w `settings.json`
  (przebieg próbny `--dry-run` tylko ostrzega i niczego nie wysyła).

Gdy pliku `settings.json` nie da się odczytać (uszkodzony albo zajęty), program startuje
w trybie prywatnym i Cache-only i nie zapisuje ustawień, dopóki użytkownik nie zdecyduje, co
zrobić z plikiem. Do 0.9.0 nieczytelny plik oznaczał ciche ustawienia domyślne, czyli wyłączony
tryb prywatny.

Uwaga: tryb prywatny nie zmienia faktu, że przy korzystaniu z zewnętrznego API rozpoznany
tekst nadal jest wysyłany do dostawcy tłumaczeń. Strumieniowanie odpowiedzi modeli językowych
(„Pierwsze linie od razu”) nie zmienia tego, co trafia do dostawcy — zmienia się tylko sposób
odbioru odpowiedzi. Aby nic nie opuszczało komputera, połącz
tryb prywatny z trybem Cache-only.

## Dane przechowywane lokalnie

Wszystkie dane programu leżą w `%LOCALAPPDATA%\GameTranslatorOverlay`:

| Dane | Co zawierają | Uwagi |
|---|---|---|
| `settings.json` | ustawienia programu, także nazwa procesu i tytuł okna ostatniej gry tłumaczonej w live (`lastGameProcess`, `lastGameTitle`) | bez klucza API w postaci jawnej; tytuł okna może zawierać np. nazwę zapisu lub postaci; w trybie prywatnym ostatnia gra nie jest zapisywana |
| cache SQLite (`cache.db`) | teksty i tłumaczenia, także z kreatora i `CorpusTool translate`, oznaczone `src=corpus` | dla jednej kwestii mogą istnieć różne wpisy zależne od mówcy. Tryb prywatny korzysta z oddzielnej pamięci ulotnej |
| klucze API (osobny dla każdego dostawcy) | zaszyfrowane Windows DPAPI (`CurrentUser`) | odczyta je tylko ten sam użytkownik Windows na tej maszynie |
| logi (Serilog, rolling) | zdarzenia techniczne, błędy (stack trace tylko do logu); liczba tekstów wczytanego korpusu i zużycie tokenów modeli językowych jako same liczby | nigdy kluczy API; bez treści tłumaczeń w trybie prywatnym |
| profile i słowniki | pliki JSON (`profiles/`, `glossaries/`) | profile z zestawu i słowniki to dane statyczne; **własne profile gier** utworzone w oknie (`profiles\<id>\profile.json`) zawierają nazwę gry (domyślnie z tytułu okna) i nazwę procesu `.exe`, a po edycji także tytuły okien (mogą zawierać np. nazwę zapisu) i opis; kopia profilu z zestawu ma pole `basedOn` z identyfikatorem oryginału; identyfikator profilu (skrót nazwy) zapisuje się też jako aktywny profil w `settings.json` i przy wpisach cache; w logu własny profil występuje jako „(własny)” albo „własny profil”, bez nazwy i identyfikatora |
| lista ostrzeżeń jakości | oryginał, tłumaczenie, powód i godzina ostatnich 20 ostrzeżeń | tylko w pamięci procesu, nigdy na dysku ani w logu |
| korpus gry (`corpus\<profil>.corpus.jsonl`) | teksty, mówcy, klucze i kontekst z gry | powstaje po wskazaniu folderu w kreatorze lub wywołaniu `extract`. Aplikacja wczytuje istniejący plik dla aktywnego profilu, również w trybie prywatnym |
| układ gry (`gameZones` w `settings.json`) | nazwa procesu, rodzaj i pozycja każdego obszaru | bez obrazu ani treści OCR. Zmiany wprowadzone w trybie prywatnym pozostają w pamięci |

Usunięcie folderu `%LOCALAPPDATA%\GameTranslatorOverlay` usuwa dane z tego katalogu.
Osobne eksporty, pliki zapisane pod innymi ścieżkami i dane na kontach dostawców pozostają.

## Czego program nie robi

- Nie zbiera telemetrii ani statystyk użycia i niczego nie wysyła „do producenta"
  (jedyny ruch sieciowy to zapytania do wybranego przez użytkownika API tłumaczeniowego;
  to samo dotyczy narzędzia korpusu z ADR-014, które tłumaczy korpus tylko na wyraźne polecenie).
  Kroje nakładki Lexend Deca i Zilla Slab są dołączone do aplikacji — nic nie jest pobierane z sieci.
- Nie zapisuje ani nie wysyła screenshotów.
- Nakładka nie czyta pamięci procesu gry ani nie modyfikuje jej plików. W trakcie gry używa
  obrazu i opcjonalnie lokalnego korpusu. Osobny proces odczytuje pliki wybranej gry
  na polecenie użytkownika zgodnie z [ADR-014](TECHNOLOGY_DECISIONS.md).
- Program nie wysyła pliku bazy ani pliku korpusu. Dostawca może dostać teksty z korpusu
  zarówno przy zleceniu tłumaczenia z wyprzedzeniem, jak i po dopasowaniu zdania do OCR.
- Nie tworzy kont, nie wymaga logowania, nie profiluje użytkownika.
