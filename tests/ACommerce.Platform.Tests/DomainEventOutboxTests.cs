using ACommerce.Templates.Customer.Marketplace.Services;
using ACommerce.Templates.Customer.Marketplace.Services.Composition;
using ACommerce.Templates.Customer.Marketplace.Services.Events;
using ACommerce.Templates.Customer.Marketplace.Services.Projections;
using ACommerce.Templates.Customer.Marketplace.Services.ReadModels;
using ACommerce.Templates.Customer.Marketplace.Services.Scopes;
using Marten;
using Wolverine;
using Xunit;
using Xunit.Abstractions;

namespace ACommerce.Platform.Tests;

public class DomainEventOutboxTests(ITestOutputHelper output)
{
    private const string Slug = "flower-shop";
    private static readonly DateTime T0 = new(2026, 12, 24, 10, 0, 0, DateTimeKind.Utc);

    private static CompositionLayer StoreLayer(
        string color = "#112233",
        string title = "First hero",
        string slug = Slug) => new()
    {
        Ref = CompositionLayerRef.StoreLayer(slug),
        Tokens = new() { ["color.primary"] = color },
        Variants = new() { ["header.bar"] = "compact" },
        Content = new()
        {
            ["hero.title"] = title,
            ["store.description"] = "Store description"
        },
        Schema = new()
        {
            ["material"] = new CompositionFieldSpec(
                "material", "Material", CompositionFieldKind.Text)
        }
    };

    private static CompositionRevision Revision(
        string id = "rev-1",
        long number = 1,
        string? note = "initial",
        string? publishedBy = "publisher",
        DateTime? publishedAt = null,
        string? rolledBackFrom = null,
        string slug = Slug)
    {
        var revision = new CompositionRevision
        {
            Id = id,
            StoreSlug = slug,
            Number = number,
            CreatedBy = "creator",
            CreatedAt = T0,
            Note = note,
            PublishedBy = publishedBy,
            PublishedAt = publishedAt,
            RolledBackFromRevisionId = rolledBackFrom
        };
        revision.Layers.Add(StoreLayer(slug: slug));
        return revision;
    }

    private sealed class RecordingOutboxFactory(DocWorld world) : IDomainEventOutboxFactory
    {
        public DocWorld World { get; } = world;
        public List<IDomainEvent> Events { get; } = new();
        public List<IDocumentSession> Sessions { get; } = new();
        public List<int> SaveCallsAtPublish { get; } = new();

        public IDomainEventOutbox ForSession(IDocumentSession session) =>
            new Recorder(this, session);

        private sealed class Recorder(
            RecordingOutboxFactory owner,
            IDocumentSession session) : IDomainEventOutbox
        {
            public ValueTask PublishAsync<T>(
                T domainEvent,
                CancellationToken ct = default) where T : class, IDomainEvent
            {
                ct.ThrowIfCancellationRequested();
                owner.Sessions.Add(session);
                owner.SaveCallsAtPublish.Add(owner.World.SaveCalls);
                owner.Events.Add(domainEvent);
                return ValueTask.CompletedTask;
            }
        }
    }

    private sealed record UnknownEvent(DomainEventMetadata Metadata) : IDomainEvent
    {
        public string AggregateType => "unknown";
        public string AggregateId => "unknown";
    }

    private static StoreCompositionDraftCreated Created(
        Guid? eventId,
        DateTimeOffset at,
        long number = 1,
        string slug = Slug) =>
        StoreCompositionEventFactory.DraftCreated(
            slug,
            Revision(id: $"rev-{number}", number: number, slug: slug),
            "owner",
            at,
            eventId);

