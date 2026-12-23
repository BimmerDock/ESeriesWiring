<p align="center">
  <img src="ESeriesWiring/Assets/icon_256.png" width="112" alt="ESeries Wiring icon">
</p>

<h1 align="center">ESeries Wiring</h1>

<p align="center">
  <b>The wiring diagrams, pin assignments, connector views and component locations of your own BMW WDS or ISTA, in a modern Windows 11 app.</b>
</p>

<p align="center">
  Made by <a href="https://bimmerdock.com"><b>BimmerDock</b></a> · <a href="https://bimmerdock.com">bimmerdock.com</a>
</p>

<p align="center">
  🇭🇺 <a href="README.hu.md">Magyar leírás / Hungarian README</a>
</p>

<p align="center">
  <a href="https://github.com/BimmerDock/ESeriesWiring/releases/latest/download/ESeriesWiring.exe"><b>⬇️ Download ESeriesWiring.exe</b></a> · <a href="https://github.com/BimmerDock/ESeriesWiring/releases">all releases</a>
</p>

<p align="center">
  <img src="docs/banner.png" alt="ESeries Wiring: a wiring diagram with the location of the fuel pump beside it">
</p>

---

## Why

BMW WDS (Wiring Diagram System) is the collection of wiring diagrams for the E-series cars, but it needs Internet Explorer,
Java and Adobe's old SVG plugin, which no longer work or only with tricks. **ESeries Wiring** reads the WDS you have once,
and from then on shows it without any of these, fast and searchable. If you have no WDS, a BMW ISTA or the old factory manuals as
PDF will do too.

> **The app contains no BMW data and does not download any.** You need your own copy of WDS (v12, v15), ISTA or the
> PDF manuals. One of them is enough.

## Features

<p align="center">
  <img src="docs/features.png" alt="ESeries Wiring features: cars by picture, clickable diagrams, search, v12 and v15 in one, wires in colour, filter, English and Hungarian, portable">
</p>

- **Choose the car from its picture**, the recently used ones first.
- **v12 and v15 together**: you see the newest edition, plus everything that only the older one has (tagged *v12*). When a
  diagram changed between the editions, one click switches between its versions. Each edition can be viewed alone too.
- **Search** in one car or in all of them: component or connector code (A65, X1746), name, or anything written in the
  diagrams and descriptions.
- **Clickable diagrams**: click a code and the location, connector and pin assignment of the component appear on the right,
  with every diagram it is in.
- **Follow a wire**: click it, and it is marked from end to end. Beside the diagram you see its colour and size, the components,
  pins and splices it connects, and the other diagrams it is in. Open one of them, and the wire is marked there too.
- **Retrofit list** for a module: every pin with the colour and size of its wire, where it goes and which fuse it has. The app collects
  it from the diagrams; it can be printed and saved.
- **Favourites and notes**: star a diagram or a component, or write a note of your own on it. They are kept in the library, so they stay
  when you read in something new, and go to the other PC too.
- **Two documents side by side**, for example the diagram and the pin assignment.
- **Wires in their own colours**, with their stripes, where the diagram tells the colour. It can be turned off with a button, and
  for every start in Settings. The colour is also shown below the label (BR/SW…), and in words when you point at it.
- **Filter** by engine, month of production and steering side. It only hides what is certainly for another car.
- **BMW ISTA too**, beside the WDS or instead of it: its E-series part goes into the library: newer versions of the diagrams,
  the facelift models, bus diagrams, films, and the E67, E72 and E84. Nothing of WDS is lost, you can switch between the versions.
- **Chassis number** (with ISTA): type all 17 characters or the last seven, and the app finds the E-series car and sets the filter.
- **Optional equipment** (with ISTA): enter the options of your car, and the app marks what is for other equipment. You can still
  open all of it, for a retrofit for example.
- **Cars before the WDS** (optional): the scanned US factory manuals (ETM) of the E23, E24, E28, E30, E31, E32, E34 and E36 and the
  CDs “BMW Technical Documentation”, if you have them as PDF. Sorted by car, model year and chapter, and searchable: the app
  recognises the text of the pages.
- **On another PC too**: the whole library goes to the laptop at the car as one file, without WDS or ISTA.
- Tabs, back and forward, mouse wheel zoom (with its percentage), find in the diagram.
- **Printing**: the whole diagram, only the part you have zoomed in on, or enlarged on up to 4 or 9 pages to put together.
- **Saving as PDF or picture**: the whole diagram or only the part you see. The PDF is sharp at any zoom, and its text can be searched.
- **Legend** beside the diagram: what the symbols (from your WDS) and the wire colour codes mean.
- **Built-in help** with all keys (F1). The list can be hidden, so that the diagram gets the whole width.
- Location pictures and the pictures in descriptions open large in the middle with a click, and can be zoomed there too.
- **English and Hungarian** interface, light and dark theme, a single portable `.exe`, no installation, no admin rights.

The texts of the diagrams and descriptions are in English for now.

## Screenshots

| Choose the car | The diagram and everything about a component |
|---|---|
| <img src="docs/cars.png" alt="The cars with their pictures"> | <img src="docs/diagram.png" alt="A diagram in the dark theme, with the details of the clicked component on the right"> |

| Search, with the hits marked in the diagram | The legend beside the diagram |
|---|---|
| <img src="docs/search.png" alt="Search for the fuel pump, marked in the diagram that was found"> | <img src="docs/legend.png" alt="The legend with the wire colours and the symbols"> |

