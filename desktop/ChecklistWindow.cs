using System.Globalization;
using System.Diagnostics;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace Checklist;

internal sealed class ChecklistWindow : Form
{
    private const int WmDisplayChange = 0x007E;
    private const int WmDpiChanged = 0x02E0;
    private static readonly Size PreferredMinimumSize = new(800, 560);
    private const string AppUrl = "https://checklist.local/";
    private const string ReadyCheck = "window.checklistDesktop?.checkReminders();";
    private static readonly JsonSerializerOptions WireJson = new(JsonSerializerDefaults.Web);
    private static readonly string AppVersion = typeof(ChecklistWindow).Assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        ?? typeof(ChecklistWindow).Assembly.GetName().Version?.ToString(3) ?? "";
    private readonly string dataFolder;
    private readonly DesktopSettings settings;
    private readonly AttachmentStore attachments;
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
    private string? pendingBackupPath;
    private DesktopPalette palette = DesktopPalette.ForTheme("graphite");
    private DesktopLanguage language = DesktopLanguage.For(CultureInfo.CurrentUICulture.Name);
    private ReminderPopup? reminderPopup;

    public ChecklistWindow()
    {
        dataFolder = Environment.GetEnvironmentVariable("CHECKLIST_TEST_DATA")
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Checklist");
        settings = new DesktopSettings(dataFolder);
        attachments = new AttachmentStore(Path.Combine(dataFolder, "attachments"));
        appIcon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!) ?? (Icon)SystemIcons.Application.Clone();
        Text = language.AppName;
        Icon = appIcon;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(1360, 860);
        MinimumSize = PreferredMinimumSize;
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
        tray.MouseClick += (_, args) =>
        {
            if (args.Button == MouseButtons.Left) OpenFromTray();
        };
        reminderTimer = new System.Windows.Forms.Timer { Interval = 5000 };
        reminderTimer.Tick += async (_, _) => await CheckRemindersAsync();
    }

    public void Start(bool startInTray)
    {
        tray.Visible = true;
        if (!startInTray)
        {
            FitWindowToWorkArea();
            Show();
        }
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
            core.Settings.AreDefaultContextMenusEnabled = false;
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
                $"window.checklistWindowsLanguage = {JsonSerializer.Serialize(CultureInfo.CurrentUICulture.Name)};" +
                $"window.checklistAppVersion = {JsonSerializer.Serialize(AppVersion)};");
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
        if (args.Request.Uri == AppUrl + "project-workbook.js")
        {
            var script = Assembly.GetExecutingAssembly().GetManifestResourceStream("Checklist.project-workbook.js")!;
            args.Response = environment.CreateWebResourceResponse(script, 200, "OK",
                "Content-Type: text/javascript; charset=utf-8\r\nCache-Control: no-store");
            return;
        }
        if (args.Request.Uri != AppUrl)
        {
            args.Response = environment.CreateWebResourceResponse(Stream.Null, 404, "Not Found", "");
            return;
        }

        using var reader = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("Checklist.index.html")!);
        var html = Encoding.UTF8.GetBytes(reader.ReadToEnd());
        args.Response = environment.CreateWebResourceResponse(new MemoryStream(html), 200, "OK",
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
            case "copyVersion":
                CopyVersion();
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
                ExportBackup(root.GetProperty("data").GetString(), ReadAttachments(root));
                break;
            case "readBackup":
                ReadBackup();
                break;
            case "exportProjectWorkbook":
                ExportProjectWorkbook(root.GetProperty("parts"));
                break;
            case "readProjectWorkbook":
                ReadProjectWorkbook(root.GetProperty("id").GetString());
                break;
            case "restoreBackup":
                RestoreBackup(root.GetProperty("id").GetString(), root.GetProperty("files").Deserialize<AttachmentTransfer[]>(WireJson) ?? []);
                break;
            case "addAttachments":
                AddAttachments(root.GetProperty("taskId").GetString());
                break;
            case "openAttachment":
                if (ReadAttachments(root).FirstOrDefault() is { } file) OpenAttachment(file);
                break;
            case "pruneAttachments":
                try { attachments.Prune(ReadAttachments(root)); }
                catch (Exception error) when (IsFileError(error)) { }
                break;
        }
    }

    private void CopyVersion()
    {
        if (AppVersion.Length == 0) return;
        try
        {
            Clipboard.SetText(AppVersion);
            Send(new { type = "feedback", message = "Версия скопирована" });
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            Send(new { type = "feedback", message = "Не удалось скопировать версию.", error = true });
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
        var shownIds = reminders.Select(reminder => reminder.NoticeId).ToArray();
        reminderPopup?.Close();
        var popup = new ReminderPopup(palette, language, title, subtitle, () => OpenReminders(target),
            delay => Send(new { type = "snoozeReminders", ids = shownIds, delay }));
        reminderPopup = popup;
        popup.FormClosed += (_, _) =>
        {
            if (ReferenceEquals(reminderPopup, popup)) reminderPopup = null;
        };
        popup.ShowNearTray();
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

    private static Attachment[] ReadAttachments(JsonElement root) => root.GetProperty("files").Deserialize<Attachment[]>(WireJson) ?? [];

    private static bool IsFileError(Exception error) => error is IOException or UnauthorizedAccessException
        or InvalidDataException or InvalidOperationException or System.ComponentModel.Win32Exception;

    private void AddAttachments(string? taskId)
    {
        if (string.IsNullOrEmpty(taskId)) return;
        using var picker = new OpenFileDialog { Multiselect = true, CheckFileExists = true };
        if (picker.ShowDialog(this) != DialogResult.OK) return;
        try { Send(new { type = "attachmentsAdded", taskId, files = attachments.Add(picker.FileNames) }); }
        catch (Exception error) when (IsFileError(error))
        {
            Send(new { type = "attachmentError", message = "Не удалось прикрепить файлы." });
        }
    }

    private void OpenAttachment(Attachment file)
    {
        try
        {
            var path = attachments.FilePath(file);
            if (!File.Exists(path)) throw new FileNotFoundException();
            var extension = Path.GetExtension(path).ToLowerInvariant();
            var target = extension is ".exe" or ".com" or ".bat" or ".cmd" or ".lnk" or ".ps1" or ".msi" or ".scr" or ".hta" or ".url" or ".vbs" or ".js" or ".reg"
                ? Path.GetDirectoryName(path)! : path;
            using var process = Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
        }
        catch (Exception error) when (IsFileError(error))
        {
            Send(new { type = "attachmentError", message = "Не удалось открыть файл." });
        }
    }

    private void ExportProjectWorkbook(JsonElement payload)
    {
        var result = "error";
        try
        {
            var parts = payload.Deserialize<Dictionary<string, string>>(WireJson);
            if (parts is not null)
            {
                using var save = new SaveFileDialog
                {
                    Filter = "Excel (*.xlsx)|*.xlsx",
                    FileName = $"Checklist-Tasks-{DateTime.Today:yyyy-MM-dd}.xlsx",
                    AddExtension = true,
                    DefaultExt = "xlsx"
                };
                if (save.ShowDialog(this) == DialogResult.OK)
                {
                    ProjectWorkbookArchive.Save(save.FileName, parts);
                    result = "saved";
                }
                else result = "canceled";
            }
        }
        catch (Exception error) when (IsFileError(error) || error is JsonException or ArgumentException) { }
        Send(new { type = "projectWorkbookExport", result });
    }

    private void ReadProjectWorkbook(string? id)
    {
        if (string.IsNullOrEmpty(id)) return;
        using var picker = new OpenFileDialog { Filter = "Excel (*.xlsx)|*.xlsx", CheckFileExists = true };
        if (picker.ShowDialog(this) != DialogResult.OK)
        {
            Send(new { type = "projectWorkbookRead", id, result = "canceled" });
            return;
        }
        try
        {
            var parts = ProjectWorkbookArchive.Read(picker.FileName);
            Send(new { type = "projectWorkbookRead", id, parts });
        }
        catch (Exception error) when (IsFileError(error) || error is ArgumentException)
        {
            Send(new { type = "projectWorkbookRead", id, result = "error" });
        }
    }

    private void ReadBackup()
    {
        pendingBackupPath = null;
        using var picker = new OpenFileDialog { Filter = $"{language.BackupFilter} (*.zip;*.json)|*.zip;*.json", CheckFileExists = true };
        if (picker.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            var archive = Path.GetExtension(picker.FileName).Equals(".zip", StringComparison.OrdinalIgnoreCase);
            var data = AttachmentStore.ReadBackup(picker.FileName, archive);
            if (archive) pendingBackupPath = picker.FileName;
            Send(new { type = "backupRead", archive, data });
        }
        catch (Exception error) when (IsFileError(error))
        {
            Send(new { type = "feedback", message = "Не удалось прочитать резервную копию Чеклиста.", error = true });
        }
    }

    private void RestoreBackup(string? id, AttachmentTransfer[] files)
    {
        try
        {
            attachments.Restore(pendingBackupPath, files);
            Send(new { type = "backupFilesReady", id });
        }
        catch (Exception error) when (IsFileError(error))
        {
            Send(new { type = "backupFilesReady", id, error = true });
        }
    }

    private void ExportBackup(string? data, Attachment[] files)
    {
        if (string.IsNullOrWhiteSpace(data)) return;
        using var save = new SaveFileDialog
        {
            Filter = $"{language.BackupFilter} (*.zip)|*.zip",
            FileName = $"checklist-{DateTime.Today:yyyy-MM-dd}.zip",
            AddExtension = true,
            DefaultExt = "zip"
        };
        if (save.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            attachments.Export(save.FileName, data, files);
            Send(new { type = "feedback", message = "Копия сохранена" });
        }
        catch (Exception error) when (IsFileError(error))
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
        FitWindowToWorkArea();
        Show();
        Activate();
        openingWindow = false;
        _ = CheckRemindersAsync();
    }

    private void FitWindowToWorkArea()
    {
        if (quitting || IsDisposed || Disposing) return;
        FitWindowTo(Screen.FromControl(this).WorkingArea, LogicalToDeviceUnits(PreferredMinimumSize));
    }

    private void FitWindowTo(Rectangle area, Size minimum)
    {
        MinimumSize = new Size(Math.Min(minimum.Width, area.Width), Math.Min(minimum.Height, area.Height));
        if (WindowState != FormWindowState.Normal) return;

        var width = Math.Min(Width, area.Width);
        var height = Math.Min(Height, area.Height);
        var left = Math.Clamp(Left, area.Left, area.Right - width);
        var top = Math.Clamp(Top, area.Top, area.Bottom - height);
        var fitted = new Rectangle(left, top, width, height);
        if (Bounds != fitted) Bounds = fitted;
    }

    protected override void WndProc(ref Message message)
    {
        base.WndProc(ref message);
        if ((message.Msg is WmDisplayChange or WmDpiChanged) && IsHandleCreated)
            BeginInvoke(FitWindowToWorkArea);
    }

    protected override void OnResizeEnd(EventArgs args)
    {
        base.OnResizeEnd(args);
        FitWindowToWorkArea();
    }

    protected override void OnResize(EventArgs args)
    {
        base.OnResize(args);
        if (openingWindow || quitting || !Visible) return;
        if (WindowState == FormWindowState.Minimized) ShowPendingReminders();
        else
        {
            var restoring = restoredState == FormWindowState.Maximized && WindowState == FormWindowState.Normal;
            restoredState = WindowState;
            if (restoring) FitWindowToWorkArea();
        }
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
