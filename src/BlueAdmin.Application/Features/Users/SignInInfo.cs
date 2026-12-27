using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Features.Common;
using BlueAdmin.Application.Features.Health;
using BlueAdmin.Application.Features.Messages;
using BlueAdmin.Application.Integrations.BlueId;
using MediatR;

namespace BlueAdmin.Application.Features.Users;

/// <summary>
/// "Email the sign-in info" on the last page of Add a user (docs/11 M-063): the user name and where to sign in. Never the password: BlueAdmin
/// shows it once and keeps it nowhere, and mail is not a place for it; the text says it comes from the administrator another way.
/// </summary>
public sealed record SendSignInInfo(string Id, IReadOnlyList<string>? Emails) : IRequest<Unit>;

public sealed class SendSignInInfoHandler(IBlueIdDirectory directory, ICurrentAdmin admin, IOrgMailer email, ITextResources text, IActionRecorder recorder, IAppSettings settings)
    : IRequestHandler<SendSignInInfo, Unit>
{
    public async Task<Unit> Handle(SendSignInInfo r, CancellationToken ct)
    {
        var to = EmailRules.Recipients(r.Emails);
        if (!email.Enabled) throw new AppException(503, "email_not_configured");
        var found = await directory.GetUserAsync(r.Id, ct);
        if (found.State == SourceState.NotFound) throw AppException.NotFound("user_not_found");
        var user = found.OrThrow();
        var locale = user.Locale ?? admin.Locale;
        var args = new Dictionary<string, string>
        {
            ["name"] = user.DisplayName, ["userName"] = user.UserPrincipalName, ["link"] = settings.SignInUrl,
            ["from"] = admin.DisplayName ?? admin.UserPrincipalName ?? admin.Sub,
        };
        var sent = await email.SendAsync(admin.TenantId, to, text.Get(locale, "email.signInInfo.subject", args), text.Get(locale, "email.signInInfo.body", args), ct);
        await recorder.RecordAsync("user.signInInfo.send", "user", user.Id, user.DisplayName, sent, sent ? null : "email_failed",
            new Dictionary<string, string> { ["recipients"] = to.Count.ToString(System.Globalization.CultureInfo.InvariantCulture) }, ct);
        if (!sent) throw new AppException(502, "email_failed");
        return Unit.Value;
    }
}
