using MoneyManagement.Core;
using MoneyManagement.Views;
using static MoneyManagement.Views.Design;

namespace MoneyManagement;

public partial class MainPage
{
    private static readonly Color[] SpendingColors =
    [
        Color.FromArgb("#6042B8"), Color.FromArgb("#268479"), Color.FromArgb("#DB8D38"),
        Color.FromArgb("#467BBC"), Color.FromArgb("#B95974"), Color.FromArgb("#798436"),
        Color.FromArgb("#74748D"), Color.FromArgb("#99659C"), Color.FromArgb("#BA624D")
    ];

    private string CategoryLabel(string key) => state.Settings.SpendingGroups?
        .SelectMany(group => group.Categories).FirstOrDefault(category => category.Key == key)?.Name
        ?? EntryCategory.Label(L, key);

    private string GroupName(SpendingGroup group) => group.Name ?? L[group.Id];

    private Task OpenSpendingAnalysisAsync(IEnumerable<LedgerEntry> entries)
    {
        var display = Stack(13);
        var options = Action(L["CustomizeChart"], () => CustomizeChartAsync(Refresh), Lavender, Purple);
        options.IsVisible = CanManageLedger;
        var filters = ledgerFilter.HasDetails ? Copy(FilterDetails(), 13, Muted) : null;
        View[] content = filters is null ? [options, display] : [filters, options, display];
        Refresh();
        return Navigation.PushModalAsync(new EditorPage(L, L.Format("MonthHeading", viewedMonth),
            L["SpendingAnalysis"], content));

        void Refresh()
        {
            display.Children.Clear();
            var layout = SpendingGroups.For(state);
            var totals = SpendingGroups.Analyse(entries, layout);
            var total = totals.Sum(group => group.Amount);
            if (total <= 0)
            {
                var message = entries.Any(entry => entry.Kind == EntryKind.Expense)
                    ? "ChartEmptySelection" : ledgerFilter.HasDetails ? "NoMatchingExpenses" : "NoExpensesThisMonth";
                display.Add(Card(Copy(L[message], 14, Muted), stroke: Line));
                return;
            }

            var colors = layout.Select((group, index) => (group.Id, Color: SpendingColors[index % SpendingColors.Length]))
                .ToDictionary(item => item.Id, item => item.Color);
            var ring = new GraphicsView
            {
                Drawable = new SpendingChart(totals.Select(item =>
                    new ChartSlice(colors[item.Group.Id], (double)(item.Amount / total))).ToArray()),
                HeightRequest = 230,
                InputTransparent = true
            };
            var amount = Copy(Amount(total), 24, Ink, true);
            amount.HorizontalTextAlignment = TextAlignment.Center;
            var label = Copy(L["ChartTotal"], 12, Muted, true);
            label.HorizontalTextAlignment = TextAlignment.Center;
            var center = Stack(1, label, amount);
            center.WidthRequest = 145;
            center.HorizontalOptions = center.VerticalOptions = LayoutOptions.Center;
            display.Add(Card(new Grid { Children = { ring, center } }, stroke: Line));

            foreach (var group in totals.OrderByDescending(item => item.Amount))
                display.Add(SpendingGroupCard(group, total, colors[group.Group.Id]));
        }
    }

    private View SpendingGroupCard(GroupSpending item, decimal total, Color color)
    {
        var name = GroupName(item.Group);
        var share = (item.Amount / total).ToString("P1", L.Culture);
        var title = Copy(name, 16, Ink, true);
        var dot = Card(new ContentView(), color, 5, 0);
        dot.WidthRequest = dot.HeightRequest = 10;
        dot.VerticalOptions = LayoutOptions.Center;
        var values = Stack(1, Copy(Amount(item.Amount), 15, Ink, true), Copy(share, 12, Muted));
        foreach (var label in values.Children.OfType<Label>())
            label.HorizontalTextAlignment = TextAlignment.End;

        var detail = Stack(6);
        detail.Padding = new Thickness(20, 2, 0, 0);
        foreach (var category in item.Categories)
        {
            var row = Row(Copy("•  " + CategoryLabel(category.Category), 14, Muted),
                Copy(Amount(category.Amount), 14, Ink));
            detail.Add(row);
        }

        var arrow = Copy("⌄", 15, Purple);
        arrow.VerticalOptions = LayoutOptions.Center;
        var heading = Row(Row(dot, title, "Auto,*", 8), Row(values, arrow, "Auto,Auto"), spacing: 8);
        var description = L.Format("ChartGroupAccessibility", name, Amount(item.Amount), share);
        var header = HitRow(heading, description, () =>
        {
            detail.IsVisible = !detail.IsVisible;
            arrow.Text = detail.IsVisible ? "⌄" : "›";
            return Task.CompletedTask;
        });
        return Card(Stack(6, header, detail), White, 17, new Thickness(13, 7), Line);
    }

