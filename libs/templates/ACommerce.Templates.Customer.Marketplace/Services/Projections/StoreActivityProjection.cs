using ACommerce.Templates.Customer.Marketplace.Services.Events;
using ACommerce.Templates.Customer.Marketplace.Services.ReadModels;
using Marten;
using Wolverine;
using Wolverine.Configuration;

namespace ACommerce.Templates.Customer.Marketplace.Services.Projections;

public static class StoreActivityProjectionHandler
{
    public static Task Handle(
        StoreCompositionDraftCreated domainEvent,
        IDocumentStore store,
        CancellationToken ct) =>
        ApplyAsync(store, domainEvent, ct);

    public static Task Handle(
        StoreCompositionDraftUpdated domainEvent,
        IDocumentStore store,
        CancellationToken ct) =>
        ApplyAsync(store, domainEvent, ct);

    public static Task Handle(
        StoreCompositionPublished domainEvent,
        IDocumentStore store,
        CancellationToken ct) =>
        ApplyAsync(store, domainEvent, ct);

    public static Task Handle(
        StoreCompositionRolledBack domainEvent,
        IDocumentStore store,
        CancellationToken ct) =>
        ApplyAsync(store, domainEvent, ct);

    private static async Task ApplyAsync(
        IDocumentStore store,
        IDomainEvent domainEvent,
        CancellationToken ct)
    {
        var tenantSlug = domainEvent.Metadata.TenantSlug;
        await using var session = store.LightweightSession(tenantSlug);
        var model = await session.LoadAsync<StoreActivityReadModel>(
                        StoreActivityReadModel.DocumentId,
                        ct)
                    ?? StoreActivityProjector.Empty(tenantSlug);

        var outcome = StoreActivityProjector.Apply(model, domainEvent);
        if (!outcome.Changed)
            return;

        session.Store(model);
        await session.SaveChangesAsync(ct);
    }
}

public static class DomainEventProjections
{
    public static void Configure(WolverineOptions opts)
    {
        opts.Discovery.IncludeType(typeof(StoreActivityProjectionHandler));
        opts.LocalQueueFor<StoreCompositionDraftCreated>().UseDurableInbox();
        opts.LocalQueueFor<StoreCompositionDraftUpdated>().UseDurableInbox();
        opts.LocalQueueFor<StoreCompositionPublished>().UseDurableInbox();
        opts.LocalQueueFor<StoreCompositionRolledBack>().UseDurableInbox();
    }
}
