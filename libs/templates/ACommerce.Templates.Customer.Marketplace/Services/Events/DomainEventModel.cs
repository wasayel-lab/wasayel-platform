using ACommerce.Templates.Customer.Marketplace.Services.Scopes;

namespace ACommerce.Templates.Customer.Marketplace.Services.Events;

public static class DomainEventTypes
{
    public const string StoreCompositionDraftCreated = "composition.draft_created";
    public const string StoreCompositionDraftUpdated = "composition.draft_updated";
    public const string StoreCompositionPublished = "composition.published";
    public const string StoreCompositionRolledBack = "composition.rolled_back";

    public static readonly IReadOnlyList<string> All =
    [
        StoreCompositionDraftCreated,
        StoreCompositionDraftUpdated,
        StoreCompositionPublished,
        StoreCompositionRolledBack
    ];

    public static bool IsKnown(string? eventType) =>
        !string.IsNullOrEmpty(eventType)
        && All.Contains(eventType, StringComparer.Ordinal);
}

public static class DomainEventAggregateTypes
{
    public const string StoreComposition = "store_composition";
}

public static class DomainEventCatalog
{
    public const int CurrentSchemaVersion = 1;

    private static readonly IReadOnlyList<DomainEventDescriptor> Descriptors =
    [
        new(
            DomainEventTypes.StoreCompositionDraftCreated,
            DomainEventAggregateTypes.StoreComposition,
            1),
        new(
            DomainEventTypes.StoreCompositionDraftUpdated,
            DomainEventAggregateTypes.StoreComposition,
            1),
        new(
            DomainEventTypes.StoreCompositionPublished,
            DomainEventAggregateTypes.StoreComposition,
            1),
        new(
            DomainEventTypes.StoreCompositionRolledBack,
            DomainEventAggregateTypes.StoreComposition,
            1),
    ];

    public static IReadOnlyList<DomainEventDescriptor> All => Descriptors;

    public static DomainEventDescriptor? Find(string? eventType) =>
        string.IsNullOrEmpty(eventType)
            ? null
            : Descriptors.FirstOrDefault(d =>
                string.Equals(d.EventType, eventType, StringComparison.Ordinal));

    public static bool IsKnown(string? eventType) => Find(eventType) is not null;
}

public sealed record DomainEventDescriptor(
    string EventType,
    string AggregateType,
    int SchemaVersion);

public sealed record DomainEventMetadata
{
    public Guid EventId { get; init; }
    public string EventType { get; init; } = "";
    public int SchemaVersion { get; init; } = DomainEventCatalog.CurrentSchemaVersion;
    public string TenantSlug { get; init; } = "";
    public ScopeRef Scope { get; init; } = ScopeRef.PlatformScope;
    public string Actor { get; init; } = "";
    public DateTimeOffset OccurredAt { get; init; }
    public string? CorrelationId { get; init; }
    public string? CausationId { get; init; }

    public bool IsValid
    {
        get
        {
            if (EventId == Guid.Empty) return false;
            if (!DomainEventCatalog.IsKnown(EventType)) return false;
            if (SchemaVersion < 1) return false;
            if (!Scope.IsValid || Scope.Kind != ScopeKind.Store) return false;
            if (string.IsNullOrEmpty(TenantSlug)) return false;
            if (!string.Equals(TenantSlug, Scope.StoreSlug, StringComparison.Ordinal)) return false;
            if (string.IsNullOrWhiteSpace(Actor)) return false;
            return OccurredAt != default;
        }
    }
}

public interface IDomainEvent
{
    DomainEventMetadata Metadata { get; }
    string AggregateType { get; }
    string AggregateId { get; }
}
