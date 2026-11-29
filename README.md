# Checklist

A personal desktop checklist for projects, deadlines, delegated tasks, and reminders. Keep planned and actual completion dates in the same table and open each task to see its details and activity.

![Project overview with workstreams, task statuses, and subtasks in the Graphite theme](docs/screenshots/project-overview.png)

## Download

Get `Checklist-1.0.9-Windows-x64.zip` from the latest release, extract it, and run `Checklist.exe`. The app runs on 64-bit Windows and uses the Microsoft Edge WebView2 Runtime. [Latest release](../../releases/latest) · [WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/#download)

A macOS build for Apple Silicon is planned.

When upgrading, close the running copy with **Exit** in the tray menu before starting the new build.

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
