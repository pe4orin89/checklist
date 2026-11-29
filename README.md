# Checklist

A personal desktop checklist for projects, deadlines, delegated tasks, and reminders. Keep planned and actual completion dates in the same table and open each task to see its details and activity.

![Project overview with workstreams, task statuses, and subtasks in the Graphite theme](docs/screenshots/project-overview.png)

## Download

Get the archive for your platform from the [latest release](../../releases/latest).

### Windows x64

Extract `Checklist-<version>-Windows-x64.zip` and run `Checklist.exe`. Checklist uses the Microsoft Edge WebView2 Runtime. [Download WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/#download)

When updating, choose **Exit** from the tray menu before starting the new build.

### macOS Apple Silicon (macOS 13 or later)

1. Download `Checklist-<version>-macOS-arm64.zip` and extract it with Finder.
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

- Organize tasks into projects and workstreams. Use the My tasks, Delegated tasks, and Paused tasks views to work across projects.
- Track due dates and times, completion dates, assignees, and status. Keep additional details, comments, and a change history in the task panel.
- Expand one level of subtasks in the same table. Complete a parent task once each subtask is completed or canceled. Choose whether to pause, resume, or cancel affected subtasks together with the parent.
- Set one-time or recurring reminders for a chosen date, before a deadline, on its due date, or after it. Click a reminder to open its task. The tray can also show unread counts and reminder pop-ups.
- Choose Graphite, Light, or Blue, and adjust both side panels. The interface supports English, French, Spanish, German, and Russian.
- Keep data on your device and export or import a JSON backup from Settings.

![Reminder center with triggered, upcoming, and past reminders in the Light theme](docs/screenshots/reminder-center.png)

## Build from source

On Windows with the .NET 10 SDK installed, run this command from the repository root.

```powershell
dotnet publish .\desktop\Checklist.csproj -c Release -o .\release\win-x64
```

The command produces `Checklist.exe` in `release\win-x64`. The WinForms shell embeds `index.html` and uses WebView2 for the application interface. [Download .NET 10](https://dotnet.microsoft.com/download/dotnet/10.0)
