using MoneyManagement.Services;

namespace MoneyManagement;

public partial class App : Application
{
    public App()
    {
        InitializeComponent();
        UserAppTheme = AppTheme.Light;
    }

    protected override Window CreateWindow(IActivationState? activationState)
    {
        DeviceServices.CancelLegacyActivityReminder();
        var page = new MainPage();
        var window = new Window(new NavigationPage(page));
        window.SetBinding(Window.TitleProperty, Binding.Create(static (MainPage source) => source.Title, source: page));
        window.Activated += (_, _) => page.OnAppActivated();
        window.Deactivated += (_, _) => page.PauseHouseholdRefresh();
        window.Stopped += (_, _) => page.PauseHouseholdRefresh();
        return window;
    }
}
