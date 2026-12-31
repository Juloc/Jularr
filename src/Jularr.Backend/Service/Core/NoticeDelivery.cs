using System.Threading.Channels;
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
    // The commit only hands the ids over: its connection is still held then, and one reader reads the people afterwards on a connection of its own.
    internal sealed class NoticeDelivery(SqlDatabase database, [FromKeyedServices(SqlLane.Worker)] SqlDatabase workers, IPersonBell bell, ILogger<NoticeDelivery> logger) : BackgroundService
    {
        private const int WaitingWrites = 1024;

        private readonly Channel<IReadOnlyList<long>> _written = Channel.CreateBounded<IReadOnlyList<long>>(new BoundedChannelOptions(WaitingWrites) { SingleReader = true });

        public override Task StartAsync(CancellationToken cancellationToken)
        {
            database.NoticesCommitted = Take;
            workers.NoticesCommitted = Take;
            return base.StartAsync(cancellationToken);
        }

        // what was already taken is still told before the host stops
        public override Task StopAsync(CancellationToken cancellationToken)
        {
            _written.Writer.TryComplete();
            return base.StopAsync(cancellationToken);
        }

        private void Take(IReadOnlyList<long> notificationIds)
        {
            if (!_written.Writer.TryWrite(notificationIds))
            {
                logger.LogWarning("{Count} notices were written but will not reach the bell: too many are waiting or the program is stopping.", notificationIds.Count);
            }
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            // ends when the channel is completed and empty, not with the stopping token
            await foreach (var notificationIds in _written.Reader.ReadAllAsync(CancellationToken.None))
            {
                await DeliverAsync(notificationIds);
            }
        }

        private async Task DeliverAsync(IReadOnlyList<long> notificationIds)
        {
            // one failed write of notices must not end the reader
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
