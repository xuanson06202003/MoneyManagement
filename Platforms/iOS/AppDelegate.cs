using Foundation;
using MoneyManagement.Services;
using UserNotifications;

namespace MoneyManagement;

[Register("AppDelegate")]
public class AppDelegate : MauiUIApplicationDelegate
{
    private readonly ForegroundNotifications notifications = new();

    protected override MauiApp CreateMauiApp()
    {
        UNUserNotificationCenter.Current.Delegate = notifications;
        return MauiProgram.CreateMauiApp();
    }
}
