using System.Globalization;
using System.Reflection;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace Checklist;

internal sealed class ChecklistWindow : Form
{
    private const string AppUrl = "https://checklist.local/";
    private const string ReadyCheck = "window.checklistDesktop?.checkReminders();";
    private static readonly JsonSerializerOptions WireJson = new(JsonSerializerDefaults.Web);
    private readonly string dataFolder;
    private readonly DesktopSettings settings;
    private readonly WebView2 browser;
    private readonly Icon appIcon;
    private readonly NotifyIcon tray;
    private readonly ChecklistTrayMenu trayMenu;
    private readonly ToolStripMenuItem trayOpen;
    private readonly ToolStripMenuItem trayReminders;
    private readonly ToolStripMenuItem trayExit;
    private readonly System.Windows.Forms.Timer reminderTimer;
    private readonly HashSet<string> displayedPopupIds = new(StringComparer.Ordinal);
    private TrayReminder[] unreadReminders = [];
    private FormWindowState restoredState = FormWindowState.Normal;
    private bool quitting;
    private bool pageReady;
    private bool checkingReminders;
    private bool openingWindow;
    private bool pendingReminderNavigation;
    private DesktopPalette palette = DesktopPalette.ForTheme("graphite");
    private DesktopLanguage language = DesktopLanguage.For(CultureInfo.CurrentUICulture.Name);
    private ReminderPopup? reminderPopup;

    public ChecklistWindow()
    {
        dataFolder = Environment.GetEnvironmentVariable("CHECKLIST_TEST_DATA")
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Checklist");
        settings = new DesktopSettings(dataFolder);
        appIcon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!) ?? (Icon)SystemIcons.Application.Clone();
        Text = language.AppName;
        Icon = appIcon;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(1360, 860);
        MinimumSize = new Size(800, 560);
        AutoScaleMode = AutoScaleMode.Dpi;
        BackColor = Color.FromArgb(27, 28, 30);
        browser = new WebView2 { Dock = DockStyle.Fill, DefaultBackgroundColor = BackColor, AllowExternalDrop = false };
        Controls.Add(browser);

