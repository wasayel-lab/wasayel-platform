using System.Reflection;
using ACommerce.Templates.Customer.Marketplace.Services;
using ACommerce.Templates.Customer.Marketplace.Services.Incubator;
using Xunit;

namespace ACommerce.Platform.Tests;

public class AgentFailoverAndTrialTests
{
    [Fact]
    public void ResolveChain_ReadsOrderedNumericFallbacks()
    {
        var cfg = AgentCfg.Of(
            ("Agents:Studio:Provider", "openai"),
            ("Agents:Studio:ApiKey", "k-main"),
            ("Agents:Studio:BaseUrl", "https://api.groq.com/openai"),
            ("Agents:Studio:Model", "m-main"),
            ("Agents:Studio:Fallbacks:10:Provider", "gemini"),
            ("Agents:Studio:Fallbacks:10:ApiKey", "k-10"),
            ("Agents:Studio:Fallbacks:10:Model", "m-10"),
            ("Agents:Studio:Fallbacks:2:Provider", "openai"),
            ("Agents:Studio:Fallbacks:2:ApiKey", "k-2"),
            ("Agents:Studio:Fallbacks:2:BaseUrl", "https://api.cerebras.ai"),
            ("Agents:Studio:Fallbacks:2:Model", "m-2"));

        var chain = AgentProfileResolver.ResolveChain(
            cfg, AgentNames.Studio, reviewLane: false, env: AgentCfg.NoEnv);

        Assert.Equal(3, chain.Count);
        Assert.Equal(new[] { "m-main", "m-2", "m-10" }, chain.Select(p => p.Model));
        Assert.Equal(new[] { "openai", "openai", "gemini" }, chain.Select(p => p.Provider));
        Assert.Equal(new[] { "k-main", "k-2", "k-10" }, chain.Select(p => p.ApiKey));
    }

    [Fact]
    public void ResolveChain_ReviewerLaneComesFirstThenMainFallback()
    {
        var cfg = AgentCfg.Of(
            ("Agents:Studio:Provider", "openai"),
            ("Agents:Studio:ApiKey", "k-main"),
            ("Agents:Studio:Model", "m-main"),
            ("Agents:Studio:Reviewer:Provider", "gemini"),
            ("Agents:Studio:Reviewer:ApiKey", "k-review"),
            ("Agents:Studio:Reviewer:Model", "m-review"),
            ("Agents:Studio:Reviewer:Fallbacks:0:Provider", "openai"),
            ("Agents:Studio:Reviewer:Fallbacks:0:ApiKey", "k-review-backup"),
            ("Agents:Studio:Reviewer:Fallbacks:0:Model", "m-review-backup"));

        var review = AgentProfileResolver.ResolveChain(
            cfg, AgentNames.Studio, reviewLane: true, env: AgentCfg.NoEnv);
        var main = AgentProfileResolver.ResolveChain(
            cfg, AgentNames.Studio, reviewLane: false, env: AgentCfg.NoEnv);

        Assert.Equal(new[] { "m-review", "m-review-backup", "m-main" }, review.Select(p => p.Model));
        Assert.Equal(new[] { "gemini", "openai", "openai" }, review.Select(p => p.Provider));
        Assert.Equal(new[] { "m-main" }, main.Select(p => p.Model));
    }

    [Fact]
    public void Provider_RoutesFor_MainAndReviewerLanes()
    {
        var provider = new AgentBackendProvider(new HttpClient(), AgentCfg.Of(
            ("Agents:Studio:Provider", "openai"),
            ("Agents:Studio:BaseUrl", "https://api.groq.com/openai"),
            ("Agents:Studio:ApiKey", "k-main"),
            ("Agents:Studio:Model", "m-main"),
            ("Agents:Studio:Reviewer:Provider", "gemini"),
            ("Agents:Studio:Reviewer:ApiKey", "k-review"),
            ("Agents:Studio:Reviewer:Model", "m-review")));

        var main = provider.RoutesFor(AgentNames.Studio);
        var review = provider.RoutesFor(AgentNames.Studio, reviewLane: true);

        Assert.Single(main);
        Assert.IsType<OpenAIBackend>(main[0].Backend);
        Assert.Equal("m-main", main[0].Model);
        Assert.Equal(2, review.Count);
        Assert.IsType<GeminiBackend>(review[0].Backend);
        Assert.Equal("m-review", review[0].Model);
        Assert.IsType<OpenAIBackend>(review[1].Backend);
        Assert.Equal("m-main", review[1].Model);
    }

