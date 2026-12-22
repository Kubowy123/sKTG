# sKTG — SimpleKeyboardToGamepad

Zamień klawiaturę i mysz w prawdziwy kontroler Xbox 360. sKTG tworzy wirtualny pad z pomocą
sterownika ViGEmBus, więc każda gra widzi zwykły kontroler — bez wsparcia w grze, bez modów,
bez wstrzykiwania kodu.

[English version →](README.md)

![sKTG — widok pada](docs/screenshots/pad.png)

## Dlaczego sKTG?

- **Prosty z założenia.** Klikasz przycisk na rysunku pada i naciskasz klawisz. To cały proces.
- **Lekki.** Interfejs odświeża się tylko wtedy, gdy coś się zmienia, pętla emulacji śpi przy
  wyłączonym padzie, a profile zapisują się raz, po krótkim opóźnieniu.
- **Do codziennego grania.** Wiele wejść na jeden przycisk, tryb „przytrzymaj” lub „przełącz”,
  martwe strefy dla każdej osi, sterowanie gałką myszą, profile zapisujące się same i skrót globalny,
  który natychmiast wyłącza pada.

## Funkcje

- **Przypisywanie na rysunku** — kliknij dowolny przycisk, bumper, trigger, gałkę albo kierunek
  D-pada i przypisz klawisz, przycisk myszy lub rolkę. Klik L3/R3 jest częścią gałki: otwórz panel
  gałki, aby go przypisać i wybrać tryb przytrzymania lub przełącznika. Jedno wejście może sterować
  kilkoma elementami (sKTG pokazuje ostrzeżenie zamiast blokować).
- **Ruch myszy na gałkach** — przypisz całą gałkę, ruszając myszą przez chwilę, albo ruch myszy dla
  konkretnego kierunku (↑ ↓ ← →) na obu gałkach.
- **Przytrzymaj lub przełącz** — każdy przycisk może działać jak klawisz trzymany albo jak przełącznik.
- **Dwie martwe strefy na oś** — strefa przy środku, która pomija drobne wychylenia, oraz strefa przy
  końcu, która odcina końcówkę zakresu — dla gałek **i** triggerów, plus czułość i płynność.
- **Podgląd na żywo** — rysunek pada podświetla się razem z wejściami, więc widzisz to, co widzi gra.
- **Profile** — twórz, zmieniaj nazwy, duplikuj, przywracaj i usuwaj. Każda zmiana zapisuje się
  automatycznie, a profile przełączasz z paska bocznego w dowolnym momencie.
- **Włączanie bez zamykania** — przełącznik w nagłówku i konfigurowalny skrót globalny
  (domyślnie `Ctrl + Alt + G`) natychmiast wyłączają wirtualny pad.
- **Angielski, polski, System** — język zmienisz pigułkami 🌍/EN/PL w nagłówku lub w Ustawieniach,
  wybierając „System”, aby podążać za językiem Windows.
- **Blokada wejścia** — przekazuje klawiaturę i mysz do wirtualnego pada, nawet gdy aktywna jest
  inna aplikacja, a okno sKTG pozostaje sprawne i `Alt + Tab` działa. 3-sekundowe bezpieczne
  odliczanie ostrzega o skrócie awaryjnym (domyślnie `Ctrl + Alt + Q`, do zmiany w Ustawieniach).
  W Ustawieniach możesz dodać klawisze i przyciski myszy (oraz kierunki kółka) do **wyjątków
  blokady wejścia**, aby działały normalnie zamiast być przechwytywane.
- **Spokój z okienkami Windows** — opcjonalnie blokuje okno „Pobierz aplikację, aby otworzyć ten
  link” (`ms-gamingoverlay`) po naciśnięciu przycisku Guide.
- **Powiadomienia o aktualizacjach** - sKTG zawsze sprawdza na GitHubie nowsze wydanie przy starcie
  i pokazuje w rogu okno z przyciskiem **Aktualizuj**; instalator jest pobierany, weryfikowany sumą z
  `SHA256SUMS` i uruchamiany automatycznie. Automatyczne sprawdzanie w tle jest domyślnie wyłączone
  i można je włączyć w Ustawieniach.
- **Czysta deinstalacja** — instalator usuwa podmianę protokołu, wpis autostartu i aplikację.

## Zrzuty ekranu

| Panel przypisywania | Profile | Ustawienia | Blokada wejścia |
| --- | --- | --- | --- |
| ![Przypisywanie](docs/screenshots/tuning.png) | ![Profile](docs/screenshots/profiles.png) | ![Ustawienia](docs/screenshots/settings.png) | ![Blokada wejścia](docs/screenshots/input-lock.png) |

## Pobieranie i instalacja

