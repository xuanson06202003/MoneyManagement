using MoneyManagement.Core;
using MoneyManagement.Views;
using static MoneyManagement.Views.Design;
using static MoneyManagement.Views.EditorPage;

namespace MoneyManagement;

public partial class MainPage
{
    private View SavingsGoalCard()
    {
        var goal = state.Settings.SavingsGoal;
        var title = Heading(L["SavingsGoal"], 19);
        title.VerticalOptions = LayoutOptions.Center;
        var summary = Row(IconTile("trend", Mint, Green, 38), title, "Auto,*");
        var heading = CanManageLedger
            ? Row(summary, Link(goal is null ? L["SetSavingsGoalShort"] : L["Edit"], EditSavingsGoalAsync)) : summary;

        if (goal is null)
            return Card(Stack(8, heading, Copy(L["SavingsGoalIntro"], 13, Muted)), stroke: Line);

        var content = Stack(9, heading,
            Copy(L.Format("SavingsGoalProgress", Amount(goal.Saved), Amount(goal.Target)), 15, Ink, true),
            Meter((double)goal.Progress, Green, Mint));
        if (goal.TargetDate is { } due)
            content.Add(Copy(L.Format("SavingsGoalDate", L.Date(due)), 13, Muted));

        if (goal.Remaining == 0)
        {
            content.Add(Copy(L["SavingsGoalReached"], 14, Green, true));
            return Card(content, stroke: Line);
        }

        content.Add(Copy(L.Format("SavingsGoalRemaining", Amount(goal.Remaining)), 13, Muted));
        var plan = goal.Plan(Today, state.Settings.Currency);
        if (plan is null)
        {
            content.Add(Copy(L["SavingsGoalOverdue"], 13, Red));
            return Card(content, stroke: Line);
        }

        var suggestion = goal.TargetDate is null
            ? L.Format("SavingsGoalExample", Amount(plan.Contribution), plan.Installments)
            : plan.Installments == 1
                ? L.Format("SavingsGoalOnePayment", Amount(plan.Contribution))
                : L.Format("SavingsGoalWeekly", Amount(plan.Contribution), plan.Installments);
        content.Add(Card(Stack(5, Copy(suggestion, 15, Green, true),
            Copy(L["SavingsGoalAction"], 13, Green)), Mint, 14, new Thickness(12)));
        return Card(content, stroke: Line);
    }

    private Task EditSavingsGoalAsync()
    {
        var goal = state.Settings.SavingsGoal;
        var target = AmountInput(goal?.Target, L["SavingsGoalTarget"]);
        var saved = AmountInput(goal?.Saved, L["SavingsGoalSaved"], L["SavingsGoalSavedHint"]);
        var chosenDate = goal?.TargetDate ?? Today;
        var useDate = new Switch { IsToggled = goal?.TargetDate.HasValue == true, OnColor = Purple };
        var date = DateInput(L, chosenDate, allowFuture: true);
        date.MinimumDate = (chosenDate < Today ? chosenDate : Today).ToDateTime(TimeOnly.MinValue);
        var dateField = Field(L["SavingsGoalDateLabel"], date);
        dateField.IsVisible = useDate.IsToggled;
        useDate.Toggled += (_, args) => dateField.IsVisible = args.Value;

        View[] fields = [target, saved, SwitchField(L["SavingsGoalAddDate"], useDate), dateField];

        return Navigation.PushModalAsync(new EditorPage(L, L.Upper("SavingsGoal"),
            goal is null ? L["SetSavingsGoal"] : L["EditSavingsGoal"], L["SaveSavingsGoal"], async editor =>
            {
                if (!target.TryRead(out var targetAmount))
                {
                    editor.ShowError(L["SavingsGoalTargetInvalid"]);
                    return;
                }

                var savedAmount = 0m;
                if (!saved.IsBlank && !saved.TryRead(out savedAmount, allowZero: true))
                {
                    editor.ShowError(L["SavingsGoalSavedInvalid"]);
                    return;
                }

                DateOnly? targetDate = useDate.IsToggled && date.Date is { } selectedDate
                    ? DateOnly.FromDateTime(selectedDate) : null;
                if (useDate.IsToggled && (targetDate is null || (targetDate < Today && targetDate != goal?.TargetDate)))
                {
                    editor.ShowError(L["SavingsGoalDateInvalid"]);
                    return;
                }

                var settings = state.Settings with { SavingsGoal = new SavingsGoal(targetAmount, savedAmount, targetDate) };
                await SaveEditorAsync(editor, state with { Settings = settings });
            }, fields, goal is null ? null : DeleteSavingsGoalAsync));
    }

    private async Task DeleteSavingsGoalAsync()
    {
        var editor = Navigation.ModalStack.LastOrDefault() as EditorPage;
        if (editor is null || !await editor.DisplayAlertAsync(L["DeleteSavingsGoal"], L["DeleteSavingsGoalPrompt"],
                L["Delete"], L["Keep"]))
            return;

        await SaveEditorAsync(editor, state with { Settings = state.Settings with { SavingsGoal = null } });
    }
}
