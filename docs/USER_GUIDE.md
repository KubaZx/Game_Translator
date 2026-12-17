# Instrukcja użytkownika — GameTranslatorOverlay

Instrukcja opisuje **wersję przedpremierową 0.11.0**. Zmiany w poprzednich wersjach opisuje
[historia zmian](https://github.com/KubaZx/Game_Translator/blob/main/CHANGELOG.md).

GameTranslatorOverlay rozpoznaje tekst w obrazie gry za pomocą systemowego OCR Windows
i pokazuje tłumaczenie w osobnym oknie nad grą. Do zwykłej gry wystarczy wskazać okno.
Profil gry jest opcjonalny.

- Jeśli napisy nachodzą na przyciski lub ruszają się razem z tłem, wybierz
  [Dopasuj do gry](#dopasuj-do-gry).
- Aby wykluczyć obraz pulpitu z live, włącz **Pulpit → Live tylko z okna gry**.
- Jeśli chcesz mieć teksty gotowe przed rozgrywką, otwórz
  [Przygotuj grę](#przygotuj-grę-w-aplikacji). Odczyt plików obsługuje obecnie Escape Academy.
  W pozostałych grach nadal działa tłumaczenie z obrazu.

## Instalacja

1. Rozpakuj całe archiwum `GameTranslatorOverlay-vX.Y.Z-win-x64.zip` do folderu poza
   katalogiem instalacji gry. Zostaw podfolder `CorpusTool` przy pliku wykonywalnym aplikacji.
2. Uruchom `GameTranslatorOverlay.exe`. Paczka zawiera środowisko .NET.
3. Wymagania: Windows 10 (2004+) lub Windows 11 oraz **pakiet językowy Windows dla języka
   gry** (dla angielskiego: *Ustawienia → Czas i język → Język i region → Dodaj język →
   English (United States)*). Status OCR widać w sekcji **Gra** pod podglądem okna.

## Okno aplikacji

Okno ma po lewej sześć sekcji; przełączasz je kliknięciem, a zmiany ustawień działają od razu.

| Sekcja | Co tam jest |
|---|---|
| **Pulpit** | wybrana gra, **Start live** / **Stop live**, **Cache-only**, **Prywatny**, **Live tylko z okna gry**, **Komunikaty w nakładce**, skróty do tłumaczenia regionu i ukrywania nakładki, liczniki sesji i ostatni wynik |
| **Gra** | lista **Uruchomione okna**, **Odśwież**, karta **Profil tej gry**, **Dopasuj do gry**, **Przygotuj grę**, **Podgląd okna** i **Test OCR** |
| **Tłumaczenie** | języki, dostawca, klucz API, limit znaków, **Pierwsze linie od razu** dla modeli językowych, **Profil gry**, przypięcie profilu, **Przygotuj grę** i **Postać gracza** |
| **Wygląd nakładki** | **Położenie dymków**, **Wyświetlanie w trybie live**, **Tło dymków**, **Znacznik ostrzeżeń w nakładce**, **Wyświetlanie wyniku**, **Krój czcionki** i **Rozmiar czcionki** |
| **Dane i słownik** | **Słownik…**, **Ostatnie ostrzeżenia**, cache tłumaczeń (eksport, import, czyszczenie), szybkość i folder danych |
| **O programie** | wersja, zastrzeżenie, prywatność i skróty klawiszowe (z edycją) |

Belka u góry pokazuje stan trybu live (wyłączony / działa / wstrzymany), a pasek na dole —
komunikaty i liczniki (zapytania API, cache, słownik, ostrzeżenia, błędy). Minimalizacja chowa okno do
zasobnika — ikona z dymkiem „PL” przy zegarze. Okno jest wykluczone z przechwytywania obrazu,
więc nie widać go na zrzutach ekranu ani w nakładce.


## Pierwsze uruchomienie — wybór dostawcy tłumaczeń

W sekcji **Tłumaczenie** kliknij kartę dostawcy (**Dostawca tłumaczeń**), który ma tłumaczyć
tekst. Panel pod kartami pokazuje pola potrzebne dla wybranego dostawcy. Każdy dostawca ma **osobny klucz** — zapisanie
klucza Azure nie usuwa klucza DeepL. Klucze są przechowywane lokalnie z ochroną Windows
DPAPI. Po wpisaniu klucza kliknij **Zapisz klucz**, a potem **Testuj**.

| Dostawca | Kiedy wybrać | Co przygotować |
|---|---|---|
| **DeepL** | domyślny dostawca EN→PL | klucz DeepL API |
| **Azure AI Translator** | dla użytkowników Azure | klucz zasobu Translator i region, np. `westeurope` (puste dla zasobu globalnego) |
| **Google Cloud Translation** | alternatywa dla DeepL | klucz API projektu z włączonym Cloud Translation API |
| **Model językowy (OpenAI / Ollama / LM Studio…)** | tłumaczenie z kontekstem gry; lokalnie — bez internetu | adres serwera i nazwa modelu; klucz tylko dla usług w chmurze |
| **Claude (Anthropic)** | tłumaczenie z kontekstem gry przez Claude | klucz z console.anthropic.com; model domyślny `claude-opus-5-5` |
| **Mock** | test działania bez internetu | nic — dokleja `[PL]` zamiast tłumaczyć |

Bez klucza możesz też korzystać z trybu **Cache-only** (lokalne poprawki, słownik
i zapisane tłumaczenia). Zwykły dostęp do tłumacza na stronie DeepL lub Google nie
zastępuje klucza API.

### Słownik wewnątrz zdań (DeepL, Claude, model językowy)

Terminy z Twojego słownika działają także w środku dłuższych zdań
(np. „Energy Shield” → „Tarcza energetyczna” w „+40 to maximum Energy Shield”):

- **DeepL** dostaje glosariusz zbudowany ze słownika i sam odmienia terminy po polsku.
  Glosariusz zapisuje się na Twoim koncie DeepL jako „GameTranslatorOverlay …”; po zmianie
  słownika aplikacja podmienia go na nowy. Glosariusz przygotowuje się w tle: pierwsza partia
  po zmianie słownika czeka na niego najwyżej 0,3 s, a jeśli nie jest gotowy, idzie bez niego.
  W trybie prywatnym glosariusz nie powstaje, a terminy dodane w trybie prywatnym nie trafiają
  do niego nigdy — także po wyłączeniu trybu prywatnego.
- **Model językowy** i **Claude** dostają pasujące terminy i nazwę gry z profilu.
- **Azure** i **Google** używają słownika tylko dla tekstów, które w całości są terminem.

Terminy są rozpoznawane także w liczbie mnogiej i dopełniaczu („Waystones”, „Exalted Orbs”,
„Waystone's”) oraz gdy OCR złamie je na dwa wiersze („Energy⏎Shield”). Formy mnogiej aplikacja
nie tłumaczy sama (słownik nie zna polskiej odmiany) — termin trafia do dostawcy jako podpowiedź.
Etykieta z dwukropkiem („Rarity:”) jest tłumaczona lokalnie („Rzadkość:”).

**Zakres „Etykieta”.** Krótkie słowa, które w grze są przyciskiem albo nagłówkiem („Save”,
„Attack”), w zdaniu często znaczą coś innego („save the village”). Zaznacz dla takiego terminu
kolumnę **Etykieta** w edytorze słownika (w pliku JSON: `"scope": "label"`). Termin działa wtedy
tylko jako cały napis — nie jest podpowiadany w zdaniach i nie trafia do glosariusza DeepL.
W słowniku ogólnym tak oznaczono Save, Chest, Key, Trade, Attack i Upgrade, w PoE2 — Staff.

Gdy dwa słowniki mają ten sam termin z różnym tłumaczeniem, wygrywa wyższy priorytet, potem
termin z rozróżnianiem wielkości liter, a na końcu słownik wczytany później (ogólny → profil
gry → Twój → sesja). DeepL i tłumaczenie lokalne stosują tę samą regułę.

Tłumaczenia zapisane w cache przed dodaniem terminu nie zmieniają się same. Popraw je ręcznie
albo wyczyść cache.

### Lokalny model — tłumaczenie bez wysyłania tekstu

1. Zainstaluj [Ollamę](https://ollama.com) albo [LM Studio](https://lmstudio.ai)
   i pobierz model (np. w Ollamie: `ollama pull qwen2.5:7b`).
2. Wybierz dostawcę **Model językowy**, kliknij przycisk **Ollama** albo **LM Studio**
   (wpisze adres serwera) i podaj nazwę modelu.
3. Klucz zostaw pusty i kliknij **Testuj** — zobaczysz próbne tłumaczenie.

Adres `http://localhost…` oznacza, że tekst nie opuszcza komputera; aplikacja pokazuje to
pod polem klucza. Adres zdalnego serwera musi zaczynać się od `https://`. Klucz zapisany
dla jednego serwera (np. OpenAI) nie jest wysyłany do innego — po zmianie adresu zapisz
klucz ponownie. Mały model
lokalny tłumaczy wolniej i słabiej niż usługi w chmurze — sprawdza się najlepiej
w trybie ręcznym i przy dialogach.

Sprawdzony wybór na polski: **Bielik 11B v3.0 Instruct** (SpeakLeash) w LM Studio, wersja
Q5_K_M (ok. 8 GB, mieści się na karcie z 16 GB pamięci). Na korpusie testowym projektu dał
jakość między DeepL a DeepSeekiem (chrF 73–77 wobec 70,7 i 80,0) przy ok. 0,45 s na linię,
a z **Pierwszymi liniami od razu** pierwsza linia pojawia się po ok. 1 s zamiast 1,7 s. W LM
Studio nie ustawiaj formatu odpowiedzi `json_object` (opcja `responseFormat`) — serwer go nie
obsługuje i odrzuca każde zapytanie.

Pod polem **Adres serwera** (w wierszu **Gotowe:**) są przyciski **OpenAI**, **DeepSeek**, **Ollama** i **LM Studio**.
**DeepSeek** (usługa w chmurze, potrzebny klucz) wpisuje adres `https://api.deepseek.com/v1`,
model `deepseek-flash` i wyłącza „myślenie” modelu — bez tego model zawsze najpierw rozumował,
a paczka 5 linii trwała 7–20 s. **Ollama** wyłącza rozumowanie modelu (`reasoning_effort: none`).
Takie opcje obowiązują tylko dla serwera, dla którego je zapisano; widać je w statusie klucza
(„Opcje serwera: thinking=disabled.”) i w wyniku **Testuj** („…, opcje serwera: …”).

### Claude

Domyślnym modelem jest `claude-opus-5-5`; w polu **Model** możesz wybrać tańszy
i szybszy model (`claude-sonnet-5-5` albo `claude-haiku-5-5`) albo wpisać inny identyfikator. Gdy filtr
bezpieczeństwa odrzuci fragment (zdarza się rzadko, np. przy brutalnych opisach),
Claude sam ponawia zapytanie na modelu zastępczym wskazanym przez Anthropic; dotyczy to
modeli `claude-opus-5-5`, `claude-opus-5`, `claude-sonnet-5-5` i `claude-fable-5-1`.
Opłaty rozlicza Anthropic według zużytych tokenów, nie znaków.

### Strumieniowanie odpowiedzi modeli

Przy **Claude** i **Modelu językowym** (serwer zgodny z OpenAI) przełącznik **Pierwsze linie od
razu** (sekcja **Tłumaczenie**, panel dostawcy; domyślnie włączony) każe modelowi odsyłać
odpowiedź strumieniem. W trybie live gotowe linie trafiają nad grę, zanim model skończy całą
odpowiedź — w scenie testowej z 5 liniami i symulowanym dostawcą pierwsza linia pojawiała się
po mniej więcej połowie czasu (ok. 1,5 s zamiast 2,9 s), a całość tak samo szybko jak bez
strumienia; na prawdziwym API tego jeszcze nie mierzono. Koszt zapytania się nie zmienia.

- Wczesna linia przechodzi tę samą kontrolę jakości co wynik końcowy; linia z problemem czeka na
  zwykłe ponowienie. Do cache, pamięci dialogu i liczników trafia tylko wynik końcowy.
- Wynik końcowy decyduje: inny tekst podmienia linię w miejscu, a błąd albo odmowa modelu zdejmuje
  wcześnie pokazane linie. Gdy model zwróci złą liczbę linii, znikają od razu wczesne linie tej
  jednej partii (inne partie zostają), a partia jest tłumaczona ponownie: od 2 do 12 linii —
  linia po linii, dłuższa — w dwóch mniejszych częściach (dodatkowe zapytania, jak bez strumienia;
  połowa nadal za duża albo pojedyncza linia z nieczytelną odpowiedzią kończy się błędem).
- Na nieruchomej scenie linia pojawia się tylko wtedy, gdy świeże przechwycenie potwierdza, że
  tekst w tym miejscu się nie zmienił. Przy przechwytywaniu zrzutem ekranu (pełny ekran bez obsługi
  okna) linie czekają na całą odpowiedź.
- Serwer zgodny z OpenAI dostaje w trybie live `stream: true` i `stream_options.include_usage`.
  Serwer, który odrzuci strumień błędem, dostaje zwykłe zapytanie i jest zapamiętany jako „bez
  strumienia” do końca działania aplikacji. DeepL, Azure i Google działają jak dotąd.
- Czas pierwszej linii widać w karcie **Szybkość** (etap „Pierwsza linia”).

### Pamięć dialogu i postać gracza (tylko Claude i model językowy)

Model językowy dostaje do 6 ostatnich linii z tej sesji (łącznie ok. 1500 znaków) razem
z tłumaczeniami, które **sam już dla nich zwrócił**. Dzięki temu trzyma się wybranych form
(„gotowy” czy „gotowa”), formy zwracania się i pisowni imion. Do pamięci nie trafiają teksty
z cache i słownika ani wyniki puste, nieprzetłumaczone i „rozgadane”. Ręczna poprawka linii
(**Popraw**) zastępuje jej tłumaczenie w pamięci, więc kolejne linie trzymają się poprawionej
formy. Pamięć jest tylko w RAM; czyści ją zmiana dostawcy, profilu lub ustawień tłumaczenia
i zamknięcie programu. Zmiana samego wyglądu (czcionka, tło, styl napisów, komunikaty,
znacznik ostrzeżeń), skrótów ani przełącznika **Pierwsze linie od razu** jej nie czyści — przy
zmianie wyglądu status pokazuje „Wygląd zapisany.”. DeepL dostaje jako
kontekst tylko angielskie linie, jak dotąd.

**Postać gracza** (sekcja **Tłumaczenie**, obok profilu gry): *nieznana*, *mężczyzna* albo
*kobieta*. Po angielsku „you” nie ma rodzaju; przy wybranej płci model odmienia zwroty do
gracza („zrobiłaś”, „jesteś gotowa” / „zrobiłeś”, „jesteś gotowy”). DeepL, Azure, Google
i Mock ignorują to ustawienie. Po zmianie płci linie z cache, które zwracają się do gracza
(you/your/yours/yourself), są raz tłumaczone ponownie — to płatne zapytania. Ręczne poprawki
nie są nadpisywane; w Cache-only i przy błędzie dostawcy zostaje stary wynik.

## Tłumaczenie ręczne (podstawowy tryb)

1. Uruchom grę w trybie **okienkowym** lub **borderless fullscreen** (pełny ekran
   „wyłączny” nie jest obsługiwany). Zalecane: **okno bez ramki** (w ustawieniach grafiki gry
   zwykle „Borderless”, „Windowed fullscreen” albo „Pełny ekran w oknie”). Na wyłącznym pełnym
   ekranie gra często nie daje się przechwycić jako okno — aplikacja przechodzi wtedy na zrzut
   ekranu (w kadrze mogą się znaleźć inne okna), a nakładka może migać albo chować się pod grą.
   W trybie live, gdy okna gry nie da się przechwycić, a gra zajmuje cały monitor, w nakładce
   (przy włączonych **Komunikatach w nakładce**) pojawi się raz na sesję (na 8 s) komunikat „⚠ Pełny ekran utrudnia nakładkę — przełącz na okno
   bez ramki”, a w oknie aplikacji „⚠ Przełącz grę na okno bez ramki — pełny ekran utrudnia
   nakładkę.”. Aplikacja nie odróżnia jeszcze wyłącznego pełnego ekranu od okna bez ramki na cały
   monitor — jeśli gra już działa bez ramki, komunikat znaczy tylko, że live czyta zrzut ekranu
   (patrz [Uwaga o prywatności w trybie live](#uwaga-o-prywatności-w-trybie-live)).
2. Wciśnij **Ctrl+Shift+T** — ekran przyciemni się; zaznacz myszą fragment z tekstem
   (tooltip, dialog). **Esc** albo ponowne **Ctrl+Shift+T** anuluje zaznaczanie.
3. Tłumaczenie pojawi się w panelu obok zaznaczenia (albo w nakładce — do wyboru
   w „Wyświetlanie wyniku”). Panel nie zabiera grze fokusu; **Ctrl+Shift+H** chowa nakładkę.

W panelu wyniku możesz:

- **Kopiuj** — skopiować tłumaczenie,
- **Popraw** — wpisać własne tłumaczenie; zostanie zapamiętane i od tej pory zawsze wygrywa,
- **Słownik** (przycisk z plusem) — dodać parę termin→tłumaczenie do prywatnego słownika.

## Tryb live (automatyczny)

1. W sekcji **Gra** kliknij okno gry na liście **Uruchomione okna**, a potem **Start live**
   na **Pulpicie** — albo w grze wciśnij **Ctrl+Shift+L** (opis niżej).
2. Program obserwuje okno kilka razy na sekundę. Tekst, który już zna (cache, słownik, korpus),
   pokazuje zaraz po tym, jak obraz przestanie się zmieniać (ok. 0,1 s). Nowy tekst czeka, aż obraz
   postoi 0,25 s (0,16 s, gdy zmiana była jednym skokiem po chwili spokoju); gdy pojawi się nowy, stabilny tekst,
   tłumaczy go automatycznie i pokazuje w nakładce.
3. Karta **Wyświetlanie w trybie live** (sekcja **Wygląd nakładki**) wybiera układ:
   **Przy oryginale** (dymki przy tekście) albo **Napisy na dole** (pasek jak napisy filmowe —
   najlepszy do dialogów). Przy oryginale karta **Położenie dymków** decyduje, czy tłumaczenie stoi **Pod oryginałem**, czy
   **Na oryginale (zakrywa)** — w miejscu napisu gry
   ([opis niżej](#tryb-na-oryginale-zakrywa--napis-jak-w-grze)).
4. **Stop live** (albo ponownie **Ctrl+Shift+L**) kończy tryb live. Minimalizacja gry chowa
   nakładkę automatycznie.

**Gra w tle.** Gdy na pierwszy plan wyjdzie okno innego programu i zasłoni co najmniej 15% okna
gry (Alt+Tab do przeglądarki, komunikator, także okno samego tłumacza), live po chwili
wstrzymuje czytanie, chowa napisy i pokazuje „Live wstrzymany — gra w tle”. Po powrocie do gry
wznawia się sam i od razu czyta ekran od nowa. Okno na drugim monitorze niczego nie wstrzymuje.
Żeby oglądać zmiany wyglądu nakładki na żywo, trzymaj okno tłumacza obok gry, nie na niej.

**Live tylko z okna gry.** Ten przełącznik znajdziesz na **Pulpicie**. Po włączeniu live
korzysta z obrazu okna przez PrintWindow lub Windows Graphics Capture. Gdy zabraknie takiej
klatki, ukryje napisy i poczeka na obraz okna. Jeśli widzisz ten komunikat stale, przełącz grę
na okno bez ramki. Przełącznik dotyczy tylko live. Ręczne zaznaczenie regionu nadal obejmuje
wszystko, co widać w zaznaczonym prostokącie.

**Przy ustawieniach domyślnych** aplikacja może porównać obraz okna ze zrzutem ekranu.
Gdy przechwytywanie okna zawiedzie, może też użyć takiego zrzutu jako źródła obrazu gry.
Żółty znacznik „⚠ Czytam zrzut ekranu…” ostrzega, że do OCR mogą trafić powiadomienia
i inne okna nad grą. Samo włączenie trybu prywatnego nie zmienia źródła obrazu.

**Błędy.** Pojedynczy błąd pomija klatkę. Live zatrzymuje się dopiero po 10 s nieprzerwanych
błędów i podaje powód nad grą i w zasobniku (zamknięte okno gry, brak obrazu, brak pakietu
OCR, seria błędów).

W ruchu kamery tłumaczenie jedzie razem z napisem. Gdy śledzenie na chwilę zgubi napis (np.
przysłonięty przez postać albo rozmyty przy szybkim obrocie), aplikacja czyta lokalnie mały
wycinek w przewidywanym miejscu: ten sam tekst — tłumaczenie zostaje i jedzie dalej (bez zapytania
do dostawcy), inny albo brak — znika jak dotąd. Do rozstrzygnięcia (zwykle ok. 0,1 s) napis stoi
w miejscu. Zmiana ustawień tłumaczenia w trakcie live (dostawca, słownik, profil) przebudowuje
tłumaczenie; jeśli przerwała tłumaczenie w toku, ekran jest odczytany od nowa po ułamku sekundy,
a w innym razie nowe ustawienia działają od kolejnej zmiany obrazu (najpóźniej po 4 s).

### Dopasuj do gry

1. Zatrzymaj live. Zostaw w grze na ekranie elementy, które chcesz oznaczyć.
2. W sekcji **Gra** wybierz okno, a następnie **Dopasuj do gry**. Aplikacja pobierze jeden
   obraz okna i przeanalizuje go lokalnie. Gdy podgląd jest niedostępny, spróbuj trybu okna
   bez ramki. Edytor wymaga obrazu z PrintWindow.
3. Sprawdź propozycję OCR lub wybierz rodzaj obszaru i przeciągnij myszą po podglądzie.
   **Zaproponuj układ** zastępuje bieżącą listę propozycją, jeśli udało się ją utworzyć.
   Prawy przycisk usuwa zaznaczenie pod kursorem. **Cofnij** odwraca ostatnią zmianę.
4. Kliknij **Zapisz układ** i uruchom live. Możesz ustawić do 32 obszarów. Aby wrócić do
   ustawień automatycznych, wybierz **Wyczyść**, a następnie **Zapisz układ**.

| Rodzaj | Działanie w live |
|---|---|
| **Chroń obszar** | Pomija wiersze OCR przecinające prostokąt. Przydaje się przy ikonach i przyciskach. |
| **Stały interfejs** | Utrzymuje położenie tekstu interfejsu przy ruchu kamery. |
| **Dialog** | Przy zmianie wewnątrz dymka rozszerza odczyt na cały obszar i utrzymuje jego pozycję. |
| **Napis w świecie** | Pozwala śledzić tekst wraz z ruchem kamery, np. na tabliczce. |
| **Menu** | Rozdziela wiersze na osobne pozycje i utrzymuje je na miejscu. |

Układ jest przypisany do nazwy procesu gry, niezależnie od profilu. Współrzędne są względne
wobec okna. Po zmianie proporcji obrazu lub skali interfejsu sprawdź pozycje ponownie.
W trybie prywatnym **Zastosuj na sesję** zachowuje zmiany wyłącznie w pamięci, do wyłączenia
trybu albo zamknięcia programu. **Chroń obszar** działa po OCR i nie zapewnia poufności.
Jeżeli czat ma pozostać lokalny, włącz **Cache-only**.

### Profile gier w zestawie

Gdy wybierasz okno w sekcji **Gra** lub uruchamiasz live, program dopasowuje profil
po nazwie procesu, pomijając wielkość liter i końcówkę `.exe`. Zachowuje pasujący profil.
Przy szukaniu nowego preferuje własny profil gracza. Brak dopasowania oznacza przejście
na ustawienia ogólne, dzięki czemu kolejna gra nie dziedziczy słownika ani korpusu poprzedniej.

Możesz wybrać profil ręcznie dla bieżącego okna. Aby go używać także po zmianie gry, zaznacz
**Tłumaczenie → Zachowaj wybór przy zmianie gry**. Dotyczy to również wyboru trybu
uniwersalnego oraz profilu bez przypisanych procesów. Przypięcie dotyczy profilu, a okno do
przechwytywania nadal wybierasz osobno.

| Profil | Proces gry | Co daje poza rozpoznaniem gry |
|---|---|---|
| Path of Exile 2 | `PathOfExile.exe`, `PathOfExileSteam.exe`, `PathOfExile_x64.exe`, `PathOfExile_x64Steam.exe` | słownik terminów PoE2, OCR pod drobny tekst |
| Escape Academy | `Escape Academy.exe` | krój Lexend Deca, Zilla Slab dla imion i tytułów, pomijany zegar poziomu, recepta korpusu |

### Własne profile gier

Najprościej z okna: w sekcji **Gra** zaznacz okno gry, a w karcie **Profil tej gry** kliknij
**Utwórz profil dla tej gry**. Nazwa podpowiada się z tytułu okna (możesz ją zmienić), proces
`.exe` bierze się z okna, a język — z bieżących ustawień. Profil zapisuje się w folderze danych
(`%LOCALAPPDATA%\GameTranslatorOverlay\profiles\<id>\profile.json`, `id` to nazwa bez polskich
znaków, np. `mroczna-latarnia`) i od razu się włącza, bez restartu. Na start zawiera tylko nazwę,
proces i język — nie zmienia ustawień OCR ani wykrywania zmian; resztę ustawisz przyciskiem
**Dostosuj profil**.

**Dostosuj profil** (tylko własne profile) otwiera w karcie edytor: nazwa, procesy (przycisk
**Dodaj proces okna** bierze proces zaznaczonego okna), tytuły okien (tylko opis — grę rozpoznaje
proces), język (na razie tylko zapisywany — tłumaczenie bierze język z ustawień), słownik
profilu (z zestawu albo z folderu danych, dla bieżącej pary języków),
powiększenie OCR (Automatycznie / 1× / 2× / 3×), minimalna wysokość tekstu (na razie tylko
zapisywana), analizy na sekundę (1–30, puste = 6), próg zmiany obrazu (0–0,5, puste = 0), krój
nakładki (działa przy kroju „Jak w grze”), zalecany tryb (tylko podpowiedź), pomijane obszary trybu live (ułamki
okna 0–1, np. zegar w rogu) i opis. Puste pole = ustawienia aplikacji. **Zapisz profil** zmienia
w pliku tylko ruszone pola i nie gubi pól spoza edytora (np. reguł kroju; komentarze dopisane
ręcznie znikają), a zmiana działa od razu;
Esc anuluje. Gdy plik zmienił się na dysku od otwarcia edytora, zapis jest przerywany.

Gdy okno ma już profil, karta wskazuje jego pochodzenie i stan. Własny profil można
przemianować albo usunąć po potwierdzeniu. Zmiana nazwy usuwa ręcznie dopisane komentarze.
Usunięcie dotyczy tylko folderu danego profilu. Układ z **Dopasuj do gry** jest przypisany do
procesu, więc usuń go osobno w edytorze układu.

Profile z zestawu są tylko do odczytu. **Utwórz własną kopię** tworzy i aktywuje edytowalny
profil bez własnej recepty korpusu. Kopia korzysta ze wspólnych tłumaczeń, poprawek i korpusu
oryginału za pośrednictwem pola `basedOn`. Edycja profili jest zablokowana podczas live.
W trybie prywatnym nie można tworzyć, przemianowywać i kopiować profili ani zapisać nazwy,
procesów, tytułów okien lub opisu. Można nadal dostroić OCR, krój, słownik i wykrywanie zmian.

Ręcznie (droga zaawansowana, np. dla reguł kroju): utwórz folder
`%LOCALAPPDATA%\GameTranslatorOverlay\profiles\<id>\` i zapisz w nim `profile.json`, np.:

```json
{
  "id": "moja-gra",
  "name": "Moja gra",
  "sourceLanguage": "en",
  "processNames": ["MojaGra.exe"]
}
```

`id` musi być unikalne i równe nazwie folderu, a `processNames` to nazwa pliku `.exe` okna gry
(Menedżer zadań → Szczegóły). Taki profil tylko rozpoznaje grę: model językowy i Claude dostają
jej nazwę, a OCR, wykrywanie zmian i krój napisów zostają z ustawień aplikacji. Pozostałe pola
(słownik, OCR, krój) opisuje [ARCHITECTURE.md](ARCHITECTURE.md#profil-gry--profilesidprofilejson).
Profile z folderu danych nie są nadpisywane przy aktualizacji programu; profil o tym samym `id` co
profil z zestawu jest pomijany (ostrzeżenie w logu). Profil dopisany ręcznie wczytuje się po
ponownym uruchomieniu aplikacji; utworzony w oknie — od razu.

### Start i stop live skrótem (Ctrl+Shift+L)

Skrót działa bez przełączania się do okna tłumacza. Gdy live działa, skrót je zatrzymuje
(jak **Stop live**). Gdy nie działa, tłumacz wybiera okno w tej kolejności:

1. **aktywne okno** — to, w którym jesteś w chwili wciśnięcia skrótu, chyba że to pulpit,
   pasek zadań, menu Start, wyszukiwarka, klawiatura ekranowa albo sam tłumacz. Jeśli program
   nie zna tego okna (nie jest ostatnio tłumaczoną grą, grą z profilem ani oknem wybranym
   w sekcji **Gra**), live nie rusza od razu: zobaczysz „Nowe okno — wciśnij skrót jeszcze raz
   w ciągu 6 s, żeby zacząć tłumaczyć.” Drugie wciśnięcie na tym samym oknie startuje live;
2. **ostatnio tłumaczona gra** (najpierw okno o tym samym tytule, potem największe okno
   tego procesu);
3. **gra z profilem**, jeśli jest uruchomiona;
4. jeśli nic nie pasuje — komunikat „Przełącz się do gry i wciśnij skrót ponownie.” w pasku
   statusu i w zasobniku.

Przed startem obowiązują [zasady wyboru profilu](#profile-gier-w-zestawie).
Po uruchomieniu aplikacji i po **Odśwież** program zaznacza ostatnią grę na liście.
Samo odświeżenie nie uruchamia live ani nie zmienia profilu.

Menu ikony w zasobniku ma pozycję **▶ Start live na aktywnej grze** (w trakcie sesji
**⏹ Stop live**); podpowiedź ikony pokazuje „live: włączony / wyłączony”. Gdy skrót udało się
zarejestrować, widać go pod przyciskiem **Start live** i w karcie **Skrót live** w menu okna.

Skrót zmienisz w oknie: **O programie → Skróty klawiszowe** ([opis](#skróty)). Gdy skrót jest
zajęty przez inny program albo zapisany błędnie, pasek statusu i edytor skrótów to pokazują,
a reszta aplikacji działa.

Ograniczenia:

- Skrót tłumaczy dokładnie aktywne okno — po potwierdzeniu drugim wciśnięciem live uruchomi
  się także na przeglądarce. Zatrzymasz je tym samym skrótem.
- Gry UWP / Microsoft Store / Game Pass (okno `ApplicationFrameHost`) nie są wybierane jako
  aktywne okno. Wybierz grę raz w sekcji **Gra** i kliknij **Start live**; później skrót znajdzie
  ją jako ostatnią grę.

### Komunikaty w nakładce

W trakcie gry okno aplikacji jest zwykle schowane, więc ważne zdarzenia pokazują się jako
krótki, półprzezroczysty pasek wyśrodkowany przy górnej krawędzi okna gry. Pasek znika po
3–5 s (komunikaty o zrzucie ekranu po 8 s, zatrzymanie live z powodu błędu po 9 s) i nie przyjmuje kliknięć. W tabeli „DeepL”
i „Claude” stoją za nazwą wybranego dostawcy; pełny opis błędu jest w oknie aplikacji.

| Komunikat w nakładce | Co znaczy | Co zrobić |
|---|---|---|
| „▶ Tłumaczenie na żywo włączone”, „■ Tłumaczenie na żywo zatrzymane” | start i stop trybu live | — |
| „⚠ Brak klucza DeepL” | dostawca nie ma zapisanego klucza | wpisz klucz, **Zapisz klucz**, **Testuj** |
| „⚠ Klucz DeepL został odrzucony” | dostawca odrzucił klucz | sprawdź klucz ([Rozwiązywanie problemów](#rozwiązywanie-problemów)) |
| „⚠ Limit znaków DeepL wyczerpany” | wyczerpany limit konta u dostawcy | zmień dostawcę albo włącz Cache-only |
| „⏳ DeepL ogranicza zapytania”, „⏳ DeepL nie odpowiada na czas” | dostawca chwilowo dławi zapytania albo odpowiada za wolno | zwykle mija samo; gdy się powtarza, sprawdź połączenie |
| „⚠ Brak połączenia z dostawcą”, „⚠ DeepL chwilowo niedostępny” | brak sieci, serwer nieosiągalny albo awaria usługi | sprawdź internet; lokalny model — uruchom jego serwer |
| „⚠ Model Claude niedostępny — sprawdź ustawienia”, „⚠ Ustawienia DeepL są niepełne” | zła nazwa modelu albo brak adresu, modelu lub regionu | popraw pola dostawcy w oknie aplikacji |
| „⚠ Claude odmówił tłumaczenia fragmentu” | filtr treści dostawcy | inny model albo dostawca dla tego fragmentu |
| „⚠ Tekst za długi dla DeepL”, „⚠ DeepL odrzucił zapytanie” | dostawca nie przyjął tekstu | zaznacz mniejszy fragment (**Ctrl+Shift+T**); szczegóły w logu |
| „⚠ DeepL zwrócił pusty wynik” | pusty wynik dostawcy (zostaje oryginał) | [Kontrola jakości](#kontrola-jakości-tłumaczeń) |
| „⚠ Błąd tłumaczenia (DeepL)” | inny, nierozpoznany błąd dostawcy | opis w oknie aplikacji; gdy się powtarza, zajrzyj do logów |
| „⚠ Zużyto 80% limitu znaków tej sesji” | zbliżasz się do limitu znaków na sesję (raz na sesję) | zwiększ limit w sekcji **Tłumaczenie** albo graj dalej |
| „⚠ Limit znaków sesji wyczerpany — zmień w Tłumaczeniu” | osiągnięty **Limit znaków na sesję** | zwiększ limit albo wyczyść pole w sekcji **Tłumaczenie**; licznik zeruje ponowne uruchomienie programu |
| „ℹ Licznik na ekranie zmienia się — tłumaczę go rzadziej” | tekst zmienia się tylko cyframi (zegar, punkty) — program podstawia cyfry bez zapytań | — ([Hamulce kosztów](#hamulce-kosztów)) |
| „■ Live zatrzymany: okno gry zostało zamknięte”, „…nie da się przechwycić obrazu gry”, „…brak pakietu OCR (en)”, „…seria błędów — szczegóły w logu”, „…nieoczekiwany błąd programu” | live zatrzymał się sam; pokazuje się także przy wyłączonych komunikatach i w zasobniku | uruchom live ponownie; przy serii błędów zajrzyj do logów |
| „⚠ Czytam zrzut ekranu — okna nad grą mogą być tłumaczone” | okna gry nie da się przechwycić, program czyta ekran w miejscu gry | zamknij okna leżące nad grą albo zatrzymaj live |
| „Cache-only: 5 tekstów bez tłumaczenia” | tych tekstów nie ma w lokalnych wynikach | celowe — Cache-only nie pyta dostawcy |
| „⚠ Cache niedostępny — tłumaczenia nie są zapisywane” | baza tłumaczeń nie działa | [Gdy baza tłumaczeń nie działa](#słownik-i-dane) |
| „⚠ Pełny ekran: czytam zrzut — przełącz na okno bez ramki” | okna gry nie da się przechwycić, a gra zajmuje cały monitor | przełącz grę na okno bez ramki ([wyżej](#tłumaczenie-ręczne-podstawowy-tryb)) |
| „ℹ Nie rozpoznano tekstu w zaznaczeniu” | ręczne tłumaczenie nie znalazło tekstu | zaznacz większy fragment |
| „⚠ Tłumaczenie nie powiodło się” | ręczne tłumaczenie skończyło się błędem | zajrzyj do logów (folder danych → `logs\`) |

Ten sam komunikat pojawia się najwyżej raz na 30 s. Błąd wypiera informację, a informacja
nie przykrywa widocznego błędu. Start i stop live są pokazywane zawsze. Braki w Cache-only
są zbierane w jeden licznik, który wraca dopiero przy nowych tekstach; ostrzeżenie
o niedziałającym cache pojawia się raz na sesję live.

Przy nakładce schowanej **Ctrl+Shift+H** przechodzą tylko komunikaty krytyczne: zatrzymany
live, brak lub odrzucony klucz, wyczerpany limit dostawcy albo sesji. Napisy pozostają schowane.
Ręczne tłumaczenie (**Ctrl+Shift+T**) w trybie „Nakładka na ekranie” zawsze daje odpowiedź —
także przy schowanej nakładce: tłumaczenie albo komunikat („ℹ Nie rozpoznano tekstu
w zaznaczeniu”, błąd dostawcy, braki Cache-only, „⚠ Tłumaczenie nie powiodło się”).

Komunikaty zawierają tylko stały opis i nazwę dostawcy, nigdy tekst z ekranu. Wyłączysz je
polem **Komunikaty w nakładce** (pod Cache-only i trybem prywatnym); błędy widać wtedy tylko
w oknie aplikacji.

### Jak uzyskać czytelny wynik

- Do opisów i menu wybierz **Przy oryginale**. W polu **Położenie dymków** opcja
  **Na oryginale (zakrywa)** stawia tłumaczenie w miejscu tekstu gry
  ([opis niżej](#tryb-na-oryginale-zakrywa--napis-jak-w-grze)); **Pod oryginałem** pokazuje
  je poniżej.
- Do dialogów możesz wybrać **Napisy na dole**. Jest to wspólny pasek świeżych
  tekstów rozpoznanych przez live, bez automatycznego rozpoznawania rodzaju wypowiedzi.
- Program może śledzić tekst poruszający się z kamerą. Jeżeli elementy interfejsu przesuwają
  się razem z tłem, oznacz odpowiednie obszary w [Dopasuj do gry](#dopasuj-do-gry).
- Gdy interesuje Cię tylko opis przedmiotu, użyj **Ctrl+Shift+T** i zaznacz
  interesujący fragment. Automatyczne wydzielanie obszaru tooltipu jest w planach.

Stałe menu może pozostać podczas ruchu tła, jeśli obraz pod jego napisami nie zmienił
się ani o piksel. Zmieniony lub zasłonięty napis traci tę ochronę. Animowane tło,
skalowanie odczytu lub zapasowe przechwytywanie ekranu mogą uniemożliwić zachowanie menu.

**Znikanie starego napisu.** Gdy napis gry znika, tłumaczenie znika razem z nim. Jeśli
najbliższy odczyt OCR nie widzi napisu, a w jego miejscu nie zostało nawet ćwierć kontrastu,
jaki napis miał przy ostatnim odczycie, nakładka zdejmuje tłumaczenie — w powtórkach
syntetycznych (narzędzie SceneReplay, nie w grze) po 0,3–0,55 s, także na teksturowanym tle
(przed zmianą: 0,9 s, ok. 6 s albo wcale). Gdy w miejscu napisu zostaje coś jasnego i piksele tego
nie rozstrzygają, tłumaczenie znika po kilku odczytach OCR — śmieciowy odczyt w tym miejscu go
nie podtrzymuje, a pełny odczyt ekranu przychodzi co 4 s także wtedy, gdy gdzie indziej coś
ciągle się rusza. Napis przygaszony albo ciemniejszy, który OCR nadal czyta, zachowuje
tłumaczenie; napis przygaszony poniżej ćwierci dawnej jasności może raz zniknąć na ok. 0,6 s.
W **Napisach na dole** tłumaczenie znika z paska razem z napisem gry, a gdy napis wróci
w ciągu 10 s, wraca też na pasek. Nowy napis w miejscu poprzedniego, gdy zniknięcia
poprzedniego nie widać w pikselach, może czekać na tłumaczenie do 10 s. Bieżący kod dokładniej
dopasowuje też pozycję. Te mechanizmy ograniczają błędy, ale nie zapewniają jednakowego czasu
i wyglądu w każdej grze.

### Tryb „Na oryginale (zakrywa)” — napis jak w grze

W karcie **Wyświetlanie w trybie live** wybierz **Przy oryginale** i **Położenie dymków: Na oryginale (zakrywa)**, a grę
uruchom w oknie bez ramki. Tryb działa jak spolszczenie, ale nadal wyłącznie na obrazie:

- **Z obrazu gry znikają same litery oryginału** — ich piksele są wypełniane kolorami tła
  z otoczenia, a reszta obrazu gry zostaje żywa i nietknięta (łatka poza literami jest
  przezroczysta). Taka łatka powstaje w trybie live; ręczne tłumaczenie regionu w nakładce
  zakrywa tekst jak dotąd.
- **Polski tekst wygląda jak napis gry:** kolor, kontur, cień, wysokość liter i linia bazowa są
  zmierzone z napisu gry. Pomiar na klatkach 4K z Escape Academy: wysokość liter 0,96–1,10×
  oryginału, linia bazowa w 0–1 px (przed zmianą 0,54–0,58×).
- **Rozmiar wynika z oryginału.** Pole **Rozmiar czcionki** (0 = jak oryginał) w tym trybie nie
  działa. **Tło dymków** dotyczy tylko dawnej, rozmytej łatki, której aplikacja używa, gdy
  łatki z wypełnionymi literami nie udało się zbudować.
- **Dłuższy polski tekst** w dialogu najpierw lekko się zmniejsza (najwyżej do 85%), potem łamie
  się w szerokości oryginału z jego odstępem wierszy. Pojedyncza etykieta może wejść w wolne
  miejsce obok (do następnego napisu albo krawędzi monitora) i nie wychodzi poza monitor.
  Jednowierszowy napis wyśrodkowany na ekranie rośnie w obie strony.
- **Ikony zostają:** ikona klawisza przed napisem („X Hint” → ikona X + „Podpowiedź”) i ikonka
  za napisem (np. ✓) nie są zamazywane, a litera odczytana z ikony nie pojawia się w tłumaczeniu
  na ekranie.
- **Ikony w środku zdania** (klawisz, mysz w „Sprinting with [Shift] is not permitted”) jadą
  razem z tłumaczeniem: polski napis robi na nie miejsce w odpowiednim słowie („Bieganie z
  [Shift] jest niedozwolone”), a ikona jest kopiowana z obrazu gry. Gdy dostawca zgubi miejsce
  ikony, zostaje ona tam, gdzie była w oryginale. Pod oryginałem i na pasku napisów w miejscu
  ikony stoi znak ▢ (ikonę widać w oryginale obok).
- **Ogonki i podkreślenia:** w miejscu ogonków liter („p”, „y”) i ich cienia nie zostają ciemne
  plamy (najwyżej słaba smuga), także tuż nad paskiem okna dialogu, a podkreślenie pod tytułem
  zostaje. Wyśrodkowany tytuł nie wychodzi poza kartkę albo ramkę, na której stoi.
- **Tłumaczenie identyczne z oryginałem** (nazwy, „OK”, logo) nie jest rysowane — widać grę.
- **Jedna grubość w jednym stylu:** napisy o tym samym rozmiarze, kolorze i obrysie (np. pozycje
  menu) dostają tę samą grubość kroju.
- **Ruchome tło:** gdy tło pod napisem się rusza, łatka obejmuje całe pole napisu z miękkim
  brzegiem, dopóki obraz nie stanie.
- **Ruch kamery:** tłumaczenie HUD zostaje na miejscu, a tłumaczenie napisu w świecie stara się
  jechać za nim (śledzenie kształtu liter; tak samo w trybie **Pod oryginałem** i przy pasku
  napisów). Tło łatki jest odświeżane z bieżącego obrazu — na
  Windows 11 przez Windows Graphics Capture do ok. 30 razy na sekundę, bez niego ok. 10 razy na
  sekundę. Napis, którego nie da się znaleźć (odjechał, zasłonięty, mocno zmienił rozmiar), znika;
  OCR w ruchu działa co ok. 0,9 s, ale napis na ścianie często wraca dopiero po zatrzymaniu
  kamery (na nagraniach tekst w świecie miał w ruchu kamery tłumaczenie tylko przez 0–16% czasu).
- **Kwestia pisana literami** (gdy gra ma korpus) zostaje po angielsku, dopóki gra ją wypisuje —
  [opis w sekcji o korpusie](#spolszczenie-z-wyprzedzeniem-korpus-gry).

**Krój czcionki → Jak w grze (krój z profilu)** (domyślnie) bierze krój z profilu gry, we
wszystkich układach nakładki. Profil Escape Academy używa dołączonego kroju Lexend Deca (licencja
SIL OFL 1.1, patrz `THIRD-PARTY-NOTICES.md`); w trybie zakrywania wariant (od zwykłego do
pogrubionego) jest dobierany do grubości liter w grze. Bez profilu albo przy profilu bez kroju
jest to Segoe UI. Wybór innej czcionki z listy ma pierwszeństwo przed profilem. Ustawienia
z poprzednich wersji z domyślnym Segoe UI przechodzą raz na „Jak w grze” — jeśli wolisz Segoe UI,
wybierz je ponownie. Krój dla innej gry wskazuje profil gry polem `overlay.fontFamily` (nazwa
kroju zainstalowanego w Windows albo `Lexend Deca`). W trybie zakrywania profil może dać osobny
krój rodzajowi tekstu rozpoznanemu po kolorze liter i obrysie (pole `overlay.fontRules`): w Escape
Academy żółty napis z czarnym obrysem — imię mówiącego nad oknem dialogu, tytuły w tym samym
stylu — dostaje dołączony szeryfowy krój Zilla Slab (też SIL OFL 1.1). Ręczny wybór czcionki
z listy wyłącza te reguły.

Znane ograniczenia (z przeglądu klatek gry i powtórek):

- Przy szybkim ruchu kamery tło łatki zostaje o ułamek sekundy za obrazem gry (w pomiarach na
  nagraniach brzeg łatki w ruchu różni się od tła (mediana) o 8–11 poziomów na 255, w spoczynku
  o 2–4). Napis na ścianie, który przy podchodzeniu rośnie albo obraca się w perspektywie,
  bywa gubiony i pokazywany ponownie po odczycie. Na gęstej teksturze w kolorze liter łatka może
  wygładzić fragment tła albo nie powstać (wtedy dawna, rozmyta łatka).
- Kursywa, odstępy między literami i szerokość kroju gry nie są odwzorowane; Lexend Deca jest
  węższy niż krój Escape Academy, a polski wiersz dialogu bywa dłuższy od oryginału. Krój
  szeryfowy (Zilla Slab) dostaje blok, który w całości jest żółtym napisem z obrysem. Imię
  mówiącego jest wydzielane z bloku dialogu po kolorze (krótka pierwsza linia: do 3 słów i 30
  znaków, kolor wyraźnie inny niż w kwestii); gdy wydzielenie się nie uda (np. dłuższe imię albo
  podobny kolor), cały blok, z imieniem, zostaje w Lexend Deca. Zilla Slab jest najbliższym darmowym
  krojem z polskimi znakami, ale nie tym samym co w grze (m.in. inny ogonek „y”, nieco cieńszy).
- Długi pojedynczy wiersz bez wolnego miejsca obok zmniejsza się najwyżej do 85% i dalej wystaje;
  przy przyciskach z ramką może wyjść poza ramkę.
- Wygląd sprawdzono tylko na klatkach 4K z Escape Academy (narzędzie OverlayPreview) — nie
  w oknie gry na żywo ani w innych grach.

## Spolszczenie z wyprzedzeniem (korpus gry)

Korpus to lokalna lista tekstów z gry. Z jej pomocą nakładka może dopasować odczyt OCR do
znanej kwestii, nawet gdy pomyli literę lub gra inaczej podzieli zdanie na wiersze. Przygotowany
wcześniej przekład trafia do bazy na komputerze. Live nadal rozpoznaje obraz, żeby ustalić,
kiedy i gdzie wyświetlić tekst. Pliki gry pozostają bez zmian.

### Przygotuj grę w aplikacji

1. **Zatrzymaj live i zamknij grę** wraz z programem uruchamiającym z jej folderu. W sekcji
   **Tłumaczenie** wybierz **Profil gry → Escape Academy** lub własną kopię tego profilu.
   Sprawdź języki, dostawcę i limit znaków. Kreator obsługuje DeepL oraz skonfigurowany
   **Model językowy** zgodny z OpenAI, w tym serwer lokalny.
2. Kliknij **Przygotuj grę** pod profilem lub w sekcji **Gra**. Kreator korzysta z aktywnego
   profilu. Wybierz **Wybierz folder i wczytaj** i wskaż lokalny folder instalacji. Osobny
   proces `CorpusTool` sprawdzi grę i zastąpi listę w folderze danych tłumacza. Pusty wynik
   nie zastąpi wcześniejszej listy. Gdy już masz listę, kliknij **Użyj zapisanej listy**,
   aby pominąć odczyt plików gry.
3. Na pierwszą próbę wybierz **Menu i interfejs**, wpisz np. **20** w polu **Maks. tekstów**
   i kliknij **Przelicz**. Możesz też wybrać **Dialogi**, **Napisy** lub **Wszystkie teksty**.
   Puste pole limitu obejmuje cały wybrany zakres. Sprawdź liczbę tekstów, znaków i partii
   pozostałych po uwzględnieniu pamięci tłumaczeń i słownika. **Wycena odbywa się lokalnie**.
4. Sprawdź odbiorcę, podany koszt i aktualny cennik konta. Jeśli chcesz zlecić tłumaczenie,
   zaznacz zgodę i kliknij **Przetłumacz i zapisz**. Dopiero wtedy aplikacja może wysłać
   wybrane teksty i kontekst, w tym informacje o scenach i mówcach. Model językowy może też
   otrzymać pasujące terminy ze słownika. Kreator nie tworzy glosariusza na koncie DeepL.
5. **Przerwij** zatrzymuje dalszą pracę. Wysłane zapytania mogą zostać rozliczone.
   Zapisane partie pozostaną w bazie. Aby dokończyć, ponownie przelicz zakres i potwierdź
   nowy plan. Po zamknięciu kreatora aplikacja odświeży korpus. Uruchom grę i włącz live.

**Koszt jest orientacyjny.** Stawki wbudowane w wycenę DeepL i modelu `deepseek-flash`
pod adresem `api.deepseek.com` pochodzą z 5 października 2026 r. Dla pozostałych zdalnych
modeli kreator szacuje tokeny bez kwoty w USD. Dla serwera na tym komputerze zakłada koszt
0 USD. Sprawdź, czy serwer nie korzysta z płatnej usługi zdalnej. Cennik, kontekst, ponowienia
i rozdzielenie dużych partii mogą zmienić rachunek. Gdy plan przekracza pozostały limit sesji,
zmniejsz zakres lub maksymalną liczbę tekstów i kliknij **Przelicz**.

**Cache-only** pozwala wczytać listę lokalnie i obliczyć plan. Blokuje wysyłanie do dostawcy.
**Tryb prywatny** blokuje cały kreator, ponieważ ten zapisuje teksty na dysku. W trakcie gry
ten tryb wciąż pozwala dopasować odczyt OCR do wcześniej utworzonej listy, ale nie korzysta
z tłumaczeń w bazie na dysku.

### Kiedy korpus ma sens

- Gra jest **jednoosobowa i offline**, a jej teksty leżą w plikach jako czytelne tabele opisane
  „receptą” w profilu gry (sekcja `corpus` w `profiles/<id>/profile.json`). Dziś receptę ma tylko
  profil Escape Academy; narzędzie czyta rodzinę formatów Unity TextAsset (kontener UnityFS albo
  luźny plik serializowany Unity).
- Najwięcej zyskujesz w grze z dużą ilością menu, dialogów i napisów: znane teksty nie czekają na
  dostawcę, a odczyty z błędami OCR trafiają w poprawne zdanie.
- Tekst namalowany w teksturach i grafikach nie trafi do korpusu — dalej tłumaczy go OCR
  i dostawca.

Zasady narzędzia (ADR-014) są zaszyte w kodzie, bez opcji obejścia:

- **gra wyłączona** — odmowa, gdy działa proces gry z profilu albo dowolny program z folderu gry,
- **bez gier online i z anti-cheatem** — odmowa przy folderach EasyAntiCheat / BattlEye, profilu
  oznaczonym jako online i grach z listy wykluczeń (Path of Exile 1 i 2),
- **bez podpisanych i zaszyfrowanych plików** — narzędzie nie ma kodu deszyfrującego,
- **tylko odczyt** — niczego nie zapisuje w folderze gry; wyniki nie mogą leżeć w folderze gry,
  pod `steamapps\common` ani w bibliotekach Epic i GOG,
- **bez sieci przy odczycie** — `extract` czyta wskazaną grę lokalnie. Odrębne tłumaczenie
  może przesłać teksty do wskazanego dostawcy,
- **lokalne przechowywanie** — zachowaj pliki korpusu i bazy tłumaczeń na własnym komputerze.

Gry, których to nie obejmuje, tłumaczysz jak dotąd — z obrazu.

### Alternatywnie w PowerShellu

W paczce 0.11.0 narzędzie znajdziesz w `CorpusTool\GameTranslatorOverlay.CorpusTool.exe`.
W przykładach poniżej możesz zastąpić `dotnet run --project tools/GameTranslatorOverlay.CorpusTool -c Release --`
przez `.\CorpusTool\GameTranslatorOverlay.CorpusTool.exe` i wykonać polecenia z katalogu paczki.
Do uruchomienia ze źródeł potrzebujesz .NET 10 SDK i katalogu repozytorium.

**Polecenie `translate` działa osobno od aplikacji.** Bez `--dry-run` może od razu
zlecić płatne tłumaczenie. Nie przejmuje trybu Cache-only, limitu znaków sesji ani klucza
z aplikacji. Sprawdza tryb prywatny w pliku ustawień swojego katalogu danych. W tym trybie
odmówi tłumaczenia, a przy `--dry-run` tylko ostrzeże. Samo `extract` może zapisać korpus
także przy włączonym trybie prywatnym.

1. **Wyłącz grę** (także jej launcher z folderu gry, jeśli go ma). Gdy gra działa, narzędzie
   kończy się komunikatem „Gra jest uruchomiona (proces: …). Zamknij ją i spróbuj ponownie.”.
   Gdy wskażesz podfolder gry, zabezpieczenia sprawdzą cały jej folder (np.
   `steamapps\common\<gra>`).
2. **Odczytaj korpus** (tylko do odczytu, bez sieci; sam odczyt Escape Academy trwa ok. 0,2 s):

   ```powershell
   dotnet run --project tools/GameTranslatorOverlay.CorpusTool -c Release -- extract `
     --profile escape-academy --game-dir "C:\Program Files (x86)\Steam\steamapps\common\Escape Academy"
   ```

   `--game-dir` to folder instalacji gry (w Steam pokazuje go *Zarządzaj → Przeglądaj pliki
   lokalne*). Narzędzie wypisuje same liczby (wpisy, unikalne teksty, znaki) i ścieżkę zapisu.
   Korpus trafia do `%LOCALAPPDATA%\GameTranslatorOverlay\corpus\escape-academy.corpus.jsonl`
   (**Dane i słownik** → **Otwórz folder** → `corpus\`) — tylko tam szuka go aplikacja.
3. **Przelicz koszt** w konsoli. Podaj adres serwera i model. Klucz do właściwego przebiegu
   ustaw w zmiennej środowiskowej `GTO_LLM_KEY` dla bieżącej sesji PowerShell.
   Narzędzie nie korzysta z klucza aplikacji. Polecenie z `--dry-run` wyświetla liczbę
   tekstów, znaków i partii bez wysyłania tekstu i bez zapisywania przekładów.

   ```powershell
   $env:GTO_LLM_ENDPOINT = "https://api.deepseek.com/v1"
   $env:GTO_LLM_MODEL = "deepseek-flash"
   dotnet run --project tools/GameTranslatorOverlay.CorpusTool -c Release -- translate `
     --profile escape-academy --provider llm --dry-run --limit 20
   ```

   Jeśli akceptujesz koszt i chcesz przesłać pierwsze 20 tekstów do skonfigurowanego
   serwera, uruchom oddzielne polecenie.

   ```powershell
   dotnet run --project tools/GameTranslatorOverlay.CorpusTool -c Release -- translate `
     --profile escape-academy --provider llm --llm-thinking disabled --limit 20
   ```

   Dla DeepL ustaw `GTO_DEEPL_KEY` i wybierz `--provider deepl`. W wersji konsolowej
   wyłącz tworzenie glosariusza na koncie DeepL opcją `--no-deepl-glossary`, jeśli tego
   nie chcesz. Dla serwera lokalnego wpisz jego adres w `GTO_LLM_ENDPOINT` i nazwę
   modelu w `GTO_LLM_MODEL`.

   Po przerwaniu możesz ponownie przeliczyć plan. Program pomija zapisane, aktualne
   tłumaczenia. Każde następne uruchomienie z `--limit 20` może więc objąć kolejne
   20 tekstów. Korekty ręczne, wpisy zatwierdzone i słownik pozostają zachowane.
   Wyniki trafiają do `cache.db` w folderze danych.

4. **Uruchom aplikację** (jeśli działała — zamknij ją i otwórz ponownie, żeby wczytała korpus
   i nowe wpisy) i wybierz **Escape Academy** w polu **Profil gry**. Przy profilu „— brak profilu
   (tryb uniwersalny) —” bez przypięcia wystarczy zaznaczyć okno gry na liście.
   Aplikacja dopasuje profil automatycznie. Po ręcznym
   wyborze profilu pasek stanu pokazuje „Ustawienia zapisane (dostawca: …, profil: Escape
   Academy, korpus: … tekstów).”; liczbę tekstów korpusu zapisuje też log (folder danych →
   `logs\`) przy starcie i przy każdej przebudowie ustawień tłumaczenia. Brak „korpus: …”
   = aplikacja nie znalazła pliku korpusu albo nie mogła go wczytać (powód w logu).
5. **Graj z trybem live** jak zwykle (`Ctrl+Shift+L`). Po przetłumaczeniu korpusu możesz włączyć
   **Cache-only** — znane teksty działają wtedy bez internetu, a nowe nie są wysyłane.

Najczęściej przydatne opcje (pełna lista: `--help` albo
[README narzędzia](https://github.com/KubaZx/Game_Translator/blob/main/tools/GameTranslatorOverlay.CorpusTool/README.md)):

| Polecenie | Opcja | Działanie |
|---|---|---|
| `extract` | `--out PLIK` | inny plik korpusu (aplikacja czyta tylko domyślne miejsce) |
| `extract`, `translate` | `--data-dir KATALOG` | inny folder danych niż `%LOCALAPPDATA%\GameTranslatorOverlay` |
| `extract`, `translate` | `--stats PLIK` | statystyki do pliku JSON — same liczby, bez tekstów gry |
| `translate` | `--limit N` | najwyżej N tekstów (dialogi, napisy, potem UI) — tani przebieg pilotażowy |
| `translate` | `--kinds ui,dialog,subtitle` | tylko wybrane rodzaje tekstów |
| `translate` | `--skip-cached` | pomija teksty, które mają już aktualny automatyczny wpis (także bez profilu, np. z gry na żywo) |
| `translate` | `--force` | tłumaczy ponownie automatyczne wpisy profilu (nigdy korekt, wpisów zatwierdzonych i słownika) |
| `translate` | `--player-gender male\|female\|unknown` | płeć postaci gracza dla modelu językowego; domyślnie z ustawień aplikacji |
| `translate` | `--batch N`, `--parallel N` | mniejsze partie, liczba partii naraz (domyślnie 3, lokalny serwer 1) |
| `translate` | `--price-in`, `--price-out`, `--price-chars` | własne stawki do szacunku kosztu (USD za 1 mln tokenów modelu albo znaków DeepL) |

Kody wyjścia: 0 — gotowe, 1 — błąd (np. brak korpusu albo klucza), 2 — złe opcje, 3 — odmowa
(zabezpieczenia, tryb prywatny, brak profilu albo recepty), 4 — część partii `translate`
nieudana (ponowne uruchomienie je dokończy), 130 — przerwano.

### Jak korpus działa w grze

- Gdy ta sama kwestia występuje u różnych postaci, kreator i narzędzie konsolowe mogą
  zapisać osobne przekłady. Przy odczycie „Anna: I was there.” albo „[Anna] I was there.”
  nakładka szuka wersji dla rozpoznanego imienia. Bez czytelnego prefiksu korzysta
  ze zwykłego dopasowania. Nie przypisuje tekstu do postaci na podstawie wyglądu sceny.
  Ręczne korekty i dokładne dopasowanie słownika mają pierwszeństwo.
- Znane teksty pojawiają się bez zapytania do dostawcy — w powtórce 242 bloków z dawnych sesji
  Escape Academy (przez pipeline z Mockiem, nie w grze) ok. 76% znaków i 62% bloków było gotowych
  lokalnie (bez korpusu: 0,3% znaków), a do dostawcy poszło 57 zapytań zamiast 241.
- Odczyt z błędami OCR („Itls”, „11m”, ucięty koniec zdania) dostaje tłumaczenie poprawnego zdania.
- **Krótkie etykiety z pomyłkami OCR** („Ihspect” zamiast „Inspect”, „Userltem” zamiast
  „Use Item”) dostają tłumaczenie etykiety z korpusu. Bez przyciągania zostają odczyty, gdy dwie
  etykiety są podobnie blisko, gdy odczyt jest innym słowem z gry („Exit” nie zostaje „Edit”),
  gdy na brzegu brakuje albo przybywa zwykłej litery („The fir” nie zostaje „The Fire”) i gdy
  nie zgadzają się liczby. Etykieta odczytana raz poprawnie, raz z pomyłką nie jest podmieniana
  na ekranie.
- **Dialog pisany literami.** Gdy odczyt jest jednoznacznym początkiem jednej linii dialogu albo
  napisów z korpusu (od 12 liter i 3 słów), aplikacja zna całą kwestię:
  - w trybie **Na oryginale (zakrywa)** kwestia zostaje po angielsku, dopóki gra ją wypisuje,
    a gdy gra skończy, od razu pojawia się całe polskie tłumaczenie (w powtórce syntetycznej
    ok. 0,1–0,3 s po ostatniej literze, bez polskiego tekstu na dopisywanych angielskich literach).
    Za koniec pisania aplikacja uznaje pełną linię albo brak nowych liter przez 0,9 s;
    najdłużej kwestia czeka 8 s. W tym trybie czeka też krótszy początek kwestii z korpusu (od
    4 liter). Niedokończony początek nie jest w tym czasie wysyłany do dostawcy,
  - w trybach **Pod oryginałem** i **Napisy na dole** tłumaczenie całej kwestii może pojawić się,
    zanim gra wypisze ją do końca; dłuższe odczyty tej samej kwestii trafiają w ten sam wpis
    (bez nowych zapytań) i aktualizują napis w miejscu,
  - gdy tej kwestii nie ma jeszcze w bazie, do dostawcy idzie całe zdanie z korpusu, także jego
    niewyświetlona jeszcze część,
  - ograniczenia: pauza dłuższa niż 0,9 s w środku kwestii pokaże pełne tłumaczenie już w tej
    pauzie (dopisane potem litery wyjdą spod łatki do następnego odczytu); tekst spoza korpusu,
    który zaczyna się jak kwestia z korpusu, czeka 0,9 s; dwie kwestie o wspólnym początku czekają,
    aż odczyt je rozróżni; w trybach z tekstem obok oryginału jednowierszowy początek kwestii
    dostaje tłumaczenie w jednym wierszu (może wyjść poza okno dialogu), dopóki gra nie zacznie
    drugiego wiersza.
- **Śmieci OCR** (zlepki liter odczytane z ikon i tekstur, same liczby typu „11/11”) przy aktywnym
  korpusie nie idą w trybie live do dostawcy ani na nakładkę — oryginał zostaje widoczny. Termin
  słownika nie jest śmieciem. Koszt: prawdziwy krótki napis, którego słów nie ma w plikach gry
  (np. napis z tekstury), też zostaje bez tłumaczenia — dodaj go w **Słownik…** (sekcja **Dane i słownik**) z własnym
  tłumaczeniem albo przetłumacz ręcznie (**Ctrl+Shift+T**; tłumaczenie regionu nie używa tego filtra).
- Pomiar na tekstach z pierwszej sesji gracza na wersji z korpusem (36 tekstów, które poszły do
  DeepL; powtórka z Mockiem): po poprawkach etykiet, dialogu i śmieci 15 obsłużonych lokalnie,
  11 odrzuconych jako śmieci, do dostawcy 10 zamiast 36.
- Liczby muszą się zgadzać: odczyt z innym znakiem, walutą albo procentem („-10%” zamiast „+10%”)
  albo z inną liczbą sklejoną z literami („6kg” zamiast „5kg”) nie jest przyciągany do korpusu
  i idzie do tłumaczenia tak, jak go odczytano. Wyjątek: cyfra w miejscu litery, którą OCR myli
  z cyfrą („o1d” → „old”, „11m” → „I'm”).
- Tłumaczenie zachowuje układ wierszy z ekranu. Imię mówcy („Captain:”, „[CAPTAIN]”), klawisze
  obok etykiet („E Inspect” → „E Zbadaj”) i pojedyncze liczby zostają bez zmian.
- Nieznana część bloku (np. nowa linia pod znaną etykietą) idzie do dostawcy sama — znana część
  nie jest płacona drugi raz.
- Ręczna poprawka bloku, który w całości jest jednym tekstem z korpusu odczytanym dokładnie
  (najwyżej inna wielkość liter albo zawinięcie wierszy), zapisuje się pod tym tekstem, więc
  działa także dla innych odczytów tego samego zdania. Gdy blok został dopasowany przybliżeniem
  (odczyt z błędami OCR) albo składa się z kilku części, poprawka działa dla tego odczytu, jak dotąd.
- Bez pliku korpusu i bez profilu aplikacja działa dokładnie jak dotąd. Cache-only działa także
  z korpusem. **W trybie prywatnym** aplikacja nie czyta bazy z dysku, więc tłumaczenia
  z wyprzedzeniem są wtedy niedostępne (przyciąganie nadal ujednolica odczyty w pamięci).
- Gdy używasz osobnego programu konsolowego, uruchom nakładkę ponownie po `extract`
  lub `translate`, żeby odświeżyć wpisy odczytane wcześniej w tej sesji.

Opcja dla zaawansowanych: `"paragraphCacheKeys": true` w `settings.json` zapisuje tłumaczenia
po akapitach także bez korpusu (każda gra) — ten sam akapit w innym bloku nie jest płacony drugi
raz (np. statystyki przedmiotów w PoE2). Domyślnie wyłączone.

## Hamulce kosztów

Program pilnuje, żeby płatny dostawca nie dostawał zbędnych zapytań:

- **Limit znaków na sesję** ustawisz w sekcji **Tłumaczenie**. Puste pole oznacza brak
  limitu. Podaj np. 100000, żeby ograniczyć liczbę znaków tekstu źródłowego od uruchomienia
  aplikacji. Budżet jest wspólny dla live, tłumaczenia ręcznego i kreatora. Program rezerwuje
  znaki przed wysłaniem, wlicza próby zakończone błędem oraz ponowienia. Może odmówić
  całej partii, jeśli nie mieści się w pozostałym limicie. Obniżenie limitu nie cofa zapytań
  już dopuszczonych. Przy 80% możesz zobaczyć ostrzeżenie. Limit nie dotyczy serwera LLM
  na tym komputerze. Słownik i cache pozostają dostępne.
- Na **Pulpicie** licznik prób API może przekraczać liczbę zakończonych partii widoczną
  w podpowiedzi. Nie przeliczaj go wprost na kwotę. Dostawca może rozliczać również
  kontekst, tokeny odpowiedzi lub inne pozycje zgodnie z planem konta.
- **Wstrzymanie po błędzie dostawcy.** Brak albo zły klucz, wyczerpany limit konta, nieznany
  model i zła konfiguracja wstrzymują zapytania do chwili, gdy zapiszesz klucz, zmienisz
  ustawienia, zrobisz udany **Test** albo uruchomisz live ponownie. Kłopoty chwilowe (sieć,
  przeciążenie, limit tempa) dają przerwy 5, 15 i 60 s. Stan widać pod statusem klucza.
- **Liczniki i zegary.** Tekst, w którym zmieniają się tylko cyfry, nie jest wysyłany za każdym
  razem. Zegar, ułamek („3/10”) i procent po trzecim wariancie w pół minuty dostają ostatnie
  tłumaczenie z nowymi cyframi. Liczba przy słowach („Score 15200”) — dopiero po ósmym
  wariancie w pół minuty i na 10 minut. Program rozróżnia odmianę niektórych prostych
  polskich etykiet, np. „1 klucz”, „2 klucze”, „5 kluczy”. Złożone opisy mogą wymagać
  osobnego tłumaczenia. Tekst bez liter („+25%”, „12:30”) nie wymaga zapytania.
- **Tekst, którego dostawca nie umie przetłumaczyć** (odmowa, pusty wynik), po dwóch porażkach
  z rzędu czeka 5 minut.

## Szybkość

Panel **Szybkość** pokazuje medianę czasów z bieżącej sesji (p90 = 9 na 10 przypadków
było szybszych):

- **Zmiana → napis** (tylko live) — od pierwszej klatki, w której zauważono zmianę obrazu, do
  gotowych napisów: łącznie z czekaniem na stabilizację, OCR, kolejką i dostawcą. To czas
  najbliższy temu, co widzi gracz,
- **Nowy tekst** — od przechwycenia klatki do gotowego napisu, gdy trzeba było zapytać dostawcę,
- **Znany** — to samo dla tekstu z cache albo słownika,
- **nazwa dostawcy** (np. DeepL) — samo zapytanie do dostawcy,
- **Pierwsza linia** (tylko strumień Claude albo modelu językowego) — od wysłania zapytania do
  pierwszej gotowej linii odpowiedzi,
- **OCR** i **Klatka** — rozpoznanie tekstu i przechwycenie obrazu,
- **WPF** — osobny pomiar do pierwszej klatki nakładki.

**Kopiuj raport** kopiuje pomiary do schowka bez tekstów z gry. Oprócz mediany zawiera p90,
p95, maksimum i liczbę próbek. Jeśli zebrano dane, widać również czas do pierwszej części
wyniku, przekazanie do WPF oraz usuwanie napisów. To pomiary aplikacji, bez czasu odświeżenia
monitora. **Wyzeruj** rozpoczyna pomiar od nowa.

## Kontrola jakości tłumaczeń

Program porównuje wynik z oryginałem lokalnie. Sprawdza m.in. brakujące liczby, klawisze
w nawiasach kwadratowych, oznaczenia ikon, podejrzanie długie odpowiedzi i zdania pozostawione
po angielsku. Uwzględnia typowe różnice zapisu liczb, np. „2.5” i „2,5”.

**Kiedy pozostaje oryginał.** Pusta odpowiedź lub wykryta istotna zmiana, np. „+20%” na
„−20%”, „[E]” na „[F]” albo pominięcie powtórzonej wartości, wyklucza wadliwy automatyczny
przekład z zapisu. Kreator pomija takie wyniki, więc liczba zapisanych tekstów może być mniejsza
od zaplanowanej. Kontrola nie wykrywa wszystkich błędów znaczenia.

**Kiedy widać ostrzeżenie.** Pozostałe podejrzane wyniki mogą trafić do cache z oznaczeniem.
Model językowy może dostać jedną dodatkową próbę poprawy tekstu w ramach limitu. To kolejne
potencjalnie płatne zapytanie. Przy następnym odczycie aplikacja może ponownie przetłumaczyć
oznaczony wpis. Niezależnie od kontroli jakości błędy sieciowe też mogą skutkować ponowieniem.

Gdzie widać ostrzeżenia:

- **Pulpit**: kafelek **Ostrzeżenia jakości** (różne tłumaczenia oznaczone w tej sesji; liczba
  robi się bursztynowa, gdy są) i **Ponowienia** (płatne drugie zapytania do modelu), chip „Ostrzeżenia N” na pasku stanu.
- **Dane i słownik → Ostatnie ostrzeżenia**: do 20 ostatnich pozycji z godziną, oryginałem,
  tłumaczeniem i powodem (chip z powodem: „zmienione liczby”, „bez tłumaczenia”, „za długie”;
  podpowiedź po najechaniu go wyjaśnia, a przy bloku z kilku akapitów zaczyna się od „Dotyczy co
  najmniej jednego z fragmentów bloku.”).
  **Popraw** zapisuje ręczną korektę tak samo jak panel wyniku (w trakcie live napis nad grą
  zmienia się od razu, a gdy aplikacja czeka na tłumaczenie nowego tekstu — zaraz po nim),
  z profilem i językami z chwili
  ostrzeżenia. **Wyczyść** opróżnia listę (licznik na Pulpicie zostaje). Lista jest tylko w pamięci —
  nigdy na dysku — i czyści się przy włączeniu albo wyłączeniu trybu prywatnego.
- **Panel wyniku** (Ctrl+Shift+T): bursztynowy chip „⚠ powód” przy linii z ostrzeżeniem.
- **Nakładka**: bursztynowy rożek w rogu dymka pod oryginałem, dymka ręcznej nakładki i paska
  napisów; przy tle „Brak” — kropka obok tekstu. W dymkach **nigdy** w trybie „Na oryginale
  (zakrywa)”, bo napis ma wyglądać jak w grze; pasek napisów ma znacznik przy każdym położeniu. Wyłączysz go przełącznikiem **Znacznik ostrzeżeń w nakładce**
  (sekcja **Wygląd nakładki**; zmiana działa od razu).

Częsty fałszywy alarm „zmienione liczby” to zmiana zapisu godziny (np. 10:30 PM → 22:30).

## Słownik i dane

Wszystko poniżej jest w sekcji **Dane i słownik**:

- **Słownik…** — edytor prywatnego słownika: dodawanie, edycja, priorytety,
  import/eksport JSON, wykrywanie konfliktów. Zamknięcie okna z niezapisanymi zmianami pyta
  „Zapisać zmiany?”, **Anuluj** porzuca zmiany, a wiersz z terminem bez tłumaczenia blokuje
  zapis. Przed każdym zapisem poprzednia wersja zostaje w pliku
  `user-glossary.en-pl.json.bak`. Jeśli pliku słownika nie da się odczytać (uszkodzony, zajęty,
  inna para języków), edytor otwiera się tylko do odczytu i niczego nie nadpisuje, a program
  mówi o pominiętym słowniku w pasku statusu. W trybie prywatnym edytor jest tylko do odczytu.
- **Wyczyść** (karta **Cache tłumaczeń**) — usuwa automatyczne tłumaczenia (ręczne poprawki
  zostają).
- **Eksport…** / **Import…** — kopia zapasowa tłumaczeń (w tym poprawek) do pliku JSON.
- **Otwórz folder** (karta **Folder danych**) — otwiera `%LOCALAPPDATA%\GameTranslatorOverlay`
  (cache, ustawienia, logi).
- Eksport/import zachowuje znacznik formatu i jakości wpisu (pole `context`); starsze pliki
  bez tego pola nadal się importują.

**Gdy plik ustawień jest uszkodzony** (na przykład po ręcznej edycji) albo zajęty przez inny
program: program robi kopię `settings.json.corrupt-RRRRMMDD-GGMMSS.bak`, startuje w trybie
prywatnym i Cache-only — czyli nic nie wysyła i nic nie zapisuje — i pyta, co dalej. **Zacznij
od ustawień domyślnych** zapisze nowy plik; tryb prywatny i Cache-only zostają włączone, dopóki
sam ich nie wyłączysz. **Zostaw plik — poprawię go sam** niczego nie zapisuje do końca sesji.
Gdy złą wartość ma tylko pojedyncze pole, wraca ono do wartości domyślnej, a reszta ustawień
zostaje. Ustawień zapisanych przez nowszą wersję programu starsza wersja nie nadpisuje.

**Gdy baza tłumaczeń jest uszkodzona**, program odkłada ją pod nazwą
`cache.corrupt-RRRRMMDD-GGMMSS.db` i zakłada nową, pustą. Odłożony plik to zwykła baza SQLite —
zapamiętane tłumaczenia i ręczne poprawki da się z niej odzyskać. Bazy z nowszej wersji programu
starsza wersja nie zapisuje.

**Gdy baza tłumaczeń nie działa** (blokada przez inny program, pełny dysk,
plik tylko do odczytu): tłumaczenie działa dalej, a w grze raz na sesję live pojawia się
„⚠ Cache niedostępny — tłumaczenia nie są zapisywane”. Wyniki są wtedy pamiętane tylko
w pamięci programu (do 2000 tekstów, do zmiany dostawcy lub ustawień), więc ten sam tekst
nie idzie drugi raz do dostawcy w tej sesji — ale każdy nowy tekst kosztuje jedno zapytanie
i po restarcie nic z tego nie zostaje. Błąd zapisu samych liczników użycia trafia tylko do logu.
W Cache-only przy niedziałającej bazie nic nie jest wysyłane.

## Prywatność

- Wybrany dostawca otrzymuje tekst i zależnie od konfiguracji również kontekst, np. nazwę gry,
  pasujące terminy słownika i wcześniej przetłumaczone kwestie. Obrazy pozostają na komputerze.
  Serwer pod adresem `localhost` otrzymuje tekst lokalnie. Dalszy przepływ danych zależy od
  jego konfiguracji.
- **Tryb prywatny** utrzymuje tłumaczenia w pamięci, bez zapisu do bazy i odczytu wcześniejszych
  wpisów z dysku. Wybrany profil i zmiany w **Dopasuj do gry** obowiązują do wyłączenia trybu.
  Ostatnia gra nie jest zapisywana. Tworzenie, kopiowanie i zmiana nazw profili oraz zapis
  procesów, tytułów okien i opisu są zablokowane. Ustawienia techniczne nadal mogą się zapisywać.
  Termin dodany w panelu wyniku obowiązuje do końca sesji. Program nie tworzy wtedy glosariusza
  na koncie DeepL. **Tryb prywatny sam nie blokuje tłumaczeń sieciowych.**
- **Lista ostrzeżeń jakości** (Dane i słownik) jest tylko w pamięci programu i czyści się przy
  przełączeniu trybu prywatnego.
- **Własne profile gier** zapisane w folderze danych zawierają nazwę gry (domyślnie z tytułu okna),
  nazwę procesu i to, co ustawisz w edytorze (np. tytuły okien, opis).
- **Cache-only** ogranicza aplikację do lokalnych wyników. Wyłącza także przycisk testu dostawcy
  i wysyłkę z kreatora. Nie kontroluje osobnych poleceń konsolowych.
- **Korpus gry** pozostaje na dysku. Przy tłumaczeniu z obrazu do dostawcy może trafić pełne
  dopasowane zdanie, także jego jeszcze niewidoczna część. Przy tłumaczeniu z wyprzedzeniem
  do dostawcy może trafić cały wybrany zakres, w tym późniejsze sceny.
- Więcej szczegółów zawiera [polityka prywatności](PRIVACY.md).

## Skróty

| Skrót | Działanie |
|---|---|
| Ctrl+Shift+T | przetłumacz zaznaczony region |
| Ctrl+Shift+L | start / stop trybu live na aktywnej grze |
| Ctrl+Shift+H | ukryj / pokaż nakładkę |
| Esc lub Ctrl+Shift+T (podczas zaznaczania) | anuluj |

Skróty zmienisz w **O programie → Skróty klawiszowe**: kliknij pole skrótu i wciśnij nową
kombinację; **Esc** anuluje. Zmiana działa od razu i zapisuje się w `settings.json`
(`translateHotkey`, `toggleOverlayHotkey`, `liveToggleHotkey`). **Przywróć domyślne** wraca do
Ctrl+Shift+T, Ctrl+Shift+L i Ctrl+Shift+H — wszystkie naraz albo żaden, gdy któryś zajmuje inny
program.

- Litera i cyfra wymagają Ctrl, Alt albo Win (sam Shift nie wystarczy); klawisze F1–F24 mogą być same.
- Edytor odrzuca: ten sam skrót dla dwóch czynności, samo Esc, Alt+F4, Ctrl+C/V/X/Z/A, sam Shift
  z literą lub cyfrą (blokowałby wielkie litery, np. na czacie gry) oraz **Ctrl+Alt z literą lub
  cyfrą** — w Windows to AltGr, więc skrót zablokowałby polskie znaki (ą, ę, ł…).
- Skrót zajęty przez inny program system zwykle „połyka”: gdy po wciśnięciu w polu nic się nie
  zmienia, wybierz inną kombinację. Skrót, którego nie udało się zarejestrować przy starcie, edytor
  oznacza ostrzeżeniem.
- Esc anulujący zaznaczanie regionu jest stały.

## Rozwiązywanie problemów

| Problem | Rozwiązanie |
|---|---|
| „Brak pakietu językowego OCR” | doinstaluj język w ustawieniach Windows (patrz wyżej) |
| OCR nie widzi tekstu | zaznacz większy fragment; zwiększ rozmiar czcionki w grze; unikaj mocno ozdobnych fontów |
| Czarny podgląd okna | gra blokuje przechwytywanie okna — przełącz na borderless; tryb regionu (Ctrl+Shift+T) zwykle działa mimo to |
| „⚠ Pełny ekran utrudnia nakładkę” | okna gry nie da się przechwycić, a gra zajmuje cały monitor — przełącz ją w ustawieniach grafiki na okno bez ramki (borderless); jeśli już jest bez ramki, live działa na zrzucie ekranu ([Uwaga o prywatności](#uwaga-o-prywatności-w-trybie-live)) |
| Polski napis ma inny krój niż gra | wybierz **Krój czcionki → Jak w grze (krój z profilu)**; gra bez profilu (albo z profilem bez `overlay.fontFamily`) dostaje Segoe UI |
| **Rozmiar czcionki** nic nie zmienia | w trybie **Na oryginale (zakrywa)** rozmiar wynika z napisu gry; własny rozmiar działa **Pod oryginałem** i w **Napisach na dole** |
| Nad nazwą albo „OK” nie ma tłumaczenia | w trybie zakrywania tłumaczenie identyczne z oryginałem nie jest rysowane — celowo, widać grę |
| Wypełnione litery odstają od ruchomego tła | łatka jest liczona z odczytu OCR, więc między odczytami nie nadąża za tłem; zatrzymaj na chwilę kamerę albo wybierz **Pod oryginałem** |
| Kwestia dialogu zostaje po angielsku, dopóki gra ją pisze | celowe w trybie zakrywania z korpusem: tłumaczenie pojawia się po zakończeniu pisania (najdłużej po 8 s); tłumaczenie całej kwestii jeszcze w trakcie pisania dają **Pod oryginałem** i **Napisy na dole** |
| Pasek stanu nie pokazuje „korpus: … tekstów” | przy automatycznym wykryciu profilu pasek pokazuje „Wykryto grę …”, a liczbę tekstów korpusu znajdziesz w logu; poza tym sprawdź, czy wybrano profil gry i czy w folderze danych jest `corpus\<profil>.corpus.jsonl` (powód błędu wczytania jest w logu) |
| Krótki prawdziwy napis nie jest tłumaczony przy aktywnym korpusie | filtr śmieci OCR uznał go za śmieć (jego słów nie ma w plikach gry); dodaj go w **Słownik…** (sekcja **Dane i słownik**) z własnym tłumaczeniem albo przetłumacz go ręcznie (**Ctrl+Shift+T**) |
| CorpusTool: „Gra jest uruchomiona (proces: …)” | zamknij grę i jej launcher z folderu gry, potem uruchom polecenie ponownie |
| CorpusTool: „Gra ma zabezpieczenie anti-cheat …” albo inna odmowa (kod 3) | celowe zabezpieczenie ADR-014 bez opcji obejścia; tę grę tłumacz z obrazu |
| CorpusTool: „Brak korpusu … Najpierw uruchom: extract …” | najpierw `extract` dla tego profilu (z tym samym `--data-dir`, jeśli go podajesz) |
| CorpusTool: „Tryb prywatny jest włączony …” | wyłącz tryb prywatny w aplikacji albo uruchom tylko `--dry-run` |
| CorpusTool: „Dostawca llm niedostępny: …” albo „Dostawca deepl niedostępny: …” | dla `llm` ustaw `GTO_LLM_ENDPOINT` i `GTO_LLM_MODEL` (i `GTO_LLM_KEY` dla usługi w chmurze), dla `deepl` — `GTO_DEEPL_KEY`, w tym samym oknie PowerShella |
| „DeepL odrzucił klucz” | sprawdź klucz (darmowy kończy się na `:fx`) i czy plan API jest aktywny |
| „Azure Translator odrzucił klucz” | sprawdź klucz i **region** zasobu; dla zasobu globalnego zostaw region pusty |
| „Cloud Translation API nie jest włączone” | włącz Cloud Translation API w projekcie Google, do którego należy klucz |
| „Serwer LLM na tym komputerze nie odpowiada” | uruchom Ollamę albo serwer w LM Studio; sprawdź port w adresie |
| „Wybrany model nie istnieje” | popraw nazwę modelu; w Ollamie pobierz go: `ollama pull <model>` |
| „Model językowy odmówił przetłumaczenia” | filtr treści dostawcy; spróbuj innego modelu albo dostawcy dla tego fragmentu |
| Nakładka niewidoczna na nagraniu OBS | to celowe — nakładka jest wykluczona z przechwytywania ekranu |
| Widać `[PL]` i nadal angielski tekst | wybrano Mock; do prawdziwego tłumaczenia wybierz innego dostawcę i skonfiguruj go |
| Live jest opóźniony lub znika przy ruchu | zatrzymaj na chwilę kamerę; sprawdź osobno czas nowego wyniku i znikania starego; porównaj z ręcznym regionem |
| W Cache-only nie pojawia się nowy opis | tego tekstu może nie być w lokalnych wynikach; tryb celowo nie pyta dostawcy |
| Ctrl+Shift+L nie reaguje | sprawdź pasek statusu — skrót mógł być zajęty przez inny program; zmień go w **O programie → Skróty klawiszowe** |
| „Przełącz się do gry i wciśnij skrót ponownie.” | kliknij w okno gry i wciśnij skrót; gry UWP/Game Pass wybierz raz na liście |
| „⚠ Cache niedostępny — tłumaczenia nie są zapisywane” | zamknij program blokujący plik bazy w folderze danych, zwolnij miejsce na dysku; tłumaczenie działa dalej bez zapisu |
| Inny problem | zajrzyj do logów: folder danych → `logs\` (logi nie zawierają treści z ekranu) |

### Najczęstsze pytania

**Czy korpus zmienia grę albo jej pliki?** Nie. `CorpusTool` otwiera pliki gry tylko do
odczytu, przy wyłączonej grze, i zapisuje wynik w folderze danych aplikacji (nigdy w folderze
gry). Nakładka czyta tylko ten wynik, nigdy plików gry.

**Czy zrobię korpus dla innej gry?** Tylko wtedy, gdy jej profil ma receptę `corpus`, gra
przechodzi zabezpieczenia (offline, bez anti-cheatu, bez podpisanych i zaszyfrowanych plików),
a jej teksty są w rodzinie formatów Unity TextAsset. Dziś receptę ma tylko Escape Academy.
Pozostałe gry działają jak dotąd — z obrazu.

**Czy mogę udostępnić korpus albo przetłumaczoną bazę?** Nie rób tego: teksty gier są chronione
prawem autorskim, więc korpus i jego tłumaczenia mają zostać na Twoim komputerze.

**Czy tryb „Na oryginale (zakrywa)” działa w każdej grze?** Działa na obrazie każdej gry
w trybie live, ale wygląd strojono na klatkach Escape Academy. Przy kroju „Jak w grze” gra
bez kroju w profilu dostaje Segoe UI; inne ograniczenia opisuje
[sekcja o trybie zakrywania](#tryb-na-oryginale-zakrywa--napis-jak-w-grze).

**Czy potrzebuję korpusu, żeby używać trybu zakrywania?** Nie. Korpus dodaje tylko gotowe
tłumaczenia, dopasowanie odczytów z błędami OCR, odrzucanie śmieci OCR i czekanie na koniec
kwestii pisanej literami.

## Uwaga o prywatności w trybie live

Włącz **Pulpit → Live tylko z okna gry**, jeśli chcesz wykluczyć odczyt prostokąta pulpitu,
również przy sprawdzaniu źródła obrazu. Jeżeli Windows nie udostępni klatki z okna, live
może wtedy czekać bez wyświetlania tłumaczeń. Opcja nie obejmuje ręcznego zaznaczenia regionu.

Domyślnie live może korzystać ze zrzutu ekranu w granicach okna gry, gdy PrintWindow
nie działa i nie ma aktualnego obrazu z Windows Graphics Capture. Może wtedy rozpoznać
i przetłumaczyć tekst z powiadomienia lub okna widocznego nad grą. Wyłączenie samego Windows
Graphics Capture przez `"liveGraphicsCapture": false` nie blokuje zrzutów. Więcej o źródłach
obrazu i przesyłaniu tekstu znajdziesz w [PRIVACY.md](PRIVACY.md#co-program-przechwytuje).

## Uwaga o grach online

Program niczego nie wstrzykuje do gry i nie automatyzuje rozgrywki — działa wyłącznie
na obrazie ekranu. Mimo to regulaminy niektórych gier różnie traktują nakładki.
**Sprawdź zasady swojej gry przed użyciem.** Narzędzie korpusu (`CorpusTool`) odmawia pracy
dla gier oznaczonych w profilu jako online, gier z listy wykluczeń (Path of Exile 1 i 2) i gier
z wykrytym anti-cheatem EasyAntiCheat albo BattlEye. Projekt nie jest powiązany z twórcami
żadnej z gier.

## Jak zgłosić problem jakości

Podaj nazwę gry, rozdzielczość, skalowanie Windows, tryb okna gry (okno, okno bez ramki,
pełny ekran), wybrany profil, sposób wyświetlania (**Wyświetlanie w trybie live**, **Położenie dymków**,
**Krój czcionki**) i liczbę tekstów korpusu (z paska stanu „korpus: … tekstów” albo z logu),
jeśli go używasz. Opisz konkretną sytuację: pojawienie się dialogu, otwarcie opisu, zamknięcie
panelu lub obrót kamery.
Rozdziel objawy: spóźnienie, pozostawanie starego napisu, znikanie aktualnego tekstu,
przesunięcie względem oryginału i wygląd napisu (krój, wielkość, prześwitujące litery gry).
Nie dołączaj klucza API, całego folderu danych aplikacji ani pliku korpusu.