    [Fact]
    public void Factory_Builds_Valid_Store_Scoped_Metadata_And_Projection_Fields()
    {
        var eventId = Guid.NewGuid();
        var occurredAt = new DateTimeOffset(2026, 12, 24, 10, 30, 0, TimeSpan.Zero);
        var created = StoreCompositionEventFactory.DraftCreated(
            "  FLOWER-SHOP ",
            Revision(note: "first draft"),
            "  owner ",
            occurredAt,
            eventId,
            " corr-1 ",
            " cause-1 ");

        Assert.Equal(DomainEventTypes.StoreCompositionDraftCreated, created.Metadata.EventType);
        Assert.Equal(DomainEventCatalog.CurrentSchemaVersion, created.Metadata.SchemaVersion);
        Assert.Equal(eventId, created.Metadata.EventId);
        Assert.Equal(Slug, created.Metadata.TenantSlug);
        Assert.Equal(ScopeRef.StoreScope(Slug), created.Metadata.Scope);
        Assert.Equal("owner", created.Metadata.Actor);
        Assert.Equal(occurredAt, created.Metadata.OccurredAt);
        Assert.Equal("corr-1", created.Metadata.CorrelationId);
        Assert.Equal("cause-1", created.Metadata.CausationId);
        Assert.True(created.Metadata.IsValid);
        Assert.Equal(DomainEventAggregateTypes.StoreComposition, created.AggregateType);
        Assert.Equal($"{Slug}/rev-1", created.AggregateId);
        Assert.Equal(Slug, created.StoreSlug);
        Assert.Equal("rev-1", created.RevisionId);
        Assert.Equal(1, created.RevisionNumber);
        Assert.Equal("creator", created.CreatedBy);
        Assert.Equal(T0, created.CreatedAt);
        Assert.Equal("first draft", created.Note);
        Assert.Equal(1, created.LayerCount);

        var defaults = StoreCompositionEventFactory.DraftCreated(
            Slug, Revision(), null, default);
        Assert.NotEqual(Guid.Empty, defaults.Metadata.EventId);
        Assert.Equal("system", defaults.Metadata.Actor);
        Assert.NotEqual(default, defaults.Metadata.OccurredAt);
        Assert.Null(defaults.Metadata.CorrelationId);
        Assert.Null(defaults.Metadata.CausationId);
        Assert.True(defaults.Metadata.IsValid);

        var publishedAt = new DateTimeOffset(2026, 12, 24, 11, 0, 0, TimeSpan.Zero);
        var published = StoreCompositionEventFactory.Published(
            Slug,
            Revision(id: "rev-2", number: 2, publishedBy: null, publishedAt: null),
            "rev-1",
            "approver",
            publishedAt,
            Guid.NewGuid());
        Assert.Equal("approver", published.PublishedBy);
        Assert.Equal(publishedAt.UtcDateTime, published.PublishedAt);
        Assert.Equal("rev-1", published.PreviousHeadRevisionId);

        var rolledBack = StoreCompositionEventFactory.RolledBack(
            Slug,
            Revision(
                id: "rev-3",
                number: 3,
                note: "restore",
                publishedBy: "editor",
                publishedAt: publishedAt.UtcDateTime,
                rolledBackFrom: "rev-1"),
            "editor",
            publishedAt,
            Guid.NewGuid());
        Assert.Equal("rev-1", rolledBack.RolledBackFromRevisionId);
        Assert.Equal("editor", rolledBack.RolledBackBy);
        Assert.Equal(publishedAt.UtcDateTime, rolledBack.RolledBackAt);
        Assert.Equal("restore", rolledBack.Note);
    }

    [Fact]
    public void Metadata_Validation_Rejects_Unknown_Unscoped_Or_Stale_Events()
    {
        var valid = StoreCompositionEventFactory.Metadata(
            Slug,
            DomainEventTypes.StoreCompositionPublished,
            "owner",
            DateTimeOffset.UtcNow);
        Assert.True(valid.IsValid);

        var invalid = new[]
        {
            valid with { EventId = Guid.Empty },
            valid with { EventType = "composition.unknown" },
            valid with { SchemaVersion = 0 },
            valid with { Scope = ScopeRef.PlatformScope },
            valid with { TenantSlug = "other-shop" },
            valid with { Actor = "   " },
            valid with { OccurredAt = default }
        };
        Assert.All(invalid, metadata => Assert.False(metadata.IsValid));

        Assert.Equal(DomainEventTypes.All, DomainEventCatalog.All.Select(d => d.EventType).ToArray());
        Assert.All(DomainEventCatalog.All, descriptor =>
        {
            Assert.Equal(DomainEventAggregateTypes.StoreComposition, descriptor.AggregateType);
            Assert.Equal(DomainEventCatalog.CurrentSchemaVersion, descriptor.SchemaVersion);
            Assert.True(DomainEventCatalog.IsKnown(descriptor.EventType));
        });
        Assert.False(DomainEventCatalog.IsKnown("composition.unknown"));
    }

