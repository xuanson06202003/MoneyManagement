using System.Text.Json;
using Android.App;
using Android.Content;
using Android.OS;
using MoneyManagement.Core;

namespace MoneyManagement;

internal static class ReminderAlarms
{
    internal const string Channel = "nhip.daily";
    internal const string Deliver = "com.companyname.moneymanagement.DAILY_REMINDER";

    private const int BudgetNotificationId = 1900;
    private const int LegacyActivityNotificationId = 1901;
    private const int Unconfigured = -2;
    private const int Disabled = -1;

    private static ISharedPreferences BudgetPreferences(Context context) =>
        context.GetSharedPreferences("budget-reminder", FileCreationMode.Private)!;

    internal static bool SaveBudgetSettings(Context context, bool enabled, TimeOnly time, AppLanguage language)
    {
        using var preferences = BudgetPreferences(context);
        var previousTime = preferences.GetInt("time", Unconfigured);
        var minutes = enabled ? ToMinutes(time) : Disabled;
        if (previousTime != minutes || preferences.GetInt("language", 0) != (int)language)
        {
            using var editor = preferences.Edit()!;
            editor.PutInt("time", minutes);
            editor.PutInt("language", (int)language);
            editor.Apply();
        }
        return previousTime != minutes;
    }

    internal static (TimeOnly Time, AppLanguage Language)? ReadBudgetSettings(Context context)
    {
        using var preferences = BudgetPreferences(context);
        var minutes = preferences.GetInt("time", Unconfigured);
        if (minutes is >= 0 and < 1440)
            return (new TimeOnly(minutes / 60, minutes % 60), (AppLanguage)preferences.GetInt("language", 0));

        // Preserve reminders from older installs until the app saves the active ledger's settings.
        if (minutes == Unconfigured && context.FilesDir?.AbsolutePath is { } directory)
        {
            var settings = new FinanceStore(directory).Load().Settings;
            if (settings.BudgetReminder && settings.MonthlyLimit.HasValue)
                return (settings.BudgetTime, settings.Language);
        }
        return null;
    }

    internal static bool Schedule(Context context, TimeOnly time, bool replace = true)
    {
        if (!replace)
        {
            using var existing = Pending(context, BudgetNotificationId, null);
            if (existing is not null)
                return true;
        }

        var alarm = (AlarmManager?)context.GetSystemService(Context.AlarmService);
        using var pending = Pending(context, BudgetNotificationId, time);
        if (alarm is null || pending is null)
            return false;

        var now = DateTime.Now;
        var next = DateOnly.FromDateTime(now).ToDateTime(time);
        if (next <= now)
            next = next.AddDays(1);
        while (TimeZoneInfo.Local.IsInvalidTime(next))
            next = next.AddMinutes(1);
        var epoch = new DateTimeOffset(next, TimeZoneInfo.Local.GetUtcOffset(next)).ToUnixTimeMilliseconds();

        if (OperatingSystem.IsAndroidVersionAtLeast(23))
            alarm.SetAndAllowWhileIdle(AlarmType.RtcWakeup, epoch, pending);
        else
            alarm.Set(AlarmType.RtcWakeup, epoch, pending);

        return true;
    }

    internal static void CancelBudget(Context context) => Cancel(context, BudgetNotificationId);

    internal static void CancelLegacyActivity(Context context) => Cancel(context, LegacyActivityNotificationId);

    private static void Cancel(Context context, int id)
    {
        using var pending = Pending(context, id, null);
        if (pending is not null)
        {
            (context.GetSystemService(Context.AlarmService) as AlarmManager)?.Cancel(pending);
            pending.Cancel();
        }
        (context.GetSystemService(Context.NotificationService) as NotificationManager)?.Cancel(id);
    }

    private static PendingIntent? Pending(Context context, int id, TimeOnly? time)
    {
        using var intent = new Intent(context, typeof(ReminderReceiver));
        intent.SetAction(Deliver);
        intent.PutExtra("kind", 0);
        if (time.HasValue)
            intent.PutExtra("time", ToMinutes(time.Value));

        var update = time.HasValue ? PendingIntentFlags.UpdateCurrent : PendingIntentFlags.NoCreate;
        return PendingIntent.GetBroadcast(context, id, intent, update | ImmutableFlag);
    }

    internal static int ToMinutes(TimeOnly time) => time.Hour * 60 + time.Minute;

    internal static void CreateChannel(NotificationManager manager, LocalizedText text)
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(26))
        {
            using var channel = new NotificationChannel(Channel, text["NotificationChannel"], NotificationImportance.Default);
            manager.CreateNotificationChannel(channel);
        }
    }

    internal static void Show(Context context, LocalizedText text)
    {
        if (context.GetSystemService(Context.NotificationService) is not NotificationManager manager ||
            (OperatingSystem.IsAndroidVersionAtLeast(24) && !manager.AreNotificationsEnabled()))
            return;

        CreateChannel(manager, text);
        using var open = new Intent(context, typeof(MainActivity));
        open.SetFlags(ActivityFlags.ClearTop | ActivityFlags.SingleTop);
        using var tap = PendingIntent.GetActivity(context, BudgetNotificationId, open,
            PendingIntentFlags.UpdateCurrent | ImmutableFlag);
#pragma warning disable CS0618 // Android 21–25 uses the constructor without a channel.
        using var builder = OperatingSystem.IsAndroidVersionAtLeast(26)
            ? new Notification.Builder(context, Channel)
            : new Notification.Builder(context);
#pragma warning restore CS0618
        var body = text["BudgetNotificationBody"];

        builder.SetSmallIcon(Resource.Drawable.nhip_notification);
        builder.SetContentTitle(text["BudgetNotificationTitle"]);
        builder.SetContentText(body);
        using var expanded = new Notification.BigTextStyle();
        expanded.BigText(body);
        builder.SetStyle(expanded);
        builder.SetContentIntent(tap);
        builder.SetAutoCancel(true);
        using var notification = builder.Build();
        manager.Notify(BudgetNotificationId, notification);
    }

    private static PendingIntentFlags ImmutableFlag =>
        OperatingSystem.IsAndroidVersionAtLeast(23) ? PendingIntentFlags.Immutable : 0;
}

[BroadcastReceiver(Enabled = true, Exported = false)]
[IntentFilter([Intent.ActionBootCompleted, Intent.ActionTimezoneChanged, Intent.ActionTimeChanged, Intent.ActionMyPackageReplaced])]
public sealed class ReminderReceiver : BroadcastReceiver
{
    public override void OnReceive(Context? context, Intent? intent)
    {
        if (context is null || intent is null)
            return;

        try
        {
            if (intent.Action == Intent.ActionMyPackageReplaced)
                ReminderAlarms.CancelLegacyActivity(context);

            if (ReminderAlarms.ReadBudgetSettings(context) is not { } settings)
                return;

            var isDelivery = intent.Action == ReminderAlarms.Deliver;
            if (isDelivery && (intent.GetIntExtra("kind", -1) != 0 ||
                intent.GetIntExtra("time", -1) != ReminderAlarms.ToMinutes(settings.Time)))
                return;

            ReminderAlarms.Schedule(context, settings.Time);
            if (isDelivery)
                ReminderAlarms.Show(context, LocalizedText.For(settings.Language));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or Java.Lang.SecurityException)
        {
            System.Diagnostics.Debug.WriteLine(error);
        }
    }
}
