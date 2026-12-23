using MoneyManagement.Services;
using MoneyManagement.Views;
using static MoneyManagement.Views.Design;
using static MoneyManagement.Views.EditorPage;

namespace MoneyManagement;

public partial class MainPage
{
    private Task OpenHouseholdJoinAsync()
    {
        if (syncSession is not null || syncBusy || restoringLedger)
            return Task.CompletedTask;

        var code = TextInput(L["HouseholdCode"], max: 32);
        code.IsSpellCheckEnabled = false;
        code.IsTextPredictionEnabled = false;
        var name = TextInput(L["HouseholdDeviceName"], DeviceInfo.Current.Model, max: 64);
        var title = L["HouseholdJoin"];
        var page = new EditorPage(L, L["SyncAccount"], title, title, editor => RunSyncOperationAsync(async () =>
        {
            if (code.Text?.Trim() is not { Length: 32 } value || !value.All(char.IsAsciiHexDigit) ||
                name.Text?.Trim() is not { Length: > 0 and <= 64 } label)
            {
                editor.ShowError(L["HouseholdInvalidCode"]);
                return;
            }

            SyncSession session;
            try
            {
                session = await syncApi!.JoinAsync(new JoinDevice(value, label));
            }
            catch (HttpRequestException error) when (error.StatusCode == System.Net.HttpStatusCode.Unauthorized)
            {
                editor.ShowError(L["HouseholdInvalidCode"]);
                return;
            }

            var ledger = store.LoadSyncLedger(syncApi.Scope, session.DeviceId!.Value, state.Settings.Language);
            await SecureStorage.Default.SetAsync(SyncSessionKey, System.Text.Json.JsonSerializer.Serialize(session,
                SyncJson.Default.SyncSession));
            OpenSyncAccount(session, ledger);
            code.Text = "";
            await Navigation.PopModalAsync();
            await SyncNowAsync();
            await UpdateBudgetReminderAsync(requestPermission: false);
        }, editor), [Field(L["HouseholdCode"], code), Field(L["HouseholdDeviceName"], name)]);
        return Navigation.PushModalAsync(page);
    }

    private Task OpenHouseholdDevicesAsync() => RunSyncOperationAsync(async () =>
    {
        if (syncSession is not { IsContributor: false } owner)
            return;

        var list = Stack(8);
        EditorPage? page = null;
        page = new EditorPage(L, L["SyncAccount"], L["HouseholdDevices"],
            [Copy(L["HouseholdInviteHint"], 14, Muted),
                Action(L["HouseholdInvite"], CreateInviteAsync), list]);
        await RefreshDevicesAsync();
        await Navigation.PushModalAsync(page);

        async Task RefreshDevicesAsync()
        {
            var devices = await syncApi!.ListDevicesAsync(owner);
            list.Children.Clear();
            if (devices.Length == 0)
                list.Add(Copy(L["HouseholdEmpty"], 14, Muted));
            foreach (var device in devices)
            {
                list.Add(Card(Row(Copy(device.Label, 15, Ink, true),
                    Link(L["HouseholdRevoke"], () => RevokeAsync(device))), stroke: Line));
            }
        }

        Task RevokeAsync(DeviceAccess device) => RunSyncOperationAsync(async () =>
        {
            if (!await page!.DisplayAlertAsync(L["HouseholdRevoke"], L.Format("HouseholdRevokeHint", device.Label),
                L["HouseholdRevoke"], L["Cancel"]))
                return;

            await syncApi!.RevokeDeviceAsync(owner, device.DeviceId);
            await RefreshDevicesAsync();
        }, page);

        Task CreateInviteAsync() => RunSyncOperationAsync(async () =>
        {
            await SyncNowAsync();
            if (syncLedger is { Revision: null } ledger)
            {
                SaveSyncLedger(ledger.Edit(ledger.State));
                await SyncNowAsync();
            }

            if (syncLedger?.SyncedRevision is null)
            {
                page!.ShowError(L["SyncFailed"]);
                return;
            }

            var invite = await syncApi!.InviteAsync(owner);
            if (await page!.DisplayAlertAsync(L["HouseholdCode"], invite.Code, L["HouseholdCopyCode"], L["Close"]))
                await Clipboard.Default.SetTextAsync(invite.Code);
        }, page);
    });

    private Task OpenOwnerPasswordAsync()
    {
        if (syncSession is not { IsContributor: false } owner)
            return Task.CompletedTask;

        var current = PasswordInput();
        var next = PasswordInput();
        var title = L["HouseholdPassword"];
        var page = new EditorPage(L, L["SyncAccount"], title, L["Set"], editor => RunSyncOperationAsync(async () =>
        {
            if (current.Text is not { Length: > 0 and <= 128 } oldPassword ||
                next.Text is not { Length: >= 15 and <= 128 } newPassword || oldPassword == newPassword)
            {
                editor.ShowError(L["HouseholdPasswordInvalid"]);
                return;
            }

            await syncApi!.ChangePasswordAsync(owner, new ChangeOwnerPassword(oldPassword, newPassword));
            current.Text = "";
            next.Text = "";
            await Navigation.PopModalAsync();
            syncStatus = "HouseholdPasswordChanged";
        }, editor, credentialEntry: true),
            [Copy(L["HouseholdPasswordHint"], 14, Muted), Field(L["HouseholdCurrentPassword"], current),
                Field(L["HouseholdNewPassword"], next)]);
        return Navigation.PushModalAsync(page);
    }
}