1. Pobierz **`sKTG-Setup-26.4.0.exe`** z [najnowszego wydania](https://github.com/Kubowy123/sKTG/releases/latest).
2. Uruchom go. Instalator jest samowystarczalny: zawiera środowisko .NET i oficjalny sterownik
   ViGEmBus 1.22.0, więc niczego nie trzeba dociągać.
3. Windows może pokazać ostrzeżenie SmartScreen, bo plik nie jest podpisany — wybierz
   *Więcej informacji → Uruchom mimo to*.

Instalacja sterownika wymaga uprawnień administratora; instalator poprosi o nie raz.
Jeśli ViGEmBus jest już zainstalowany, dołączony instalator zostanie pominięty.

**Wymagania:** Windows 10 lub Windows 11, 64-bit. Bez konta, bez telemetrii, bez usług w tle.

## Szybki start

1. Uruchom sKTG. Przy pierwszym starcie powstaje profil startowy (WASD + mysz na gałce, triggery na
   przyciskach myszy).
2. Kliknij element na rysunku pada — np. **A** — potem **Dodaj wejście** i naciśnij wybrany klawisz.
   **Esc** anuluje.
3. Powtórz dla gałek. Dla całej gałki użyj **Przypisz ruch myszy** i poruszaj myszą, aż wypełni się
   wskaźnik.
4. Włącz pad przełącznikiem w nagłówku (albo naciśnij `Ctrl + Alt + G` w dowolnej aplikacji).
5. Włącz grę — zobaczy standardowy kontroler Xbox 360.

## Jak działają gałki

- **Wejścia kierunkowe** — klawisze, przyciski myszy, rolka lub impuls ruchu myszy dla danego
  kierunku. Kierunki są łączone w wektor, a potem kształtowane ustawieniami osi.
- **Klik gałki (L3/R3)** — każda gałka jest też przyciskiem. Przypisz jego wejścia oraz tryb
  przytrzymania lub przełącznika w sekcji **Klik gałki** w panelu gałki; gałka podświetla się w trakcie
  kliknięcia.
- **Ruch myszy** — cała gałka podąża za myszą. Prędkość odpowiada wychyleniu
  (1000 px/s ≈ pełne wychylenie przy czułości 100 %).
- **Martwa strefa (środek)** — wychylenie poniżej tej wartości jest pomijane, więc gałka stoi, gdy
  ręka spoczywa blisko środka.
- **Martwa strefa (koniec)** — końcówka zakresu jest ściskana: przy 30 % gałka osiąga tylko 70 %
  maksimum, co pomaga w grach, które źle znoszą skrajne wartości.
- **Czułość i płynność** — skalują odpowiedź i dodają bezwładność; płynność powyżej 0 % sprawia, że
  gałka płynie zamiast skakać.

Te same dwie martwe strefy działają dla analogowych triggerów, razem z czułością i płynnością.

## Wskazówki

- **Przypisanie nie wychodzi?** Karta przechwytywania mówi, czego oczekuje (klawisz, przycisk myszy,
  rolka lub ruch myszy), i czeka do **Gotowe** lub **Esc**.
- **Prawy Alt** jest rozpoznawany jako prawy Alt, nawet gdy Windows zamienia go w AltGr.
- **Kilka elementów, jeden klawisz** — to dozwolone. sKTG pokazuje ostrzeżenie z listą pozostałych
  elementów używających tego samego wejścia.
- **Gdzie są dane?** `%APPDATA%\sKTG` (profile, ustawienia, log błędów). W Ustawieniach jest przycisk
  otwierający ten folder.
- **Blokada wejścia nie puszcza?** Naciśnij skrót awaryjny (domyślnie `Ctrl + Alt + Q`), wróć do
  sKTG przez `Alt + Tab` i kliknij przycisk na banerze albo wyłącz pad.
- **Okno Xbox Game Bar** — przełącznik w Ustawieniach steruje podmianą `ms-gamingoverlay`. Zmienia
  wyłącznie ustawienia Twojego konta w rejestrze.

## Budowanie ze źródeł

```powershell
dotnet build sKTG.slnx -c Debug
dotnet test  sKTG.slnx -c Debug
dotnet publish src/sKTG/sKTG.csproj -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o artifacts/publish
```

Instalator (Inno Setup 6):

```powershell
& "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe" installer\sKTG.iss
```

Układ projektu:

```
src/sKTG.Core     silnik, model wejść, profile, zapis (net10.0)
src/sKTG          aplikacja WPF (net10.0-windows)
tests/sKTG.Tests  testy xUnit dla rdzenia
installer         skrypt Inno Setup + dołączony ViGEmBus
docs              zrzuty ekranu
```

## Rozwiązywanie problemów

| Problem | Rozwiązanie |
| --- | --- |
| „Nie wykryto sterownika ViGEmBus” | Uruchom instalator ponownie albo zainstaluj ViGEmBus 1.22.0 z oficjalnej strony i zrestartuj komputer. |
| Gra nie reaguje | Sprawdź, czy pad jest włączony i czy profil ma przypisane wejścia; część gier ignoruje kontrolery podłączone po starcie — przełącz się na chwilę do pulpitu lub zrestartuj grę. |
| Skrót nie działa | Inna aplikacja może zajmować ten skrót. Wybierz inny w Ustawieniach — przy błędzie rejestracji sKTG przywraca poprzedni. |
| Antywirus zgłasza plik | Plik nie jest podpisany. Dodaj wyjątek lub zbuduj aplikację samodzielnie. |

## Komponenty zewnętrzne

Komponenty zewnętrzne (ViGEmBus, Nefarius.ViGEm.Client, .NET) opisano w
[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