    [Fact]
    public async Task Composition_Operations_Stage_All_Four_Events_Before_Saving_The_Same_Session()
    {
        var world = new DocWorld();
        var factory = new RecordingOutboxFactory(world);
        var service = new StoreCompositionService(world.Store, factory);

        var draft1 = await service.CreateDraftAsync(
            Slug, new[] { StoreLayer("#112233", "First hero") }, "creator", T0, "first");
        Assert.True(draft1.Ok, draft1.Refusal);

        var updated = await service.UpdateDraftAsync(
            Slug, draft1.Revision!.Id, new[] { StoreLayer("#223344", "Updated hero") }, "edited");
        Assert.True(updated.Ok, updated.Refusal);

        var published1 = await service.PublishAsync(
            Slug, draft1.Revision.Id, "publisher", T0.AddMinutes(1));
        Assert.True(published1.Ok, published1.Refusal);

        var draft2 = await service.CreateDraftAsync(
            Slug, new[] { StoreLayer("#334455", "Second hero") }, "creator", T0.AddMinutes(2), "second");
        Assert.True(draft2.Ok, draft2.Refusal);

        var published2 = await service.PublishAsync(
            Slug, draft2.Revision!.Id, "publisher", T0.AddMinutes(3));
        Assert.True(published2.Ok, published2.Refusal);

        var rolledBack = await service.RollbackAsync(
            Slug, draft1.Revision.Id, "editor", T0.AddMinutes(4), "restore");
        Assert.True(rolledBack.Ok, rolledBack.Refusal);

        Assert.Equal(
            new[]
            {
                DomainEventTypes.StoreCompositionDraftCreated,
                DomainEventTypes.StoreCompositionDraftUpdated,
                DomainEventTypes.StoreCompositionPublished,
                DomainEventTypes.StoreCompositionDraftCreated,
                DomainEventTypes.StoreCompositionPublished,
                DomainEventTypes.StoreCompositionRolledBack
            },
            factory.Events.Select(e => e.Metadata.EventType).ToArray());
        Assert.Equal(new[] { 0, 1, 2, 3, 4, 5 }, factory.SaveCallsAtPublish.ToArray());
        Assert.Equal(6, world.SaveCalls);
        Assert.All(factory.Sessions, session => Assert.Same(world.Session, session));
        Assert.All(factory.Events, domainEvent =>
        {
            Assert.Equal(Slug, domainEvent.Metadata.TenantSlug);
            Assert.Equal(Slug, domainEvent.Metadata.Scope.StoreSlug);
            Assert.True(domainEvent.Metadata.IsValid);
        });

        var created = Assert.IsType<StoreCompositionDraftCreated>(factory.Events[0]);
        Assert.Equal(draft1.Revision.Id, created.RevisionId);
        Assert.Equal(1, created.RevisionNumber);
        Assert.Equal("creator", created.CreatedBy);
        Assert.Equal(T0, created.CreatedAt);
        Assert.Equal("first", created.Note);
        Assert.Equal(1, created.LayerCount);
        Assert.Equal(new DateTimeOffset(T0, TimeSpan.Zero), created.Metadata.OccurredAt);

        var updatedEvent = Assert.IsType<StoreCompositionDraftUpdated>(factory.Events[1]);
        Assert.Equal(draft1.Revision.Id, updatedEvent.RevisionId);
        Assert.Equal("edited", updatedEvent.Note);
        Assert.Equal(1, updatedEvent.LayerCount);
        Assert.Equal("creator", updatedEvent.Metadata.Actor);

        var firstPublish = Assert.IsType<StoreCompositionPublished>(factory.Events[2]);
        Assert.Equal(draft1.Revision.Id, firstPublish.RevisionId);
        Assert.Equal("publisher", firstPublish.PublishedBy);
        Assert.Equal(T0.AddMinutes(1), firstPublish.PublishedAt);
        Assert.Null(firstPublish.PreviousHeadRevisionId);

        var secondPublish = Assert.IsType<StoreCompositionPublished>(factory.Events[4]);
        Assert.Equal(draft2.Revision.Id, secondPublish.RevisionId);
        Assert.Equal(2, secondPublish.RevisionNumber);
        Assert.Equal(draft1.Revision.Id, secondPublish.PreviousHeadRevisionId);

        var rollbackEvent = Assert.IsType<StoreCompositionRolledBack>(factory.Events[5]);
        Assert.Equal(rolledBack.Revision!.Id, rollbackEvent.RevisionId);
        Assert.Equal(3, rollbackEvent.RevisionNumber);
        Assert.Equal(draft1.Revision.Id, rollbackEvent.RolledBackFromRevisionId);
        Assert.Equal("editor", rollbackEvent.RolledBackBy);
        Assert.Equal("restore", rollbackEvent.Note);
        output.WriteLine($"staged events: {factory.Events.Count}; save counts before staging: {string.Join(',', factory.SaveCallsAtPublish)}");
    }

