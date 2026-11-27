# Values Tracker

A small weekly-goals tracker: tick days off for weekly goals, and work through big goals step by step.

- **Web app** (this folder): static site on GitHub Pages. Add it to your iPhone home screen from Safari, or install it from Edge on Windows.
- **Windows widget** (`widget/`): a Windows App SDK widget provider for the Windows 11 Widgets Board. Built by GitHub Actions; download it from the `widget-latest` release.

## Where the data lives

Nothing personal is stored in this repo. Goals and check-offs live in `data.json` in a separate **private** repo
(default `Teenug097/guneetgoaltracker-data`). The web app and the widget read and write that file through the GitHub API
with a fine-grained token you paste once on each device. Every change is a commit, so the private repo's history is the backup.
