# CorpusTool — lokalny korpus tekstów gry (ADR-014)

W **wersji przedpremierowej 0.11.0** program `CorpusTool` jest w paczce Windows obok
nakładki, w podfolderze `CorpusTool`. Polecenie `extract` czyta wybraną grę offline
przy zamkniętym procesie gry i zapisuje lokalną listę tekstów JSONL. Polecenie `translate`
może zlecić płatne tłumaczenie. W trakcie gry nakładka korzysta z przygotowanej listy
i lokalnej pamięci tłumaczeń, a położenie tekstu rozpoznaje z obrazu przez OCR.

Zasady wynikają z [ADR-014](../../docs/TECHNOLOGY_DECISIONS.md) i są zaszyte w kodzie z testami
(`tests/GameTranslatorOverlay.CorpusTool.Tests`).

## Przygotowanie z okna aplikacji

Wybierz aktywny profil obsługiwanej gry offline i otwórz
[Przygotuj grę](../../docs/USER_GUIDE.md#przygotuj-grę-w-aplikacji). Aktualnie taką
receptę ma Escape Academy. Własna kopia profilu korzysta z recepty oryginału.
Automatyczny wybór profilu nie uruchamia czytnika plików.

- Po wyborze lokalnego folderu kreator uruchamia wyłącznie `extract`. Przycisk
  **Użyj zapisanej listy** omija ten etap. Kreator i polecenie konsolowe współdzielą
  planowanie i obsługę bazy z `GameTranslatorOverlay.Infrastructure.Corpus`.
- **Przelicz** przygotowuje plan bez sieci. Wybierz kategorię i ewentualny limit tekstów.
  Wysyłka do DeepL lub serwera zgodnego z OpenAI wymaga osobnego zaznaczenia zgody
  oraz kliknięcia **Przetłumacz i zapisz**. Aplikacja używa własnej konfiguracji dostawcy
  i nie tworzy glosariusza na koncie DeepL podczas przygotowania.
- W kreatorze działa limit znaków sesji dla tłumaczeń zdalnych. Cache-only pozwala
  utworzyć listę i obliczyć plan lokalnie, a tryb prywatny blokuje cały kreator.
  Po zamknięciu kreatora aplikacja odświeża korpus.

## Uruchomienie

W folderze rozpakowanej paczki Windows wykonaj w PowerShellu poniższe polecenie.

```powershell
.\CorpusTool\GameTranslatorOverlay.CorpusTool.exe extract `
  --profile escape-academy `
  --game-dir "C:\Program Files (x86)\Steam\steamapps\common\Escape Academy"
```

Dla wersji ze źródeł użyj .NET 10 SDK w katalogu repozytorium.

```powershell
dotnet run --project tools/GameTranslatorOverlay.CorpusTool -c Release -- extract `
  --profile escape-academy `
  --game-dir "C:\Program Files (x86)\Steam\steamapps\common\Escape Academy"
```

| Opcja | Znaczenie |
|---|---|
| `--profile ID` | Profil gry z receptą korpusu (`profiles/<id>/profile.json`, sekcja `corpus`). |
| `--profile-file PLIK` | Profil z pliku zamiast z katalogu profili. |
| `--profiles-dir KATALOG` | Dodatkowy katalog profili (przeszukiwany przed `<data-dir>\profiles` i profilami obok narzędzia). |
| `--game-dir FOLDER` | Folder instalacji gry; czytany wyłącznie do odczytu. |
| `--out PLIK` | Plik korpusu; domyślnie `<data-dir>\corpus\<id>.corpus.jsonl` — tylko tam szuka go aplikacja. |
| `--data-dir KATALOG` | Dane lokalne; domyślnie `%LOCALAPPDATA%\GameTranslatorOverlay`. |
| `--stats PLIK` | Statystyki ekstrakcji (same liczby, bez tekstów gry) jako JSON. |

Kod wyjścia: 0 — korpus zapisany, 1 — nieczytelny plik lub nieobsługiwany format, 2 — złe
opcje, 3 — odmowa (zabezpieczenia ADR-014, brak profilu albo recepty).

## Zabezpieczenia (twarde, bez opcji obejścia)

- **Gra wyłączona.** Odmowa, gdy działa proces z `processNames` profilu albo dowolny plik
  `*.exe` z `--game-dir` lub z katalogu głównego gry. Procesy są sprawdzane, zanim narzędzie
  przeczyta cokolwiek w folderze gry (także nagłówki `.pak`/`.utoc`).
- **Katalog główny gry.** Folder `<…>\steamapps\common\<gra>` (albo `Epic Games\<gra>`,
  `GOG Galaxy\Games\<gra>`), a poza bibliotekami — najwyższy folder nad `--game-dir` z plikiem
  gry z `processNames` profilu. Gdy `--game-dir` wskazuje podfolder, zabezpieczenia niżej
  sprawdzają cały katalog główny.
- **Bez anti-cheatu i gier online.** Odmowa, gdy w folderze gry (także w katalogu głównym nad
  `--game-dir`) są foldery EasyAntiCheat / BattlEye albo pliki ich usług, gdy profil ma
  `"online": true` albo jest na liście wykluczeń (`path-of-exile`, `path-of-exile-2`), gdy
  ścieżka gry prowadzi do „Path of Exile” / „Grinding Gear Games” albo w folderze są
  `Content.ggpk`, `Bundles2`, `PathOfExile*.exe`.
- **Bez podpisanych i zaszyfrowanych kontenerów.** Odmowa przy plikach `.sig`, pakach Unreal
  z zaszyfrowanym indeksem, kontenerach IoStore (`.utoc`) z flagą Encrypted/Signed oraz
  kontenerach UnityFS z nieznanymi flagami albo znacznikiem szyfrowania UnityCN. Narzędzie nie
  ma kodu deszyfrującego.
- **Tylko odczyt.** Pliki gry są otwierane z `FileAccess.Read` i `FileShare.ReadWrite |
  FileShare.Delete` (nie blokują aktualizacji Steam). Wynik i statystyki nie mogą leżeć
  w folderze gry ani w jej katalogu głównym, pod `steamapps\common` (ani w bibliotekach
  Epic/GOG) ani w folderze z plikiem gry z profilu; korpus nie może też trafić do repozytorium
  (poza `eval/private/`).
- **Bez sieci.** Narzędzie niczego nie pobiera; test sprawdza, że jego biblioteka nie odwołuje
  się do bibliotek sieciowych .NET, a kod `extract` (czytniki, parsery, straże) — także do
  dostawców tłumaczeń. Dekompresja LZ4 jest własna (format bloku LZ4). Jedyny możliwy ruch
  sieciowy to jawne `translate --provider deepl|llm` (ADR-014 pkt 5), przez dostawców
  z `GameTranslatorOverlay.Infrastructure`.

## Recepta w profilu

Specyfika gry to dane w profilu; czytnik jest wspólny dla rodziny formatów. Obsługiwana
rodzina: `unity-textasset` — kontener UnityFS (bloki LZ4, LZ4HC albo bez kompresji; LZMA
nieobsługiwane) albo luźny plik serializowany Unity (wersje 14–23), z którego czytane są
obiekty TextAsset (nazwa i bajty).

```json
"corpus": {
  "format": "unity-textasset",
  "container": "Escape Academy_Data/data.unity3d",
  "file": "resources.assets",
  "sources": [
    { "id": "gameplay-strings", "parser": "csv", "kind": "ui", "include": ["GameplayStrings*"],
      "keyColumn": "Key", "textColumn": "Value-En", "contextColumns": ["Area", "Context", "Loc Context"] },
    { "id": "yarn-dialog", "parser": "csv", "kind": "dialog", "include": ["* (en-US)"],
      "keyColumn": "id", "textColumn": "text", "nodeColumns": ["file", "node"], "orderColumn": "lineNumber",
      "speakerPattern": "^(?<speaker>[^:\\r\\n]{0,40}):\\s*" },
    { "id": "subtitles", "parser": "srt", "kind": "subtitle", "include": ["*"], "exclude": ["*_fr", "*_de", "*_es"],
      "speakerPattern": "^\\[(?<speaker>[^\\]\\r\\n]{1,40})\\]\\s*", "inheritSpeaker": true }
  ]
}
```

- `include` / `exclude` — wzorce nazw TextAssetów (`*`, `?`, bez wielkości liter).
- `parser: csv` — tabela z nagłówkiem; kolumny po nazwie. Wiersze bez tekstu albo bez liter
  i cyfr są pomijane. Tekst, który nie jest czystym UTF-8, czytany jest odpornie (błędne bajty
  jak Windows-1252).
- `parser: srt` — napisy z czasem; `durationMs` to czas wyświetlania napisu.
- `speakerPattern` — wyrażenie z grupą `speaker`, zdejmowane z początku tekstu;
  `inheritSpeaker` przenosi mówcę na kolejne napisy tego samego pliku.
- `stripRichText` (domyślnie `true`) — usuwa znaczniki Unity rich text (`<i>`, `<color=…>`…).

## Wynik

Jeden wpis JSON w wierszu:

```json
{"key":"…","en":"…","context":"…","kind":"ui|dialog|subtitle","speaker":"…","node":"…","order":3,"durationMs":1250,"source":"<nazwa TextAssetu>"}
```

Puste pola opcjonalne są pomijane. Narzędzie zapisuje wynik atomowo przez podmianę pliku.
Przy braku tekstów odmawia zapisu z kodem 3 i zachowuje wcześniejszy korpus. Polecenie
`extract` uruchomione ręcznie może zapisać dane niezależnie od trybu prywatnego aplikacji.
Zachowaj teksty gry lokalnie.

**W aplikacji.** Gdy aktywny profil gry ma plik `<folder danych>\corpus\<id>.corpus.jsonl`,
aplikacja wczytuje go przy zmianie ustawień albo profilu (tylko ten plik — nigdy plików gry)
i przyciąga odczyty OCR do znanych tekstów: tłumaczenie szuka w cache tekstu z korpusu, a nie
odczytu z błędami. Krótkie etykiety są dopasowywane także z typowymi pomyłkami OCR, początek
linii dialogu albo napisów dostaje tłumaczenie całej kwestii, a krótki odczyt niepodobny do
tekstów gry (śmieci z ikon i tekstur) nie idzie do dostawcy. Po ponownym `extract` albo
`translate` uruchom aplikację ponownie. Literalne `\n` w tekstach korpusu są traktowane jak nowy
wiersz (także w kluczu cache `translate`). Szczegóły:
[USER_GUIDE.md → Spolszczenie z wyprzedzeniem](../../docs/USER_GUIDE.md).

## Tłumaczenie z wyprzedzeniem (`translate`)

**Wersja konsolowa** korzysta z kluczy w zmiennych środowiskowych i odrębnych parametrów.
Nie przejmuje Cache-only ani limitu znaków sesji z aplikacji. Uruchomienie bez `--dry-run`
może od razu wysłać teksty do wskazanego dostawcy. Najpierw sprawdź wycenę i ustaw
`--limit N`, aby ograniczyć liczbę tekstów. Wysyłka obejmuje również kontekst opisany niżej.

Wyniki trafiają do `cache.db` z identyfikatorem gry. Zwykły klucz to znormalizowany tekst
angielski bez znaczników rich text. Gdy ta sama kwestia występuje u różnych mówców,
`Core.Corpus.CorpusTranslationKey` rozdziela wpisy za pomocą skrótu nazwy mówcy. Kolizje
są liczone przed filtrowaniem rodzajów tekstu. Warianty różnych mówców trafiają do oddzielnych
partii. Skrót służy wyłącznie do odczytu i zapisu lokalnego. W opisie sceny może wystąpić
jawne imię. Nakładka korzysta z wariantu przy widocznym prefiksie, np. „Anna:” albo „[Anna]”.
W przeciwnym razie szuka zwykłego przekładu.

```powershell
# Najpierw lokalna wycena pierwszych 20 tekstów
$env:GTO_LLM_ENDPOINT = "https://api.deepseek.com/v1"
$env:GTO_LLM_MODEL = "deepseek-flash"
dotnet run --project tools/GameTranslatorOverlay.CorpusTool -c Release -- translate `
  --profile escape-academy --provider llm --dry-run --limit 20
```

Dopiero po sprawdzeniu planu ustaw klucz w zmiennej środowiskowej `GTO_LLM_KEY` i wykonaj
poniższe polecenie, jeśli akceptujesz koszt wysyłki do wybranego dostawcy. Ponowny przebieg
dla tego samego limitu może objąć kolejne 20 tekstów.

```powershell
dotnet run --project tools/GameTranslatorOverlay.CorpusTool -c Release -- translate `
  --profile escape-academy --provider llm --llm-thinking disabled --limit 20
```

Przykład lokalny z atrapą tłumaczenia na kopii bazy

```powershell
dotnet run --project tools/GameTranslatorOverlay.CorpusTool -c Release -- translate `
  --profile escape-academy --provider mock --cache D:\kopia\cache.db
```

| Opcja | Znaczenie |
|---|---|
| `--provider ID` | `deepl` (partie do 50 tekstów), `llm` (serwer zgodny z OpenAI, partie do 25), `mock` (bez sieci, atrapa „[PL] …”). |
| `--profile ID` / `--profile-file PLIK` / `--profiles-dir KATALOG` | Profil gry jak w `extract` (id, nazwa gry dla modelu, słownik profilu). |
| `--corpus PLIK` | Korpus JSONL; domyślnie `<data-dir>\corpus\<id>.corpus.jsonl`. |
| `--data-dir KATALOG` | Dane aplikacji: `cache.db`, `settings.json`, prywatny słownik; domyślnie `%LOCALAPPDATA%\GameTranslatorOverlay`. |
| `--cache BAZA` | Inny plik bazy (np. kopia). Bez `--data-dir` ustawienia i słownik są czytane z folderu bazy. |
| `--dry-run` | Liczba tekstów, znaków, partii i szacunek kosztu; bez wysyłania i bez zapisu (baza tylko do odczytu). |
| `--limit N` | Najwyżej N tekstów, w kolejności: dialogi, napisy, UI (tani przebieg pilotażowy). |
| `--kinds LISTA` | Tylko wybrane rodzaje: `ui`, `dialog`, `subtitle`. |
| `--batch N` / `--parallel N` | Mniejsze partie (nie większe niż limit dostawcy); liczba partii naraz (domyślnie 3, lokalny serwer LLM 1, Mock 4; najwyżej 16). |
| `--player-gender P` | `male`, `female`, `unknown`; domyślnie `playerGender` z `settings.json`. |
| `--force` | Tłumacz ponownie automatyczne wpisy profilu (nigdy korekt, zatwierdzonych i słownika). |
| `--skip-cached` | Pomiń teksty, które mają już aktualny automatyczny wpis (także globalny bez profilu). |
| `--no-deepl-glossary` | DeepL bez glosariusza na koncie DeepL. |
| `--llm-thinking`, `--llm-effort`, `--llm-max-tokens`, `--llm-json`, `--llm-no-preset` | Opcje serwera LLM jak w ProviderEval (ADR-013, dopisek 2026-10-06). Bez nich adres DeepSeek dostaje `thinking: disabled`, Ollama `reasoning_effort: none`. |
| `--price-in`, `--price-out` / `--price-chars` | Stawki (USD za 1 mln tokenów / znaków) do szacunku. |
| `--stats PLIK` | Statystyki (same liczby, bez tekstów gry) jako JSON. |

**Partie i kontekst.** Teksty są scalane po kluczu (ta sama treść tłumaczona raz). Dialogi idą
węzłami (`source` + `node`) w kolejności `order`; dłuższy węzeł jest dzielony na kolejne partie,
a każda następna dostaje poprzednie linie węzła z tłumaczeniami (jak pamięć dialogu w aplikacji,
do 6 linii / 1500 znaków). Napisy są sortowane po nazwie pliku, UI dzielone w obrębie tabeli.
Każda partia ma opis sceny (`TranslationContext.Scene`), a każdy tekst notatkę
(`TextNotes`: mówca, plik napisu, klucz i kolumna kontekstu bez flag lokalizacji zaczynających się od `%`).
Model językowy dostaje je w prompcie, DeepL — scenę w parametrze `context`. Nazwa gry pochodzi
z profilu, terminy słownika z partii jak w pipeline.

**Kontrola jakości.** Po przywróceniu układu wierszy sprawdzane są liczby, klawisze,
znaczniki i treść. Pusty wynik, zgubione znaczniki (np. `{0}`, `{Imię}`, `[X]`, `%s`, `%d`)
i istotne zmiany wykryte przez `TranslationQualityGate.RequiresOriginal`, np. zmiana znaku
przy procencie, wykluczają zapis wadliwego wyniku. Dla pozostałych podejrzanych wyników
stosowane są oznaczenia `qa=…` i `qa-final`. Model językowy może dostać jedną dodatkową
próbę poprawy. Nieczytelna odpowiedź, zła liczba tłumaczeń, odmowa filtra lub zbyt długi
tekst mogą spowodować podział partii na połowy do trzech poziomów. Ponowienia i podział
mogą zwiększyć rachunek. Błąd klucza, brak środków, zły model lub trzy kolejne nieudane
partie przerywają przebieg. Sprawdź liczbę zapisanych tekstów nawet przy kodzie wyjścia 0.

**Co trafia do bazy.** `game_profile` = id profilu, `provider` = prawdziwa nazwa dostawcy
(`DeepL`, `LLM`, `Mock`), `context` = `reflow-1[;qa=…][;qa-final][;pg=f|m];src=corpus`
(`pg` tylko u dostawcy świadomego płci, czyli LLM), `source_text` = tekst bez znaczników rich
text. Zapis jest partiami w transakcji i nie nadpisuje wpisów ręcznych ani zatwierdzonych.

**Co jest pomijane.** Teksty równe terminowi słownika (globalny, profilu i prywatny słownik
użytkownika), teksty z ręczną korektą lub wpisem zatwierdzonym (także globalnym) oraz teksty,
które mają już aktualny wpis w profilu — ponowne uruchomienie dokańcza przerwany przebieg.
Nieaktualny wpis profilu (stary format, `qa=…` bez `qa-final`, inna płeć gracza przy LLM,
atrapa Mock przy prawdziwym dostawcy) jest tłumaczony ponownie. Wpis globalny (bez profilu,
np. z trybu live) zostaje, a nowy wpis profilu go przesłania przy aktywnym profilu; `--skip-cached`
pomija takie teksty.

**Zabezpieczenia.** Konsolowe `translate` pobiera klucze wyłącznie ze zmiennych środowiskowych
`GTO_DEEPL_KEY` albo `GTO_LLM_KEY`. Klucza LLM używa tylko pod adresem z `GTO_LLM_ENDPOINT`.
Nieczytelne ustawienia skutkują odmową przed wysłaniem tekstu. Tryb prywatny w
`settings.json` blokuje tłumaczenie. Próbna wycena `--dry-run` przy czytelnym pliku i włączonym
trybie prywatnym tylko ostrzega. Jawne `--stats` może zapisać raport również po wycenie.

Baza i statystyki nie mogą leżeć w repozytorium (poza `eval/private/`), pod
`steamapps\common`, w bibliotekach Epic/GOG ani w folderze z plikiem gry z `processNames`
profilu. Mock wymaga jawnego wskazania bazy albo folderu danych. Użyj kopii, bo atrapy mogą
przesłonić automatyczne wpisy globalne. W konsoli i raporcie mogą pojawić się dane techniczne,
np. ścieżki, identyfikator profilu i nazwa modelu. Po przerwaniu przez Ctrl+C zapisane
partie pozostają w bazie.

**Szacunek kosztu.** Wbudowane stawki DeepL i `deepseek-flash` pochodzą z 5 października
2026 r. W konsoli kalkulacja dla `api.deepseek.com` zakłada stawkę Flash, także jeśli
ustawiono inny model. Podaj własne stawki przez `--price-in` i `--price-out` dla LLM lub
`--price-chars` dla DeepL. Szacunek LLM zakłada ok. 3,5 znaku na token wejściowy, 3 na
wyjściowy i tłumaczenie 1,15 razy dłuższe. Nie uwzględnia wszystkich ponowień, tokenów
rozumowania ani rabatów. Dla serwera lokalnego domyślnie przyjmuje 0 USD. Sprawdź konfigurację
serwera i cennik konta. Wartość podawana przez narzędzie nie jest limitem wydatków.

Kod wyjścia: 0 — gotowe (albo nic do zrobienia), 1 — błąd (brak korpusu, brak klucza, błąd
klucza/limitu dostawcy, 3 kolejne nieudane partie), 2 — złe opcje, 3 — odmowa, 4 — część partii
nieudana (ponowne uruchomienie je dokończy), 130 — przerwano.

Uwaga dla uruchomień z sesji, w których `%LOCALAPPDATA%` jest wirtualizowany (pakiet MSIX):
podawaj `--data-dir` albo `--cache` jawnie. Działająca aplikacja pamięta w RAM trafienia, które
już odczytała — po tłumaczeniu do jej bazy uruchom ją ponownie, żeby nowe wpisy profilu
przesłoniły wcześniej odczytane wpisy globalne. Wpisy działają tylko przy aktywnym profilu gry
(wybranym albo wykrytym automatycznie).