        trayMenu = new ChecklistTrayMenu();
        trayOpen = new ToolStripMenuItem(language.OpenApp, null, (_, _) => OpenFromTray());
        trayReminders = new ToolStripMenuItem(language.Reminders, null, (_, _) => OpenReminders());
        trayExit = new ToolStripMenuItem(language.Exit, null, (_, _) => { quitting = true; Close(); });
        trayMenu.Items.AddRange([trayOpen, trayReminders, new ToolStripSeparator(), trayExit]);
        ApplyTheme("graphite");
        tray = new NotifyIcon { Text = language.AppName, Icon = appIcon, ContextMenuStrip = trayMenu };
        tray.DoubleClick += (_, _) => OpenFromTray();
        reminderTimer = new System.Windows.Forms.Timer { Interval = 5000 };
        reminderTimer.Tick += async (_, _) => await CheckRemindersAsync();
    }

    public void Start(bool startInTray)
    {
        tray.Visible = true;
        if (!startInTray) Show();
        _ = Handle;
        _ = browser.Handle;
        BeginInvoke(async () => await InitializeAsync());
    }

    private async Task InitializeAsync()
    {
        try
        {
            Directory.CreateDirectory(dataFolder);
            settings.Load();
            var environment = await CoreWebView2Environment.CreateAsync(
                userDataFolder: Path.Combine(dataFolder, "WebView2"));
            await browser.EnsureCoreWebView2Async(environment);
            var core = browser.CoreWebView2;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.AreBrowserAcceleratorKeysEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.AreHostObjectsAllowed = false;
            core.NavigationStarting += (_, args) =>
            {
                args.Cancel = args.Uri != AppUrl;
                if (!args.Cancel) pageReady = false;
            };
            core.NewWindowRequested += (_, args) => args.Handled = true;
            core.PermissionRequested += (_, args) => args.State = CoreWebView2PermissionState.Deny;
            core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All,
                CoreWebView2WebResourceRequestSourceKinds.All);
            core.WebResourceRequested += ServeApp;
            core.WebMessageReceived += ReceiveMessage;
            await core.AddScriptToExecuteOnDocumentCreatedAsync(
                $"window.checklistWindowsLanguage = {JsonSerializer.Serialize(CultureInfo.CurrentUICulture.Name)};");
            core.Navigate(AppUrl);
            reminderTimer.Start();
        }
        catch (Exception error)
        {
            MessageBox.Show($"{language.StartupError}\n\n{error.Message}", Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
            quitting = true;
            Close();
        }
    }

    private void ServeApp(object? sender, CoreWebView2WebResourceRequestedEventArgs args)
    {
        var environment = browser.CoreWebView2.Environment;
        if (args.Request.Uri != AppUrl)
        {
            args.Response = environment.CreateWebResourceResponse(Stream.Null, 404, "Not Found", "");
            return;
        }

        var html = Assembly.GetExecutingAssembly().GetManifestResourceStream("Checklist.index.html")!;
        args.Response = environment.CreateWebResourceResponse(html, 200, "OK",
            "Content-Type: text/html; charset=utf-8\r\nCache-Control: no-store");
    }

    private void ReceiveMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs args)
    {
        if (args.Source != AppUrl) return;
        using var message = JsonDocument.Parse(args.WebMessageAsJson);
        var root = message.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("type", out var type)) return;
        switch (type.GetString())
        {
            case "ready":
                pageReady = true;
                if (root.TryGetProperty("language", out var chosenLanguage)) ApplyLanguage(chosenLanguage.GetString());
                SendSettings();
                if (pendingReminderNavigation)
                {
                    pendingReminderNavigation = false;
                    Send(new { type = "openReminder" });
                }
                break;
            case "getSettings":
                SendSettings();
                break;
            case "setSetting":
                SaveSetting(root.GetProperty("key").GetString(), root.GetProperty("enabled").GetBoolean());
                break;
            case "theme":
                ApplyTheme(root.GetProperty("name").GetString());
                break;
            case "language":
                ApplyLanguage(root.GetProperty("language").GetString());
                break;
            case "reminderState":
                UpdateReminders(root.GetProperty("items").Deserialize<TrayReminder[]>(WireJson) ?? []);
                break;
            case "exportBackup":
                ExportBackup(root.GetProperty("data").GetString());
                break;
        }
    }

    private void SaveSetting(string? key, bool enabled)
    {
        try
        {
            if (key == "startup") settings.SetStartup(enabled);
            else if (key == "popupReminders")
            {
                settings.SetPopupReminders(enabled);
                if (!enabled) reminderPopup?.Close();
                else ShowPendingReminders();
            }
            SendSettings();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            SendSettings("Не удалось сохранить настройку Windows.");
        }
    }

    private void SendSettings(string? error = null)
    {
        bool startup;
        try { startup = settings.StartupEnabled; }
        catch (Exception failure) when (failure is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            startup = false;
            error ??= "Не удалось прочитать настройку автозапуска.";
        }
        Send(new { type = "settings", startup, popupReminders = settings.PopupReminders, error });
    }

    private void Send<T>(T data)
    {
        if (pageReady) browser.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(data, WireJson));
    }

    private async Task CheckRemindersAsync()
    {
        if (!pageReady || checkingReminders) return;
        checkingReminders = true;
        try { await browser.CoreWebView2.ExecuteScriptAsync(ReadyCheck); }
        catch (Exception error) when (error is InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            // Navigation and window shutdown can interrupt a timer tick.
        }
        finally { checkingReminders = false; }
    }

    private void ApplyTheme(string? name)
    {
        palette = DesktopPalette.ForTheme(name);
        trayMenu.ApplyPalette(palette);
    }

    private void UpdateReminders(TrayReminder[] reminders)
    {
        unreadReminders = reminders;
        displayedPopupIds.IntersectWith(reminders.Select(reminder => reminder.NoticeId));
        UpdateTrayText();
        ShowPendingReminders();
    }

    private void ApplyLanguage(string? selected)
    {
        language = DesktopLanguage.For(selected);
        Text = language.AppName;
        trayOpen.Text = language.OpenApp;
        trayExit.Text = language.Exit;
        UpdateTrayText();
        trayMenu.PerformLayout();
    }

    private void UpdateTrayText()
    {
        var count = unreadReminders.Length;
        trayReminders.Text = count == 0 ? language.Reminders : $"{language.Reminders} ({count})";
        tray.Text = count == 0 ? language.AppName : $"{language.AppName} · {string.Format(language.UnreadCount, count)}";
    }

    private void ShowPendingReminders()
    {
        if (!pageReady || quitting || openingWindow || !settings.PopupReminders
            || (Visible && WindowState != FormWindowState.Minimized)) return;
        var reminders = unreadReminders.Where(reminder => !reminder.PopupShown && !displayedPopupIds.Contains(reminder.NoticeId)).ToArray();
        if (reminders.Length == 0) return;
        var target = reminders.Length == 1 ? reminders[0] : null;
        var title = target?.Title ?? string.Format(language.TriggeredCount, reminders.Length);
        var subtitle = target is null ? language.OpenReminders
            : string.Join(" · ", new[] { target.Project, target.Label }.Where(text => !string.IsNullOrWhiteSpace(text)));
        reminderPopup?.Close();
        var popup = new ReminderPopup(palette, language, title, subtitle, () => OpenReminders(target));
        reminderPopup = popup;
        popup.FormClosed += (_, _) =>
        {
            if (ReferenceEquals(reminderPopup, popup)) reminderPopup = null;
        };
        popup.ShowNearTray();
        var shownIds = reminders.Select(reminder => reminder.NoticeId).ToArray();
        displayedPopupIds.UnionWith(shownIds);
        Send(new { type = "reminderPopupsShown", ids = shownIds });
    }

    private void OpenReminders(TrayReminder? reminder = null)
    {
        OpenFromTray();
        if (!pageReady)
        {
            pendingReminderNavigation = true;
            return;
        }
        Send(new { type = "openReminder", taskId = reminder?.TaskId, noticeId = reminder?.NoticeId });
    }

    private void ExportBackup(string? data)
    {
        if (string.IsNullOrWhiteSpace(data)) return;
        using var save = new SaveFileDialog
        {
            Filter = $"{language.BackupFilter} (*.json)|*.json",
            FileName = $"checklist-{DateTime.Today:yyyy-MM-dd}.json",
            AddExtension = true
        };
        if (save.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            File.WriteAllText(save.FileName, data);
            Send(new { type = "feedback", message = "Копия сохранена" });
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Send(new { type = "feedback", message = "Не удалось сохранить копию", error = true });
        }
    }

    public void OpenFromTray()
    {
        if (quitting || IsDisposed) return;
        reminderPopup?.Close();
        openingWindow = true;
        WindowState = restoredState;
        Show();
        Activate();
        openingWindow = false;
        _ = CheckRemindersAsync();
    }

    protected override void OnResize(EventArgs args)
    {
        base.OnResize(args);
        if (openingWindow || quitting || !Visible) return;
        if (WindowState == FormWindowState.Minimized) ShowPendingReminders();
        else restoredState = WindowState;
    }

    protected override void OnFormClosing(FormClosingEventArgs args)
    {
        if (!quitting && args.CloseReason == CloseReason.UserClosing)
        {
            args.Cancel = true;
            Hide();
            ShowPendingReminders();
        }
        else
        {
            quitting = true;
            reminderPopup?.Close();
            reminderTimer.Stop();
            tray.Visible = false;
        }
        base.OnFormClosing(args);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            reminderPopup?.Dispose();
            reminderTimer.Dispose();
            tray.Dispose();
            trayMenu.Dispose();
            browser.Dispose();
            appIcon.Dispose();
        }
        base.Dispose(disposing);
    }

    private sealed record TrayReminder(string TaskId, string NoticeId, string Title, string Project, string? Label, bool PopupShown);
}
