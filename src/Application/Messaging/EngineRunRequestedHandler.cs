using System.Text.Json;
using System.Text.Json.Serialization;
using Domain;
using Kafadanat.Contracts;
using Occanc.Inbox.Postgres;
using Occanc.Outbox.Postgres;
using Occanc.SharedKernel;

namespace Application.Messaging;

internal sealed class EngineRunRequestedHandler(
    IMultiCriteriaDecisionEngine engine,
    IOutboxDbContext db,
    IDateTimeProvider dateTimeProvider)
    : InboxMessageHandlerBase<EngineRunRequested>
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    public override string MessageType => nameof(EngineRunRequested);

    public override async Task<Result> HandleAsync(EngineRunRequested message, CancellationToken cancellationToken)
    {
        var (criteria, alternatives) = RunMapper.FromRequest(message);
        var result = engine.Analyze(criteria, alternatives);

        if (result.IsFailure)
        {
            var failed = new EngineRunFailed(message.RunId, result.Error.Code, result.Error.Description);
            db.OutboxMessages.Add(OutboxMessage.Create(
                nameof(EngineRunFailed),
                JsonSerializer.Serialize(failed, JsonOpts),
                dateTimeProvider.UtcNow,
                RoutingKeys.EngineRunFailed));
        }
        else
        {
            var completed = RunMapper.ToCompleted(message.RunId, result.Value);
            db.OutboxMessages.Add(OutboxMessage.Create(
                nameof(EngineRunCompleted),
                JsonSerializer.Serialize(completed, JsonOpts),
                dateTimeProvider.UtcNow,
                RoutingKeys.EngineRunCompleted));
        }

        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}