    [Fact]
    public async Task Refused_Composition_Operations_Stage_No_Events_And_Write_Nothing()
    {
        var world = new DocWorld();
        var factory = new RecordingOutboxFactory(world);
        var service = new StoreCompositionService(world.Store, factory);

        var invalidSlug = await service.CreateDraftAsync(
            "bad slug!", new[] { StoreLayer() }, "creator", T0);
        Assert.False(invalidSlug.Ok);

        var missingLedger = await service.PublishAsync(Slug, "rev-missing", "publisher", T0);
        Assert.False(missingLedger.Ok);
        Assert.Empty(factory.Events);
        Assert.Equal(0, world.SaveCalls);

        var draft = await service.CreateDraftAsync(
            Slug, new[] { StoreLayer() }, "creator", T0);
        Assert.True(draft.Ok);
        var eventsBefore = factory.Events.Count;
        var savesBefore = world.SaveCalls;

        var updateMissing = await service.UpdateDraftAsync(
            Slug, "rev-missing", new[] { StoreLayer() }, "no");
        Assert.False(updateMissing.Ok);

        var publishMissing = await service.PublishAsync(Slug, "rev-missing", "publisher", T0);
        Assert.False(publishMissing.Ok);

        var rollbackMissing = await service.RollbackAsync(Slug, "rev-missing", "editor", T0);
        Assert.False(rollbackMissing.Ok);

        var wrongStoreLayer = await service.UpdateDraftAsync(
            Slug, draft.Revision!.Id, new[] { StoreLayer(slug: "other-shop") }, "bad");
        Assert.False(wrongStoreLayer.Ok);

        Assert.Equal(eventsBefore, factory.Events.Count);
        Assert.Equal(savesBefore, world.SaveCalls);
    }

    [Fact]
    public async Task A_Ledger_Write_Failure_Before_Staging_Stages_No_Event()
    {
        var world = new DocWorld();
        var factory = new RecordingOutboxFactory(world);
        var service = new StoreCompositionService(world.Store, factory);
        world.BeforeMember = name =>
        {
            if (name == "Store")
                throw new InvalidOperationException("ledger write failed");
        };

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.CreateDraftAsync(Slug, new[] { StoreLayer() }, "creator", T0));

