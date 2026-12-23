using MoneyManagement.Core;
using MoneyManagement.Services;
using MoneyManagement.Views;
using static MoneyManagement.Views.Design;
using static MoneyManagement.Views.EditorPage;

namespace MoneyManagement;

public partial class MainPage
{
    private async Task OpenExistingProfileAsync()
    {
        if (syncSession is not { } session)
            return;

        var profile = await syncApi!.LoadProfileAsync(session);
        await ShowSpendingProfileAsync(session, profile, onboarding: false);
    }

    private Task ShowSpendingProfileAsync(SyncSession session, SpendingProfile profile, bool onboarding)
    {
        var bands = SpendingProfileChoices.AgeBands.ToArray();
        var provinces = SpendingProfileChoices.Provinces.ToArray();
        var age = Choices([L["ProfileNoAnswer"], .. bands.Select(AgeBandLabel)], Array.IndexOf(bands, profile.AgeBand) + 1);
        var province = Choices([L["ProfileNoAnswer"], .. provinces], Array.IndexOf(provinces, profile.Province) + 1);

        var editor = new EditorPage(L, L["SyncAccount"], L["ProfileTitle"], L[onboarding ? "ProfileContinue" : "ProfileSave"],
            page => RunSyncOperationAsync(async () =>
            {
                var next = new SpendingProfile(age.SelectedIndex > 0 ? bands[age.SelectedIndex - 1] : null,
                    province.SelectedIndex > 0 ? provinces[province.SelectedIndex - 1] : null);
                if (next != profile)
                {
                    await syncApi!.SaveProfileAsync(session, next);
                    syncStatus = "ProfileSaved";
                }

                await Navigation.PopModalAsync();
            }, page),
            [Copy(L["ProfilePurpose"], 14, Muted), Field(L["ProfileAgeBand"], age), Field(L["ProfileProvince"], province)],
            closeLabel: onboarding ? L["ProfileSkip"] : null);

        return Navigation.PushModalAsync(editor);
    }

    private string AgeBandLabel(string band) => band switch
    {
        "under_18" => L["ProfileUnder18"],
        "65_plus" => "65+",
        _ => band.Replace('_', '–')
    };
}