    private Task CustomizeChartAsync(System.Action refresh)
    {
        var groups = SpendingGroups.For(state).ToList();
        var cardList = Stack(10);
        var expanded = new HashSet<string>();
        EditorPage? editor = null;

        View[] fields = [Copy(L["ChartCustomizeHint"], 13, Muted), cardList,
            Action(L["AddChartGroup"], AddGroupAsync, Lavender, Purple)];
        editor = new EditorPage(L, L.Upper("SpendingAnalysis"), L["CustomizeChart"], L["SaveChart"], async page =>
        {
            if (await SaveEditorAsync(page, state with { Settings = state.Settings with { SpendingGroups = groups.ToArray() } }))
                refresh();
        }, fields);

        RenderGroups();
        return Navigation.PushModalAsync(editor);

        void RenderGroups()
        {
            cardList.Children.Clear();
            for (var index = 0; index < groups.Count; index++)
                cardList.Add(BuildGroup(index));
        }

        View BuildGroup(int index)
        {
            var group = groups[index];
            var name = GroupName(group);
            var open = expanded.Contains(group.Id);
            var expand = Action((open ? "⌄  " : "›  ") + name, () =>
            {
                if (!expanded.Add(group.Id))
                    expanded.Remove(group.Id);
                RenderGroups();
                return Task.CompletedTask;
            }, Lavender, Purple, 44);
            SemanticProperties.SetDescription(expand, name);
            var include = new Switch { IsToggled = group.Included, OnColor = Purple };
            SemanticProperties.SetDescription(include, L.Format("ChartInclude", name));
            include.Toggled += (_, args) => groups[index] = groups[index] with { Included = args.Value };

            var card = Stack(8, Row(expand, include));
            if (open)
            {
                foreach (var category in group.Categories)
                {
                    var categoryName = category.Name ?? CategoryLabel(category.Key);
                    var checkbox = new CheckBox { IsChecked = category.Included, Color = Purple };
                    SemanticProperties.SetDescription(checkbox, L.Format("ChartInclude", categoryName));
                    checkbox.CheckedChanged += (_, args) =>
                    {
                        var current = groups[index];
                        groups[index] = current with { Categories = current.Categories.Select(item =>
                            item.Key == category.Key ? item with { Included = args.Value } : item).ToArray() };
                    };
                    var label = Copy(categoryName, 14);
                    label.VerticalOptions = LayoutOptions.Center;
                    var row = Row(Row(checkbox, label, "Auto,*", 4),
                        Link(L["MoveChartCategory"], () => MoveCategoryAsync(index, category.Key, categoryName)), spacing: 6);
                    card.Add(row);
                }

                card.Add(Row(Link(L["RenameChartGroup"], () => RenameGroupAsync(index)),
                    Link(L["AddChartCategory"], () => AddCategoryAsync(index)), "*,*", 6));
            }

            return Card(card, stroke: Line);
        }

        async Task<string?> ReadNameAsync(string title, IEnumerable<string> existing, string initialValue = "")
        {
            var value = await editor!.DisplayPromptAsync(title, L["ChartNameHint"], L["SaveChart"], L["Cancel"],
                maxLength: 32, initialValue: initialValue);
            if (value is null)
                return null;
            var name = value.Trim();
            if (name.Length == 0 || existing.Contains(name, StringComparer.Create(L.Culture, ignoreCase: true)))
            {
                await editor.DisplayAlertAsync(title, L["ChartNameInvalid"], L["Close"]);
                return null;
            }
            return name;
        }

        async Task AddGroupAsync()
        {
            var name = await ReadNameAsync(L["AddChartGroup"], groups.Select(GroupName));
            if (name is null)
                return;

            var group = new SpendingGroup($"custom-{Guid.NewGuid():N}", name, []);
            groups.Add(group);
            expanded.Add(group.Id);
            RenderGroups();
        }

        async Task RenameGroupAsync(int index)
        {
            var current = groups[index];
            var name = await ReadNameAsync(L["RenameChartGroup"], groups.Where(group => group.Id != current.Id)
                .Select(GroupName), GroupName(current));
            if (name is null)
                return;

            groups[index] = current with { Name = name };
            RenderGroups();
        }

        async Task AddCategoryAsync(int groupIndex)
        {
            var existing = groups.SelectMany(group => group.Categories)
                .Select(category => category.Name ?? CategoryLabel(category.Key));
            var name = await ReadNameAsync(L["AddChartCategory"], existing);
            if (name is null)
                return;

            var current = groups[groupIndex];
            groups[groupIndex] = current with { Categories = [.. current.Categories,
                new SpendingSubcategory($"custom-{Guid.NewGuid():N}", name)] };
            RenderGroups();
        }

        async Task MoveCategoryAsync(int fromIndex, string key, string name)
        {
            var targets = groups.Where((_, index) => index != fromIndex).ToArray();
            var options = targets.Select(GroupName).ToArray();
            var choice = await editor!.DisplayActionSheetAsync(name, L["Cancel"], null, options);
            var target = Array.IndexOf(options, choice);
            if (target < 0)
                return;

            var toIndex = groups.FindIndex(group => group.Id == targets[target].Id);
            var sourceGroup = groups[fromIndex];
            var targetGroup = groups[toIndex];
            var category = sourceGroup.Categories.Single(item => item.Key == key);
            groups[fromIndex] = sourceGroup with { Categories = sourceGroup.Categories.Where(item => item.Key != key).ToArray() };
            groups[toIndex] = targetGroup with { Categories = [.. targetGroup.Categories, category] };
            RenderGroups();
        }
    }
}