        Assert.Empty(factory.Events);
        Assert.Empty(factory.Sessions);
        Assert.Equal(0, world.SaveCalls);
    }

    [Fact]
    public void Projector_Folds_All_Event_Types_Counts_Head_And_Latest_Revision()
    {
        var model = StoreActivityProjector.Empty(Slug);
        var at = new DateTimeOffset(2026, 12, 24, 10, 0, 0, TimeSpan.Zero);
        var events = new IDomainEvent[]
        {
            StoreCompositionEventFactory.DraftCreated(Slug, Revision("rev-1", 1), "owner", at, Guid.NewGuid()),
            StoreCompositionEventFactory.DraftUpdated(Slug, Revision("rev-1", 1, note: "edited"), "editor", at.AddMinutes(1), Guid.NewGuid()),
            StoreCompositionEventFactory.Published(Slug, Revision("rev-1", 1, publishedBy: "publisher", publishedAt: at.AddMinutes(2).UtcDateTime), null, "publisher", at.AddMinutes(2), Guid.NewGuid()),
            StoreCompositionEventFactory.DraftCreated(Slug, Revision("rev-2", 2), "owner", at.AddMinutes(3), Guid.NewGuid()),
            StoreCompositionEventFactory.Published(Slug, Revision("rev-2", 2, publishedBy: "publisher2", publishedAt: at.AddMinutes(4).UtcDateTime), "rev-1", "publisher2", at.AddMinutes(4), Guid.NewGuid()),
            StoreCompositionEventFactory.RolledBack(
                Slug,
                Revision("rev-3", 3, note: "restore", publishedBy: "editor", publishedAt: at.AddMinutes(5).UtcDateTime, rolledBackFrom: "rev-1"),
                "editor",
                at.AddMinutes(5),
                Guid.NewGuid())
        };

        foreach (var domainEvent in events)
        {
            var outcome = StoreActivityProjector.Apply(model, domainEvent);
            Assert.True(outcome.Changed);
            Assert.False(outcome.Duplicate);
            Assert.Null(outcome.Refusal);
            Assert.Same(model, outcome.Model);
        }

        Assert.Equal(6, model.TotalEvents);
        Assert.Equal(2, model.DraftsCreated);
        Assert.Equal(1, model.DraftsUpdated);
        Assert.Equal(2, model.CompositionsPublished);
        Assert.Equal(1, model.CompositionsRolledBack);
        Assert.Equal(3, model.LatestRevisionNumber);
        Assert.Equal("rev-3", model.HeadRevisionId);
        Assert.Equal("editor", model.HeadPublishedBy);
        Assert.Equal(at.AddMinutes(5), model.LastEventAt);
        Assert.Equal(6, model.ProcessedEventIds.Count);
        Assert.Equal(6, model.RecentEvents.Count);
        Assert.Equal(events[5].Metadata.EventId, model.RecentEvents[0].EventId);
        Assert.Equal(DomainEventTypes.StoreCompositionRolledBack, model.RecentEvents[0].EventType);
        Assert.Equal("rev-3", model.RecentEvents[0].RevisionId);
        Assert.Equal(3, model.RecentEvents[0].RevisionNumber);
    }

    [Fact]
    public void Projector_Deduplicates_And_Refuses_Invalid_Or_Mismatched_Events_Without_Mutation()
    {
        var at = new DateTimeOffset(2026, 12, 24, 10, 0, 0, TimeSpan.Zero);
        var eventId = Guid.NewGuid();
        var valid = Created(eventId, at);
        var model = StoreActivityProjector.Empty(Slug);

        var first = StoreActivityProjector.Apply(model, valid);
        Assert.True(first.Changed);
        Assert.False(first.Duplicate);
        Assert.Null(first.Refusal);

        var duplicate = StoreActivityProjector.Apply(model, valid);
        Assert.False(duplicate.Changed);
        Assert.True(duplicate.Duplicate);
        Assert.Null(duplicate.Refusal);
        Assert.Equal(1, model.TotalEvents);
        Assert.Equal(1, model.ProcessedEventIds.Count);
        Assert.Single(model.RecentEvents);

        var invalidMetadata = valid with { Metadata = valid.Metadata with { EventId = Guid.Empty } };
        var invalidOutcome = StoreActivityProjector.Apply(model, invalidMetadata);
        Assert.False(invalidOutcome.Changed);
        Assert.False(invalidOutcome.Duplicate);
        Assert.Equal("event_metadata_invalid", invalidOutcome.Refusal);

        var unsupported = new UnknownEvent(valid.Metadata with { EventId = Guid.NewGuid() });
        var unsupportedOutcome = StoreActivityProjector.Apply(model, unsupported);
        Assert.False(unsupportedOutcome.Changed);
        Assert.Equal("event_type_unsupported", unsupportedOutcome.Refusal);

        var otherStore = Created(Guid.NewGuid(), at.AddSeconds(1), slug: "other-shop");
        var scopeOutcome = StoreActivityProjector.Apply(model, otherStore);
        Assert.False(scopeOutcome.Changed);
        Assert.Equal("store_scope_mismatch", scopeOutcome.Refusal);

        var eventStoreMismatch = valid with { StoreSlug = "other-shop" };
        var storeOutcome = StoreActivityProjector.Apply(model, eventStoreMismatch);
        Assert.False(storeOutcome.Changed);
        Assert.Equal("event_store_mismatch", storeOutcome.Refusal);

        Assert.Equal(1, model.TotalEvents);
        Assert.Equal(1, model.ProcessedEventIds.Count);
        Assert.Single(model.RecentEvents);
        Assert.Equal(Slug, model.StoreSlug);
    }

    [Fact]
    public void Projector_Handles_Out_Of_Order_Events_And_Bounds_Recent_And_Processed_Lists()
    {
        var at = new DateTimeOffset(2026, 12, 24, 10, 0, 0, TimeSpan.Zero);
        var model = StoreActivityProjector.Empty(Slug);

        var late = StoreCompositionEventFactory.Published(
            Slug,
            Revision("rev-2", 2, publishedBy: "publisher", publishedAt: at.AddMinutes(10).UtcDateTime),
            "rev-1",
            "publisher",
            at.AddMinutes(10),
            Guid.NewGuid());
        var early = StoreCompositionEventFactory.DraftCreated(
            Slug, Revision("rev-1", 1), "owner", at, Guid.NewGuid());

        Assert.True(StoreActivityProjector.Apply(model, late).Changed);
        Assert.True(StoreActivityProjector.Apply(model, early).Changed);
        Assert.Equal(2, model.TotalEvents);
        Assert.Equal(2, model.LatestRevisionNumber);
        Assert.Equal("rev-2", model.HeadRevisionId);
        Assert.Equal(at.AddMinutes(10), model.LastEventAt);
        Assert.Equal(2, model.RecentEvents[0].RevisionNumber);
        Assert.Equal(1, model.RecentEvents[1].RevisionNumber);

        var bulk = StoreActivityProjector.Empty(Slug);
        for (var i = 0; i < 1005; i++)
        {
            var id = Guid.Parse($"{i + 1:D8}-0000-0000-0000-000000000000");
            var domainEvent = StoreCompositionEventFactory.DraftCreated(
                Slug,
                Revision($"rev-{i + 1}", i + 1),
                "owner",
                at.AddSeconds(i),
                id);
            Assert.True(StoreActivityProjector.Apply(bulk, domainEvent).Changed);
        }

        Assert.Equal(1005, bulk.TotalEvents);
        Assert.Equal(1000, bulk.ProcessedEventIds.Count);
        Assert.Equal(50, bulk.RecentEvents.Count);
        Assert.Equal(1005, bulk.LatestRevisionNumber);
        Assert.DoesNotContain(Guid.Parse("00000001-0000-0000-0000-000000000000"), bulk.ProcessedEventIds);
        Assert.Contains(Guid.Parse("00000006-0000-0000-0000-000000000000"), bulk.ProcessedEventIds);
        Assert.Contains(Guid.Parse("00001005-0000-0000-0000-000000000000"), bulk.ProcessedEventIds);
        Assert.Equal(1005, bulk.RecentEvents[0].RevisionNumber);
        Assert.Equal(956, bulk.RecentEvents[^1].RevisionNumber);
    }

    [Fact]
    public async Task Projection_Handler_Saves_Once_And_Duplicate_Does_Not_Write_Again()
    {
        var world = new DocWorld();
        var at = new DateTimeOffset(2026, 12, 24, 10, 0, 0, TimeSpan.Zero);
        var domainEvent = Created(Guid.NewGuid(), at);

        await StoreActivityProjectionHandler.Handle(domainEvent, world.Store, CancellationToken.None);

        Assert.Equal(1, world.SaveCalls);
        Assert.Equal(1, world.Wrote<StoreActivityReadModel>());
        var stored = world.Read<StoreActivityReadModel>(StoreActivityReadModel.DocumentId);
        Assert.NotNull(stored);
        Assert.Equal(Slug, stored!.StoreSlug);
        Assert.Equal(1, stored.TotalEvents);
        Assert.Equal(1, stored.DraftsCreated);

        await StoreActivityProjectionHandler.Handle(domainEvent, world.Store, CancellationToken.None);

        Assert.Equal(1, world.SaveCalls);
        Assert.Equal(1, world.Wrote<StoreActivityReadModel>());
        Assert.Equal(1, stored.TotalEvents);
        Assert.Single(stored.ProcessedEventIds);
    }

    [Fact]
    public async Task Projection_Handler_Refuses_Mismatched_Or_Invalid_Events_Without_Writing()
    {
        var world = new DocWorld();
        var at = new DateTimeOffset(2026, 12, 24, 10, 0, 0, TimeSpan.Zero);
        var valid = Created(Guid.NewGuid(), at);
        var mismatched = valid with { StoreSlug = "other-shop" };

        await StoreActivityProjectionHandler.Handle(mismatched, world.Store, CancellationToken.None);
        await StoreActivityProjectionHandler.Handle(
            valid with { Metadata = valid.Metadata with { Actor = " " } },
            world.Store,
            CancellationToken.None);

        Assert.Equal(0, world.SaveCalls);
        Assert.Empty(world.Stored);
    }

    [Fact]
    public async Task Store_Activity_Queries_Read_Normalized_Slugs_And_Reject_Invalid_Without_A_Session()
    {
        var world = new DocWorld();
        var model = StoreActivityProjector.Empty(Slug);
        model.TotalEvents = 2;
        world.Put(model);
        var queries = new StoreActivityQueries(world.Store);

        var found = await queries.GetAsync("  FLOWER-SHOP ");
        Assert.NotNull(found);
        Assert.Equal(2, found!.TotalEvents);
        Assert.Contains("QuerySession", world.Members);
        Assert.Contains("LoadAsync", world.Members);

        var emptyWorld = new DocWorld();
        var emptyQueries = new StoreActivityQueries(emptyWorld.Store);
        Assert.Null(await emptyQueries.GetAsync("bad slug!"));
        Assert.Empty(emptyWorld.Touches);
        Assert.Null(await emptyQueries.GetAsync("missing-shop"));
        Assert.Contains("QuerySession", emptyWorld.Touches);
        Assert.Contains("LoadAsync", emptyWorld.Touches);
    }

    [Fact]
    public void Domain_Event_Projections_Configure_Discovers_Handler_And_Durable_Queues()
    {
        var opts = new WolverineOptions();
        DomainEventProjections.Configure(opts);

        var source = File.ReadAllText(Path.Combine(
            ThemeZeroEquivalenceTests.RepoRoot,
            "libs",
            "templates",
            "ACommerce.Templates.Customer.Marketplace",
            "Services",
            "Projections",
            "StoreActivityProjection.cs"));
        Assert.Contains(
            "opts.Discovery.IncludeType(typeof(StoreActivityProjectionHandler));",
            source,
            StringComparison.Ordinal);
        foreach (var eventType in new[]
                 {
                     nameof(StoreCompositionDraftCreated),
                     nameof(StoreCompositionDraftUpdated),
                     nameof(StoreCompositionPublished),
                     nameof(StoreCompositionRolledBack)
                 })
            Assert.Contains(
                $"opts.LocalQueueFor<{eventType}>().UseDurableInbox();",
                source,
                StringComparison.Ordinal);
        Assert.DoesNotContain("IncludeAssembly", source, StringComparison.Ordinal);
    }
}