| Follow a wire: what it connects | The same wire in another diagram |
|---|---|
| <img src="docs/wire.png" alt="A wire marked from end to end, with the components and splices it connects on the right"> | <img src="docs/wire-next.png" alt="The same wire marked in the next diagram, in the dark theme"> |

> The diagrams, photos and texts seen in these pictures are from the BMW WDS of the user and are © BMW AG. They only show how
> the app works; the app does not contain them.

## Requirements

Windows 10 or 11 (64-bit), and at least one of these. The app only reads them.

- BMW WDS. Tried with v12.0 (09/2007) and v15.0 (03/2009). About 850 MB for both.
- BMW ISTA with English. Tried with 4.59.40. About 0.5 GB beside a WDS, about 0.9 GB alone.
- PDF manuals for the cars before the WDS. The books must have their usual names (`e30_88.pdf`, `e34_91.pdf`…), the CDs their `data` folder.
  About 1.4 GB. Windows needs English or another language with Latin script.

## Download and usage

1. Download [`ESeriesWiring.exe`](https://github.com/BimmerDock/ESeriesWiring/releases/latest/download/ESeriesWiring.exe) from the [latest release](https://github.com/BimmerDock/ESeriesWiring/releases/latest),
   start it and click **Read in WDS, ISTA or PDFs**.
2. The app looks on your drives for what you have, or choose the folder (for WDS the one that contains `release`). If you have both a
   WDS and an ISTA, begin with the WDS.
3. Reading in a WDS takes a minute or two, depending on the PC, the manuals take about 40 minutes.
4. The others can be added later, also in **Settings**.
5. Choose a car.

The library is a single file: `C:\ProgramData\BimmerDock\Wiring\wds.wdslib`. It stays when you update the app, and the
WDS folders are not needed any more. For another PC, such as the laptop at the car, use
*Settings → Save to a file* here and *Load from a file* there: neither WDS nor ISTA is needed on that PC, and the file can be
deleted after loading.

> **Windows SmartScreen** may warn you on the first start because the exe is not code-signed. Click *More info* → *Run anyway*.

| Key | |
|---|---|
| Ctrl+K | search in the car |
| Ctrl+F | find in the diagram or page |
| Ctrl+click, middle button | open in a new tab |
| Shift+click | open beside |
| Ctrl+D | favourite or not |
| Ctrl+B | hide or show the list |
| Ctrl+W | close the tab |
| Alt+Left / Alt+Right | back / forward |
| wheel, +, −, 0 | zoom in, zoom out, whole diagram |
| Page Up / Page Down | previous / next page of a manual |
| Ctrl+P | print |
| Ctrl+S | save as picture or PDF |
| F1 | help |

## How it works

- **Reading in**: the trees, diagrams (SVG), pages (HTML) and pictures of WDS go into one compressed SQLite file. What is the
  same in both editions is stored once.
- **Diagrams** are drawn by the app itself, so no browser and no plugin is needed, and they stay sharp at any zoom.
- **Wires** are recognised from the lines of the drawing. Another diagram has the same wire when the pin or splice and the
  colour are the same.
- **Search** uses a full text index of everything written in the diagrams and pages.
- **PDF manuals**: Windows itself draws the pages and recognises their text, nothing leaves the PC. The chapters come from the
  headings printed on the pages. The PDF files are kept in the library as they are.
- The app only goes online to ask GitHub whether there is a newer release. The WDS folders are never changed. Settings and log files are in `%LOCALAPPDATA%\ESeriesWiring`.

## The other BimmerDock apps

- [ESeries Link](https://github.com/BimmerDock/ESeriesLink): find, check, reserve and release ICOM interfaces for the E-series tools.
- [E-Series ⇄ ISTA+ Switch](https://github.com/BimmerDock/ESeriesSwitch): one click between the legacy E-series tools and ISTA+.

## Development

```
ESeriesWiring.Core    reading WDS, the library and the search (net10.0, no Windows dependency)
ESeriesWiring         WPF app (.NET 10, Fluent theme)
ESeriesWiring.Tests   xUnit tests
```

```powershell
dotnet test ESeriesWiring.Tests/ESeriesWiring.Tests.csproj
dotnet run --project ESeriesWiring
```

> Never commit BMW data (diagrams, pictures, library files); the few screenshots in `docs` are the only exception. The tests
> use a made-up WDS of a few files.

## License

[MIT](LICENSE) © 2026 [BimmerDock](https://bimmerdock.com). The license covers the app, not the content of WDS
or what the screenshots show of it.

Not affiliated with, endorsed or supported by BMW AG. BMW and WDS are names of their respective owner. Use at your own risk:
the diagrams are as old as the WDS, so measure before you cut or connect anything. The software is provided "as is", without
warranty of any kind.

## Changelog

- **0.6.0**: favourites and own notes; two documents side by side; saving as PDF or picture; retrofit list for a module; works without a
  WDS too, with only an ISTA or only the PDF manuals
- **0.5.0**: the scanned factory manuals (PDF) of the cars before the WDS; no more empty “Open the car” card above the results
  of a search in all cars
- **0.4.0**: the E-series part of BMW ISTA in the library; search by chassis number; bus diagrams; marks what is for other
  optional equipment; taking the library to another PC as one file
- **0.3.0**: wires in their own colours; following a wire in the diagram and into the other diagrams
- **0.2.0**: first release. Legend, printing the visible part or on several pages, hiding the list, closing all folders,
  built-in help; names at the edge of a diagram are not cut off any more
- **0.1.0** (not released): reading in WDS v12 and v15, cars by picture, diagrams with wire colours, component details,
  search, filter by engine, month of production and steering side, tabs, printing
