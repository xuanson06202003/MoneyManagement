using Foundation;
using MoneyManagement.Core;
using UserNotifications;

namespace MoneyManagement.Services;

internal static partial class DeviceServices
{
    public static partial void CancelLegacyActivityReminder() =>
        CancelNotification(UNUserNotificationCenter.Current, "nhip.Activity");

    private static partial async Task<ReminderStatus> ScheduleBudgetReminderAsync(bool enabled,
        TimeOnly time, AppLanguage language, bool requestPermission)
    {
        var center = UNUserNotificationCenter.Current;
        const string identifier = "nhip.Budget";
        if (!enabled)
        {
            CancelNotification(center, identifier);
            return ReminderStatus.Off;
        }

        var permission = await center.GetNotificationSettingsAsync();
        if (permission.AuthorizationStatus == UNAuthorizationStatus.NotDetermined && requestPermission)
            permission = await RequestAlertsAsync(center);

        if (permission.AuthorizationStatus is not (UNAuthorizationStatus.Authorized or UNAuthorizationStatus.Provisional))
            return ReminderStatus.PermissionRequired;

        var text = LocalizedText.For(language);
        using var content = new UNMutableNotificationContent
        {
            Title = text["BudgetNotificationTitle"],
            Body = text["BudgetNotificationBody"],
            Sound = UNNotificationSound.Default
        };
        using var timeOfDay = new NSDateComponents { Hour = time.Hour, Minute = time.Minute };
        using var trigger = UNCalendarNotificationTrigger.CreateTrigger(timeOfDay, repeats: true);
        using var request = UNNotificationRequest.FromIdentifier(identifier, content, trigger);
        await center.AddNotificationRequestAsync(request);
        return ReminderStatus.Scheduled;
    }

    private static void CancelNotification(UNUserNotificationCenter center, string identifier)
    {
        center.RemovePendingNotificationRequests([identifier]);
        center.RemoveDeliveredNotifications([identifier]);
    }

    private static async Task<UNNotificationSettings> RequestAlertsAsync(UNUserNotificationCenter center)
    {
        await center.RequestAuthorizationAsync(UNAuthorizationOptions.Alert | UNAuthorizationOptions.Sound);
        return await center.GetNotificationSettingsAsync();
    }
}

internal sealed class ForegroundNotifications : UNUserNotificationCenterDelegate
{
    public override void WillPresentNotification(UNUserNotificationCenter center, UNNotification notification,
        Action<UNNotificationPresentationOptions> completionHandler) =>
        completionHandler(UNNotificationPresentationOptions.Banner | UNNotificationPresentationOptions.Sound);
}
