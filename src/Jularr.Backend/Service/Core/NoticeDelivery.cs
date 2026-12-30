using Jularr.Backend.Data.Enums.Notification;
using Jularr.Backend.Data.Enums.Sql;
using Jularr.Backend.Data.Logic.Notification;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Logic.Notification;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jularr.Backend.Service.Core
{
    // A notice for one person, as the host's bell needs it: the words are the host's, in that person's language.
    public sealed record PersonNotice(Guid Person, NotificationType Type, long? WorkId, string Subject, string? Link);

    // The bell of the person on the host (base's notifications). A host without one keeps the notices in Jularr's own list only.
    public interface IPersonBell
    {
        Task TellAsync(PersonNotice notice, CancellationToken cancellationToken);
    }

    // Every notice Jularr writes also reaches the bell of the person it is for, once the write is committed. Muted kinds are never written, so never told.
    internal sealed class NoticeDelivery(SqlDatabase database, [FromKeyedServices(SqlLane.Worker)] SqlDatabase workers, IPersonBell bell, ILogger<NoticeDelivery> logger) : IHostedService
    {
        public Task StartAsync(CancellationToken cancellationToken)
        {
            database.NoticesCommitted = DeliverAsync;
            workers.NoticesCommitted = DeliverAsync;
            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        private async Task DeliverAsync(IReadOnlyList<long> notificationIds, CancellationToken cancellationToken)
        {
            // the write that told it has happened: nothing here may make it look failed
            try
            {
                IReadOnlyList<NotificationPersonData> people;
                await using (var read = new SqlContext(workers))
                {
                    await read.BeginAsync(SqlAccessMode.ReadOnly, cancellationToken: CancellationToken.None);
                    people = await new LogicContext(read).ReadNotificationPeopleAsync(new NotificationWrittenListData([.. notificationIds]), CancellationToken.None);
                }

                foreach (var person in people)
                {
                    await bell.TellAsync(new PersonNotice(person.BaseUserId, person.NotificationTypeId, person.WorkId, person.Subject, person.Link), CancellationToken.None);
                }
            }
            catch (Exception exception)
            {
                logger.LogWarning(exception, "A notice was written but did not reach the bell.");
            }
        }
    }

    public static class NoticeDeliveryRegistration
    {
        public static IServiceCollection AddPersonBell<TBell>(this IServiceCollection services) where TBell : class, IPersonBell
        {
            services.AddSingleton<IPersonBell, TBell>();
            services.AddHostedService<NoticeDelivery>();
            return services;
        }
    }
}
