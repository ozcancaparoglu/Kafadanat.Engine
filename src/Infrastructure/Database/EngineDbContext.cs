using Microsoft.EntityFrameworkCore;
using Occanc.DomainEvents;
using Occanc.Inbox.Postgres;
using Occanc.Outbox.Postgres;
using Occanc.SharedKernel;

namespace Infrastructure.Database;

public sealed class EngineDbContext(
    DbContextOptions<EngineDbContext> options,
    IDomainEventDispatcher dispatcher,
    IDateTimeProvider dateTimeProvider)
    : DomainEventDbContextBase(options, dispatcher, dateTimeProvider), IInboxDbContext, IOutboxDbContext
{
    public DbSet<InboxMessage> InboxMessages => Set<InboxMessage>();
    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();

    protected override void OnModelCreating(ModelBuilder mb)
    {
        mb.HasDefaultSchema(Schemas.Message);
        mb.ApplyConfiguration(new InboxMessageConfiguration());
        mb.ApplyConfiguration(new OutboxMessageConfiguration());
    }
}
