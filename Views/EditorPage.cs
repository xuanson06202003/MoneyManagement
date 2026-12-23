using MoneyManagement.Core;
using static MoneyManagement.Views.Design;

namespace MoneyManagement.Views;

internal sealed class EditorPage : ContentPage
{
    private readonly Label error = Copy("", 13, Red, true);

    public EditorPage(LocalizedText localization, string section, string title, IEnumerable<View> fields)
        : this(localization, section, title, null, null, fields) { }

    public EditorPage(LocalizedText localization, string section, string title, string? saveLabel, Func<EditorPage, Task>? save,
        IEnumerable<View> fields, Func<Task>? delete = null, string? closeLabel = null)
    {
        BackgroundColor = Canvas;
        SafeAreaEdges = SafeAreaEdges.All;
        Title = title;
        NavigationPage.SetHasNavigationBar(this, false);

        var heading = Row(Caption(section, Purple), Link(closeLabel ?? localization["Close"], () => Navigation.PopModalAsync()));
        var body = Stack(15, heading, Heading(title, 30));
        foreach (var field in fields)
            body.Add(field);
        if (saveLabel is not null && save is not null)
        {
            body.Add(error);
            body.Add(Action(saveLabel, () => save(this)));
        }
        if (delete is not null)
            body.Add(Action(localization["Delete"], delete, Rose, Red));
        error.IsVisible = false;
        SemanticProperties.SetHeadingLevel((Label)body.Children[1], SemanticHeadingLevel.Level1);
        body.Padding = new Thickness(20, 15, 20, 28);
        body.MaximumWidthRequest = 620;
        var scroll = new ScrollView { Content = new Grid { Children = { body } } };
        body.HorizontalOptions = LayoutOptions.Center;
        scroll.SizeChanged += (_, _) => body.WidthRequest = Math.Min(620, scroll.Width);
        Content = scroll;
    }

    public void ShowError(string message)
    {
        error.Text = message;
        error.IsVisible = true;
        SemanticScreenReader.Announce(message);
    }

    public void ClearError() => error.IsVisible = false;

    public static View Field(string name, View input, string? help = null)
    {
        SemanticProperties.SetDescription(input, name);
        var field = Stack(3, Copy(name, 14, Ink, true),
            Card(input, White, 13, new Thickness(9, 2), Line));
        if (help is not null)
            field.Add(Copy(help, 12, Muted));
        return field;
    }

    public static Entry TextInput(string placeholder, string? text = null, Keyboard? keyboard = null, int max = 70) =>
        new()
        {
            Text = text, Placeholder = placeholder, PlaceholderColor = Muted, Keyboard = keyboard ?? Keyboard.Text,
            TextColor = Ink, BackgroundColor = Colors.Transparent, FontSize = 16, MaxLength = max, HeightRequest = 46
        };

    public static Picker Choices(string[] options, int selected) => new()
    {
        ItemsSource = options, SelectedIndex = selected, TextColor = Ink,
        BackgroundColor = Colors.Transparent, HeightRequest = 46
    };

    public static DatePicker DateInput(LocalizedText localization, DateOnly day, bool allowFuture) => new()
    {
        MinimumDate = new DateTime(1900, 1, 1), MaximumDate = allowFuture ? new DateTime(2099, 12, 31) : DateTime.Today,
        Date = day.ToDateTime(TimeOnly.MinValue), TextColor = Ink, Format = localization.DatePattern, HeightRequest = 46
    };
}
