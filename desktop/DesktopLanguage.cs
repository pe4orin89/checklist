namespace Checklist;

internal sealed record DesktopLanguage(
    string AppName, string OpenApp, string Reminders, string Exit,
    string UnreadCount, string TriggeredCount, string OpenReminders,
    string Reminder, string CloseReminder, string StartupError, string BackupFilter)
{
    public static DesktopLanguage For(string? language) => language?.Split('-')[0].ToLowerInvariant() switch
    {
        "ru" => new("Чеклист", "Открыть Чеклист", "Напоминания", "Выход",
            "Непрочитанных: {0}", "Сработало напоминаний: {0}", "Открыть напоминания",
            "Напоминание", "Закрыть напоминание", "Не удалось открыть Чеклист.", "Резервная копия Чеклиста"),
        "fr" => new("Checklist", "Ouvrir Checklist", "Rappels", "Quitter",
            "Non lus : {0}", "Rappels déclenchés : {0}", "Ouvrir les rappels",
            "Rappel", "Fermer le rappel", "Impossible d’ouvrir Checklist.", "Sauvegarde Checklist"),
        "es" => new("Checklist", "Abrir Checklist", "Recordatorios", "Salir",
            "Sin leer: {0}", "Recordatorios activados: {0}", "Abrir recordatorios",
            "Recordatorio", "Cerrar recordatorio", "No se pudo abrir Checklist.", "Copia de seguridad de Checklist"),
        "de" => new("Checkliste", "Checkliste öffnen", "Erinnerungen", "Beenden",
            "Ungelesen: {0}", "Ausgelöste Erinnerungen: {0}", "Erinnerungen öffnen",
            "Erinnerung", "Erinnerung schließen", "Checkliste konnte nicht geöffnet werden.", "Checkliste-Sicherung"),
        _ => new("Checklist", "Open Checklist", "Reminders", "Exit",
            "Unread: {0}", "Reminders triggered: {0}", "Open reminders",
            "Reminder", "Close reminder", "Could not open Checklist.", "Checklist backup")
    };
}
