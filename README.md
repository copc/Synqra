# Synqra: free file sync & backup for Windows

Free, private file sync and backup. No subscription, no account, no telemetry. It's a single `.exe`.

By [ClickOnPC.com](https://clickonpc.com). Full instructions are built in: **Help → User guide** (F1).

![Synqra main window: toolbar, folder cards with free space, filter buttons, and a two-way job analyzed with copies both ways, a deletion and a rename](docs/screenshots/main-light.png)

## Download

Get **Synqra-1.1-win-x64.zip** from the [Releases](../../releases/latest) page, unzip it, and run `Synqra.exe`. Windows 10 or 11, 64-bit. No installer, no .NET needed. Windows may say "Windows protected your PC" because the app isn't code-signed yet: click **More info → Run anyway**.

## Quick start

1. Run `Synqra.exe` from the zip. To build it from source, put rclone.exe in `third_party\rclone` and run `.\build.ps1` (needs the .NET 10 SDK).
2. Click **New Job** and pick a left folder and a right folder. Either can be a local drive, USB drive, NAS, network share (`\\server\share`), or a OneDrive / Google Drive / Dropbox folder.
3. Pick a mode: **Two-way sync**, **Backup** (left → right, never deletes) or **Mirror** (right becomes an exact copy).
4. Click **Analyze** to preview every change. You can uncheck rows, or right-click a row to change its direction.
5. Click **Sync**.

## Screenshots

**Dark mode.** Switch with the sun/moon button or Tools → Theme.

![Synqra main window in dark mode](docs/screenshots/main-dark.png)

| Job Options: Auto page | Schedule |
|---|---|
| ![Job Options window, Auto page: triggers, conditions and unattended runs](docs/screenshots/options-auto-dark.png) | ![Schedule dialog with quick setup, presets, five fields and next run times](docs/screenshots/schedule-dark.png) |

**Built-in user guide** (Help → User guide, F1)

![User guide window with topics on the left](docs/screenshots/guide-light.png)

## Features

| Feature | Synqra |
|---|---|
| One-way and two-way sync | ✅ Two-way, Backup, Mirror |
| Analyze before sync | ✅ Full preview. Uncheck items, or right-click to flip direction or skip |
| Auto triggers: on file change, folders connect, program start, periodic timer, logoff, schedule | ✅ All six, each with its own delay/settings, plus **after another job finishes**. Each trigger can Sync or just Analyze and notify |
| Schedule (minute / hour / weekday / day / month) | ✅ Same five fields with lists, ranges and steps, plus a quick time + weekdays picker, presets, and a "next runs" preview. Missed times catch up on wake |
| Do not sync if too many files changed | ✅ Per job, for automatic runs |
| Auto conditions | ✅ Plus extras: only on AC power, only between two times, retry failed runs, max run time, AutoRun on/off (F4), parallel auto jobs |
| Pre / Analyze-only / Post scripts | ✅ With `errors:` and `nowait:` prefixes and %JOBNAME% %RESULT% %CHANGED% %ERRORS% %CONFLICTS% %TELAPSED% … variables |
| Shutdown after job | ✅ Sleep, hibernate or shut down, after a 60 s countdown you can cancel |
| Create missing folders, Move mode | ✅ |
| Exclude empty / hidden / system / temporary | ✅ |
| Symbolic links: ignore / copy / drill down | ✅ |
| Copy creation time and attributes, safe copy | ✅ |
| Skip files changed between Analyze and Sync, wait between them | ✅ |
| Recycle Bin or history folder for replaced files | ✅ History (multiple versions), Recycle Bin, or delete |
| Reconnect retries, wait for locks | ✅ |
| Estimate disk space | ✅ Folder cards show free space and space needed; the sync refuses to start if it won't fit |
| Portable paths for removable drives | ✅ `[DRIVELABEL]\Folder` finds the drive whatever its letter |
| Runs in background / at login | ✅ System tray, plus Tools → Start with Windows |
| Version history of changed/deleted files | ✅ Plain files in `.synqra\history\<date>\`, with a set retention period |
| Restore old versions | ✅ History / Restore window, with search |
| Conflict resolution | ✅ Newer wins, Keep both, Left wins, Right wins, or Ask me. The losing version is always saved |
| Move/rename detection | ✅ Moves the file instead of copying it again |
| Time-shift detection (DST, FAT) | ✅ |
| Include/exclude filters (name, path, size, age) | ✅ Wildcards incl. `**` |
| Parallel transfers | ✅ 1–32 threads |
| Bandwidth throttling | ✅ |
| Checksum verification | ✅ SHA-256 |
| Copy open/locked files | ⚠️ Partly. Files another program opened with shared access copy fine. Exclusively locked files need VSS (not yet built) |
| Cloud storage (OneDrive, Google Drive, Dropbox, SharePoint, Box, S3, B2, Wasabi, MEGA, WebDAV/Nextcloud, SFTP, FTP) | ✅ Via bundled rclone: 70+ services |
| Logs | ✅ On screen, plus monthly log files per job |
| Command line / Task Scheduler | ✅ `Synqra.exe --run "Job"`, `--run-all`, `--force` |
| Portable install | ✅ Put a file named `portable` next to the exe and all settings stay in `.\data` |


## Cloud storage (OneDrive, Google Drive, Dropbox, Nextcloud, and more)

Either side of a job can be a cloud folder. Cloud access uses [rclone](https://rclone.org) (free, MIT-licensed), which ships beside `Synqra.exe`.

1. **Tools → Cloud accounts → Add account.**
   - **OneDrive, Dropbox, Box, pCloud:** a console window opens, then your browser asks you to sign in and allow access. Close the console when it says *Success*, then click **Refresh**.
   - **Google Drive:** Google limits rclone's shared sign-in, which causes *Error 403: rate_limit_exceeded*. Create your own free Google client ID (about 10 minutes, one time) and paste the Client ID and Client secret into the Add account dialog. Click **How do I get these?** for the step-by-step guide (`Google Drive setup.txt`, next to `Synqra.exe`).
   - If an account shows **Not signed in**, select it and click **Sign in again**.
   - **Nextcloud:** enter your server address, user name, and an *app password* (Nextcloud → Settings → Security → Devices & sessions).
   - **WebDAV, SFTP, FTP:** server, user name, password.
   - **S3, Backblaze B2, Wasabi, MEGA, Azure and 60+ others:** choose *Other (advanced)* to use rclone's setup wizard.
2. In the job editor, click **Cloud…** next to a folder to browse your account, or type `account:Folder/Sub` (e.g. `gdrive:Backups/Laptop`).

Everything else works the same on cloud folders: Analyze preview, two-way, backup, mirror, conflict handling, move detection, version history (kept in `.synqra/history` in the cloud folder), restore, safety stop and bandwidth limit.

Notes:
- Real-time watching only sees **local** changes. To pick up changes made in the cloud, also add a timer or schedule (e.g. every 15 minutes).
- Accounts are stored in rclone's standard config (`%APPDATA%\rclone\rclone.conf`). Passwords there are obscured, not encrypted; rclone can encrypt the whole file (`rclone config` → *Set configuration password*).
- Cloud-to-cloud jobs work too (e.g. `onedrive:Photos` ⇄ `gdrive:Photos`). Data passes through this PC.

## Extra safety and conveniences

- **Safety stop.** If a sync would delete more than 50% of one side's files (adjustable), it asks first, and automatic runs pause. This protects you when a drive is unplugged or a folder gets wiped by mistake.
- **Unreadable folders are protected.** If a folder can't be read during a scan (permissions, network glitch), nothing inside it is deleted on either side.
- **Atomic copies.** Each file is written to a temp file and renamed into place only when complete. A cancelled or interrupted copy never leaves a half-written file.
- **History never overwrites.** Two versions of the same file saved in the same second are both kept.
- **Import/export jobs** as JSON.
- **Light and dark mode.** Click the sun/moon button on the toolbar, or choose **Tools → Theme** (Match Windows, Light, Dark). Your choice is remembered.

## Not built yet (possible next steps)

- Block-level (delta) transfer for huge files that change slightly
- Encrypted backups (AES-256)
- VSS snapshot copy of exclusively locked files (needs admin)
- Running as a Windows service while logged out. For now, use Task Scheduler with `--run` (the Auto page has a **Copy command for Task Scheduler** button).
- E-mail reports (SMTP). For now, an after-job script can send one.
- Copying file owner / ACL permissions, and comparing by checksum during Analyze

## Where things live

- Jobs, settings, sync state, logs: `%APPDATA%\Synqra` (Tools → Open data folder)
- Saved versions: a hidden `.synqra\history` folder inside each synced folder

## Project layout

- `src/Synqra.Core`: sync engine (scanner, planner, executor, history) and backends (local, cloud via rclone). No UI dependency.
- `third_party/rclone`: put rclone.exe here before building (not stored in git because of its size; get it from rclone.org/downloads, windows-amd64, or from the Release zip). See NOTICE.txt
- `src/Synqra.App`: Windows Forms app, tray icon, automation, command line
- `tests/Synqra.Tests`: sync scenarios run against a local folder and through rclone (42 tests) (`dotnet run --project tests\Synqra.Tests`)
- `tools/make-icon.ps1`: regenerates the app icon
