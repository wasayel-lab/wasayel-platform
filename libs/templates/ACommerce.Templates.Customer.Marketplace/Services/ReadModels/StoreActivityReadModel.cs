using ACommerce.Templates.Customer.Marketplace.Services.Events;
using ACommerce.Templates.Customer.Marketplace.Services.Modules;
using ACommerce.Templates.Customer.Marketplace.Services.Scopes;

namespace ACommerce.Templates.Customer.Marketplace.Services.ReadModels;

public sealed class StoreActivityReadModel
{
    public const string DocumentId = "store-activity";
    public const int MaxRecentEvents = 50;
    public const int MaxProcessedEventIds = 1000;

    public string Id { get; set; } = DocumentId;
    public string StoreSlug { get; set; } = "";
    public int TotalEvents { get; set; }
    public int DraftsCreated { get; set; }
    public int DraftsUpdated { get; set; }
    public int CompositionsPublished { get; set; }
    public int CompositionsRolledBack { get; set; }
    public long LatestRevisionNumber { get; set; }
    public string? HeadRevisionId { get; set; }
    public string? HeadPublishedBy { get; set; }
    public DateTimeOffset? LastEventAt { get; set; }
    public List<StoreActivityEntry> RecentEvents { get; set; } = new();
    public List<Guid> ProcessedEventIds { get; set; } = new();
}

public sealed record StoreActivityEntry(
    Guid EventId,
    string EventType,
    string Actor,
    DateTimeOffset OccurredAt,
    string? RevisionId,
    long? RevisionNumber);

public sealed record StoreActivityProjection(
    bool Changed,
    bool Duplicate,
    string? Refusal,
    StoreActivityReadModel Model);

public sealed record ReadModelDescriptor(
    string Key,
    string Module,
    string DocumentId,
    IReadOnlyList<string> SourceEventTypes);

public static class ReadModelCatalog
{
    public const string StoreActivity = "store-activity";

    private static readonly IReadOnlyList<ReadModelDescriptor> Descriptors =
    [
        new(
            StoreActivity,
            ModuleKeys.ReadModels,
            StoreActivityReadModel.DocumentId,
            DomainEventTypes.All),
    ];

    public static IReadOnlyList<ReadModelDescriptor> All => Descriptors;

    public static ReadModelDescriptor? Find(string? key) =>
        string.IsNullOrWhiteSpace(key)
            ? null
            : Descriptors.FirstOrDefault(d =>
                string.Equals(d.Key, key, StringComparison.Ordinal));
}

public static class StoreActivityProjector
{
    private sealed record EventPlan(
        string EventType,
        string StoreSlug,
        string? RevisionId,
        long? RevisionNumber,
        bool MovesHead,
        string? HeadPublishedBy);

    public static StoreActivityReadModel Empty(string? storeSlug) => new()
    {
        Id = StoreActivityReadModel.DocumentId,
        StoreSlug = ScopeRef.StoreScope(storeSlug ?? "").StoreSlug ?? ""
    };

    public static StoreActivityProjection Apply(
        StoreActivityReadModel model,
        IDomainEvent domainEvent)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(domainEvent);

        var metadata = domainEvent.Metadata;
        if (metadata is null || !metadata.IsValid)
            return new(false, false, "event_metadata_invalid", model);

        var plan = PlanFor(domainEvent);
        if (plan is null)
            return new(false, false, "event_type_unsupported", model);

        var store = string.IsNullOrEmpty(model.StoreSlug)
            ? metadata.TenantSlug
            : model.StoreSlug;
        if (!string.Equals(store, metadata.TenantSlug, StringComparison.Ordinal))
            return new(false, false, "store_scope_mismatch", model);
        if (!string.Equals(plan.StoreSlug, store, StringComparison.Ordinal))
            return new(false, false, "event_store_mismatch", model);

        model.ProcessedEventIds ??= new List<Guid>();
        model.RecentEvents ??= new List<StoreActivityEntry>();

        if (model.ProcessedEventIds.Contains(metadata.EventId))
            return new(false, true, null, model);

        model.Id = string.IsNullOrEmpty(model.Id)
            ? StoreActivityReadModel.DocumentId
            : model.Id;
        model.StoreSlug = store;
        model.TotalEvents++;
        model.LatestRevisionNumber = Math.Max(
            model.LatestRevisionNumber,
            plan.RevisionNumber ?? 0);

        switch (plan.EventType)
        {
            case DomainEventTypes.StoreCompositionDraftCreated:
                model.DraftsCreated++;
                break;
            case DomainEventTypes.StoreCompositionDraftUpdated:
                model.DraftsUpdated++;
                break;
            case DomainEventTypes.StoreCompositionPublished:
                model.CompositionsPublished++;
                break;
            case DomainEventTypes.StoreCompositionRolledBack:
                model.CompositionsRolledBack++;
                break;
        }

        if (plan.MovesHead)
        {
            model.HeadRevisionId = plan.RevisionId;
            model.HeadPublishedBy = plan.HeadPublishedBy;
        }

        if (model.LastEventAt is null || metadata.OccurredAt > model.LastEventAt)
            model.LastEventAt = metadata.OccurredAt;

        model.ProcessedEventIds.Add(metadata.EventId);
        if (model.ProcessedEventIds.Count > StoreActivityReadModel.MaxProcessedEventIds)
            model.ProcessedEventIds.RemoveRange(
                0,
                model.ProcessedEventIds.Count - StoreActivityReadModel.MaxProcessedEventIds);

        model.RecentEvents.Add(new StoreActivityEntry(
            metadata.EventId,
            plan.EventType,
            metadata.Actor,
            metadata.OccurredAt,
            plan.RevisionId,
            plan.RevisionNumber));
        model.RecentEvents = model.RecentEvents
            .OrderByDescending(e => e.OccurredAt)
            .ThenBy(e => e.EventId)
            .Take(StoreActivityReadModel.MaxRecentEvents)
            .ToList();

        return new(true, false, null, model);
    }

    private static EventPlan? PlanFor(IDomainEvent domainEvent) => domainEvent switch
    {
        StoreCompositionDraftCreated created => new(
            DomainEventTypes.StoreCompositionDraftCreated,
            created.StoreSlug,
            created.RevisionId,
            created.RevisionNumber,
            false,
            null),
        StoreCompositionDraftUpdated updated => new(
            DomainEventTypes.StoreCompositionDraftUpdated,
            updated.StoreSlug,
            updated.RevisionId,
            updated.RevisionNumber,
            false,
            null),
        StoreCompositionPublished published => new(
            DomainEventTypes.StoreCompositionPublished,
            published.StoreSlug,
            published.RevisionId,
            published.RevisionNumber,
            true,
            published.PublishedBy),
        StoreCompositionRolledBack rolledBack => new(
            DomainEventTypes.StoreCompositionRolledBack,
            rolledBack.StoreSlug,
            rolledBack.RevisionId,
            rolledBack.RevisionNumber,
            true,
            rolledBack.RolledBackBy),
        _ => null
    };
}
