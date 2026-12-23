using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using MoneyManagement.Core;
using MoneyManagement.Services;
using MoneyManagement.Views;
using static MoneyManagement.Views.Design;
using static MoneyManagement.Views.EditorPage;

namespace MoneyManagement;

public partial class MainPage
{
    private readonly LedgerSyncApi? syncApi = LedgerSyncApi.FromBuild();
    private SyncSession? syncSession;
    private SyncLedger? syncLedger;
    private bool syncBusy;
    private Task? cloudBackup;
    private string? syncStatus;
    private IDispatcherTimer? householdRefreshTimer;
    private bool CanManageLedger => syncSession?.IsContributor != true;
    private AppLanguage DisplayLanguage => CanManageLedger ? state.Settings.Language :
        (AppLanguage)Preferences.Default.Get("money.household.language", (int)state.Settings.Language);
    private string SyncSessionKey => $"money-sync.{syncApi!.Scope}";

    private void OnConnectivityChanged(object? sender, ConnectivityChangedEventArgs args)
    {
        if (args.NetworkAccess == NetworkAccess.Internet)
            Dispatcher.Dispatch(() => QueueCloudBackup(pull: true));
    }

    private void StartHouseholdRefresh()
    {
        if (householdRefreshTimer is null)
        {
            householdRefreshTimer = Dispatcher.CreateTimer();
            householdRefreshTimer.Interval = TimeSpan.FromSeconds(30);
            householdRefreshTimer.Tick += (_, _) => QueueCloudBackup(pull: true);
        }
        householdRefreshTimer.Start();
        QueueCloudBackup(pull: true);
    }

    internal void PauseHouseholdRefresh() => householdRefreshTimer?.Stop();

    private void QueueCloudBackup(bool pull = false)
    {
        if (!restoringLedger && !syncBusy && cloudBackup is not { IsCompleted: false } &&
            syncSession is not null && (pull || syncLedger?.HasPendingChanges == true))
            cloudBackup = BackUpPendingLedgerAsync(pull);
    }

    private async Task BackUpPendingLedgerAsync(bool pull)
    {
        await Task.Delay(400);
        if (syncBusy || syncSession is not { } session || (syncStatus == "SyncExpired" && !session.IsContributor))
            return;

        var prior = state;
        try
        {
            if (pull && Navigation.ModalStack.Count > 0)
            {
                if (session.IsContributor)
                    await syncApi!.CheckSessionAsync(session);
                return;
            }
            await SyncHouseholdAsync(interactive: false, pull);
        }
        catch (HttpRequestException error) when (error.StatusCode == HttpStatusCode.Unauthorized)
        {
            if (session.IsContributor)
                await EndRevokedDeviceAsync();
            else
                syncStatus = "SyncExpired";
        }
        catch (Exception error) when (error is HttpRequestException or OperationCanceledException or
            IOException or UnauthorizedAccessException or JsonException)
        {
            if (syncLedger?.HasPendingChanges == true)
                syncStatus = "SyncPending";
        }

        if (!syncBusy && (!ReferenceEquals(prior, state) || selected == Tab.Settings))
            Render();
    }

    private async Task<bool> RestoreSyncAccountAsync()
    {
        if (syncApi is null)
            return false;

        if (!Preferences.Default.ContainsKey(SyncSessionKey))
        {
            SecureStorage.Default.Remove(SyncSessionKey);
            Preferences.Default.Set(SyncSessionKey, true);
            return false;
        }

        var json = await SecureStorage.Default.GetAsync(SyncSessionKey);
        if (json is null || JsonSerializer.Deserialize(json, SyncJson.Default.SyncSession) is not { IsValid: true } saved)
            return false;

        var ledger = store.LoadSyncLedger(syncApi.Scope, saved.DeviceId ?? saved.UserId, state.Settings.Language);
        OpenSyncAccount(saved, ledger);
        return true;
    }

