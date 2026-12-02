<p align="center"><img src="assets/icon.png" width="96" alt="PixelLogic"></p>
<h1 align="center">PixelLogic</h1>
<p align="center"><b>Wizualny, programowalny auto-clicker dla Windows. Bez kodu, bez instalacji, bez zależności.</b></p>
<p align="center"><a href="README.md">English</a> · Polski</p>

![Okno główne](docs/screenshots/pl/click.png)

## Uruchomienie

Pobierz **PixelLogic.exe** z [Releases](https://github.com/rideee/PixelLogic/releases/latest) i uruchom. To wszystko:
jeden plik (około 300 KB), który korzysta tylko z tego, co Windows 10 (od 1903) i Windows 11 już mają.
Plik nie jest podpisany cyfrowo, więc SmartScreen może raz zapytać: *Więcej informacji → Uruchom mimo to*.

**Wypróbuj w minutę:** menu **⋯ → Wczytaj przykład i okno treningowe**, potem **Start** (F6). Zatrzymanie: **F8**.

| Domyślny skrót | Działanie |
|---|---|
| F6 | Start / Wznów |
| F7 | Pauza |
| F8 | Zatrzymanie awaryjne - natychmiast kończy pętle i funkcje oraz zwalnia trzymane klawisze |

Skróty działają przy ukrytym oknie. Zmienisz je w Ustawieniach, które od razu zgłaszają konflikty.

## Możliwości

- **Bloki zamiast kodu** - klikaj lub przeciągaj bloki, a szczegóły ustawiaj po prawej. Rzadsze opcje są zwinięte w sekcjach
  *Losowość*, *Zaawansowane*, *Bezpieczeństwo* i *Tolerancja*. Cofanie, kopiowanie, powielanie, wyłączanie, notatki, *Uruchom tylko ten blok*.
- **Sterowanie** - If / Else If / Else, For, While, Do-While, Break, Continue, Return oraz **funkcje** z parametrami i zwracaną wartością.
- **Czas** - Sleep, *Co X sekund* (cooldown), Czekaj aż, nazwane stopery i warunek upływu czasu.
- **Mysz** - kliknięcie, podwójne, przytrzymanie, zwolnienie, przeciąganie, kółko; w punkcie lub przy kursorze. Powtarzanie N razy, dopóki trwa warunek
  albo do zatrzymania; częstotliwość w ms lub na sekundę, **rozrzut ± ms**, **losowe przesunięcie pozycji** (prostokąt lub promień) w granicach monitora.
- **Klawiatura** - klawisze i skróty, np. `Ctrl+Shift+S` lub `Q+W`, czas trzymania, te same opcje powtarzania, wpisywanie tekstu.
- **Warunki ekranowe** - obszar pasuje do obrazu, kolor piksela i inne; każdy można odwrócić przez **Jeśli NIE** i łączyć przez ORAZ / LUB.
- **Alerty** - wbudowane dźwięki, `.wav` / `.mp3`, powiadomienie Windows i opcjonalna automatyczna pauza.
- **Zmienne** - liczby i true / false. Każde pole liczbowe przyjmuje też zmienną lub działanie: `hp - 10`, `random(1, 5)`, `match_x`.
- **Zasobnik systemowy** - kolor stanu, podpowiedź z aktywnym krokiem, Start / Wznów, Pauza, Zatrzymanie awaryjne, Otwórz okno, Zakończ.
- **Pliki** - profile i eksportowane funkcje to czytelny JSON z obrazami wzorcowymi w środku.
- Interfejs polski i angielski.

![Podgląd na żywo](docs/screenshots/pl/preview.png)

## Jak działa porównywanie obrazu

Zaznacz obszar na zamrożonym zrzucie ekranu; jego zawartość staje się wzorcem. **Test / podgląd na żywo** pokazuje bieżące podobieństwo,
próg, wynik i ramkę na ekranie. *Min. zgodność 90%* i *Maks. różnica 10%* znaczą to samo.

| Metoda | Podobieństwo | Do czego |
|---|---|---|
| Zgodne piksele (domyślna) | odsetek pikseli, których R, G i B różnią się najwyżej o tolerancję (24) | paski, ikony, wskaźniki: pasek zdrowia wypełniony w 70% jest podobny w około 70% |
| Średnia różnica kolorów | `100 · (1 − √MSE / 255)` po wszystkich kanałach | obraz zaszumiony lub lekko animowany. Wartości są wysokie: 90% to już widoczna różnica |
| Szukaj obrazu w pobliżu | znormalizowana korelacja (ZNCC) jasności, w obszarze i wokół niego | rzeczy, które się przesuwają. Środek trafienia zapisuje się w `match_x`, `match_y` |

Gdy warunku nie da się sprawdzić (brak obrazu, zły rozmiar), cały warunek jest niespełniony, **także z NIE**, a dziennik podaje powód.
Gry muszą działać w oknie lub w trybie bez ramek; wyłącznego pełnego ekranu nie da się odczytać.

## Przykład

[examples/practice-heal-and-click.json](examples/practice-heal-and-click.json) działa z wbudowanym oknem treningowym. Zawiera funkcję z parametrem,
pętlę i stopery, warunek NIE na pasku zdrowia, powtarzany klawisz i kliknięcia z rozrzutem czasu i pozycji oraz alarm z pauzą, gdy pojawi się „CAPTCHA”.

## Bezpieczeństwo

- While, Do-While i powtarzanie z warunkiem kończą się domyślnie po 10 000 powtórzeń lub 3600 s. Zmienisz to w Ustawieniach lub w bloku; 0 = bez limitu.
- *Do zatrzymania* i *Powtarzaj do zatrzymania* działają aż do F8 - taki jest ich cel.
- Pauza zatrzymuje stopery, zwalnia trzymane klawisze i wciska je ponownie po wznowieniu.
- Windows nie pozwala zwykłemu programowi sterować programem działającym jako administrator. Jeśli kliknięcia nie działają, uruchom PixelLogic także jako administrator.
- Przestrzegaj zasad używanych programów i gier; wiele gier online zabrania automatyzacji.

## Zużycie zasobów

Zmierzone na komputerze autora: okno gotowe w 0,2 s, 0% procesora w bezczynności, około 65 MB pamięci prywatnej (w zasobniku około 10 MB zestawu roboczego),
około 2% jednego rdzenia podczas działania przykładu razem z oknem treningowym.

## Dlaczego ta technologia

**C# + WPF na .NET Framework 4.8.** To część Windows, więc program jest jednym małym plikiem i nic nie trzeba doinstalowywać. Daje bezpośredni dostęp
do `SendInput`, `RegisterHotKey`, kopiowania małych obszarów przez `BitBlt` i zasobnika systemowego. Electron lub dołączony Python zajęłyby 50-150 MB.

## Budowanie ze źródeł

Bez Visual Studio i SDK: skrypt używa kompilatora C# wbudowanego w Windows.

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1          # bin\PixelLogic.exe
powershell -ExecutionPolicy Bypass -File .\build.ps1 -Test    # budowanie i testy
```

Opis struktury kodu jest w [README.md](README.md#build-from-source). Ustawienia leżą w `%APPDATA%\PixelLogic`. Autostart jest domyślnie wyłączony
i jest jednym wpisem w `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`. Aby odinstalować, wyłącz go, a potem usuń plik i ten folder.

## Licencja

[CC BY-NC-SA 4.0](LICENSE)