    [Fact]
    public void Provider_ReviewerLaneFallsBackToMainWhenUnconfigured()
    {
        var provider = new AgentBackendProvider(new HttpClient(), AgentCfg.Of(
            ("Agents:Studio:Provider", "openai"),
            ("Agents:Studio:ApiKey", "k-main"),
            ("Agents:Studio:Model", "m-main")));

        var main = provider.RoutesFor(AgentNames.Studio);
        var review = provider.RoutesFor(AgentNames.Studio, reviewLane: true);

        Assert.Single(review);
        Assert.Equal(main[0].Profile, review[0].Profile);
        Assert.Same(main[0].Backend, review[0].Backend);
    }

    [Fact]
    public async Task AgentService_FailsOverToNextRouteAndMetersTheAnsweringRoute()
    {
        var owner = Guid.NewGuid();
        var world = new DocWorld();
        world.Put(new StudioUser { Id = owner, Tier = "spark" });

        var primary = new RouteProbeBackend(
            "probe-primary", "m-primary", _ => new AgentBackendResponse(null, null, "429 quota exhausted"));
        var backup = new RouteProbeBackend(
            "probe-backup", "m-backup", _ => new AgentBackendResponse("تم من البديل", null, null));
        var provider = new RouteProbeProvider(
            [
                new AgentBackendRoute(primary.Profile, primary, "m-primary"),
                new AgentBackendRoute(backup.Profile, backup, "m-backup"),
            ],
            [new AgentBackendRoute(backup.Profile, backup, "m-backup")]);

        var agent = new AgentService(world.Store, provider, new StudioAgentSwitch(true));
        var routes = await RoutesForAsync(agent, owner);
        var response = await CallRoutesAsync(agent, owner, routes);

        Assert.Equal(2, routes.Count);
        Assert.Equal(1, primary.Calls);
        Assert.Equal(1, backup.Calls);
        Assert.Equal("m-backup", backup.LastModel);
        Assert.Equal("تم من البديل", response!.Text);
        Assert.Equal(2, world.Stored.Count);
    }

    [Fact]
    public async Task AgentService_ReviewAccountUsesReviewerLane()
    {
        var owner = Guid.NewGuid();
        var world = new DocWorld();
        world.Put(new StudioUser { Id = owner, Tier = "spark", IsReviewAccount = true });

        var main = new RouteProbeBackend(
            "probe-main", "m-main", _ => new AgentBackendResponse("الخط العام", null, null));
        var review = new RouteProbeBackend(
            "probe-review", "m-review", _ => new AgentBackendResponse("خط المراجع", null, null));
        var provider = new RouteProbeProvider(
            [new AgentBackendRoute(main.Profile, main, "m-main")],
            [new AgentBackendRoute(review.Profile, review, "m-review")]);

        var agent = new AgentService(world.Store, provider, new StudioAgentSwitch(true));
        var routes = await RoutesForAsync(agent, owner);
        var response = await CallRoutesAsync(agent, owner, routes);

        Assert.Single(routes);
        Assert.Same(review.Profile, routes[0].Profile);
        Assert.Equal(0, main.Calls);
        Assert.Equal(1, review.Calls);
        Assert.Equal("خط المراجع", response!.Text);
    }

    [Fact]
    public async Task TrialUser_GetsLowLimitEvenWhenStoredTierIsScale()
    {
        var owner = Guid.NewGuid();
        var world = new DocWorld();
        world.Put(new StudioUser
        {
            Id = owner,
            Tier = "scale",
            CreatedAt = DateTime.UtcNow,
            TrialStartedAtUtc = DateTime.UtcNow.AddMinutes(-5),
            TrialEndsAtUtc = DateTime.UtcNow.AddDays(3),
        });

        var limits = await new StudioTierService(world.Store).AgentLimitsAsync(owner);

        Assert.Equal(AgentBudgetCatalog.Trial.Tier, limits.Tier);
        Assert.Equal(AgentBudgetCatalog.Trial.MessagesPerDay, limits.MessagesPerDay);
        Assert.True(limits.MessagesPerDay < AgentBudgetCatalog.Scale.MessagesPerDay);
        Assert.True(limits.UserMessageChars < AgentBudgetCatalog.Scale.UserMessageChars);
    }

