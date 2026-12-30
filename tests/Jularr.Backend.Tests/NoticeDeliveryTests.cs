using Jularr.Backend.Data.Enums.Sql;
using Jularr.Backend.Infrastructure.Sql;
using Jularr.Backend.Service.Core;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Host = Jularr.Backend.Tests.AuthenticationTests.Host;

namespace Jularr.Backend.Tests
{
    [TestClass]
    public sealed class NoticeDeliveryTests
    {
        [TestMethod]
        public async Task ANoticeReachesTheBell_WhileTheCommitHoldsTheOnlyConnectionOfTheLane()
        {
            await using var host = await Host.CreateAsync(media: true);
            var person = Guid.NewGuid();
            await host.Fixture.RunSqlAsync($"""
                INSERT INTO "AccountBaseUsers" ("AccountId", "BaseUserId") SELECT "OwnerAccountId", '{person}' FROM "Profiles" WHERE "Id" = 101;
                INSERT INTO "Notifications" ("Id", "ProfileId", "NotificationTypeId", "Subject") OVERRIDING SYSTEM VALUE VALUES (900, 101, 1, 'Made-up film');
                """);
            var options = new NpgsqlConnectionStringBuilder(host.Fixture.ConnectionString) { Pooling = true, MaxPoolSize = 1, Timeout = 3 };
            await using var lane = new SqlDatabase(new NpgsqlDataSourceBuilder(options.ConnectionString).Build(), SqlLane.Worker);
            var bell = new Bell();
            using var delivery = new NoticeDelivery(lane, lane, bell, NullLogger<NoticeDelivery>.Instance);
            await delivery.StartAsync(CancellationToken.None);

            await using (var write = new SqlContext(lane))
            {
                await write.BeginAsync(SqlAccessMode.ReadWrite);
                write.AnnounceAfterCommit([900]);
                await write.CommitAsync();
            }

            var told = await bell.Told.Task.WaitAsync(TimeSpan.FromSeconds(30));
            await delivery.StopAsync(CancellationToken.None);
            Assert.AreEqual(person, told.Person);
            Assert.AreEqual("Made-up film", told.Subject);
        }

        private sealed class Bell : IPersonBell
        {
            public TaskCompletionSource<PersonNotice> Told { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

            public Task TellAsync(PersonNotice notice, CancellationToken cancellationToken)
            {
                Told.TrySetResult(notice);
                return Task.CompletedTask;
            }
        }
    }
}
