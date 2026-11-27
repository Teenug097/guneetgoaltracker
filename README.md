# Values Tracker

A small weekly-goals tracker: tick days off for weekly goals, and work through big goals step by step.

- **Web app** (this folder): static site on GitHub Pages. Add it to your iPhone home screen from Safari, or install it from Edge on Windows.
- **Windows widget** (`widget/`): a Windows App SDK widget provider for the Windows 11 Widgets Board. Built by GitHub Actions; download it from the `widget-latest` release.

## Where the data lives

Nothing personal is stored in this repo. Goals and check-offs live in `data.json` in a separate **private** repo
(default `Teenug097/guneetgoaltracker-data`). The web app and the widget read and write that file through the GitHub API
with a fine-grained token you paste once on each device. Every change is a commit, so the private repo's history is the backup.

### Token

GitHub → Settings → Developer settings → Fine-grained tokens → Generate new token:
- Repository access: only the data repo
- Permissions: Contents → Read and write

The token is stored on each device only (browser storage for the web app, Windows Credential Locker for the widget).

## Data format

```json
{
  "v": 2,
  "goals":  [{ "id": "workout", "t": "Work out", "n": 3, "d": "me" }],
  "checks": { "2026-11-22": { "workout": [0, 3] } },
  "big":    [{ "id": "t1", "t": "Blue Jays trip", "d": "me", "steps": [{ "t": "Book travel", "on": false }] }]
}
```

Weeks start on Sunday. `checks` is keyed by the Sunday's date; the numbers are days of the week (0 = Sunday).
`d` is the area: `me`, `kj` (K + J), `fr` (friends), `wk` (work).

## Widget troubleshooting

The widget writes a log to `%LOCALAPPDATA%\Packages\ValuesTracker.Widget_*\LocalState\widget.log`.
