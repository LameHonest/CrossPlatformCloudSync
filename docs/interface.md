# Desktop interface

The English interface uses a two-line wordmark, a compact icon rail and the lakeside illustration. The sign-in and first-folder screens share the same artwork. At narrow widths the folder actions remain visible and the search input can replace the filters.

| Shortcut | Action |
| --- | --- |
| Ctrl+F | Focus folder search |
| F5 | Check all folders |
| Escape | Close a dialog or clear search |
| Tab or arrow keys | Move focus |
| Enter | Activate the focused control |

## Screenshot workflow

Build Release and run the following on a Windows desktop.

```sh
dotnet src/CrossPlatformCloudSync.Desktop/bin/Release/net10.0/CrossPlatformCloudSync.dll --smoke
```

The app prints a temporary directory path and renders synthetic content into PNG files. Never capture the active personal account for documentation. Inspect every selected screenshot for alignment, legibility and private data. The [README gallery](../README.md) uses the following images.

| Generated PNG | Repository PNG |
| --- | --- |
| window | welcome |
| library-1280 | folders |
| library-853 | compact |
| empty-1280 | first-folder |
| Resolve-desktop | compare |
| History-desktop | history |
| Settings-desktop | settings |
| activity | activity |

The checks compare button centers, checkbox indicators, menu offsets, empty-state alignment and dialog footer bounds. They cover layouts down to 640×410 and small dialog hosts. See the [manual matrix](manual.md) for hardware testing.
