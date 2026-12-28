using System.Globalization;
using Jularr.Backend.Data;
using Jularr.Backend.Data.Admin.Account.V1;
using Jularr.Backend.Data.Common;
using Jularr.Backend.Data.Enums.Account;
using Jularr.Backend.Service.Admin.Account.V1;
using Jularr.Backend.Data.Public.Instance.V1;
using Jularr.Backend.Service.Core;
using Jularr.Backend.Service.Public.Instance.V1;
using Jularr.Frontend.Framework;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace Jularr.Frontend.Pages.Admin.Accounts
{
    public sealed class AccountsModel(ReadAccountsV1 accounts, ReadAccountV1 account, UpdateAccountV1 update,
        ReadAccountSessionsV1 sessions, RevokeAccountSessionV1 revokeSession,
        ReadProfileMediaAccessV1 readMedia, UpdateProfileMediaAccessV1 updateMedia, CreateAccountPasswordLinkV1 passwordLink, HostSignIn signIn, ReadInstancePresentationV1 presentation, IAntiforgery antiforgery, UiText texts) : JularrPage
    {
        private PageResult<AccountDetailsV1>? _accounts;
        private AccountDetailsV1? _selected;
        private UpdateAccountDataV1? _input;
        private ILookup<long, ProfileMediaAccessV1> _media = Array.Empty<ProfileMediaAccessV1>().ToLookup(item => item.ProfileId);
        private long? _mediaProfileId;
        private PageResult<AccountSessionDetailsV1>? _sessions;
        private RevokeAccountSessionParametersV1? _revocation;
        private string? _passwordLinkUrl;
        private DateTime? _passwordLinkExpires;
        private bool _creatingLink;

        [BindProperty(SupportsGet = true)]
        public long? AccountId { get; set; }

        [BindProperty(SupportsGet = true)]
        public int PageNumber { get; set; } = 1;

        [BindProperty(SupportsGet = true)]
        public int SessionPageNumber { get; set; } = 1;

        protected override void Define(Page page)
        {
            page.Title("admin.accounts.title");
            page.Navigation("nav.admin");
            page.Asset("Pages/Admin/Accounts/Accounts.entry.scss");

            // Responsive list and editor.
            page.Content.Add(new Split(split =>
            {
                // Account administration, not quotas.
                if (_accounts is not null)
                {
                    split.Primary.Add(new Table<AccountDetailsV1>(_accounts.Items)
                        .Text(item => item.Username, "account.field.username")
                        .Text(item => item.DisplayName, "admin.accounts.name")
                        .Text(item => item.Email, "account.field.email")
                        .Resource(item => item.AccountRoleTypeId, "admin.accounts.role", RoleKey)
                        .Resource(item => item.IsEnabled, "admin.accounts.status", enabled => enabled ? "admin.accounts.enabled" : "admin.accounts.disabled")
                        .Link(item => item.Id, "common.actions", id => Address(id, PageNumber), "common.edit").Paged(primary: true));
                }

                if (_selected is not null)
                {
                    split.Secondary.Add(new P(new ValueText(_selected.Email is { Length: > 0 } email ? _selected.Username + " · " + email : _selected.Username)));
                    var roles = Enum.GetValues<AccountRoleType>().Select(role => new SelectOption(((byte)role).ToString(CultureInfo.InvariantCulture), texts[RoleKey(role)]));
                    var states = new[] { new SelectOption("True", texts["admin.accounts.enabled"]), new SelectOption("False", texts["admin.accounts.disabled"]) };
                    split.Secondary.Add(new Form<UpdateAccountDataV1>(form =>
                    {
                        form.Text(item => item.DisplayName, "admin.accounts.name");
                        form.Select(item => item.AccountRoleTypeId, "admin.accounts.role", roles);
                        form.Select(item => item.IsEnabled, "admin.accounts.status", states);
                        form.Select(item => item.MayConfirmSources, "admin.accounts.mayConfirmSources",
                            [new SelectOption("True", texts["common.yes"]), new SelectOption("False", texts["common.no"])]);
                        form.Select(item => item.TranscodingPriority, "admin.accounts.transcodingPriority",
                            [new SelectOption("True", texts["common.yes"]), new SelectOption("False", texts["common.no"])]);
                        form.Select(item => item.MayDownload, "admin.accounts.mayDownload",
                            [new SelectOption("True", texts["common.yes"]), new SelectOption("False", texts["common.no"])]);
                        form.Save();
                    }, Address(_selected.Id), antiforgery.GetAndStoreTokens(HttpContext).RequestToken,
                        _input ?? new UpdateAccountDataV1(_selected.DisplayName, _selected.AccountRoleTypeId, _selected.IsEnabled, _selected.MayConfirmSources, _selected.TranscodingPriority, _selected.MayDownload),
                        _input is null ? null : FormError));
                    split.Secondary.Add(new P(new Text("admin.accounts.sessionWarning")));

                    // A link with which the person (the Owner for their own account, too) sets a new password.
                    split.Secondary.Add(new Form<AccountParametersV1>(form => form.Submit("admin.accounts.passwordLink"),
                        Address(_selected.Id) + "&handler=PasswordLink", antiforgery.GetAndStoreTokens(HttpContext).RequestToken, null, _creatingLink ? FormError : null));
                    if (_passwordLinkUrl is not null)
                    {
                        split.Secondary.Add(new P(new Text("admin.accounts.passwordLinkShown")).Attribute("role", "status"));
                        split.Secondary.Add(new P(new ValueText(_passwordLinkUrl)).Class("account-link"));
                    }

                    // The media types the account's profile may not use (an account has exactly one profile).
                    foreach (var media in _media)
                    {
                        var profileId = media.Key;
                        var items = media.ToArray();
                        split.Secondary.Add(new Form<UpdateProfileMediaAccessDataV1>(form =>
                        {
                            form.Choices(item => item.BlockedKeys, "admin.accounts.profileMediaBlocked",
                                items.Select(item => new SelectOption(item.Key, texts[MediaTypeLabel.Key(item.Key, item.IsSubtype)])));
                            form.Save();
                        }, Address(_selected.Id) + "&handler=ProfileMedia&profileId=" + profileId.ToString(CultureInfo.InvariantCulture), antiforgery.GetAndStoreTokens(HttpContext).RequestToken,
                            new UpdateProfileMediaAccessDataV1([.. items.Where(item => item.IsBlocked).Select(item => item.Key)]), _mediaProfileId == profileId ? FormError : null));
                    }

                    // Inspect and revoke account sessions.
                    split.Secondary.Add(new H2(new Text("settings.sessions")));
                    foreach (var session in _sessions?.Items ?? [])
                    {
                        split.Secondary.Add(new P(new Text(session.IsCurrent ? "session.current" : "session.other"),
                            new Span(new ValueText((session.DevicePlatform is { } platform ? " · " + DeviceNames.Show(session.DeviceName, texts) + " (" + platform + ")" : "") + " · "), new LocalTime(session.CreatedAt))));
                        split.Secondary.Add(new Form<RevokeAccountSessionParametersV1>(form =>
                        {
                            form.Hidden(item => item.SessionPublicId);
                            form.Submit("session.revoke");
                        }, Address(_selected.Id) + "&handler=RevokeSession", antiforgery.GetAndStoreTokens(HttpContext).RequestToken,
                            new RevokeAccountSessionParametersV1(_selected.Id, session.Id)));
                    }

                    split.Secondary.Add(new Span().Paged(_sessions?.Items.Count ?? 0, key: "SessionPageNumber"));
                    if (_revocation is not null && FormError is not null) split.Secondary.Add(new P(new Text(FormError.ResourceKey)).Attribute("role", "alert"));
                }
                else if (FormError is not null)
                {
                    split.Primary.Add(new P(new Text(FormError.ResourceKey)).Attribute("role", "alert"));
                }
            }).MasterDetail(_selected is not null, Address()));


        }

        public async Task<IActionResult> OnGetAsync()
        {
            await LoadDataAsync();
            PreparePage();
            return Page();
        }

        public async Task<IActionResult> OnPostAsync(string? displayName, AccountRoleType accountRoleTypeId, [BindRequired] bool isEnabled, bool? mayConfirmSources, bool? transcodingPriority, bool? mayDownload)
        {
            _input = new UpdateAccountDataV1(displayName ?? "", accountRoleTypeId, isEnabled, mayConfirmSources, transcodingPriority, mayDownload);
            await update.ExecuteAsync<UpdateResult>(SelectedParameters(), _input, HttpContext.RequestAborted);
            return LocalRedirect(Address(AccountId));
        }

        private AccountParametersV1 SelectedParameters() => new(AccountId ?? throw new KeyNotFoundException("No account was selected."));

        public async Task<IActionResult> OnPostProfileMediaAsync(long profileId, string[]? blockedKeys)
        {
            _mediaProfileId = profileId;
            await updateMedia.ExecuteAsync<UpdateResult>(new ProfileMediaAccessParametersV1(profileId), new UpdateProfileMediaAccessDataV1(blockedKeys ?? []), HttpContext.RequestAborted);
            return LocalRedirect(Address(AccountId));
        }

        public async Task<IActionResult> OnPostPasswordLinkAsync()
        {
            // with base as the one sign-in a person gets a new invitation from base's page of the people
            if (signIn.IsBase) return Redirect("/people");

            _creatingLink = true;
            var result = await passwordLink.ExecuteAsync<AccountPasswordLinkResultV1>(SelectedParameters(), default, HttpContext.RequestAborted);
            _creatingLink = false;
            // The public address of the instance, not the one the administrator happens to browse by.
            var instance = await presentation.ExecuteAsync<InstancePresentationDetailsV1>(new ReadInstancePresentationParametersV1(), HttpContext.RequestAborted);
            var address = PublicAddress(instance.PublicUrl) ?? $"{Request.Scheme}://{Request.Host}/";
            _passwordLinkUrl = $"{address.TrimEnd('/')}/Account/ResetPassword?token={result.Token}";
            _passwordLinkExpires = result.ExpiresAt;
            await LoadDataAsync();
            PreparePage();
            return Page();
        }

        public async Task<IActionResult> OnPostRevokeSessionAsync(Guid sessionPublicId)
        {
            _revocation = new RevokeAccountSessionParametersV1(SelectedParameters().AccountId, sessionPublicId);
            var result = await revokeSession.ExecuteAsync<RevokeAccountSessionResultV1>(_revocation, default, HttpContext.RequestAborted);
            await ServiceApi.ApplyAuthenticationAsync(HttpContext, result, antiforgery);
            return result.EndsCurrentSession ? RedirectToPage("/Account/Login/Login") : LocalRedirect(Address(AccountId));
        }

        protected override async Task LoadDataAsync()
        {
            var token = HttpContext.RequestAborted;
            _accounts = await accounts.ExecuteAsync<PageResult<AccountDetailsV1>>(new ReadAccountsParametersV1(PageNumber), token);
            if (AccountId is not null)
            {
                _selected = await account.ExecuteAsync<AccountDetailsV1>(SelectedParameters(), token);
                _media = (await readMedia.ExecuteAsync<BaseDataList<ProfileMediaAccessV1>>(new AccountProfileMediaParametersV1(AccountId.Value), token)).ToLookup(item => item.ProfileId);

                _sessions = await sessions.ExecuteAsync<PageResult<AccountSessionDetailsV1>>(new ReadAccountSessionsParametersV1(AccountId.Value, SessionPageNumber), token);
            }
        }

        private static string RoleKey(AccountRoleType role) => "admin.accounts.role." + role.ToString().ToLowerInvariant();

        private static string Address(long? accountId = null, int pageNumber = 1)
        {
            var address = "/Admin/Accounts?PageNumber=" + pageNumber.ToString(CultureInfo.InvariantCulture);
            if (accountId is not null) address += "&AccountId=" + accountId.Value.ToString(CultureInfo.InvariantCulture);
            return address;
        }
    }
}