    [Fact]
    public async Task ReviewAccount_GetsFullScaleNotTrialCap()
    {
        var owner = Guid.NewGuid();
        var world = new DocWorld();
        world.Put(new StudioUser
        {
            Id = owner,
            Tier = "spark",
            IsReviewAccount = true,
            CreatedAt = DateTime.UtcNow,
        });

        var limits = await new StudioTierService(world.Store).AgentLimitsAsync(owner);

        Assert.Equal(AgentBudgetCatalog.Scale.Tier, limits.Tier);
        Assert.Equal(AgentBudgetCatalog.Scale.MessagesPerDay, limits.MessagesPerDay);
    }

    [Fact]
    public async Task PaidPlayAccount_GetsItsTierNotTrialCap()
    {
        var owner = Guid.NewGuid();
        var world = new DocWorld();
        world.Put(new StudioUser
        {
            Id = owner,
            Tier = "spark",
            PlayTier = "scale",
            PlayTierExpiresAtUtc = DateTime.UtcNow.AddDays(20),
            CreatedAt = DateTime.UtcNow,
        });

        var limits = await new StudioTierService(world.Store).AgentLimitsAsync(owner);

        Assert.Equal(AgentBudgetCatalog.Scale.Tier, limits.Tier);
        Assert.Equal(AgentBudgetCatalog.Scale.MessagesPerDay, limits.MessagesPerDay);
    }

    private static async Task<IReadOnlyList<AgentBackendRoute>> RoutesForAsync(
        AgentService agent, Guid? ownerId)
    {
        var method = typeof(AgentService).GetMethod(
            "RoutesForAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var task = (Task<IReadOnlyList<AgentBackendRoute>>)method.Invoke(
            agent, new object?[] { ownerId, CancellationToken.None })!;
        return await task;
    }

    private static async Task<AgentBackendResponse?> CallRoutesAsync(
        AgentService agent, Guid? ownerId, IReadOnlyList<AgentBackendRoute> routes)
    {
        var method = typeof(AgentService).GetMethod(
            "CallRoutesAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var request = new AgentRequest(
            "sys", Array.Empty<AgentMessage>(), Array.Empty<AgentToolDef>(), "m-main", 2048);
        var task = (Task<AgentBackendResponse?>)method.Invoke(
            agent, new object?[] { ownerId, request, routes, CancellationToken.None })!;
        return await task;
    }
}

internal sealed class RouteProbeBackend : IAgentBackend
{
    private readonly Func<AgentRequest, AgentBackendResponse> _answer;
    private int _calls;

    public RouteProbeBackend(
        string providerName, string model, Func<AgentRequest, AgentBackendResponse> answer)
    {
        ProviderName = providerName;
        DefaultModel = model;
        _answer = answer;
        Profile = new AgentProfile(AgentNames.Studio, providerName, null, "probe-key", model, providerName);
    }

    public AgentProfile Profile { get; }
    public int Calls => Volatile.Read(ref _calls);
    public string? LastModel { get; private set; }

    public string ProviderName { get; }
    public string DefaultModel { get; }
    public bool IsConfigured => true;
    public string Endpoint => "probe://route/";

    public Task<AgentBackendResponse> CallAsync(AgentRequest req, CancellationToken ct)
    {
        Interlocked.Increment(ref _calls);
        LastModel = req.Model;
        return Task.FromResult(_answer(req));
    }
}

internal sealed class RouteProbeProvider : IAgentBackendProvider
{
    private readonly IReadOnlyList<AgentBackendRoute> _main;
    private readonly IReadOnlyList<AgentBackendRoute> _review;

    public RouteProbeProvider(
        IReadOnlyList<AgentBackendRoute> main, IReadOnlyList<AgentBackendRoute> review)
    {
        _main = main;
        _review = review;
    }

    public AgentProfile ProfileFor(string agentName) => _main[0].Profile;
    public IAgentBackend For(string agentName) => _main[0].Backend;
    public string ModelFor(string agentName) => _main[0].Model;

    public IReadOnlyList<AgentBackendRoute> RoutesFor(string agentName, bool reviewLane = false)
        => reviewLane ? _review : _main;
}