    private View SyncAccountCard()
    {
        var content = Stack(8, Heading(L["SyncAccount"], 19));
        if (syncSession is null)
        {
            content.Add(Action(L["SyncSignIn"], () => OpenCredentialsAsync(register: false), Lavender, Purple));
            content.Add(Link(L["SyncRegister"], () => OpenCredentialsAsync(register: true)));
            content.Add(Link(L["HouseholdJoin"], OpenHouseholdJoinAsync));
        }
        else
        {
            content.Add(Copy(syncSession.Username, 15, Ink, true));
            content.Add(Copy(L[CanManageLedger ? "HouseholdOwner" : "HouseholdContributor"], 13, Muted));
            if (syncSession.IsExpired || syncStatus == "SyncExpired")
            {
                if (CanManageLedger)
                    content.Add(Action(L["SyncSignIn"], () => OpenCredentialsAsync(register: false), Lavender, Purple));
            }
            else
            {
                content.Add(Action(L["SyncNow"], () => RunSyncOperationAsync(SyncNowAsync), Lavender, Purple));
                if (CanManageLedger)
                {
                    if (syncLedger?.Revision is null)
                        content.Add(Link(L["SyncCopyDevice"], () => RunSyncOperationAsync(CopyDeviceLedgerAsync)));
                    content.Add(Link(L["HouseholdDevices"], OpenHouseholdDevicesAsync));
                    content.Add(Link(L["HouseholdPassword"], OpenOwnerPasswordAsync));
                    content.Add(Link(L["ProfileTitle"], () => RunSyncOperationAsync(OpenExistingProfileAsync)));
                    content.Add(Link(L["SyncDeleteAccount"], OpenDeleteAccountAsync));
                }
            }

            content.Add(Link(L["SyncSignOut"], () => RunSyncOperationAsync(SignOutAsync)));
        }

        var message = syncStatus ?? (syncLedger?.HasPendingChanges == true ? "SyncPending" : null);
        if (message is not null)
            content.Add(Copy(L[message], 13, Muted));
        return Card(content, stroke: Line);
    }

    private Task OpenCredentialsAsync(bool register)
    {
        if (syncBusy || restoringLedger)
            return Task.CompletedTask;

        var username = TextInput(L["SyncUsername"], syncSession?.Username, max: 32);
        username.IsSpellCheckEnabled = false;
        username.IsTextPredictionEnabled = false;
        username.IsEnabled = syncSession is null;
        var password = PasswordInput();
        var title = L[register ? "SyncRegister" : "SyncSignIn"];
        var page = new EditorPage(L, L["SyncAccount"], title, title,
            editor => RunSyncOperationAsync(async () =>
            {
                var name = username.Text?.Trim();
                if (name is not { Length: >= 3 and <= 32 } || !name.All(c => char.IsAsciiLetterOrDigit(c) || c == '_') ||
                    password.Text is not { Length: > 0 and <= 128 } secret || (register && secret.Length < 15))
                {
                    editor.ShowError(L[register ? "SyncRegisterHint" : "SyncCredentialsInvalid"]);
                    return;
                }

                var signedIn = await syncApi!.SignInAsync(new SyncCredentials(name, secret), register);
                if (syncSession is { } current && current.UserId != signedIn.UserId)
                {
                    await syncApi.SignOutAsync(signedIn);
                    editor.ShowError(L["SyncAccountMismatch"]);
                    return;
                }

                var ledger = store.LoadSyncLedger(syncApi.Scope, signedIn.UserId, state.Settings.Language);
                await SecureStorage.Default.SetAsync(SyncSessionKey, JsonSerializer.Serialize(signedIn, SyncJson.Default.SyncSession));
                OpenSyncAccount(signedIn, ledger);
                password.Text = "";
                await Navigation.PopModalAsync();
                try
                {
                    if (register)
                        await ShowSpendingProfileAsync(signedIn, SpendingProfile.Empty, onboarding: true);
                    else
                        await SyncNowAsync();
                }
                finally { await UpdateBudgetReminderAsync(requestPermission: false); }
            }, editor, credentialEntry: true),
            [Field(L["SyncUsername"], username), Field(L["SyncPassword"], password, register ? L["SyncRegisterHint"] : null)]);
        return Navigation.PushModalAsync(page);
    }

