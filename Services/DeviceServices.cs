using MoneyManagement.Core;

namespace MoneyManagement.Services;

internal enum ReminderStatus { Scheduled, Off, PermissionRequired, Unavailable }

internal static partial class DeviceServices
{
    public static Task<ReminderStatus> SyncBudgetReminderAsync(Settings settings, bool requestPermission) =>
        ScheduleBudgetReminderAsync(settings.BudgetReminder && settings.MonthlyLimit.HasValue,
            settings.BudgetTime, settings.Language, requestPermission);

    public static partial void CancelLegacyActivityReminder();

    private static partial Task<ReminderStatus> ScheduleBudgetReminderAsync(bool enabled,
        TimeOnly time, AppLanguage language, bool requestPermission);

#if !IOS && !ANDROID
    public static partial void CancelLegacyActivityReminder() { }

    private static partial Task<ReminderStatus> ScheduleBudgetReminderAsync(bool enabled,
        TimeOnly time, AppLanguage language, bool requestPermission) =>
        Task.FromResult(enabled ? ReminderStatus.Unavailable : ReminderStatus.Off);
#endif
}
