<p align="center">
  <img src="ESeriesWiring/Assets/icon_256.png" width="112" alt="ESeries Wiring ikon">
</p>

<h1 align="center">ESeries Wiring</h1>

<p align="center">
  <b>A saját BMW WDS-ed kapcsolási rajzai, lábkiosztásai, csatlakozóképei és beépítési helyei, modern Windows 11-es appban.</b>
</p>

<p align="center">
  Készítette: <a href="https://bimmerdock.com"><b>BimmerDock</b></a> · <a href="https://bimmerdock.com">bimmerdock.com</a>
</p>

<p align="center">
  🇬🇧 <a href="README.md">English README</a>
</p>

---

## Miért

A BMW WDS (Wiring Diagram System) az E-szériák kapcsolási rajzainak gyűjteménye, de Internet Explorer, Java és az Adobe
régi SVG-bővítménye kell hozzá, amelyek ma már nem, vagy csak kerülőúton működnek. Az **ESeries Wiring** egyszer beolvassa
a nálad meglévő WDS-t, és onnantól ezek nélkül, gyorsan és kereshetően mutatja.

> **Az app nem tartalmaz BMW-adatot, és nem is tölt le ilyet.** Saját WDS-másolat kell hozzá (v12, v15 vagy mindkettő).

## Funkciók

- **Autóválasztás képről**, a legutóbb használtak elöl.
- **A v12 és a v15 egyszerre**: alapból a legújabb kiadás látszik, és mellette minden, ami csak a régebbiben van meg
  (*v12* jelöléssel). Ha egy rajz módosult a két kiadás között, egy kattintással válthatsz a változatai között. Egy-egy
  kiadás külön is nézhető.
- **Keresés** egy autóban vagy az összesben egyszerre: alkatrész- vagy csatlakozókód (A65, X1746), név, vagy bármi, ami a
  rajzokon és a leírásokban szerepel.
- **Kattintható rajzok**: egy kódra kattintva jobb oldalt megjelenik az alkatrész beépítési helye, csatlakozója,
  lábkiosztása, és az összes rajz, amin rajta van.
- **Vezetékszínek** a feliratok alatt (BR/SW…), rámutatva kiírva is.
- **Szűrő** motorra, gyártási hónapra és kormányoldalra. Csak azt rejti el, ami biztosan másik autóhoz tartozik.
- Lapok, vissza és előre, nagyítás görgővel (a mértéke látszik), keresés a rajzon belül, nyomtatás.
- A beépítési hely és a leírások képei kattintásra középen, nagyban nyílnak meg, ott is nagyíthatók.
- **Angol és magyar** felület, világos és sötét téma, egyetlen hordozható `.exe`, telepítés és rendszergazdai jog nélkül.

A rajzok és leírások szövege egyelőre angol.

## Használat

1. Indítsd el az `ESeriesWiring.exe`-t, és kattints a **WDS beolvasása** gombra.
2. Az app megkeresi a WDS-t a meghajtókon, vagy válaszd ki a mappáját (azt, amelyikben a `release` mappa van).
3. A beolvasás géptől függően egy-két perc. A két kiadás együtt kb. 850 MB helyet foglal. A WDS-mappákat az app csak olvassa.
4. Válassz autót.

A könyvtár egyetlen fájl: `C:\ProgramData\BimmerDock\Wiring\wds.wdslib`. Az app frissítése után is megmarad, és a
WDS-mappák már nem kellenek hozzá. Átmásolhatod egy másik gépre is, ott a *Beállítások → Másik könyvtár megnyitása* gombbal nyitható meg.

| Billentyű | |
|---|---|
| Ctrl+K | keresés az autóban |
| Ctrl+F | keresés a rajzon vagy az oldalon |
| Ctrl+kattintás, középső gomb | megnyitás új lapon |
| Ctrl+W | lap bezárása |
| Alt+Balra / Alt+Jobbra | vissza / előre |
| görgő, +, −, 0 | nagyítás, kicsinyítés, teljes rajz |
| Ctrl+P | nyomtatás |

## Követelmények

Windows 10 vagy 11, 64 bites, és saját BMW WDS. A v12.0 (09/2007) és a v15.0 (03/2009) lett kipróbálva.

## Fejlesztés

```
ESeriesWiring.Core    a WDS beolvasása, a könyvtár és a keresés (net10.0, Windows-függőség nélkül)
ESeriesWiring         WPF app (.NET 10, Fluent téma)
ESeriesWiring.Tests   xUnit tesztek
```

```powershell
dotnet test ESeriesWiring.Tests/ESeriesWiring.Tests.csproj
dotnet run --project ESeriesWiring
```

> BMW-adatot (rajzot, képet, könyvtárfájlt, vagy ezeket mutató képernyőképet) soha ne commitolj. A tesztek egy kitalált,
> pár fájlos WDS-sel dolgoznak.

## Licenc

[MIT](LICENSE) © 2026 [BimmerDock](https://bimmerdock.com). A licenc az appra vonatkozik, a WDS tartalmára nem.

Nem kapcsolódik a BMW AG-hez, és a BMW AG nem támogatja vagy hagyja jóvá. A BMW és a WDS név a jogtulajdonosé. Használata
saját felelősségre történik: a rajzok olyan régiek, mint a WDS, ezért mérj, mielőtt bármit elvágsz vagy bekötsz. A program
„ahogy van” alapon, mindennemű garancia nélkül érhető el.