    private Task OpenDeleteAccountAsync()
    {
        if (syncBusy || syncSession is not { } current)
            return Task.CompletedTask;

        var password = PasswordInput();
        var title = L["SyncDeleteAccount"];
        var page = new EditorPage(L, L["SyncAccount"], title, title,
            editor => RunSyncOperationAsync(async () =>
            {
                if (password.Text is not { Length: > 0 and <= 128 } secret)
                {
                    editor.ShowError(L["SyncCredentialsInvalid"]);
                    return;
                }

                await syncApi!.DeleteAccountAsync(current, secret);
                password.Text = "";
                await Navigation.PopModalAsync();
                try { store.DeleteSyncLedger(syncApi.Scope, current.UserId); }
                finally { await CloseSyncAccountAsync(); }
                syncStatus = "SyncDeleted";
            }, editor, credentialEntry: true),
            [Copy(L["SyncDeleteHint"], 14, Muted), Field(L["SyncPassword"], password)]);
        return Navigation.PushModalAsync(page);
    }

    private Entry PasswordInput()
    {
        var password = TextInput(L["SyncPassword"], max: 128);
        password.IsPassword = true;
        password.IsSpellCheckEnabled = false;
        password.IsTextPredictionEnabled = false;
        return password;
    }

    private async Task CopyDeviceLedgerAsync()
    {
        if (syncLedger is not { Revision: null } ledger)
            return;

        var device = store.Load();
        if (!device.HasMoneyData && device.Settings.SpendingGroups is null && device.Skips.Count == 0)
        {
            syncStatus = "SyncDeviceEmpty";
            return;
        }

        if (!await DisplayAlertAsync(L["SyncCopyDevice"], L["SyncCopyHint"], L["SyncCopyDevice"], L["Cancel"]))
            return;

        SaveSyncLedger(ledger.Edit(device));
        try { await SyncNowAsync(); }
        finally { await UpdateBudgetReminderAsync(requestPermission: false); }
    }

    private Task SyncNowAsync() => SyncHouseholdAsync(interactive: true, pull: true);

    private async Task SyncHouseholdAsync(bool interactive, bool pull)
    {
        if (syncSession is not { } session || syncLedger is null)
            return;

        if (session.IsExpired)
        {
            if (session.IsContributor)
                await EndRevokedDeviceAsync();
            else
                syncStatus = "SyncExpired";
            return;
        }

        var previousSettings = state.Settings;
        try
        {
            if (session.IsContributor)
                await SyncContributorAsync(session, pull, interactive);
            else
                await SyncOwnerAsync(session, pull, interactive);
        }
        finally
        {
            var currentSettings = state.Settings;
            if (!session.IsContributor &&
                (previousSettings.BudgetReminder != currentSettings.BudgetReminder ||
                 previousSettings.BudgetTime != currentSettings.BudgetTime ||
                 previousSettings.MonthlyLimit.HasValue != currentSettings.MonthlyLimit.HasValue ||
                 previousSettings.Language != currentSettings.Language))
                await UpdateBudgetReminderAsync(requestPermission: false);
        }
    }

    private async Task SyncOwnerAsync(SyncSession session, bool pull, bool interactive)
    {
        for (var attempt = 0; attempt < 6 && (interactive || !syncBusy); attempt++)
        {
            var local = syncLedger!;
            if (pull)
            {
                var remote = await syncApi!.DownloadAsync(session);
                if (!interactive && (syncBusy || Navigation.ModalStack.Count > 0))
                    return;

                local = syncLedger!;
                if (local.Revision == remote?.Revision || !local.HasPendingChanges)
                {
                    if (remote is not null && (local.Revision != remote.Revision || local.SyncedState is null ||
                        local.HasPendingChanges))
                        SaveRemoteSnapshot(remote);
                    syncStatus = "SyncComplete";
                    return;
                }

                if (remote?.Revision != local.SyncedRevision)
                {
                    var baseline = local.SyncedState ?? (local.SyncedRevision is null ? new FinanceState() : null);
                    if (baseline is null || remote is null || LedgerMerge.Combine(baseline, local.State, remote.Ledger) is not { } merged)
                    {
                        syncStatus = "SyncConflict";
                        if (interactive)
                            await ResolveSyncConflictAsync(session, local, remote);
                        return;
                    }

                    local = new SyncLedger(merged, Guid.NewGuid(), remote.Revision, remote.Ledger);
                    SaveSyncLedger(local);
                }
            }

            if (!local.HasPendingChanges)
                return;

            if (await TryUploadOwnerAsync(session, local, local.SyncedRevision))
            {
                syncStatus = syncLedger!.HasPendingChanges ? "SyncPending" : "SyncComplete";
                if (!syncLedger.HasPendingChanges)
                    return;
                pull = false;
            }
            else
                pull = true;
        }

        if (syncLedger?.HasPendingChanges == true)
            syncStatus = "SyncPending";
    }

