using ACommerce.Templates.Customer.Marketplace.Services.Composition;
using ACommerce.Templates.Customer.Marketplace.Services.Scopes;

namespace ACommerce.Templates.Customer.Marketplace.Services.Events;

public sealed record StoreCompositionDraftCreated(
    DomainEventMetadata Metadata,
    string StoreSlug,
    string RevisionId,
    long RevisionNumber,
    string CreatedBy,
    DateTime CreatedAt,
    string? Note,
    int LayerCount) : IDomainEvent
{
    public string AggregateType => DomainEventAggregateTypes.StoreComposition;
    public string AggregateId => $"{StoreSlug}/{RevisionId}";
}

public sealed record StoreCompositionDraftUpdated(
    DomainEventMetadata Metadata,
    string StoreSlug,
    string RevisionId,
    long RevisionNumber,
    string? Note,
    int LayerCount) : IDomainEvent
{
    public string AggregateType => DomainEventAggregateTypes.StoreComposition;
    public string AggregateId => $"{StoreSlug}/{RevisionId}";
}

public sealed record StoreCompositionPublished(
    DomainEventMetadata Metadata,
    string StoreSlug,
    string RevisionId,
    long RevisionNumber,
    string PublishedBy,
    DateTime PublishedAt,
    string? PreviousHeadRevisionId) : IDomainEvent
{
    public string AggregateType => DomainEventAggregateTypes.StoreComposition;
    public string AggregateId => $"{StoreSlug}/{RevisionId}";
}

public sealed record StoreCompositionRolledBack(
    DomainEventMetadata Metadata,
    string StoreSlug,
    string RevisionId,
    long RevisionNumber,
    string RolledBackFromRevisionId,
    string RolledBackBy,
    DateTime RolledBackAt,
    string? Note) : IDomainEvent
{
    public string AggregateType => DomainEventAggregateTypes.StoreComposition;
    public string AggregateId => $"{StoreSlug}/{RevisionId}";
}

public static class StoreCompositionEventFactory
{
    public static StoreCompositionDraftCreated DraftCreated(
        string storeSlug,
        CompositionRevision revision,
        string? actor,
        DateTimeOffset occurredAt,
        Guid? eventId = null,
        string? correlationId = null,
        string? causationId = null)
    {
        ArgumentNullException.ThrowIfNull(revision);
        var slug = Normalize(storeSlug);
        return new(
            Metadata(
                slug,
                DomainEventTypes.StoreCompositionDraftCreated,
                actor,
                occurredAt,
                eventId,
                correlationId,
                causationId),
            slug,
            revision.Id,
            revision.Number,
            revision.CreatedBy,
            revision.CreatedAt,
            revision.Note,
            revision.Layers.Count);
    }

    public static StoreCompositionDraftUpdated DraftUpdated(
        string storeSlug,
        CompositionRevision revision,
        string? actor,
        DateTimeOffset occurredAt,
        Guid? eventId = null,
        string? correlationId = null,
        string? causationId = null)
    {
        ArgumentNullException.ThrowIfNull(revision);
        var slug = Normalize(storeSlug);
        return new(
            Metadata(
                slug,
                DomainEventTypes.StoreCompositionDraftUpdated,
                actor,
                occurredAt,
                eventId,
                correlationId,
                causationId),
            slug,
            revision.Id,
            revision.Number,
            revision.Note,
            revision.Layers.Count);
    }

    public static StoreCompositionPublished Published(
        string storeSlug,
        CompositionRevision revision,
        string? previousHeadRevisionId,
        string? actor,
        DateTimeOffset occurredAt,
        Guid? eventId = null,
        string? correlationId = null,
        string? causationId = null)
    {
        ArgumentNullException.ThrowIfNull(revision);
        var slug = Normalize(storeSlug);
        return new(
            Metadata(
                slug,
                DomainEventTypes.StoreCompositionPublished,
                actor,
                occurredAt,
                eventId,
                correlationId,
                causationId),
            slug,
            revision.Id,
            revision.Number,
            revision.PublishedBy ?? actor ?? "",
            revision.PublishedAt ?? occurredAt.UtcDateTime,
            string.IsNullOrWhiteSpace(previousHeadRevisionId)
                ? null
                : previousHeadRevisionId);
    }

    public static StoreCompositionRolledBack RolledBack(
        string storeSlug,
        CompositionRevision revision,
        string? actor,
        DateTimeOffset occurredAt,
        Guid? eventId = null,
        string? correlationId = null,
        string? causationId = null)
    {
        ArgumentNullException.ThrowIfNull(revision);
        var slug = Normalize(storeSlug);
        return new(
            Metadata(
                slug,
                DomainEventTypes.StoreCompositionRolledBack,
                actor,
                occurredAt,
                eventId,
                correlationId,
                causationId),
            slug,
            revision.Id,
            revision.Number,
            revision.RolledBackFromRevisionId ?? "",
            revision.PublishedBy ?? actor ?? "",
            revision.PublishedAt ?? occurredAt.UtcDateTime,
            revision.Note);
    }

    public static DomainEventMetadata Metadata(
        string storeSlug,
        string eventType,
        string? actor,
        DateTimeOffset occurredAt,
        Guid? eventId = null,
        string? correlationId = null,
        string? causationId = null)
    {
        var slug = Normalize(storeSlug);
        var scope = ScopeRef.StoreScope(slug);
        return new DomainEventMetadata
        {
            EventId = eventId is { } id && id != Guid.Empty ? id : Guid.NewGuid(),
            EventType = eventType,
            SchemaVersion = DomainEventCatalog.CurrentSchemaVersion,
            TenantSlug = scope.StoreSlug ?? "",
            Scope = scope,
            Actor = string.IsNullOrWhiteSpace(actor) ? "system" : actor.Trim(),
            OccurredAt = occurredAt == default ? DateTimeOffset.UtcNow : occurredAt,
            CorrelationId = string.IsNullOrWhiteSpace(correlationId) ? null : correlationId.Trim(),
            CausationId = string.IsNullOrWhiteSpace(causationId) ? null : causationId.Trim()
        };
    }

    private static string Normalize(string? storeSlug) =>
        ScopeRef.StoreScope(storeSlug ?? "").StoreSlug ?? "";
}
