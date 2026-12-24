using ACommerce.Templates.Customer.Marketplace.Services.Events;
using Marten;
using Wolverine;
using Wolverine.Marten;
using Wolverine.Runtime;

namespace ACommerce.Templates.Customer.Marketplace.Services;

public interface IDomainEventOutboxFactory
{
    IDomainEventOutbox ForSession(IDocumentSession session);
}

public sealed class MartenDomainEventOutboxFactory : IDomainEventOutboxFactory
{
    private readonly IWolverineRuntime _runtime;

    public MartenDomainEventOutboxFactory(IWolverineRuntime runtime)
    {
        _runtime = runtime ?? throw new ArgumentNullException(nameof(runtime));
    }

    public IDomainEventOutbox ForSession(IDocumentSession session) =>
        new MartenDomainEventOutbox(session, _runtime);
}

public sealed class MartenDomainEventOutbox : IDomainEventOutbox
{
    private readonly IMessageBus _outbox;

    public MartenDomainEventOutbox(IDocumentSession session, IWolverineRuntime runtime)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(runtime);
        _outbox = new MartenOutbox(runtime, session);
    }

    public async ValueTask PublishAsync<T>(
        T domainEvent,
        CancellationToken ct = default) where T : class, IDomainEvent
    {
        ArgumentNullException.ThrowIfNull(domainEvent);
        ct.ThrowIfCancellationRequested();

        var metadata = domainEvent.Metadata;
        if (metadata is null || !metadata.IsValid)
            throw new InvalidOperationException(
                $"Domain event '{domainEvent.GetType().Name}' has invalid metadata.");
        if (!DomainEventCatalog.IsKnown(metadata.EventType))
            throw new InvalidOperationException(
                $"Domain event type '{metadata.EventType}' is not in the catalog.");

        await _outbox.PublishAsync(domainEvent);
    }
}