    private async Task SyncContributorAsync(SyncSession session, bool pull, bool interactive)
    {
        for (var attempt = 0; attempt < 6 && (interactive || !syncBusy); attempt++)
        {
            var local = syncLedger!;
            if (!local.HasPendingChanges)
            {
                if (!pull || await syncApi!.DownloadAsync(session) is not { } latest ||
                    (!interactive && (syncBusy || Navigation.ModalStack.Count > 0)))
                    return;

                if (syncLedger!.HasPendingChanges)
                    continue;
                if (syncLedger.Revision != latest.Revision || syncLedger.SyncedState is null)
                    SaveRemoteSnapshot(latest);
                syncStatus = "SyncComplete";
                return;
            }

            var baseIds = SyncedEntryIds(local);
            var batch = local.State.Entries.Where(entry => !baseIds.Contains(entry.Id)).Take(100).ToArray();
            if (batch.Length == 0)
            {
                syncStatus = "SyncConflict";
                return;
            }

            var remote = await syncApi!.AppendEntriesAsync(session, new AppendEntries(local.State.Settings.Currency, batch));
            if (remote is null)
            {
                syncStatus = "SyncConflict";
                return;
            }

            local = syncLedger!;
            baseIds.UnionWith(remote.Ledger.Entries.Select(entry => entry.Id));
            var pending = local.State.Entries.Where(entry => !baseIds.Contains(entry.Id)).ToArray();
            if (pending.Length == 0)
            {
                SaveRemoteSnapshot(remote);
                syncStatus = "SyncComplete";
                return;
            }

            var combined = remote.Ledger with { Entries = [.. pending, .. remote.Ledger.Entries] };
            SaveSyncLedger(new SyncLedger(combined, Guid.NewGuid(), remote.Revision, remote.Ledger));
            syncStatus = "SyncPending";
        }
    }

    private static HashSet<Guid> SyncedEntryIds(SyncLedger ledger) =>
        (ledger.SyncedState?.Entries ?? []).Select(entry => entry.Id).ToHashSet();

    private void SaveRemoteSnapshot(RemoteLedger remote) =>
        SaveSyncLedger(new SyncLedger(remote.Ledger, remote.Revision, remote.Revision, remote.Ledger));

    private async Task ResolveSyncConflictAsync(SyncSession current, SyncLedger local, RemoteLedger? remote)
    {
        var keepDevice = L["SyncUseDevice"];
        var useServer = L["SyncUseServer"];
        string[] choices = remote is null ? [keepDevice] : [keepDevice, useServer];
        var choice = await DisplayActionSheetAsync(L["SyncConflict"], L["Cancel"], null, choices);
        if (choice == keepDevice && await DisplayAlertAsync(keepDevice, L["SyncReplaceServer"], keepDevice, L["Cancel"]))
        {
            syncStatus = await TryUploadOwnerAsync(current, local, remote?.Revision) ? "SyncComplete" : "SyncConflict";
        }
        else if (choice == useServer && remote is not null &&
            await DisplayAlertAsync(useServer, L["SyncReplaceDevice"], useServer, L["Cancel"]))
        {
            SaveRemoteSnapshot(remote);
            syncStatus = "SyncComplete";
        }
        else
            syncStatus = "SyncConflict";
    }

    private async Task<bool> TryUploadOwnerAsync(SyncSession current, SyncLedger local, Guid? expected)
    {
        var revision = local.Revision ?? throw new InvalidOperationException("Missing local revision.");
        if (!await syncApi!.UploadAsync(current, new LedgerUpload(revision, expected, local.State)))
            return false;

        SaveSyncLedger(syncLedger! with { SyncedRevision = revision, SyncedState = local.State });
        return true;
    }

