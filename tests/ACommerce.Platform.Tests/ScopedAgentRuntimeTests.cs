using System.Reflection;
using ACommerce.Kit.Tenants;
using ACommerce.Templates.Customer.Marketplace.Services;
using ACommerce.Templates.Customer.Marketplace.Services.Agents;
using ACommerce.Templates.Customer.Marketplace.Services.Composition;
using ACommerce.Templates.Customer.Marketplace.Services.Scopes;
using Xunit;

namespace ACommerce.Platform.Tests;

public class ScopedAgentRuntimeTests
{
    private const string Slug = "flower-shop";
    private static readonly Guid OwnerId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid MemberId = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly DateTime T0 = new(2026, 12, 24, 10, 0, 0, DateTimeKind.Utc);

    private sealed class RecordingStudioHandler : IScopedAgentToolHandler
    {
        public int Calls { get; private set; }
        public string? LastTool { get; private set; }
        public AgentToolStage? LastStage { get; private set; }
        public ScopeContext? LastContext { get; private set; }

        public Task<AgentToolHandlerResult> ExecuteAsync(
            AgentToolDescriptor descriptor,
            AgentToolStage stage,
            ScopeContext context,
            System.Text.Json.JsonElement input,
            CancellationToken ct)
        {
            Calls++;
            LastTool = descriptor.Name;
            LastStage = stage;
            LastContext = context;
            return Task.FromResult(AgentToolHandlerResult.Success("ok"));
        }
    }

    private static ScopeSignals StoreOwnerSignals(Guid? owner = null)
    {
        var ownerId = owner ?? OwnerId;
        return new ScopeSignals(
            TenantSlug: Slug,
            RequestedKind: ScopeKind.Store,
            StoreOwnerUserId: ownerId,
            PlatformArea: "studio",
            Principal: ScopePrincipal.StoreOwner(ownerId));
    }

    private static ScopeSignals PlatformSignals(Guid? admin = null)
        => new(
            PlatformArea: "admin",
            Principal: ScopePrincipal.PlatformAdmin(admin ?? OwnerId));

    private static AgentToolRegistry Registry(
        DocWorld world,
        RecordingStudioHandler? studio = null)
        => StudioAgentToolCatalog.CreateRegistry(
            studio ?? new RecordingStudioHandler(),
            ScopedStoreAgentTools.Registrations(
                new StoreCompositionService(world.Store)));

