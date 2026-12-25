# Linked

A standalone bookmark manager for Windows 11. Your bookmarks stay in one file on your PC, and the app works with or without internet.

## Features

- Add, edit and delete bookmarks, with folders, tags and notes
- Instant search across titles, addresses, tags and notes
- Quick add: copy a link in any program and press Ctrl + Alt + B
- Suggested tags, worked out on your PC
- Import a browser's HTML export, or paste many links at once
- Export to HTML or JSON, automatic backups and restore
- Undo for every change

Only getting page titles, checking for updates and opening websites use the internet. A link saved while offline gets its title later.

## Where things are kept

`Documents\Linked` holds `bookmarks.db`, `settings.json` and the `Backups` folder. Uninstalling the app leaves this folder alone.

## Code

| Folder | What it is |
| --- | --- |
| `src/Linked.Core` | Storage, search, import, export, backups, tag suggestions. No Windows parts. |
| `src/Linked.App` | The Windows app (WPF, .NET 10) |
| `tests/Linked.Tests` | Tests for the core, run anywhere |
| `tests/Linked.UiTests` | Clicks through the real app on Windows |
| `installer` | Inno Setup script |

GitHub Actions builds and tests every push to `main` and keeps the installer and screenshots as downloads on the run.

To build it yourself on Windows with the .NET 10 SDK:

```
dotnet test tests/Linked.Tests
dotnet run --project src/Linked.App
```

Set `LINKED_DATA` to a folder to try the app without touching your own bookmarks.