    private async Task EndRevokedDeviceAsync()
    {
        if (syncSession?.IsContributor != true)
            return;
        while (Navigation.ModalStack.Count > 0)
            await Navigation.PopModalAsync(animated: false);
        await CloseSyncAccountAsync();
        syncStatus = "HouseholdRevoked";
        Render();
    }

    private async Task SignOutAsync()
    {
        if (syncSession is not { } current)
            return;

        if (syncLedger?.HasPendingChanges == true && !await DisplayAlertAsync(L["SyncSignOut"], L["SyncSignOutHint"],
            L["SyncSignOut"], L["Cancel"]))
            return;

        await CloseSyncAccountAsync();
        if (!current.IsExpired)
        {
            try { await syncApi!.SignOutAsync(current); }
            catch (Exception error) when (error is HttpRequestException or OperationCanceledException) { }
        }
    }

    private async Task CloseSyncAccountAsync()
    {
        var device = syncSession?.DeviceId;
        SecureStorage.Default.Remove(SyncSessionKey);
        syncSession = null;
        syncLedger = null;
        try
        {
            if (device is Guid id)
                store.DeleteSyncLedger(syncApi!.Scope, id);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Debug.WriteLine(error.GetType().Name);
        }
        try { SelectLedger(store.Load()); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            SelectLedger(new FinanceState());
            loadFailed = true;
        }

        Render();
        await UpdateBudgetReminderAsync(requestPermission: false);
    }

    private void OpenSyncAccount(SyncSession session, SyncLedger ledger)
    {
        syncSession = session;
        syncLedger = ledger;
        SelectLedger(ledger.State);
    }

    private void SaveSyncLedger(SyncLedger ledger)
    {
        store.SaveSyncLedger(syncApi!.Scope, syncSession!.DeviceId ?? syncSession.UserId, ledger);
        syncLedger = ledger;
        state = ledger.State;
    }

    private void SelectLedger(FinanceState next)
    {
        state = next;
        loadFailed = false;
        viewedMonth = Today;
        ledgerFilter = new();
        budgetStatus = null;
    }

    private async Task RunSyncOperationAsync(Func<Task> operation, EditorPage? editor = null, bool credentialEntry = false)
    {
        if (syncBusy || restoringLedger)
            return;

        syncBusy = true;
        syncStatus = null;
        scroll.InputTransparent = true;
        toolbar.InputTransparent = true;
        var modalContent = editor?.Content;
        if (modalContent is not null)
            modalContent.InputTransparent = true;

        try
        {
            if (cloudBackup is not null)
                await cloudBackup;
            syncStatus = null;
            await operation();
        }
        catch (HttpRequestException error) when (error.StatusCode == HttpStatusCode.Unauthorized &&
            syncSession?.IsContributor == true && !credentialEntry)
        {
            await EndRevokedDeviceAsync();
        }
        catch (Exception error) when (error is HttpRequestException or OperationCanceledException or IOException or
            UnauthorizedAccessException or JsonException or CryptographicException or InvalidOperationException or NotSupportedException)
        {
            var inEditor = editor is not null && Navigation.ModalStack.Contains(editor);
            var message = error switch
            {
                HttpRequestException { StatusCode: HttpStatusCode.TooManyRequests } => "SyncRateLimited",
                HttpRequestException { StatusCode: HttpStatusCode.Conflict } when inEditor && credentialEntry => "SyncUsernameUsed",
                HttpRequestException { StatusCode: HttpStatusCode.Unauthorized } => inEditor && credentialEntry
                    ? "SyncCredentialsInvalid" : "SyncExpired",
                _ => "SyncFailed"
            };

            if (inEditor)
                editor!.ShowError(L[message]);
            else
                syncStatus = message;
        }
        finally
        {
            syncBusy = false;
            scroll.InputTransparent = false;
            toolbar.InputTransparent = false;
            if (modalContent is not null)
                modalContent.InputTransparent = false;
            Render();
            QueueCloudBackup();
        }
    }
}
