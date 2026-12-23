using Android.App;
using Android.Content;
using Android.Content.PM;
using MoneyManagement.Core;
using Permissions = Microsoft.Maui.ApplicationModel.Permissions;

namespace MoneyManagement.Services;

internal static partial class DeviceServices
{
    public static partial void CancelLegacyActivityReminder() =>
        ReminderAlarms.CancelLegacyActivity(Android.App.Application.Context);

    private static partial async Task<ReminderStatus> ScheduleBudgetReminderAsync(bool enabled,
        TimeOnly time, AppLanguage language, bool requestPermission)
    {
        var context = Android.App.Application.Context;
        var timeChanged = ReminderAlarms.SaveBudgetSettings(context, enabled, time, language);
        var text = LocalizedText.For(language);
        var manager = (NotificationManager?)context.GetSystemService(Context.NotificationService);
        if (!enabled)
        {
            if (OperatingSystem.IsAndroidVersionAtLeast(26) && manager?.GetNotificationChannel(ReminderAlarms.Channel) is not null)
                ReminderAlarms.CreateChannel(manager, text);
            ReminderAlarms.CancelBudget(context);
            return ReminderStatus.Off;
        }

        if (OperatingSystem.IsAndroidVersionAtLeast(33) &&
            context.CheckSelfPermission(Android.Manifest.Permission.PostNotifications) != Permission.Granted &&
            requestPermission)
            await Permissions.RequestAsync<Permissions.PostNotifications>();

        if (manager is null)
            return ReminderStatus.Unavailable;

        if (OperatingSystem.IsAndroidVersionAtLeast(24) && !manager.AreNotificationsEnabled())
        {
            ReminderAlarms.CancelBudget(context);
            return ReminderStatus.PermissionRequired;
        }

        ReminderAlarms.CreateChannel(manager, text);
        if (OperatingSystem.IsAndroidVersionAtLeast(26) &&
            manager.GetNotificationChannel(ReminderAlarms.Channel)?.Importance == NotificationImportance.None)
        {
            ReminderAlarms.CancelBudget(context);
            return ReminderStatus.PermissionRequired;
        }

        return ReminderAlarms.Schedule(context, time, replace: requestPermission || timeChanged)
            ? ReminderStatus.Scheduled : ReminderStatus.Unavailable;
    }
}
