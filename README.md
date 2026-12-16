# Checklist

A desktop checklist for Windows and macOS. See what's overdue across your projects, plan upcoming work, and follow up on delegated tasks. Checklist stores tasks and attachments on your device.

[Download for Windows x64](../../releases/latest) · [Download for macOS Apple Silicon](../../releases/tag/v1.0.35)

![Overview with deadline counts, a project breakdown, and overdue tasks sorted by delay in the Graphite theme](docs/screenshots/overview.png)

## Download

### Windows x64

Get `Checklist-<version>-Windows-x64.zip` from the [latest release](../../releases/latest), extract it, and run `Checklist.exe`. Checklist uses the Microsoft Edge WebView2 Runtime. [Download WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/#download)

When updating, choose **Exit** from the tray menu before starting the new build.

### macOS Apple Silicon (macOS 13 or later)

1. Download `Checklist-1.0.35-macOS-arm64.zip` from the [1.0.35 release](../../releases/tag/v1.0.35) and extract it with Finder.
2. If you already have Checklist open, quit it with **⌘Q**.
3. Move `Checklist.app` to **Applications**. When updating, choose **Replace** if Finder asks.
4. Open Checklist from **Applications**.

The macOS preview uses an ad-hoc signature, so macOS may block the first launch. If that happens with the copy downloaded from this repository's Releases page, open Terminal and run these commands.

```sh
/usr/bin/xattr -dr com.apple.quarantine "/Applications/Checklist.app"
open "/Applications/Checklist.app"
```

Checklist keeps your tasks and settings in `~/Library/Application Support/Checklist/`, so replacing the app in **Applications** keeps your data.

## Features

- **Overview.** See what's overdue, due today, due in the next seven days, or missing a due date. Switch between all, personal, and delegated tasks. Check the longest delay by project and open a task card or jump to its project row.
- **Projects and workstreams.** See project progress, expand subtasks in place, and work across projects in **My tasks**, **Delegated tasks**, or **Paused tasks**. Save combinations of filters you use often.
- **Project tables.** Each project remembers deadline, status, assignee and workstream filters, visible columns and row density. Sort active and closed tasks separately. Click a column header a third time to reset its sort order.
- **Excel transfer.** In the source project's settings, export tasks to an Excel workbook. In the destination project's settings, import the `.xlsx` file and confirm the task count. Tasks keep their descriptions, comments, dates and subtask links. Unknown statuses use the project's starting status. Unmatched assignees and workstreams stay blank. Use a ZIP backup to include attachments.
- **Project archive.** Archive projects when all tasks and subtasks are closed. Open their tasks and activity from **Archive**, restore them to active lists, or find them by name in the global search.
- **Deadlines and task details.** Track planned and actual completion dates, assign work from your contact list, and use custom statuses and colors. Add descriptions, comments, and attachments, then review changes in **Activity**. Delete, Cancel, and Save stay visible at the bottom of the card on every tab.
- **Reminders.** Set one-time or recurring reminders for a date or around a deadline. Set shared defaults or separate rules for each project. Open the task from the reminder center or snooze a pop-up. Windows shows unread reminders in the system tray.
- **Recurring tasks.** Set a template to create a new task every few days, weeks, or months. Pick its project and starting status, and set a deadline relative to the scheduled date.
- **Layout and languages.** Choose Graphite, Light, or Blue, resize table columns and side panels, or collapse the sidebar. In shorter windows, find secondary sidebar actions under **More**. Use Checklist in English, French, Spanish, German, or Russian.
- **Backups.** Export and restore ZIP backups with attachments from Settings. Checklist also imports earlier JSON backups.

## Screenshots

### Project tasks and details

![Website launch project with progress, workstreams, expanded subtasks, and the task details panel in the Graphite theme](docs/screenshots/project-overview.png)

### Reminder center

![Reminder center with triggered, upcoming, and past reminders in the Light theme](docs/screenshots/reminder-center.png)

### Default reminders by project

![Default reminders for the Website launch project with rules before, on, and after the deadline in the Blue theme](docs/screenshots/project-reminders.png)

## Build from source

### Windows x64

Install the .NET 10 SDK and run this command from the repository root.

```powershell
dotnet publish .\desktop\Checklist.csproj -c Release -o .\release\win-x64
```

The command produces `Checklist.exe` in `release\win-x64`. The WinForms shell embeds `index.html` and uses WebView2 for the application interface. [Download .NET 10](https://dotnet.microsoft.com/download/dotnet/10.0)

### macOS Apple Silicon

On macOS, install Go 1.25 or later and Python with Pillow, then run this command from the repository root.

```sh
python3 macos/build.py
```

The script builds an arm64 app, applies an ad-hoc signature with `codesign`, and puts the ZIP in `release/<version>/`.