    private static CompositionLayer StoreLayer(string color, string title) => new()
    {
        Ref = CompositionLayerRef.StoreLayer(Slug),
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

    // ─── سِجلُّ الأَدَواتِ: التَوافُقُ مَعَ أَدَواتِ الاستوديو القائِمَة ─────

    [Fact]
    public void Registry_Studio_Descriptors_Preserve_Every_Legacy_Name_Description_And_Schema()
    {
        var build = typeof(AgentService).GetMethod(
            "BuildAbstractTools",
            BindingFlags.NonPublic | BindingFlags.Static,
            Type.EmptyTypes);
        Assert.NotNull(build);
        var legacy = (List<AgentToolDef>)build!.Invoke(null, null)!;
        var world = new DocWorld();
        var registry = Registry(world);

        Assert.Equal(legacy.Count + 4, registry.Count);
        foreach (var tool in legacy)
        {
            var descriptor = registry.Descriptor(tool.Name);
            Assert.NotNull(descriptor);
            Assert.Equal(tool.Description, descriptor!.Description);
            Assert.Equal(tool.InputSchemaJson, descriptor.InputSchemaJson);
            Assert.Equal("tenant.manage", descriptor.Requirement.Permission);
            Assert.Equal(
                tool.Name == "create_tenant" ? ScopeKind.Platform : ScopeKind.Store,
                descriptor.Requirement.Kind);
            Assert.Equal(AgentToolApply.ExplicitApproval, descriptor.Semantics.Apply);
        }

        var create = registry.Descriptor("create_tenant")!;
        Assert.Equal(AgentToolRollback.Irreversible, create.Semantics.Rollback);
        Assert.True(create.Requirement.AllowStoreOwner);
        Assert.True(create.Requirement.AllowPlatformAdmin);

        var branding = registry.Descriptor("set_branding")!;
        Assert.Equal(AgentToolRollback.None, branding.Semantics.Rollback);
    }

    [Fact]
    public void Registry_Scoped_Store_Tools_Declare_Schema_Permission_Scope_And_Semantics()
    {
        var world = new DocWorld();
        var registry = Registry(world);

        foreach (var name in new[]
                 {
                     ScopedStoreAgentTools.CurrentTool,
                     ScopedStoreAgentTools.PreviewTool,
                     ScopedStoreAgentTools.ApplyTool,
                     ScopedStoreAgentTools.RollbackTool
                 })
        {
            var descriptor = registry.Descriptor(name);
            Assert.NotNull(descriptor);
            Assert.Equal(ScopeKind.Store, descriptor!.Requirement.Kind);
            Assert.Equal("tenant.manage", descriptor.Requirement.Permission);
            Assert.True(descriptor.Requirement.AllowPlatformAdmin);
            Assert.True(descriptor.Requirement.AllowStoreOwner);
            Assert.True(descriptor.Requirement.AllowStoreMember);
            Assert.False(descriptor.Requirement.AllowSeller);
            Assert.False(descriptor.Requirement.AllowCustomer);
            Assert.Contains("\"slug\"", descriptor.InputSchemaJson);
            Assert.Null(registry.ValidateSchema(
                name,
                name == ScopedStoreAgentTools.RollbackTool
                    ? """{"slug":"flower-shop","target_revision_id":"rev-1"}"""
                    : name == ScopedStoreAgentTools.ApplyTool
                        ? """{"slug":"flower-shop","revision_id":"rev-1"}"""
                        : """{"slug":"flower-shop"}"""));
        }

        var preview = registry.Descriptor(ScopedStoreAgentTools.PreviewTool)!;
        Assert.Equal(AgentToolPreview.DryRun, preview.Semantics.Preview);
        Assert.Equal(AgentToolApply.None, preview.Semantics.Apply);
        Assert.Equal(AgentToolRollback.None, preview.Semantics.Rollback);

        var apply = registry.Descriptor(ScopedStoreAgentTools.ApplyTool)!;
        Assert.Equal(AgentToolPreview.DryRun, apply.Semantics.Preview);
        Assert.Equal(AgentToolApply.ExplicitApproval, apply.Semantics.Apply);
        Assert.Equal(AgentToolRollback.CompensatingUseCase, apply.Semantics.Rollback);
        Assert.Equal(ScopedStoreAgentTools.RollbackTool, apply.Semantics.RollbackTool);

        var rollback = registry.Descriptor(ScopedStoreAgentTools.RollbackTool)!;
        Assert.Equal(AgentToolApply.ExplicitApproval, rollback.Semantics.Apply);
        Assert.Equal(AgentToolRollback.CompensatingUseCase, rollback.Semantics.Rollback);
    }

    [Fact]
    public void Registry_Rejects_Unknown_Or_Invalid_Schema_Payloads()
    {
        var registry = Registry(new DocWorld());

        Assert.NotNull(registry.ValidateSchema("no_such_tool", "{}"));
        Assert.Contains("أَداة غَير مَعروفَة",
            registry.ValidateSchema("no_such_tool", "{}"));
        Assert.NotNull(registry.ValidateSchema(
            ScopedStoreAgentTools.CurrentTool, """
            {"slug":"bad slug"}
            """));
        Assert.NotNull(registry.ValidateSchema(
            ScopedStoreAgentTools.CurrentTool, "not json"));
    }

    // ─── السِياسَةُ وَالنِّطاقُ ────────────────────────────────────────────

    [Fact]
    public void Policy_Allows_Store_Owner_On_Studio_Create_Only_When_Declared()
    {
        var context = new ScopeContext(
            ScopeRef.PlatformScope,
            ScopePrincipal.StoreOwner(OwnerId),
            StoreOwnerUserId: OwnerId,
            PlatformArea: "studio");

        Assert.True(ScopePolicy.Authorize(
            context, StudioAgentToolCatalog.StudioCreateRequirement).Allowed);
        Assert.False(ScopePolicy.Authorize(
            context, ScopeRequirement.Platform()).Allowed);

        var wrongOwner = context with { Principal = ScopePrincipal.StoreOwner(Guid.NewGuid()) };
        Assert.Equal(ScopeRefusalCodes.OwnerMismatch,
            ScopePolicy.Authorize(
                wrongOwner, StudioAgentToolCatalog.StudioCreateRequirement).Refusal);
    }

    [Fact]
    public void Runtime_Is_Keyed_By_Scope_And_Filters_Tools_By_Kind_And_Authority()
    {
        var world = new DocWorld();
        var runtime = new ScopedAgentRuntime(new UseCasePipeline(), Registry(world));

        var platform = runtime.Resolve(PlatformSignals());
        Assert.True(platform.Ok);
        Assert.Equal("platform", ScopedAgentRuntime.AgentKey(platform.Context!));
        Assert.Equal("Studio", ScopedAgentRuntime.AgentName(platform.Context!));

        var store = runtime.Resolve(StoreOwnerSignals());
        Assert.True(store.Ok);
        Assert.Equal($"store:{Slug}", ScopedAgentRuntime.AgentKey(store.Context!));
        Assert.Equal("Store", ScopedAgentRuntime.AgentName(store.Context!));

        var platformTools = runtime.ToolsFor(PlatformSignals())
            .Select(d => d.Name).ToList();
        Assert.Equal(new[] { "create_tenant" }, platformTools);

        var ownerTools = runtime.ToolsFor(StoreOwnerSignals())
            .Select(d => d.Name).ToList();
        Assert.DoesNotContain("create_tenant", ownerTools);
        Assert.Contains("set_branding", ownerTools);
        Assert.Contains(ScopedStoreAgentTools.CurrentTool, ownerTools);
        Assert.Contains(ScopedStoreAgentTools.ApplyTool, ownerTools);

        var member = new ScopeSignals(
            TenantSlug: Slug,
            RequestedKind: ScopeKind.Store,
            StoreOwnerUserId: OwnerId,
            Principal: ScopePrincipal.StoreMember(MemberId, "customer"));
        Assert.Empty(runtime.ToolsFor(member));
    }

    [Fact]
    public async Task Runtime_Runs_Handler_Under_Resolved_Context_And_Denies_Missing_Permission()
    {
        var studio = new RecordingStudioHandler();
        var runtime = new ScopedAgentRuntime(
            new UseCasePipeline(), Registry(new DocWorld(), studio));

        var allowed = new ScopeSignals(
            TenantSlug: Slug,
            RequestedKind: ScopeKind.Store,
            StoreOwnerUserId: OwnerId,
            PlatformArea: "admin",
            Principal: ScopePrincipal.StoreMember(
                MemberId, "tenant_admin", new[] { "tenant.manage" }));

        var ok = await runtime.ExecuteAsync(
            "set_branding",
            """{"slug":"flower-shop","name":"Bloom"}""",
            allowed);
        Assert.True(ok.Ok);
        Assert.Equal("Store", ok.AgentName);
        Assert.Equal($"store:{Slug}", ok.AgentKey);
        Assert.Equal(AgentToolStage.Apply, ok.Stage);
        Assert.Equal(1, studio.Calls);
        Assert.Equal(MemberId, studio.LastContext!.Principal.UserId);
        Assert.Equal(ScopeKind.Store, studio.LastContext.Scope.Kind);

        var deniedSignals = allowed with
        {
            Principal = ScopePrincipal.StoreMember(MemberId, "customer")
        };
        var denied = await runtime.ExecuteAsync(
            "set_branding",
            """{"slug":"flower-shop","name":"Bloom"}""",
            deniedSignals);
        Assert.False(denied.Ok);
        Assert.Equal(ScopeRefusalCodes.PermissionMissing, denied.Refusal);
        Assert.Contains("غَير مَسموح", denied.Message);
        Assert.Equal(1, studio.Calls);
    }

    [Fact]
    public async Task Runtime_Refuses_Wrong_Scope_And_Unsupported_Stage()
    {
        var studio = new RecordingStudioHandler();
        var runtime = new ScopedAgentRuntime(
            new UseCasePipeline(), Registry(new DocWorld(), studio));

        var wrongScope = await runtime.ExecuteAsync(
            "create_tenant",
            """{"slug":"new-shop"}""",
            StoreOwnerSignals());
        Assert.False(wrongScope.Ok);
        Assert.Equal(ScopeRefusalCodes.WrongScope, wrongScope.Refusal);
        Assert.Equal(0, studio.Calls);

        var wrongStage = await runtime.ExecuteAsync(
            ScopedStoreAgentTools.PreviewTool,
            """{"slug":"flower-shop"}""",
            StoreOwnerSignals(),
            AgentToolStage.Apply);
        Assert.False(wrongStage.Ok);
        Assert.Equal("agent_tool_stage_unsupported", wrongStage.Refusal);
        Assert.Equal(
            AgentToolStage.Apply,
            wrongStage.Stage);
    }

    // ─── أَدَواتُ تَركيبِ المَتجَرِ المَحصورَةُ بِالنِّطاق ─────────────────

    [Fact]
    public async Task Composition_Tools_Preview_Without_Writing_And_Apply_And_Rollback_Through_Scopes()
    {
        var world = new DocWorld();
        var service = new StoreCompositionService(world.Store);
        var runtime = new ScopedAgentRuntime(
            new UseCasePipeline(), Registry(world));
        var owner = StoreOwnerSignals();

        var draft1 = await service.CreateDraftAsync(
            Slug, new[] { StoreLayer("#112233", "First hero") }, "seed", T0);
        Assert.True(draft1.Ok, draft1.Refusal);
        var published1 = await service.PublishAsync(
            Slug, draft1.Revision!.Id, "seed", T0);
        Assert.True(published1.Ok, published1.Refusal);

        var draft2 = await service.CreateDraftAsync(
            Slug, new[] { StoreLayer("#223344", "Second hero") }, "seed", T0);
        Assert.True(draft2.Ok, draft2.Refusal);

        world.SaveCalls = 0;
        var preview = await runtime.ExecuteAsync(
            ScopedStoreAgentTools.PreviewTool,
            $$"""{"slug":"{{Slug}}","revision_id":"{{draft2.Revision!.Id}}"}""",
            owner,
            AgentToolStage.Preview);
        Assert.True(preview.Ok, preview.Message);
        Assert.Equal(0, world.SaveCalls);
        Assert.Contains(draft2.Revision!.Id, preview.OutputJson);
        Assert.Contains("#223344", preview.OutputJson);
        Assert.Contains("store:flower-shop", preview.OutputJson);

        var current = await runtime.ExecuteAsync(
            ScopedStoreAgentTools.CurrentTool,
            $$"""{"slug":"{{Slug}}"}""",
            owner,
            AgentToolStage.Apply);
        Assert.True(current.Ok, current.Message);
        Assert.Equal(0, world.SaveCalls);
        Assert.Contains(draft1.Revision.Id, current.OutputJson);
        Assert.Contains("#112233", current.OutputJson);

        var previewStageOfApply = await runtime.ExecuteAsync(
            ScopedStoreAgentTools.ApplyTool,
            $$"""{"slug":"{{Slug}}","revision_id":"{{draft2.Revision.Id}}"}""",
            owner,
            AgentToolStage.Preview);
        Assert.True(previewStageOfApply.Ok, previewStageOfApply.Message);
        Assert.Equal(0, world.SaveCalls);

        var applied = await runtime.ExecuteAsync(
            ScopedStoreAgentTools.ApplyTool,
            $$"""{"slug":"{{Slug}}","revision_id":"{{draft2.Revision.Id}}"}""",
            owner,
            AgentToolStage.Apply);
        Assert.True(applied.Ok, applied.Message);
        Assert.True(world.SaveCalls > 0);
        Assert.Contains(draft2.Revision.Id, applied.OutputJson);
        Assert.Equal(ScopedStoreAgentTools.RollbackTool, applied.RollbackTool);

        var afterApply = await service.CurrentAsync(Slug);
        Assert.Equal("#223344", afterApply.Value!.Theme["color.primary"]);

        var savesBeforeRollback = world.SaveCalls;
        var rolledBack = await runtime.ExecuteAsync(
            ScopedStoreAgentTools.RollbackTool,
            $$"""{"slug":"{{Slug}}","target_revision_id":"{{draft1.Revision.Id}}","note":"restore"}""",
            owner);
        Assert.True(rolledBack.Ok, rolledBack.Message);
        Assert.True(world.SaveCalls > savesBeforeRollback);

        var ledger = await service.GetLedgerAsync(Slug);
        var newRevision = ledger.Current();
        Assert.NotNull(newRevision);
        Assert.Equal(draft1.Revision.Id, newRevision!.RolledBackFromRevisionId);
        Assert.NotEqual(draft1.Revision.Id, newRevision.Id);
        Assert.NotEqual(draft2.Revision.Id, newRevision.Id);

        var afterRollback = await service.CurrentAsync(Slug);
        Assert.Equal("#112233", afterRollback.Value!.Theme["color.primary"]);
        Assert.Equal("First hero", afterRollback.Value.Content["hero.title"]);
    }

    [Fact]
    public async Task Composition_Tools_Refuse_A_Slug_Outside_The_Resolved_Scope()
    {
        var world = new DocWorld();
        var service = new StoreCompositionService(world.Store);
        var runtime = new ScopedAgentRuntime(
            new UseCasePipeline(), Registry(world));

        var draft = await service.CreateDraftAsync(
            Slug, new[] { StoreLayer("#112233", "First hero") }, "seed", T0);
        Assert.True(draft.Ok);
        world.SaveCalls = 0;

        var refused = await runtime.ExecuteAsync(
            ScopedStoreAgentTools.ApplyTool,
            $$"""{"slug":"other-shop","revision_id":"{{draft.Revision!.Id}}"}""",
            StoreOwnerSignals());

        Assert.False(refused.Ok);
        Assert.Equal(ScopeRefusalCodes.WrongScope, refused.Refusal);
        Assert.Contains("خارِجَ نِطاقِ المَتجَر", refused.Message);
        Assert.Equal(0, world.SaveCalls);
    }

    [Fact]
    public async Task Composition_Preview_Stage_Without_A_Revision_Uses_The_Head()
    {
        var world = new DocWorld();
        var service = new StoreCompositionService(world.Store);
        var runtime = new ScopedAgentRuntime(
            new UseCasePipeline(), Registry(world));

        var draft = await service.CreateDraftAsync(
            Slug, new[] { StoreLayer("#112233", "First hero") }, "seed", T0);
        Assert.True(draft.Ok);
        Assert.True((await service.PublishAsync(
            Slug, draft.Revision!.Id, "seed", T0)).Ok);
        world.SaveCalls = 0;

        var preview = await runtime.ExecuteAsync(
            ScopedStoreAgentTools.PreviewTool,
            $$"""{"slug":"{{Slug}}"}""",
            StoreOwnerSignals(),
            AgentToolStage.Preview);
        Assert.True(preview.Ok, preview.Message);
        Assert.Equal(0, world.SaveCalls);
        Assert.Contains(draft.Revision.Id, preview.OutputJson);
    }

    // ─── تَوافُقُ المُنَفِّذِ القائِم ────────────────────────────────────────

    [Fact]
    public async Task Legacy_Executor_Still_Rejects_Unapproved_Ownership_And_Unknown_Tools()
    {
        var world = new DocWorld().Put(new Tenant
        {
            Id = Slug,
            OwnerUserId = OwnerId
        });
        var executor = new AgentToolExecutor(
            world.Store, new TenantRoleService(world.Store));

        var foreignOwner = await executor.ExecuteAsync(
            "set_branding",
            """{"slug":"flower-shop","name":"Bloom"}""",
            Guid.NewGuid());
        Assert.False(foreignOwner.Ok);
        Assert.Contains("غَير مَسموح", foreignOwner.Message);

        var unknown = await executor.ExecuteAsync(
            "no_such_tool", "{}", OwnerId);
        Assert.False(unknown.Ok);
        Assert.Contains("أَداة غَير مَعروفَة", unknown.Message);
    }
}
