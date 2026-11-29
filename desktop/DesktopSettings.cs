using System.Text.Json;
using Microsoft.Win32;

namespace Checklist;

internal sealed class DesktopSettings(string folder)
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunName = "Checklist.Desktop";
    private string SettingsPath => Path.Combine(folder, "settings.json");
    private static string StartupCommand => $"\"{Environment.ProcessPath}\" --tray";

    public bool PopupReminders { get; private set; } = true;

    public void Load()
    {
        if (!File.Exists(SettingsPath)) return;
        try
        {
            PopupReminders = JsonSerializer.Deserialize<Preferences>(File.ReadAllText(SettingsPath))?.PopupReminders ?? true;
        }
        catch (JsonException)
        {
            PopupReminders = true;
        }
    }

    public bool StartupEnabled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return string.Equals(key?.GetValue(RunName) as string, StartupCommand, StringComparison.OrdinalIgnoreCase);
        }
    }

    public void SetStartup(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (enabled) key.SetValue(RunName, StartupCommand, RegistryValueKind.String);
        else key.DeleteValue(RunName, throwOnMissingValue: false);
    }

    public void SetPopupReminders(bool enabled)
    {
        var pending = SettingsPath + ".tmp";
        File.WriteAllText(pending, JsonSerializer.Serialize(new Preferences(enabled)));
        File.Move(pending, SettingsPath, overwrite: true);
        PopupReminders = enabled;
    }

    private sealed record Preferences(bool PopupReminders);
}
