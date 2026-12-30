using Base.Accounts;
using Base.Web.Notifications;
using Jularr.Backend.Data.Enums.Notification;
using Jularr.Backend.Service.Core;

namespace Jularr.Web;

/// <summary>
/// Jularr's notices in base's bell (with the phone push and the person's quiet hours), in the person's language. One notice per thing: the key is the title it is about, so a later one of the same kind replaces the earlier.
/// Which kinds a person gets is decided before: a muted kind is never written.
/// </summary>
internal sealed class PersonBell(Notifier notifier, PersonTexts texts) : IPersonBell
{
    public async Task TellAsync(PersonNotice notice, CancellationToken cancellationToken)
    {
        var words = await texts.ForAsync(notice.Person, cancellationToken);
        var summary = notice.Subject == NotificationSubject.DownloadsWaiting;
        var (subject, _) = NotificationSubject.Split(notice.Subject);
        var (kind, level) = notice.Type switch
        {
            NotificationType.RequestApproved => ("approved", "ok"),
            NotificationType.RequestRejected => ("rejected", "warn"),
            NotificationType.MediaAvailable => ("available", "ok"),
            NotificationType.DownloadFailed => ("failed", "danger"),
            NotificationType.StorageOffline => ("storage", "danger"),
            _ => ("waiting", "warn")
        };
        // the one summary of all waiting downloads names no title
        var title = PersonTexts.Plain(words, "notice." + kind);
        var body = summary ? PersonTexts.Plain(words, "notice.waiting_text") : subject;
        var key = notice.WorkId is { } work ? "work-" + work : summary ? "all" : Cut(subject, NotificationRules.MaxKey);
        await notifier.SendAsync(notice.Person, new NotificationDraft("jularr." + kind, title, Cut(body, NotificationRules.MaxBody), Link(notice.Link), level, key), cancellationToken);
    }

    private static string? Link(string? link) => link is not null && NotificationRules.LinkOk(link) ? link : null;

    private static string Cut(string text, int length)
    {
        var plain = new string([.. text.Select(character => char.IsControl(character) ? ' ' : character)]);
        return plain.Length <= length ? plain : plain[..length];
    }
}
