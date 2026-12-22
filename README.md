# HydrViewerUWP

A **UWP (Universal Windows Platform)** PDF viewer that recreates the classic
**EdgeHTML-era Microsoft Edge PDF experience** as a native Windows app.

PDF pages are rendered with the built-in [`Windows.Data.Pdf`](https://learn.microsoft.com/windows/uwp/networking/pdf)
API — no third-party rendering dependencies.

## Features

Reproduced from the EdgeHTML PDF experience:

- **Continuous scroll** of all pages, rendered on demand (windowed rendering with caching).
- **Fit to width** / **Fit to page** and free **zoom** (25%–400%) with a live zoom readout.
- **Page navigation**: previous/next, a page-number box, `PageUp` / `PageDown` / `Home` / `End`.
- **Thumbnail sidebar** (toggle with `T`) with clickable page previews.
- **Rotate** page by 90° (`R`).
- **Light / dark theme** toggle that follows the app chrome; pages stay paper-white.
- **Presentation mode** (`F11` / `Esc`) that hides the command bar for a chrome-free reading view.
- **Open PDFs** three ways: the file picker (`Ctrl+O`), **drag & drop**, or a launch
  argument (local path or `http(s)` URL).
- High-DPI-aware rendering (render resolution scales with the display's logical DPI).

## Known limitations

- **No in-document text search.** The built-in `Windows.Data.Pdf` renderer exposes page
  *rendering* only — it does not extract the text layer — so full-text search is not
  implemented. Adding it would require a PDF text-extraction library.
- Launch-argument file access is best-effort (UWP sandbox may restrict arbitrary paths).

## Project layout

```
HydrViewerUWP.sln
HydrViewerUWP/
  HydrViewerUWP.csproj        # Classic UWP (AppContainerExe, uap10.0)
  Package.appxmanifest
  App.xaml / App.xaml.cs      # App entry, forwards launch args to MainPage
  MainPage.xaml / .xaml.cs    # Viewer UI + orchestration
  Rendering/PdfPageRenderer.cs# Windows.Data.Pdf -> BitmapImage at a target width
  Assets/                     # Tile / splash / store logos
.github/workflows/build.yml   # Builds on a Windows GitHub runner
```

## Building

### Locally (Windows)

Open `HydrViewerUWP.sln` in **Visual Studio 2022** (with the *Universal Windows Platform
development* workload) and build for `x64`. Or from a Developer PowerShell:

```powershell
msbuild HydrViewerUWP/HydrViewerUWP.csproj /p:Configuration=Release /p:Platform=x64
```

### In CI

UWP cannot be compiled on Linux/macOS, so the project is compiled on a **Windows GitHub
Actions runner** (`.github/workflows/build.yml`). Every push to `main` builds the `x64
Release` configuration and uploads the build output as an artifact.

## License

MIT (see `LICENSE`).