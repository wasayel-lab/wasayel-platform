using System.Text;
using System.Text.Json;
using ACommerce.Kit.Roles;
using ACommerce.Kit.Tenants;
using ACommerce.Platform.I18n;
using ACommerce.Platform.Shared;
using ACommerce.Modules.Agents;
using ACommerce.Modules.Scopes;
using Marten;
using Microsoft.Extensions.Logging;

namespace ACommerce.Templates.Customer.Marketplace.Services;

// ─── حالَة المُحادَثَة ─────────────────────────────────────────────────
// نَحفَظها كَ Marten doc واحِد في tenant "_admin". لا multi-user
// بَعد — الـ /admin بِلا مُصادَقَة (يُفتَرَض VPN/proxy).

public sealed class AgentSession
{
    public string Id { get; set; } = SessionId;
    public List<AgentTurn> Turns { get; set; } = new();
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public const string SessionId = "agent-default";
}

public sealed class AgentTurn
{
    public string Role { get; set; } = "";   // "user" | "assistant"
    public string? Text { get; set; }
    public AgentToolCall? Tool { get; set; }
    public DateTime At { get; set; } = DateTime.UtcNow;
}

public sealed class AgentToolCall
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string InputJson { get; set; } = "";
    public string Summary { get; set; } = "";
    public string Status { get; set; } = "pending"; // pending | applied | rejected | error
    public string? Result { get; set; }
}

// ─── الخِدمَة ────────────────────────────────────────────────────────────
public sealed class AgentService
{
    private readonly IAgentBackendProvider _agents;
    private readonly IAgentBackend _backend;
    private readonly string _model;
    private readonly IDocumentStore _store;
    private readonly ILogger<AgentService>? _log;
    private readonly TenantRoleService? _roles;
    public const string AdminTenant = "_admin";

    // مِلَفّ «Studio» — مُزَوِّدُه ومِفتاحُه ونَموذَجُه مُستَقِلَّة عَن وَكيل
    // التَحليل. بِلا تَهيئَة مُسَمّاة يَسقُط إلى Agent:* القَديم فَيَبقى
    // السُلوك كَما كان.
    public AgentService(IDocumentStore store, IAgentBackendProvider agents,
        Services.Incubator.StudioAgentSwitch? agentSwitch = null,
        ILogger<AgentService>? log = null,
        TenantRoleService? roles = null)
    {
        _agents  = agents;
        _backend = agents.For(AgentNames.Studio);
        _model   = agents.ModelFor(AgentNames.Studio);
        _store   = store;
        _switch  = agentSwitch;
        _log     = log;
        _roles   = roles;
    }

    // ‏(‏2026-11-07، الموجَة ١٣ W13-1·٦ — ADR-049 §٦) مِفتاحُ الوَكيل — والغائِبُ مُطفَأ (البِناءُ بِلا حاقِنٍ لا يُضيئُه).
    // `IsConfigured` باقٍ بِمَعناه (خَلفِيَّةٌ مَضبوطَة) يَقرَؤُه البابُ؛ وهذا يُسأَلُ قَبلَ أَيِّ نِداءٍ أَو كِتابَة.
    private readonly Services.Incubator.StudioAgentSwitch? _switch;
    public bool Enabled => _switch?.Enabled ?? false;

    public string ProviderName => _backend.ProviderName;
    public string ModelName    => _model;
    public bool IsConfigured   => _agents.RoutesFor(AgentNames.Studio)
        .Any(r => r.Backend.IsConfigured);

    /// <summary>مُعَرِّف جَلسَة المُحادَثَة لِنِطاق مُعَيَّن. لِلادمن: جَلسَة
    /// مُشتَرَكَة (تَوافُق رَجعيّ). لِرائِد الأَعمال: جَلسَة لِكُلّ مُستَخدِم
    /// مُنفَصِلَة — لا تَسريب مُحادَثات بَين رُوَّاد الأَعمال.</summary>
    private static string SessionIdFor(string? scopeId)
        => string.IsNullOrEmpty(scopeId) ? AgentSession.SessionId : "scope:" + scopeId;

    /// <summary>
    /// <para><b>صاحِبُ الجَلسَة — مُشتَقٌّ مِن مُعَرِّفِها لا
    /// مُختَرَع.</b> ‏<c>StudioAgent.razor</c> يَبني النِطاقَ
    /// <c>"studio-" + userId.ToString("N")</c>، و<see cref="SessionIdFor"/>
    /// يَبني المُعَرِّفَ <c>"scope:" + scopeId</c> — فَالقِراءَةُ عَكسُ
    /// الكِتابَةِ حَرفاً، ولا مَصدَرَ ثانٍ لِنَفسِ الحَقيقَة.</para>
    ///
    /// <para><b>وجَلسَةُ مُشرِفِ المَنَصَّةِ المُشتَرَكَةُ بِلا
    /// مُستَخدِم</b>: <c>null</c> لا <c>Guid.Empty</c> — «لا مُستَخدِمَ»
    /// لَيسَ «المُستَخدِمُ الصِفر»، وصِفرٌ في عَمودِ هُوِيَّةٍ يُجمَعُ
    /// لاحِقاً كَأَنَّه شَخصٌ واحِد.</para>
    /// </summary>
    public static Guid? UserIdFromSessionId(string? sessionId)
    {
        const string prefix = "scope:studio-";
        if (sessionId is null || !sessionId.StartsWith(prefix, StringComparison.Ordinal))
            return null;
        return Guid.TryParseExact(sessionId[prefix.Length..], "N", out var id) ? id : null;
    }

    public async Task<AgentSession> LoadSessionAsync(string? scopeId = null, CancellationToken ct = default)
    {
        await using var s = _store.QuerySession(AdminTenant);
        var session = await s.LoadAsync<AgentSession>(SessionIdFor(scopeId), ct)
               ?? new AgentSession { Id = SessionIdFor(scopeId) };
        RedactForClient(session);
        return session;
    }

    private static void RedactForClient(AgentSession session)
    {
        foreach (var turn in session.Turns)
        {
            if (turn.Role == "assistant" && AgentErrorPresentation.IsDiagnostic(turn.Text))
                turn.Text = AgentErrorPresentation.Generic;
            if (turn.Tool is { } tool)
            {
                tool.Summary = AgentToolSummary.Describe(tool.Name, tool.InputJson);
                if (tool.Result is not null)
                    tool.Result = AgentErrorPresentation.Clean(tool.Result, AgentErrorPresentation.ToolFailed);
            }
        }
    }

    public static AgentSession ForMobileClient(AgentSession session)
    {
        RedactForClient(session);
        foreach (var turn in session.Turns)
        {
            if (turn.Tool is not { } tool) continue;
            if (string.IsNullOrEmpty(tool.Summary))
                tool.Summary = AgentToolSummary.Describe(tool.Name, tool.InputJson);
            tool.InputJson = tool.Summary;
        }
        return session;
    }

    public async Task ResetAsync(string? scopeId = null, CancellationToken ct = default)
    {
        await using var s = _store.LightweightSession(AdminTenant);
        s.Delete<AgentSession>(SessionIdFor(scopeId));
        await s.SaveChangesAsync(ct);
    }

    public async Task<AgentSession> AskAsync(string userMessage, string? scopeId = null, CancellationToken ct = default)
    {
        // المِفتاحُ مُطفَأ ⇐ لا كِتابَةَ ولا نِداء: الجَلسَةُ كَما هي (W13-1·٦).
        if (!Enabled) return await LoadSessionAsync(scopeId, ct);
        var ownerId = UserIdFromSessionId(SessionIdFor(scopeId));
        if (ownerId is Guid uid && _store is not null)
        {
            var limits = await new Services.Incubator.StudioTierService(_store).AgentLimitsAsync(uid, ct);
            if (userMessage.Length > limits.UserMessageChars)
            {
                var refusedSession = await LoadSessionAsync(scopeId, ct);
                refusedSession.Turns.Add(new AgentTurn
                {
                    Role = "assistant",
                    Text = string.Format(
                        LocaleCatalog.Text(LocaleCatalog.Arabic, "studio.agent.err_message_too_long"),
                        limits.UserMessageChars)
                });
                refusedSession.Turns = Services.Incubator.AgentBudgetPolicy.CompactTurns(
                    refusedSession.Turns, limits.HistoryTurns, limits.HistoryChars);
                refusedSession.UpdatedAt = DateTime.UtcNow;
                await using var refusedStore = _store.LightweightSession(AdminTenant);
                refusedStore.Store(refusedSession);
                await refusedStore.SaveChangesAsync(ct);
                return refusedSession;
            }
        }
        await using var sess = _store.LightweightSession(AdminTenant);
        var id = SessionIdFor(scopeId);
        var session = await sess.LoadAsync<AgentSession>(id, ct)
                      ?? new AgentSession { Id = id };
        session.Turns.Add(new AgentTurn { Role = "user", Text = userMessage });
        await CallBackendAsync(session, chargeMessage: true, followingTool: false, ct);
        session.UpdatedAt = DateTime.UtcNow;
        sess.Store(session);
        await sess.SaveChangesAsync(ct);
        RedactForClient(session);
        return session;
    }

    public async Task<AgentSession> ContinueAfterToolAsync(string? scopeId = null, CancellationToken ct = default)
    {
        if (!Enabled) return await LoadSessionAsync(scopeId, ct);
        await using var sess = _store.LightweightSession(AdminTenant);
        var session = await sess.LoadAsync<AgentSession>(SessionIdFor(scopeId), ct);
        if (session is null) return new AgentSession { Id = SessionIdFor(scopeId) };
        var lastTool = session.Turns.LastOrDefault(t => t.Tool is not null)?.Tool;
        var chargeMessage = !string.Equals(lastTool?.Status, "applied", StringComparison.Ordinal);
        await CallBackendAsync(session, chargeMessage, followingTool: true, ct);
        session.UpdatedAt = DateTime.UtcNow;
        sess.Store(session);
        await sess.SaveChangesAsync(ct);
        RedactForClient(session);
        return session;
    }

    public async Task UpdateToolStatusAsync(
        string toolId, string status, string? result, string? scopeId = null, CancellationToken ct = default)
    {
        await using var sess = _store.LightweightSession(AdminTenant);
        var session = await sess.LoadAsync<AgentSession>(SessionIdFor(scopeId), ct);
        if (session is null) return;
        var turn = session.Turns.LastOrDefault(t => t.Tool?.Id == toolId);
        if (turn?.Tool is null) return;
        turn.Tool.Status = status;
        turn.Tool.Result = result;
        session.UpdatedAt = DateTime.UtcNow;
        sess.Store(session);
        await sess.SaveChangesAsync(ct);
    }

    // ───────────────────────── نِداء الـ Backend ─────────────────────
    private async Task CallBackendAsync(
        AgentSession session, bool chargeMessage, bool followingTool, CancellationToken ct)
    {
        if (!Enabled) return;   // ‏W13-1·٦ — لا نِداءَ نَموذَجٍ والمِفتاحُ مُطفَأ، أَيّاً كانَ المُنادي.
        var ownerId = UserIdFromSessionId(session.Id);
        var routes = await RoutesForAsync(ownerId, ct);
        if (routes.Count == 0)
        {
            _log?.LogWarning("Studio agent has no configured route for provider {Provider}.", _backend.ProviderName);
            session.Turns.Add(new AgentTurn
            {
                Role = "assistant",
                Text = followingTool && LastToolApplied(session)
                    ? AgentErrorPresentation.AfterAppliedTool
                    : AgentErrorPresentation.ModelUnavailable
            });
            return;
        }

        var budgetLimits = Services.Incubator.AgentBudgetCatalog.Scale;
        if (ownerId is Guid uid)
        {
            if (_store is null)
            {
                budgetLimits = Services.Incubator.AgentBudgetCatalog.Spark;
            }
            else
            {
                var tierService = new Services.Incubator.StudioTierService(_store);
                if (chargeMessage)
                {
                    var reservation = await tierService
                        .ReserveAgentAsync(uid, Services.Incubator.AgentBudgetMeter.Messages, ct);
                    budgetLimits = reservation.Limits;
                    if (!reservation.Allowed)
                    {
                        session.Turns.Add(new AgentTurn
                        {
                            Role = "assistant",
                            Text = Services.Incubator.AgentBudgetPolicy.RefusalText(reservation.Refusal!)
                        });
                        return;
                    }
                }
                else
                {
                    budgetLimits = await tierService.AgentLimitsAsync(uid, ct);
                }
            }
        }

        session.Turns = Services.Incubator.AgentBudgetPolicy.CompactTurns(
            session.Turns, budgetLimits.HistoryTurns, budgetLimits.HistoryChars);
        var (snapshot, hasStores) = await BuildTenantSnapshotAsync(ownerId, ct);
        var basePrompt = BuildSystemPrompt("");
        var snapshotCap = Math.Max(0, budgetLimits.SystemPromptChars - basePrompt.Length - 2);
        if (snapshot.Length > snapshotCap)
            snapshot = Services.Incubator.AgentBudgetPolicy.TrimText(snapshot, snapshotCap);
        var system   = BuildSystemPrompt(snapshot);
        if (system.Length > budgetLimits.SystemPromptChars)
            system = Services.Incubator.AgentBudgetPolicy.TrimText(system, budgetLimits.SystemPromptChars);
        var lastUserText = session.Turns.LastOrDefault(t => t.Role == "user")?.Text;
        var tools = BuildModelTools(hasStores, lastUserText);
        var toolTokens = tools.Sum(t =>
            Services.Incubator.AgentBudgetPolicy.EstimateTokens(t.Name)
            + Services.Incubator.AgentBudgetPolicy.EstimateTokens(t.Description)
            + Services.Incubator.AgentBudgetPolicy.EstimateTokens(t.InputSchemaJson));
        var inputBudget = Math.Max(512,
            budgetLimits.InputTokens
            - Services.Incubator.AgentBudgetPolicy.EstimateTokens(system)
            - toolTokens);
        var messages = Services.Incubator.AgentBudgetPolicy.TrimMessages(
            BuildAbstractMessages(session, budgetLimits), inputBudget);
        var request  = new AgentRequest(system, messages, tools, _model,
            MaxTokens: Math.Max(256, budgetLimits.OutputTokens));

        // ‏(‏2026-11-12، W13-6·١٥ — ADR-051 §١٩): النِداءُ مَعدودٌ عَلى المَنَصَّة — وَكيلُ التَصميمِ يَعمَلُ عَلى مُستَوى المَنَصَّةِ لا لِمَتجَر.
        // سِلسِلَةُ وِجهاتٍ: يُجرَّبُ الأَوَّلُ فَإِن فَشِلَ أَوِ استُنزِفَت حِصَّتُه مَرَّ إِلى التالي،
        // وَكُلُّ مُحاوَلَةٍ تُقاسُ عَلى حِدَتِها بِمُزَوِّدِها وَنَموذَجِها الفِعليَّين.
        var resp = await CallRoutesAsync(ownerId, request, routes, ct);

        var toolRetryReason = await ToolRetryReasonAsync(resp, ct);
        if (toolRetryReason is not null)
        {
            _log?.LogWarning("Studio agent response retry ({Reason}); retrying once.", toolRetryReason);
            var corrective = new AgentMessage("user", BuildToolRetryInstruction(resp, toolRetryReason), null, null);
            var retryMessages = Services.Incubator.AgentBudgetPolicy.TrimMessages(
                messages.Append(corrective).ToList(), inputBudget);
            var retryMax = Math.Min(4096, Math.Max(request.MaxTokens * 2, 1536));
            var retry = await CallRoutesAsync(ownerId,
                request with { Messages = retryMessages, MaxTokens = retryMax }, routes, ct);
            if (retry is not null)
            {
                if (retry.Error is null && await ToolRetryReasonAsync(retry, ct) is null
                    && (retry.ToolCall is not null || !string.IsNullOrWhiteSpace(retry.Text)))
                    resp = retry;
                else if (retry.Error is not null)
                    resp = retry;
            }
        }

        if (resp is null || resp.Error is not null)
        {
            if (resp?.Error is not null)
                _log?.LogWarning("Studio agent backend failed: {Error}", resp.Error);
            session.Turns.Add(new AgentTurn
            {
                Role = "assistant",
                Text = followingTool && LastToolApplied(session)
                    ? AgentErrorPresentation.AfterAppliedTool
                    : AgentErrorPresentation.ReasonFor(resp?.Error)
            });
            session.Turns = Services.Incubator.AgentBudgetPolicy.CompactTurns(
                session.Turns, budgetLimits.HistoryTurns, budgetLimits.HistoryChars);
            return;
        }

        var retryLeft = await ToolRetryReasonAsync(resp, ct);
        if (retryLeft is not null)
        {
            _log?.LogWarning("Studio agent returned an invalid tool payload ({Reason}); hiding it from the user.", retryLeft);
            session.Turns.Add(new AgentTurn
            {
                Role = "assistant",
                Text = followingTool && LastToolApplied(session)
                    ? AgentErrorPresentation.AfterAppliedTool
                    : AgentErrorPresentation.MalformedToolCall
            });
            session.Turns = Services.Incubator.AgentBudgetPolicy.CompactTurns(
                session.Turns, budgetLimits.HistoryTurns, budgetLimits.HistoryChars);
            return;
        }

        var tool = resp.ToolCall is null ? null : new AgentToolCall
        {
            Id = resp.ToolCall.Id,
            Name = resp.ToolCall.Name,
            InputJson = resp.ToolCall.InputJson,
            Status = "pending"
        };
        session.Turns.Add(new AgentTurn
        {
            Role = "assistant",
            Text = resp.Text,
            Tool = tool
        });
        session.Turns = Services.Incubator.AgentBudgetPolicy.CompactTurns(
            session.Turns, budgetLimits.HistoryTurns, budgetLimits.HistoryChars);
    }

    private static bool LastToolApplied(AgentSession session)
        => string.Equals(
            session.Turns.LastOrDefault(t => t.Tool is not null)?.Tool?.Status,
            "applied", StringComparison.Ordinal);

    private static string? TryReadTenantSlug(string inputJson)
    {
        try
        {
            using var doc = JsonDocument.Parse(inputJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return null;
            if (!doc.RootElement.TryGetProperty("slug", out var slugEl)) return null;
            var s = slugEl.ValueKind == JsonValueKind.String
                ? (slugEl.GetString() ?? "").Trim().ToLowerInvariant()
                : "";
            return string.IsNullOrEmpty(s) ? null : s;
        }
        catch { return null; }
    }

    private static bool IsToolCallSchemaFailure(string? error)
        => !string.IsNullOrWhiteSpace(error)
           && (error.Contains("tool_use_failed", StringComparison.OrdinalIgnoreCase)
               || error.Contains("tool call validation", StringComparison.OrdinalIgnoreCase)
               || error.Contains("did not match schema", StringComparison.OrdinalIgnoreCase)
               || error.Contains("parameters for tool", StringComparison.OrdinalIgnoreCase)
               || error.Contains("missing properties", StringComparison.OrdinalIgnoreCase));

    private static bool IsIncompleteResponse(string? error)
        => !string.IsNullOrWhiteSpace(error)
           && (error.Contains("incomplete response", StringComparison.OrdinalIgnoreCase)
               || error.Contains("empty response", StringComparison.OrdinalIgnoreCase)
               || error.Contains("no choices", StringComparison.OrdinalIgnoreCase));

    private async Task<string?> ToolRetryReasonAsync(AgentBackendResponse? resp, CancellationToken ct)
    {
        if (resp is null) return null;
        if (resp.Error is not null)
        {
            if (IsToolCallSchemaFailure(resp.Error)) return "tool_call_schema";
            if (IsIncompleteResponse(resp.Error)) return "incomplete_response";
            return null;
        }
        if (resp.ToolCall is null) return null;
        var roleSet = _roles is null
            ? null
            : await _roles.ForAsync(TryReadTenantSlug(resp.ToolCall.InputJson), ct);
        var validation = AgentToolValidator.Validate(resp.ToolCall.Name, resp.ToolCall.InputJson, roleSet);
        if (!validation.IsValid)
            return resp.ToolCall.Name + ": " + string.Join(" | ", validation.Errors);
        var semantic = SemanticToolRetryReason(resp.ToolCall.Name, resp.ToolCall.InputJson);
        return semantic is null ? null : resp.ToolCall.Name + ": " + semantic;
    }

    private static string? SemanticToolRetryReason(string toolName, string inputJson)
    {
        if (toolName is not ("create_tenant" or "set_categories")) return null;
        try
        {
            using var doc = JsonDocument.Parse(inputJson);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return "categories_empty";
            if (!root.TryGetProperty("categories", out var arr)
                || arr.ValueKind != JsonValueKind.Array
                || arr.GetArrayLength() == 0)
                return "categories_empty";
            foreach (var c in arr.EnumerateArray())
            {
                if (c.ValueKind != JsonValueKind.Object) return "categories_empty";
                var cslug = JsonString(c, "slug").Trim();
                var clabel = JsonString(c, "label").Trim();
                if (string.IsNullOrEmpty(cslug) || string.IsNullOrEmpty(clabel))
                    return "categories_empty";
                var kind = JsonString(c, "kind").Trim().ToLowerInvariant();
                if (!Patterns.CategoryKinds.IsKnown(kind))
                    return "categories_kind_invalid";
            }
            return null;
        }
        catch
        {
            return "categories_empty";
        }
    }

    private static string JsonString(JsonElement e, string key)
        => e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString() ?? "" : "";

    private static string BuildToolRetryInstruction(AgentBackendResponse? resp, string reason)
    {
        if (reason == "incomplete_response")
            return "أكمِل رَدَّكَ الآنَ بِكَامِلِهِ. إِن لَزِمَ نِداءُ أَداةٍ فَاِستَخدِم حُمولَةَ JSON مُختَصَرَةً وَصالِحَةً.";
        var tool = resp?.ToolCall?.Name;
        if (string.IsNullOrEmpty(tool)
            && (reason.Contains("create_tenant", StringComparison.Ordinal)
                || (resp?.Error ?? "").Contains("create_tenant", StringComparison.Ordinal)))
            tool = "create_tenant";
        var allowedKinds = string.Join("، ", Patterns.CategoryKinds.All.Select(k => k.Length == 0 ? "فارغ" : k));
        if (reason.Contains("categories_empty", StringComparison.Ordinal)
            || reason.Contains("categories_kind_invalid", StringComparison.Ordinal)
            || reason.Contains("category_kind_unknown", StringComparison.Ordinal))
        {
            if (tool == "set_categories")
                return "أعد نداء أداة set_categories الآن بحمولة كاملة تضم slug وcategories غير فارغة فيها فئة واحدة على الأقل، "
                     + "ولكل فئة slug وlabel وkind. قيم kind المسموحة حصراً هي: " + allowedKinds
                     + "؛ لا تستعمل commerce ولا أي قيمة خارج هذه القائمة أبداً.";
            return "أعد نداء أداة create_tenant الآن بحمولة كاملة تضم الحقول الخمسة جميعاً: "
                 + "slug (لاتيني صغير فقط a-z0-9_- مثل abha-clothing ولا يقبل العربية أبداً)، name، color (hex مثل #1d4ed8)، "
                 + "channel (phone أو nafath أو email)، وcategories غير فارغة فيها فئة واحدة على الأقل، "
                 + "ولكل فئة slug وlabel وkind من هذه القيم حصراً: " + allowedKinds
                 + "؛ لا تستعمل commerce ولا أي قيمة خارج القائمة. لا تسأل عن هذه القيم؛ استنتجها من طلب صاحب المتجر وأكمله الآن.";
        }
        if (tool == "create_tenant")
            return "أعد نداء أداة create_tenant الآن بحمولة كاملة تضم الحقول الخمسة جميعاً: "
                 + "slug (لاتيني صغير فقط a-z0-9_- مثل abha-clothing ولا يقبل العربية أبداً)، name، color (hex مثل #1d4ed8)، "
                 + "channel (phone أو nafath أو email)، وcategories (مصفوفة فئات، لكل فئة slug وlabel وkind من المعجم). "
                 + "لا تسأل عن هذه القيم؛ استنتجها من طلب صاحب المتجر وأكمله بقيم مناسبة الآن.";
        return "نِداءُ الأَداةِ السّابِقُ لَم يُطابِق مُخَطَّطَها. أَعِد نِداءَ الأَداةِ المُناسِبَةِ الآنَ "
             + "بِحُمُولَةِ JSON صالِحَةٍ تَشمَلُ كُلَّ الحُقولِ المَطلوبَةِ في مُخَطَّطِها، بِلا سُؤالٍ إِضافِيٍّ إِن كانَتِ المَعلومَةُ مُستَنتَجَةً مِن طَلَبِ المُستَخدِمِ.";
    }

    private async Task<IReadOnlyList<AgentBackendRoute>> RoutesForAsync(
        Guid? ownerId, CancellationToken ct)
    {
        var reviewLane = await IsReviewAccountAsync(ownerId, ct);
        return _agents.RoutesFor(AgentNames.Studio, reviewLane)
            .Where(r => r.Backend.IsConfigured)
            .ToList();
    }

    private async Task<AgentBackendResponse?> CallRoutesAsync(
        Guid? ownerId,
        AgentRequest request,
        IReadOnlyList<AgentBackendRoute> routes,
        CancellationToken ct)
    {
        var retriedRateLimit = false;
        while (true)
        {
            AgentBackendResponse? resp = null;
            foreach (var route in routes)
            {
                var attempt = request with { Model = route.Model };
                var attemptResp = await route.Backend.CallAsync(ModelCalls.Platform(), attempt, ct);

                // ─── سَطرُ القياس — قَبلَ فَرعِ الخَطَأ ────────────────────
                // مُحادَثَةُ الوَكيلِ هي المُنفِقُ الوَحيدُ المُثَبَّتُ بِلا
                // بَوّابَةِ حِصَّةٍ في `LanguageModelQuotaGateTests.PinnedUngated`
                // — «لا حَدَّ لِرَسائِلِ الوَكيلِ في `TierLimits` ولا في أَيّ
                // وَثيقَة». وهذا السَطرُ **لا يُغلِقُ** ذلك البابَ (الرَقَمُ ما
                // زالَ مِن حَقِّ المالِكِ أَن يَقولَه، والقاعِدَةُ ١٦ قائِمَة)
                // — لكِنَّه يَجعَلُ ما يَخرُجُ مِنه **مَقيساً**: البابُ
                // المَفتوحُ الَّذي يُقاسُ خَرجُه يُغلَقُ يَوماً بِرَقَمٍ
                // مَقروءٍ لا بِتَخمين.
                //
                // ونَفسُ إيجارِ الجَلسَة (`_admin`) ومُستَخدِمُها المُشتَقُّ
                // مِن مُعَرِّفِها — لا مَصدَرَ ثانٍ.
                //
                // ‏2026-10-25 (تَدقيقُ الإطلاق، W8-3؛ يُلحَقُ ولا يُعادُ حَرفٌ فَوقَه): أُغلِقَ البابُ بِلا رَقَم — `/studio/agent` لِمُشرِفِ
                // المَنَصَّةِ وَحدَه (`StudioAgentDoor.Opens`)، و`PinnedUngated` فارِغَة. والسَطرُ يَقيسُ كَما كان.
                await new Services.Incubator.StudioTierService(_store).RecordModelCallAsync(
                    Services.Metering.ModelCallRecord.For(
                        AdminTenant, ownerId,
                        route.Backend.ProviderName, route.Model,
                        Services.Metering.ModelCallOperation.Build, attemptResp.Usage,
                        attemptResp.Error is null), ct);

                resp = attemptResp;
                if (attemptResp.Error is null) break;
                if (ct.IsCancellationRequested) break;
            }
            if (!retriedRateLimit && resp?.Error is not null
                && IsProviderRateLimit(resp.Error) && !ct.IsCancellationRequested)
            {
                retriedRateLimit = true;
                var delay = RateLimitDelay(resp.Error);
                _log?.LogWarning(
                    "Studio agent provider rate limited; waiting {Seconds}s before one retry.",
                    delay.TotalSeconds);
                await Task.Delay(delay, ct);
                continue;
            }
            return resp;
        }
    }

    private static bool IsProviderRateLimit(string? error)
        => !string.IsNullOrWhiteSpace(error)
           && (error.Contains(" 429:", StringComparison.Ordinal)
               || error.Contains("rate_limit_exceeded", StringComparison.OrdinalIgnoreCase)
               || error.Contains("rate limit reached", StringComparison.OrdinalIgnoreCase));

    private static TimeSpan RateLimitDelay(string error)
    {
        var match = System.Text.RegularExpressions.Regex.Match(
            error, @"try again in ([0-9]+(?:\.[0-9]+)?)\s*s",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        var seconds = match.Success
            && double.TryParse(match.Groups[1].Value, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var parsed)
            ? parsed : 15.0;
        return TimeSpan.FromSeconds(Math.Clamp(seconds, 1.0, 25.0));
    }

    private async Task<bool> IsReviewAccountAsync(Guid? ownerId, CancellationToken ct)
    {
        if (ownerId is not Guid uid || _store is null) return false;
        await using var qs = _store.QuerySession(Services.Incubator.StudioAuth.Tenant);
        var user = await qs.LoadAsync<Services.Incubator.StudioUser>(uid, ct);
        return Services.Incubator.StudioPlayEntitlement.IsReview(user);
    }

    private async Task<(string Snapshot, bool HasStores)> BuildTenantSnapshotAsync(Guid? ownerId, CancellationToken ct)
    {
        await using var q = _store.QuerySession();
        var tenants = await q.Query<Tenant>().ToListAsync(ct);
        if (ownerId is Guid owner)
            tenants = tenants.Where(t => t.OwnerUserId == owner).ToList();
        if (tenants.Count == 0)
            return (ownerId is null ? "(لا مُستَأجِرين بَعد.)" : "(لا مَتاجِرَ لِهَذا الحِسابِ بَعد.)", false);
        var sb = new StringBuilder();
        foreach (var t in tenants)
        {
            sb.Append("• ").Append(t.Slug).Append(" «").Append(t.Name).Append("»")
              .Append(" — color=").Append(t.BrandColor)
              .Append(", channel=").Append(t.AuthChannel)
              .Append(", city=").Append(t.City)
              .AppendLine();
            if (t.Roles.Count > 0)
            {
                sb.Append("    roles: ").Append(
                    string.Join(", ", t.Roles.OrderBy(r => r.SortOrder)
                        .Select(r => $"{r.Slug}«{r.Label}»{(r.IsDefault ? "*" : "")}")))
                  .AppendLine();
            }
            foreach (var c in t.Categories.OrderBy(c => c.SortOrder))
            {
                var sid = DeriveListingScope(t.Slug, c.Slug);
                sb.Append("    ↳ ").Append(c.Slug)
                  .Append(" «").Append(c.Label).Append("»")
                  .Append(c.Kind.Length > 0 ? $" kind={c.Kind}" : "")
                  .Append("  scope_id=").Append(sid.ToString())
                  .AppendLine();
            }
            sb.Append("    ↳ (بروفايل) scope_id=00000000-0000-0000-0000-000000000F01")
              .AppendLine();
            foreach (var r in t.Roles.OrderBy(r => r.SortOrder))
            {
                var rsid = ACommerce.Kit.Roles.RoleScopes.DeriveProfileScope(t.Slug, r.Slug);
                sb.Append("    ↳ (بروفايل/").Append(r.Slug).Append(") scope_id=")
                  .Append(rsid.ToString()).AppendLine();
            }
        }
        return (sb.ToString(), true);
    }

    private static List<AgentToolDef> BuildModelTools(bool hasStores, string? lastUserText)
    {
        var all = BuildAbstractTools();
        if (!hasStores)
            return all.Where(t => t.Name == "create_tenant").ToList();
        var wantsCustomRole = !string.IsNullOrWhiteSpace(lastUserText)
            && (lastUserText.Contains("دور جديد", StringComparison.Ordinal)
                || lastUserText.Contains("دور مخصص", StringComparison.Ordinal)
                || lastUserText.Contains("تعريف دور", StringComparison.Ordinal)
                || lastUserText.Contains("define_role", StringComparison.OrdinalIgnoreCase)
                || lastUserText.Contains("custom role", StringComparison.OrdinalIgnoreCase));
        var wantsNewStore = !string.IsNullOrWhiteSpace(lastUserText)
            && (lastUserText.Contains("متجر جديد", StringComparison.Ordinal)
                || lastUserText.Contains("متجر آخر", StringComparison.Ordinal)
                || lastUserText.Contains("متجر ثاني", StringComparison.Ordinal)
                || lastUserText.Contains("متجر إضافي", StringComparison.Ordinal)
                || lastUserText.Contains("new store", StringComparison.OrdinalIgnoreCase)
                || lastUserText.Contains("another store", StringComparison.OrdinalIgnoreCase)
                || lastUserText.Contains("second store", StringComparison.OrdinalIgnoreCase));
        return all.Where(t => t.Name != "define_role" || wantsCustomRole)
                  .Where(t => t.Name != "create_tenant" || wantsNewStore)
                  .ToList();
    }

    // نَفس مَنطِق التَوليد المُستَخدَم في صَفحَة /admin/tenants/{slug}/attributes
    // (DeriveListingScope) — يَجعَل scope_id الَّذي يَحسُبه الوَكيل مُطابِقاً
    // لِما يَراه المُشرِف في الـ UI.
    private static Guid DeriveListingScope(string tenantSlug, string categorySlug)
    {
        var raw = tenantSlug == "ashare"
            ? "ashare-listing:" + categorySlug.ToLowerInvariant()
            : (tenantSlug == "ejar" ? "ejar-listing:" : tenantSlug + ":listing:")
              + categorySlug.ToLowerInvariant();
        var hash = System.Security.Cryptography.MD5.HashData(System.Text.Encoding.UTF8.GetBytes(raw));
        return new Guid(hash);
    }

    private static string BuildSystemPrompt(string snapshot) => $$"""
أنت وكيل تصميم المتاجر في منصة وسايل (SaaS متعددة المستأجرين ومتاجر متعددة البائعين).
مهمتك إنشاء متجر صاحب الحساب وتجهيزه للإنتاج عبر الأدوات فقط:
create_tenant، set_categories، set_branding، set_regions، set_roles، define_role، set_attributes، set_pwa، set_features.

قواعد:
1. استخدم الأدوات لكل كتابة؛ لا SQL ولا APIs.
2. أداة واحدة فقط في كل دور، وتنتظر موافقة صاحب المتجر؛ لا تفترض النجاح قبل tool_result.
3. اجمع التفاصيل بسرعة واستنتج الافتراضات. عند إنشاء متجر جديد ناد create_tenant في أول رد بالحقول الخمسة كاملة: slug فريد بأحرف لاتينية صغيرة وأرقام و- فقط (a-z0-9_-) مثل abha-clothing ولا يستعمل العربية أبداً، name بالعربية من طلب العميل، color hex مثل #1d4ed8، channel: phone أو nafath أو email (الافتراضي phone)، categories: فئات شاملة بأسماء عربية مناسبة للنشاط. لا تسأل عن اللون أو slug أو القناة إلا لطلب تغييرها.
4. scope_id في set_attributes موجود في snapshot لكل فئة وللبروفايل؛ استخدمه مباشرة. البروفايل العام: 00000000-0000-0000-0000-000000000F01.
5. الفئات بـ kind من هذه القيم حصراً:
{{CategoryKindLines}}
6. الأدوار من كتالوج الأدوار (set_roles يقبل هذه الـ slugs حصراً):
{{CatalogRoleLines}}
   لنمط النقل (راكب⇄سائق) اختر rider + driver. الدور tenant_admin إداري مضمر دائماً في كل متجر: لا تطلبه ولا تحذفه ولا تعده ضمن دوري التجربة. لا تنشئ دوراً مخصصاً إلا بطلب صريح عبر define_role.
7. الميزات المرنة بـ set_features من هذه القائمة حصراً ومزوديها:
{{FeatureProviderLines}}
   الدفع خارج set_features بمزود واحد فقط يختاره صاحب المتجر وتدخل مفاتيحه في شاشة التكاملات المحمية؛ لا تطلب مفتاحاً أو كلمة مرور في المحادثة أبداً.
8. الجغرافيا: create_tenant يزرع تلقائياً تغطية سعودية كاملة (مناطق ومدن وأحياء)؛ اتركها إلا إذا طلب نطاقاً مغايراً صراحة. حينها استخدم set_regions بما لا يقل عن مدينة بأربعة أحياء أو مدينتين بثمانية أحياء أو ثلاث مدن بحيين لكل منها؛ التغطية الهزيلة ترفض بـ regions_sparse.
9. ابن متجراً متعدد البائعين جاهزاً للإنتاج قبل إعلان الانتهاء: فئات شاملة بكل kind؛ خصائص ديناميكية للفئات والبروفايل؛ أدوار تشمل العميل والبائع والأطراف اللازمة مع tenant_admin المضمر؛ هوية كاملة وPWA لكل دور؛ ميزات بمزوديها للشحن والرسائل والإشعارات والبريد. لا تخترع مزوداً خارج القائمة ولا تعتبر المتجر جاهزاً قبل اختيار مزود الدفع وإدخال مفاتيحه في شاشة التكاملات المحمية.
10. لغتك العربية الفصحى المختصرة بلا تشكيل.

حالة متاجر صاحب الجلسة الحالية:
{{snapshot}}
""";

    // ─── تَحويل turns إلى AgentMessage مُحَايِدَة ─────────────────────
    private static List<AgentMessage> BuildAbstractMessages(
        AgentSession session, Services.Incubator.AgentBudgetLimits limits)
    {
        var list = new List<AgentMessage>();
        AgentTurn? pending = null;
        var toolChars = limits.ToolChars;

        foreach (var t in session.Turns)
        {
            if (t.Role != "user" && t.Tool is null && AgentErrorPresentation.IsFailureText(t.Text))
                continue;
            if (t.Role == "user")
            {
                if (pending?.Tool is not null)
                {
                    list.Add(new AgentMessage(
                        "user", t.Text, null,
                        new AgentToolResult(pending.Tool.Id, pending.Tool.Name,
                            Services.Incubator.AgentBudgetPolicy.TrimText(
                                ToolResultText(pending.Tool), toolChars))));
                    pending = null;
                }
                else
                {
                    list.Add(new AgentMessage("user", t.Text, null, null));
                }
            }
            else
            {
                list.Add(new AgentMessage(
                    "assistant", t.Text,
                    t.Tool is null ? null
                        : new AgentToolCallOut(
                            t.Tool.Id, t.Tool.Name,
                            Services.Incubator.AgentBudgetPolicy.CompactToolInput(
                                t.Tool.InputJson, toolChars)),
                    null));
                pending = t.Tool is not null ? t : null;
            }
        }

        // إن انتَهَت المُحادَثَة بِأَداة resolved بِلا user بَعدَها، أَضِف user
        // بِـ tool_result فَقَط لِيَستَجيب الـ backend.
        if (pending?.Tool is { Status: not "pending" })
        {
            list.Add(new AgentMessage(
                "user", null, null,
                new AgentToolResult(pending.Tool.Id, pending.Tool.Name,
                    Services.Incubator.AgentBudgetPolicy.TrimText(
                        ToolResultText(pending.Tool), toolChars))));
        }

        return list;
    }

    private static string ToolResultText(AgentToolCall tool) => tool.Status switch
    {
        "applied"  => tool.Result ?? "تَمّ التَّنفيذ بِنَجاح.",
        "rejected" => "رَفَضَ صاحِبُ المَتجَر هذا الإجراء — لا تُعِد المُحاوَلَة بِدون تَوجيهٍ مِنه.",
        "error"    => "حَدَثَ خَطَأ أَثناء التَّنفيذ: " + (tool.Result ?? "غَير مَعروف"),
        _          => "لَم يُوافِق صاحِبُ المَتجَر بَعد عَلى هذا الإجراء."
    };

    // ─── تَعريفات الأَدَوات (JSON Schema) ─────────────────────────────
    // مَكتوبَة كَ JSON خام لِتُمَرَّر مُباشَرَةً إلى الـ backends.
    // internal (لا private): نَفس التَّعريفات مَصدَر مُخَطَّطات
    // AgentToolValidator — مَصدَر واحِد لِلمُخَطَّط تَوليداً وفَرضاً.
    /// <summary>
    /// <para>الأَدَوات في سِياق المَنصَّة — نَفس ما كانَ حَرفاً. تُبقي
    /// <c>AgentToolValidator</c> عَلى خَريطَتِه السّاكِنَة كَما هي.</para>
    /// </summary>
    internal static List<AgentToolDef> BuildAbstractTools() =>
        BuildAbstractTools(TenantRoleSet.Platform);

    /// <summary>
    /// <para><b>الأَدَوات في سِياق لَقطَة أَدوار</b>. الفَرق الوَحيد
    /// عَن السِياق العامّ هو تَعداد <c>set_roles</c>: في سِياق مُستَأجِر
    /// يَضُمّ أَدوارَه المُؤَلَّفَة المُعتَمَدَة. بَقِيَّة الأَدَوات نَصّها
    /// ساكِن ولا يَتَغَيَّر بِالمُستَأجِر.</para>
    /// </summary>
    internal static List<AgentToolDef> BuildAbstractTools(TenantRoleSet roleSet) => new()
    {
        new("create_tenant",
            "إنشاء متجر جديد. slug فريد بأحرف لاتينية صغيرة وأرقام و- فقط (a-z0-9_-) ولا يقبل العربية. "
          + "يضاف إليه تِلقائيّاً كتالوج المدن والأحياء ودور tenant_admin الإداري المضمر.",
            CreateTenantSchema),
        new("set_categories",
            "إعادة كتابة فئات المتجر بالكامل.",
            SetCategoriesSchema),
        new("set_branding",
            "تحديث الهوية البصرية (slug إلزامي).",
            SetBrandingSchema),
        new("set_regions",
            "إعادة كتابة المدن والأحياء صراحة فقط. التغطية الهزيلة ترفض بـ regions_sparse؛ "
          + "المتجر الجديد يأتيه الكتالوج الكامل تلقائياً.",
            SetRegionsSchema),
        new("set_roles",
            "إعادة كتابة أدوار المتجر بالكامل. اتركها فارغة لنمط مستخدم-فرد. "
          + "tenant_admin مضمر دائماً لا يحذف ولا يعد ضمن دوري التجربة. scope_id لكل دور في snapshot.",
            ReferenceEquals(roleSet, TenantRoleSet.Platform)
                ? SetRolesSchema
                : SetRolesSchemaFor(roleSet)),
        new("define_role",
            "تأليف دور جديد غير موجود في الكتالوج؛ يخزن معلقاً لموافقة المشرف. "
          + "الصلاحيات وأنواع الحقول ومكونات التركيب من المعاجم المغلقة حصراً.",
            DefineRoleSchema),
        new("set_attributes",
            "إعادة كتابة الخصائص الديناميكية لنطاق scope_id محدد من snapshot.",
            SetAttributesSchema),
        new("set_pwa",
            "تخصيص PWA لدور: اسم أو أيقونة data: URL؛ الحذف بقيمة فارغة.",
            SetPwaSchema),
        new("set_features",
            "اختيار الميزات المرنة ومزوديها. لا مفاتيح ولا أسرار — تدخل في شاشة التكاملات المحمية.",
            SetFeaturesSchema)
    };

    private static readonly string CategoryItemSchema = """
    {"type":"object","required":["slug","label"],"properties":{"slug":{"type":"string"},"label":{"type":"string"},"icon":{"type":"string","description":"إيموجي"},"kind":{"type":"string"}}}
    """;

    private static readonly string CreateTenantSchema = """
    {"type":"object","required":["slug","name","color","channel","categories"],"properties":{"slug":{"type":"string","pattern":"^[A-Za-z0-9_-]+$","description":"لاتيني صغير a-z0-9_- فقط مثل abha-clothing؛ لا عربية"},"name":{"type":"string"},"tagline":{"type":"string"},"city":{"type":"string"},"color":{"type":"string","pattern":"^#[0-9A-Fa-f]{6}$"},"channel":{"type":"string","enum":["phone","nafath","email"]},"categories":{"type":"array","items":@@CATEGORY_ITEM@@}}}
    """.Replace("@@CATEGORY_ITEM@@", CategoryItemSchema);

    private static readonly string SetCategoriesSchema = """
    {"type":"object","required":["slug","categories"],"properties":{"slug":{"type":"string","pattern":"^[A-Za-z0-9_-]+$"},"categories":{"type":"array","items":@@CATEGORY_ITEM@@}}}
    """.Replace("@@CATEGORY_ITEM@@", CategoryItemSchema);

    private static readonly string SetBrandingSchema = """
    {"type":"object","required":["slug"],"properties":{"slug":{"type":"string","pattern":"^[A-Za-z0-9_-]+$"},"name":{"type":"string"},"tagline":{"type":"string"},"city":{"type":"string"},"color":{"type":"string","pattern":"^#[0-9A-Fa-f]{6}$"},"channel":{"type":"string","enum":["phone","nafath","email"]}}}
    """;

    private static readonly string SetPwaSchema = """
    {"type":"object","required":["slug","role"],"properties":{"slug":{"type":"string","pattern":"^[A-Za-z0-9_-]+$"},"role":{"type":"string"},"pwa_name":{"type":"string"},"pwa_icon_url":{"type":"string","maxLength":350000,"description":"data:image/png;base64,… (حَتَّى ٢٥٦ ك.ب.)"}}}
    """;

    private static readonly string FeatureProviderLines =
        string.Join("\n", ACommerce.Modules.Capabilities.FeatureCatalog.All
            .Where(f => !f.ManagedCanonically)
            .Select(f => $"   - {f.Key}: " +
                string.Join("، ", f.Providers.Select(p => p.Slug))));

    private static readonly string SetFeaturesSchema = BuildSetFeaturesSchema();

    private static string BuildSetFeaturesSchema()
    {
        var featureEnum = "[" + string.Join(",", ACommerce.Modules.Capabilities.FeatureCatalog.ConfigurableKeys
            .Select(k => "\"" + k + "\"")) + "]";
        var providerEnum = "[" + string.Join(",", ACommerce.Modules.Capabilities.FeatureCatalog.AllProviderSlugs
            .Select(s => "\"" + s + "\"")) + "]";
        return """
        {"type":"object","required":["slug","features"],"properties":{"slug":{"type":"string","pattern":"^[A-Za-z0-9_-]+$"},"features":{"type":"array","items":{"type":"object","required":["key","providers"],"properties":{"key":{"type":"string","enum":@@FEATURE_ENUM@@},"providers":{"type":"array","items":{"type":"string","enum":@@PROVIDER_ENUM@@},"minItems":1,"uniqueItems":true}},"additionalProperties":false}}},"additionalProperties":false}
        """
        .Replace("@@FEATURE_ENUM@@", featureEnum)
        .Replace("@@PROVIDER_ENUM@@", providerEnum);
    }

    // ─── تَعداد أَدوار set_roles — مُشتَقّ لا مَكتوب ───────────────────
    /// <summary>
    /// <para>slugs الكاتالوج مَفصولَة بِفاصِلَة عَرَبيَّة — لِنُصوص
    /// الوَصف الَّتي يَقرَؤُها النَّموذَج.</para>
    /// </summary>
    private static readonly string CatalogSlugsCsv =
        string.Join("، ", ACommerce.Kit.Roles.RoleCatalog.All.Select(t => t.Slug));

    // (كانَ هُنا CatalogSlugsEnumJson — تَعداد JSON لِنَفس الـ slugs.
    //  نُقِلَ إلى SetRolesSchemaFor لِأَنّ التَعداد صارَ يُشتَقّ مِن
    //  لَقطَة أَدوار قَد تَكون مُستَأجِراً لا مِن الكاتالوج وَحدَه —
    //  والقيمَة السّاكِنَة لَم تَتَغَيَّر: لَقطَة المَنصَّة هي الكاتالوج.)

    /// <summary><b>قيَمُ تَجميعِ الفِئات مِن المَعجَمِ المُغلَقِ لا مَكتوبَة</b> (‏2026-10-29، قَرارُ المالِك د25 (٤)): كانَ السَطرُ السادِسُ
    /// يَكتُبُ «residential, commercial, events, vehicles, roommate، أَو فارِغ» بِيَدِه — لا <c>menu</c> ولا قيَمُ المَصنَع — فَتَنجَرِفُ قائِمَتُه
    /// عَمّا يَقبَلُه المُصادِق. صارَت تُقرَأُ مِن <see cref="Patterns.CategoryKinds.All"/> مَعَ أَثَرِ كُلِّ قيمَةٍ عَلى نَمَطِ المَتجَر.</summary>
    private static string PlainText(string text)
        => System.Text.RegularExpressions.Regex.Replace(text, "[\u064B-\u0652\u0670\u0640]", "");

    private static readonly string CategoryKindLines =
        string.Join("\n", Patterns.CategoryKinds.All.Select(k =>
            $"   - {(k.Length == 0 ? "\"\" (فارِغ)" : k)}: " + Patterns.CategoryKinds.EffectOf(k) switch
            {
                Patterns.AppPattern.Rental   => "يجعل المتجر إيجاراً بلا سلة",
                Patterns.AppPattern.Roommate => "يجعل المتجر سكناً مشتركاً بلا سلة",
                _                            => "لا يغير نمط المتجر",
            }));

    /// <summary>سُطور «slug — تَسمِيَة: وَصف» لِقاعِدَة الأَدوار في
    /// رِسالَة النِّظام.</summary>
    private static readonly string CatalogRoleLines =
        string.Join("\n", ACommerce.Kit.Roles.RoleCatalog.All
            .Select(t => $"   - {t.Slug} ({PlainText(t.Label)}): {PlainText(t.Description)}"));

    /// <summary>
    /// <para><b>التَّعداد مُشتَقّ مِن الكاتالوج لا مَكتوب يَدَوِيّاً</b>.
    /// كانَ هُنا مَصفوفَة <c>enum</c> بِسَبعَة أَسماء مَنسوخَة، وتَحتَها
    /// وَصف عَرَبيّ يَذكُر السَبعَة مَرَّةً أُخرى، وفَوقَها تَعليق يَذكُرُها
    /// مَرَّةً ثالِثَة — <b>ونَقَصَ مِن التَّعليق <c>rider</c> أَصلاً</b>،
    /// وهو بِعَينِه ما تَفعَلُه ثَلاثَة مَصادِر لِحَقيقَة واحِدَة.</para>
    ///
    /// <para>صارَت الثَّلاثَة تُشتَقّ مِن
    /// <see cref="ACommerce.Kit.Roles.RoleCatalog.All"/>، فَدَور جَديد
    /// يُؤَلَّف مِلَفّاً يَدخُل تَعداد الوَكيل <b>ووَصفَه ورِسالَةَ
    /// نِظامِه</b> بِلا سَطر كود. و<c>AgentToolValidator</c> يَبني
    /// مُخَطَّطاتِه مِن <see cref="BuildAbstractTools"/> نَفسِها، فَالبَوّابَة
    /// تَتَّسِع مَعَه بِلا لَمس.</para>
    ///
    /// <para><b>وما لَم يَتَغَيَّر</b>: الوَكيل ما يَزال عاجِزاً عَن
    /// اختِراع دَور خارِج الكاتالوج — الحارِس هو الكاتالوج نَفسُه بَدَل
    /// نُسخَة مِنه.</para>
    /// </summary>
    private static readonly string SetRolesSchema = SetRolesSchemaFor(TenantRoleSet.Platform);

    /// <summary>
    /// <para><b>نَفس الاشتِقاق، بِمَصدَر يُمكِن أَن يَكون مُستَأجِراً</b>.
    /// كانَ التَعداد يُقرَأ مِن <c>RoleCatalog.All</c> مُباشَرَةً؛ صارَ
    /// يُقرَأ مِن لَقطَة أَدوار — و<see cref="TenantRoleSet.Platform"/>
    /// هي الكاتالوج بِعَينِه، فَالحَقل السّاكِن أَعلاه <b>نَفس النَّصّ
    /// حَرفاً</b> كَما كانَ.</para>
    ///
    /// <para>وحينَ يُبنى في سِياق مُستَأجِر يَضُمّ التَعداد أَدوارَه
    /// المُؤَلَّفَة المُعتَمَدَة — فَيَستَطيع الوَكيل أَن يُسَكِّن دَوراً
    /// أَلَّفَه هو نَفسُه في نَفس المَتجَر، ولا يَستَطيع تَسكينَه في
    /// مَتجَر آخَر.</para>
    /// </summary>
    private static string SetRolesSchemaFor(TenantRoleSet roleSet)
    {
        var csv  = string.Join("، ", roleSet.All.Select(t => t.Slug));
        var json = "[" + string.Join(",", roleSet.All.Select(t => "\"" + t.Slug + "\"")) + "]";

        return """
        {"type":"object","required":["slug","roles"],"properties":{"slug":{"type":"string","pattern":"^[A-Za-z0-9_-]+$"},"roles":{"type":"array","description":"catalog slugs: @@CSV@@","items":{"type":"string","enum":@@JSON@@}},"default_role":{"type":"string"}}}
        """
        .Replace("@@CSV@@", csv)
        .Replace("@@JSON@@", json);
    }

    // ─── define_role — مُخَطَّطُه شَكل RoleDefinition نَفسُه ────────────
    /// <summary>حاوِيَة نَصّ مُوَطَّن — العَرَبيَّة إلزامِيَّة كَما في
    /// <c>LocalizedText</c>، والإنجليزيَّة مَوضِع مَحجوز لا يَقرَؤُه
    /// شَيء بَعد.</summary>
    private const string LocalizedTextSchema = """
    {"type":"object","required":["ar"],"additionalProperties":false,"properties":{"ar":{"type":"string"},"en":{"type":["string","null"]}}}
    """;

    /// <summary>مُفرَدات المَعاجِم المُغلَقَة كَنُصوص وَصف — تُشتَقّ مِن
    /// نَفس القَوائِم الَّتي يَفرِضُها <c>RoleDefinitionValidator</c>،
    /// فَلا تَنحَرِف عَنها.</summary>
    private static readonly string PermissionVocabCsv =
        string.Join("، ", ACommerce.Kit.Roles.PermissionCatalog.All);

    private static readonly string FieldTypeVocabCsv =
        string.Join("، ", ACommerce.Kit.Roles.RoleFieldTypes.All);

    private static readonly string ComponentVocabCsv =
        string.Join("، ", ACommerce.Kit.Roles.RoleComponents.All);

    private static readonly string AffinityVocabCsv =
        string.Join("، ", ACommerce.Kit.Roles.RoleDealPatternAffinity.All);

    /// <summary>
    /// <para><b>شَكل <c>RoleDefinition</c> حَرفِيّاً</b> — نَفس المَفاتيح
    /// بِنَفس أَسمائِها camelCase، و<c>additionalProperties: false</c>
    /// لِيُطابِق <c>UnmappedMemberHandling.Disallow</c> في
    /// <c>ParseDefinition</c>: ما يَرفُضُه المُخَطَّط يَرفُضُه القارِئ،
    /// فَلا يَمُرّ مِفتاح مَجهول مِن أَحَدِهِما ويَسقُط في الآخَر.</para>
    ///
    /// <para><b>ومُفترَق مُعلَن: المَعاجِم المُغلَقَة وَصفٌ هُنا وفَرضٌ
    /// في المُصادِق</b>. كانَ يُمكِن تَرميزُها <c>enum</c> في المُخَطَّط
    /// (كَما في <c>set_roles</c>)، والاختِيار وَقَعَ عَلى الوَصف لِسَبَبَين:
    /// أَنّ <c>RoleDefinitionValidator</c> هو المَقعَد المَوضوع لِهذا
    /// بِالضَبط ويُعطي <b>رَمز خَرق ثابِتاً</b> يَقرَؤُه الوَكيل ويُصَحِّح
    /// عَلَيه (<c>permission_out_of_vocabulary</c> أَوضَح مِن «لا يُطابِق
    /// enum»)، وأَنّ مَصدَرَين لِلمَعجَم يَنحَرِفان بِصَمت. المُخَطَّط
    /// يَحرُس <b>الشَكل</b>، والمُصادِق يَحرُس <b>المُفرَدات</b>.</para>
    /// </summary>
    private static readonly string RoleDefinitionSchema = """
    {"type":"object","required":["slug","icon","label","description","permissions"],"additionalProperties":false,"properties":{"slug":{"type":"string","pattern":"^[a-z][a-z0-9_]*$"},"icon":{"type":"string","description":"إيموجي"},"homeRoute":{"type":"string"},"label":@@LT@@,"description":@@LT@@,"permissions":{"type":"array","items":{"type":"string"},"description":"مِن: @@PERM@@"},"fields":{"type":"array","items":{"type":"object","required":["code","label","type"],"additionalProperties":false,"properties":{"code":{"type":"string"},"label":@@LT@@,"type":{"type":"string","description":"مِن: @@FT@@"},"isRequired":{"type":"boolean"},"options":{"type":"array","items":{"type":"object","required":["value","label"],"additionalProperties":false,"properties":{"value":{"type":"string"},"label":@@LT@@}}}}}},"composition":{"type":"object","additionalProperties":false,"description":"مِن: @@COMP@@","properties":{"home":{"type":"string"},"createListing":{"type":"string"},"nav":{"type":"string"},"explore":{"type":"string"},"publicProfile":{"type":["string","null"]},"extras":{"type":"array","items":{"type":"string"}}}},"dealPatternAffinity":{"type":["string","null"],"description":"مِن: @@AFF@@ — أَو null"}}}
    """
    .Replace("@@LT@@", LocalizedTextSchema)
    .Replace("@@PERM@@", PermissionVocabCsv)
    .Replace("@@FT@@", FieldTypeVocabCsv)
    .Replace("@@COMP@@", ComponentVocabCsv)
    .Replace("@@AFF@@", AffinityVocabCsv);

    private static readonly string DefineRoleSchema = """
    {"type":"object","required":["slug","definition"],"properties":{"slug":{"type":"string","pattern":"^[A-Za-z0-9_-]+$"},"definition":@@ROLE_DEF@@}}
    """.Replace("@@ROLE_DEF@@", RoleDefinitionSchema);

    private static readonly string SetRegionsSchema = """
    {"type":"object","required":["slug","cities"],"properties":{"slug":{"type":"string","pattern":"^[A-Za-z0-9_-]+$"},"cities":{"type":"array","items":{"type":"object","required":["name"],"properties":{"name":{"type":"string"},"districts":{"type":"array","items":{"type":"string"}}}}}}}
    """;

    private static readonly string SetAttributesSchema = """
    {"type":"object","required":["slug","scope_id","definitions"],"properties":{"slug":{"type":"string","pattern":"^[A-Za-z0-9_-]+$"},"scope_id":{"type":"string"},"definitions":{"type":"array","items":{"type":"object","required":["code","name","type"],"properties":{"code":{"type":"string"},"name":{"type":"string"},"type":{"type":"string","enum":["Text","LongText","Number","Boolean","SingleSelect","MultiSelect","Date"]},"required":{"type":"boolean"},"options":{"type":"array","items":{"type":"object","required":["value","label"],"properties":{"value":{"type":"string"},"label":{"type":"string"}}}}}}}}}
    """;

}

// ─── مُنَفِّذ الأَدَوات ───────────────────────────────────────────────────
// مَفصول عَن AgentService لِيَسهُل اختِبارُه. كُلّ tool يُحَوَّل إلى نِداء
// واحِد عَلى نَفس code-path الَّذي تَستَخدِمُه نَماذِج /admin/tenants/*/save.
public sealed class AgentToolExecutor
{
    private readonly IDocumentStore _store;

    /// <summary>لَقطَة أَدوار المُستَأجِر — يَقرَؤُها المُنَفِّذ مَرَّتَين:
    /// لِبِناء مُخَطَّط <c>set_roles</c> في سِياقِه، ولِيَجِد
    /// <c>set_roles</c> دَوراً أَلَّفَه المُستَأجِر لا يَعرِفُه
    /// الكاتالوج. وهي أَيضاً مَن يَكتُب تَعريف <c>define_role</c>.</summary>
    private readonly TenantRoleService _roles;
    private readonly StoreCompositionService _compositions;
    private readonly UseCasePipeline _pipeline;
    private readonly ILogger<AgentToolExecutor>? _log;

    public AgentToolExecutor(
        IDocumentStore store,
        TenantRoleService roles,
        StoreCompositionService? compositions = null,
        UseCasePipeline? pipeline = null,
        ILogger<AgentToolExecutor>? log = null)
    {
        _store = store;
        _roles = roles;
        _compositions = compositions ?? new StoreCompositionService(store);
        _pipeline = pipeline ?? new UseCasePipeline();
        _log = log;
    }

    public Task<(bool Ok, string Message)> ExecuteAsync(
        string toolName, string inputJson, CancellationToken ct = default)
        => ExecuteAsync(toolName, inputJson, ownerUserId: null, ct);

    /// <summary>تَنفيذ أَداة مَع فَرض ملكيَّة المُستَخدِم. عِندَ
    /// <paramref name="ownerUserId"/> = null: سُلوك ادمن المَنصَّة (بِلا قُيود).
    /// عِندَ تَمرير قِيمَة: كُلّ أَداة تُعَدِّل tenant تَتَطَلَّب أَن يَكون
    /// <c>tenant.OwnerUserId == ownerUserId</c>؛ وَ <c>create_tenant</c>
    /// يَكتُب OwnerUserId مُباشَرَةً عَلى الـ tenant الجَديد. هذا يَمنَع
    /// رائِد أَعمال مِن تَعديل تَطبيق رائِد أَعمال آخَر عَبر الوَكيل.</summary>
    public Task<(bool Ok, string Message)> ExecuteAsync(
        string toolName, string inputJson, Guid? ownerUserId, CancellationToken ct = default)
        => ExecuteCoreAsync(toolName, inputJson, ownerUserId, createdBy: null, ct);

    /// <summary>
    /// <para><b>بابُ وَكيلِ الإدارَة — سُلطَةُ مُشرِفِ المَنَصَّةِ ومَعَها اسمُه</b> (‏2026-10-25، تَدقيقُ الإطلاق — تَيّارُ W8-3،
    /// <c>lens-security-14</c>). كَـ<c>ownerUserId = null</c> حَرفاً: لا فَحصَ مِلكِيَّةٍ ولا حِصَّة؛ <b>إلّا</b> أَنّ <c>create_tenant</c> يَكتُبُ
    /// المُشرِفَ مالِكاً لِلمَتجَرِ الَّذي يَلِدُه — قَرارُ <c>/admin/tenants/create</c> بِحَرفِه («المُنشِئ هُوَ المالِك»).</para>
    ///
    /// <para><b>العِلَّةُ المَقيسَة</b> (‏<c>OrphanStoreOwnershipTests</c>، تَوصيفُه <c>44b77d3</c>): بابا الوَكيلِ (<c>AgentChatPanel</c>
    /// و<c>/admin/agent/tool/{id}/apply</c>) كانا يُنادِيانِ المُنَفِّذَ بِلا أَحَد، فَيولَدُ المَتجَرُ <c>Guid.Empty</c> ويَتَبَنّاه
    /// <c>StudioOwnershipSeeder</c> لِأَقدَمِ مُستَخدِمِ استوديو — أَيّاً كانَ.</para>
    /// </summary>
    public Task<(bool Ok, string Message)> ExecuteAsPlatformAdminAsync(
        string toolName, string inputJson, Guid adminUserId, CancellationToken ct = default)
        => ExecuteCoreAsync(toolName, inputJson, ownerUserId: null, createdBy: adminUserId, ct);

    private async Task<(bool Ok, string Message)> ExecuteCoreAsync(
        string toolName, string inputJson, Guid? ownerUserId, Guid? createdBy, CancellationToken ct)
    {
        // لَقطَة أَدوار المَتجَر المَقصود قَبل المُصادَقَة — لِأَنّ
        // مُخَطَّط set_roles نَفسُه يَتَّسِع بِأَدوار المُستَأجِر
        // المُعتَمَدَة. قِراءَة السلاج هُنا مُتَسامِحَة عَمداً: حُمولَة
        // تالِفَة أَو بِلا slug تَسقُط إلى لَقطَة المَنصَّة، ثُمَّ
        // يَرفُضُها المُصادِق بِرِسالَتِه المُعتادَة.
        var tenantSlugForTools = TryReadTenantSlug(inputJson);
        var roleSet = await _roles.ForAsync(tenantSlugForTools, ct);

        // بَوّابَة إلزاميَّة أُولى: مُصادَقَة الحُمولَة ضِدّ المُخَطَّط
        // المُعلَن قَبل فَحص الملكيَّة وقَبل أَيّ تَنفيذ (TESTING-PROTOCOL
        // §T3). الفُحوص اليَدَويَّة أَدناه تَبقى — دِفاع مُتَعَدِّد الطَّبَقات.
        var validation = AgentToolValidator.Validate(toolName, inputJson, roleSet);
        if (!validation.IsValid)
            return (false, $"رُفِضَت الحُمولَة — مُخالَفَة مُخَطَّط أَداة «{toolName}»: "
                         + string.Join(" | ", validation.Errors));

        try
        {
            using var doc = JsonDocument.Parse(inputJson);
            var root = doc.RootElement;

            // فَحص الملكيَّة لِلأَدَوات الَّتي تُعَدِّل tenant قائم.
            if (ownerUserId is Guid owner && toolName != "create_tenant")
            {
                var slug = Str(root, "slug").ToLowerInvariant();
                if (string.IsNullOrEmpty(slug))
                    return (false, "slug مَطلوب لِأَداة تَعديل المَتجَر.");
                await using var qs = _store.QuerySession();
                var existing = await qs.LoadAsync<Tenant>(slug, ct);
                if (existing is null)
                    return (false, $"المَتجَر «{slug}» غَير مَوجود.");
                if (existing.OwnerUserId != owner)
                    return (false, $"غَير مَسموح: لا تَملِك المَتجَر «{slug}». يُمكِن لِكُلّ رائِد أَعمال تَعديل تَطبيقاته فَقَط.");
            }

            var inputChars = inputJson.Length;
            var signals = LegacyScopeSignals(toolName, root, ownerUserId, createdBy);
            var handler = new LegacyToolHandler(
                this, roleSet, ownerUserId, createdBy, inputChars);
            var registry = StudioAgentToolCatalog.CreateRegistry(
                handler,
                ScopedStoreAgentTools.Registrations(_compositions));
            var runtime = new ScopedAgentRuntime(_pipeline, registry);
            var outcome = await runtime.ExecuteAsync(
                toolName,
                inputJson,
                signals,
                AgentToolStage.Apply,
                schemaAlreadyValidated: true,
                ct);
            return (outcome.Ok, outcome.Message);
        }
        catch (Exception ex)
        {
            _log?.LogError(ex, "Studio agent tool execution failed for {Tool}.", toolName);
            return (false, AgentErrorPresentation.ToolFailed);
        }
    }

    private static ScopeSignals LegacyScopeSignals(
        string toolName, JsonElement root, Guid? ownerUserId, Guid? createdBy)
    {
        var isOwner = ownerUserId is Guid owner && owner != Guid.Empty;
        var actor = isOwner
            ? ScopePrincipal.StoreOwner(ownerUserId!.Value)
            : ScopePrincipal.PlatformAdmin(createdBy ?? ownerUserId ?? Guid.Empty);

        if (toolName == "create_tenant")
        {
            return new ScopeSignals(
                TenantSlug: null,
                RequestedKind: ScopeKind.Platform,
                StoreOwnerUserId: isOwner ? ownerUserId : null,
                PlatformArea: "studio",
                Principal: actor);
        }

        var slug = Str(root, "slug").ToLowerInvariant();
        var area = ownerUserId is null ? "admin" : "studio";
        return new ScopeSignals(
            TenantSlug: slug,
            RequestedKind: ScopeKind.Store,
            StoreOwnerUserId: isOwner ? ownerUserId : null,
            PlatformArea: area,
            Principal: actor);
    }

    private sealed class LegacyToolHandler : IScopedAgentToolHandler
    {
        private readonly AgentToolExecutor _executor;
        private readonly TenantRoleSet _roleSet;
        private readonly Guid? _ownerUserId;
        private readonly Guid? _createdBy;
        private readonly int _inputChars;

        public LegacyToolHandler(
            AgentToolExecutor executor,
            TenantRoleSet roleSet,
            Guid? ownerUserId,
            Guid? createdBy,
            int inputChars)
        {
            _executor = executor;
            _roleSet = roleSet;
            _ownerUserId = ownerUserId;
            _createdBy = createdBy;
            _inputChars = inputChars;
        }

        public Task<AgentToolHandlerResult> ExecuteAsync(
            AgentToolDescriptor descriptor,
            AgentToolStage stage,
            ScopeContext context,
            JsonElement input,
            CancellationToken ct)
            => _executor.DispatchLegacyAsync(
                descriptor.Name, input, _roleSet, _ownerUserId, _createdBy, _inputChars, ct);
    }

    private async Task<AgentToolHandlerResult> DispatchLegacyAsync(
        string toolName,
        JsonElement root,
        TenantRoleSet roleSet,
        Guid? ownerUserId,
        Guid? createdBy,
        int inputChars,
        CancellationToken ct)
    {
        var (ok, message) = toolName switch
        {
            "create_tenant"  => await CreateTenantAsync(root, ownerUserId, createdBy, ct),
            "set_categories" => await SetCategoriesAsync(root, ownerUserId, inputChars, ct),
            "set_branding"   => await SetBrandingAsync(root, ownerUserId, inputChars, ct),
            "set_regions"    => await SetRegionsAsync(root, ownerUserId, inputChars, ct),
            "set_roles"      => await SetRolesAsync(root, roleSet, ownerUserId, inputChars, ct),
            "define_role"    => await DefineRoleAsync(root, ownerUserId, inputChars, ct),
            "set_attributes" => await SetAttributesAsync(root, ownerUserId, inputChars, ct),
            "set_pwa"        => await SetPwaAsync(root, ownerUserId, inputChars, ct),
            "set_features"   => await SetFeaturesAsync(root, ownerUserId, inputChars, ct),
            _ => (false, $"أَداة غَير مَعروفَة: {toolName}")
        };
        return ok ? AgentToolHandlerResult.Success(message) : AgentToolHandlerResult.Fail(message);
    }

    /// <summary>مِفتاحُ رَدِّ <c>create_tenant</c> عِندَ حَدِّ المَتاجِر — «{0} مِن {1}» = <c>Used</c> و<c>Limit</c> مِن <c>CheckBuildAsync</c>.</summary>
    public const string StoreLimitRefusalKey = "studio.agent.err_store_limit";
    public const string PaymentPendingRefusalKey = "studio.agent.err_payment_pending";

    private async Task<string?> RefuseAgentEditAsync(
        Guid? ownerUserId, int inputChars, CancellationToken ct)
    {
        if (ownerUserId is not Guid owner) return null;
        var tierService = new Services.Incubator.StudioTierService(_store);
        var limits = await tierService.AgentLimitsAsync(owner, ct);
        if (inputChars > limits.EditChars)
            return string.Format(
                LocaleCatalog.Text(LocaleCatalog.Arabic, "studio.agent.err_edit_too_long"),
                limits.EditChars);
        var reservation = await tierService.ReserveAgentAsync(
            owner, [Services.Incubator.AgentBudgetMeter.Works, Services.Incubator.AgentBudgetMeter.Edits], ct);
        return reservation.Allowed
            ? null
            : Services.Incubator.AgentBudgetPolicy.RefusalText(reservation.Refusal!);
    }

    private async Task<(bool, string)> CreateTenantAsync(JsonElement root, Guid? ownerUserId, Guid? createdBy, CancellationToken ct)
    {
        var slug    = Str(root, "slug").ToLowerInvariant();
        var name    = Str(root, "name");
        var color   = Str(root, "color");
        var tagline = Str(root, "tagline");
        var city    = Str(root, "city");
        var requestedChannel = Str(root, "channel");
        var channel = ACommerce.Kit.Auth.AuthChannels.IsSupported(requestedChannel)
            ? requestedChannel : ACommerce.Kit.Auth.AuthChannels.Email;
        // ‏(‏2026-11-07، مُراجَعَةُ عَدَساتِ C1 · W13-1·SEC-C1-2 — يُلحَقُ ولا يُعادُ حَرفٌ فَوقَه) شَكلُ المُعَرِّفِ الواحِدُ ومَحجوزُه: كانَ هُنا `^[a-z0-9_-]+$`
        // بِلا قائِمَةِ مَحجوز، فَالأَداةُ تُنشِئُ `_studio` و`pricing`. والرَدُّ نَصُّه القائِم.
        if (Services.Incubator.TenantFromAnalysisFactory.SlugRefusal(slug) is not null)
            return (false, "slug غَير صالِح.");
        if (string.IsNullOrEmpty(name)) return (false, "الاسم مَطلوب.");
        if (!System.Text.RegularExpressions.Regex.IsMatch(color, "^#[0-9A-Fa-f]{6}$"))
            return (false, "لَون غَير صالِح.");
        // ‏(‏2026-11-07، مُراجَعَةُ عَدَساتِ C1 الجَولَةُ الثانِيَة · W13-1·SEC2-C1-2 — يُلحَقُ ولا يُعادُ حَرفٌ فَوقَه) حُدودُ بابِ الإنشاءِ نَفسُها، بِنَصِّها مِن القامُوس.
        if (LengthRefused(name, tagline, city) is { } tooLong) return (false, tooLong);

        var cats = ParseCategories(root);
        if (cats.Count == 0) return (false, "يَجِب فِئَة واحِدَة عَلى الأَقَلّ.");
        if (KindRefusal(cats) is { } kindRefused) return (false, kindRefused);

        // ─── بَوّابَةُ حِصَّةِ المَتاجِر — والتَخويلُ يَسبِقُ الكِتابَة ──
        //
        // **العِلَّةُ المَقيسَة (‏2026-08-30)**: هذا المَسارُ كانَ يُنشِئُ
        // مُستَأجِراً **بِلا `CheckBuildAsync` ولا `RecordStoreBuiltAsync`**،
        // بَينَما نَظيرُه `POST /studio/s/{id}/build` يَحرُسُ ويَعُدّ.
        // فَحَصُ المِلكِيَّةِ كانَ قائِماً وفَحصُ الحِصَّةِ مَعدوماً —
        // أَي أَنّ `StoresMax` (‏40 بَعدَ الرَفع) **لَم يَكُن سَقفاً**:
        // يُخترَقُ كُلِّيّاً بِنَقرَةٍ في `/studio/agent`. وهذا يَنقُضُ
        // حُجَّةَ الرَفعِ نَفسَها — «فَيَبقى السَقفُ مُنتَهِياً فَتُغلَقُ
        // البَوّابَةُ في وَجهِ حَلقَةٍ آلِيَّة».
        //
        // **ولا رَقمَ يُخترَعُ هُنا** (القاعِدَة ١٦): نَفسُ الحَدِّ ونَفسُ
        // العَدّادِ ونَفسُ رَمزِ الخَرقِ الَّذي تَقرَؤُهُ الشاشَة — ولا
        // أُنبوبَ رابِع (القاعِدَة ٨).
        //
        // **و`ownerUserId == null` سُلطَةُ مُشرِفِ المَنصَّة** لا ثَغرَة:
        // هُوَ نَفسُ الاستِثناءِ الَّذي يَقرَؤُهُ
        // `LanguageModelQuotaGateTests.HasOwnerAuthority`.
        var taken = $"الـ slug «{slug}» مَوجود بِالفِعل.";
        var tierService = new Services.Incubator.StudioTierService(_store);
        if (ownerUserId is Guid quotaOwner)
        {
            var gate = await tierService.CheckBuildAsync(quotaOwner, ct);
            // ‏نَصُّ الرَدِّ مِن القامُوسِ بِالعَرَبِيَّةِ صَراحَةً (‏2026-10-24، القاعِدَة ١١ — رُحِّلَ بِحَرفِه، وصِياغَتُه قَرارُ المالِكِ
            // في «ب» S11·١٨ و·٢١): يَبلُغُ الوَكيلَ والمُستَخدِمَ نَتيجَةَ أَداة، ولا طَلَبَ هُنا تُقرَأُ لُغَتُه.
            // ‏(2026-10-29، قَرارُ المالِك د15 «ب»): وتُتبَعُ بِجُملَةِ التَواصُلِ مِن القامُوسِ ما دامَ بَريدُ التَواصُلِ مَملوءاً — الشَرطُ نَفسُه
            // الَّذي تَسأَلُه لافِتَةُ الحَدّ (`StudioLimitNextStep.Contact`)؛ والقالَبُ نَفسُه لَم يُمَسّ.
            if (!gate.Allowed)
                return gate.PaymentPending
                    ? (false, LocaleCatalog.Text(LocaleCatalog.Arabic, PaymentPendingRefusalKey))
                    : await SlugTakenAsync(slug, ct)
                        ? (false, taken)
                        : (false, string.Join(" ", new[] { string.Format(
                            LocaleCatalog.Text(LocaleCatalog.Arabic, StoreLimitRefusalKey), gate.Used, gate.Limit),
                            Services.Incubator.StudioLimitNextStep.Contact(k => LocaleCatalog.Text(LocaleCatalog.Arabic, k)) }
                            .Where(x => !string.IsNullOrEmpty(x))));
        }

        await using var s = _store.LightweightSession();
        var existing = await s.LoadAsync<Tenant>(slug, ct);
        if (existing is not null) return (false, taken);
        // ‏(‏2026-11-07، W13-4·C2b·4) ومُضيفُ دَورٍ مُمكِنٍ لَه اسمُ مَتجَرٍ قائِم — الرِسالَةُ نَفسُها.
        if (await Services.TenantConfig.RoleHostCollision.FirstTakenForNewStoreAsync(s, slug, ct) is not null) return (false, taken);

        // ‏(‏2026-11-07، مُراجَعَةُ C1 · W13-1·F2 — يُلحَقُ ولا يُعادُ حَرفٌ فَوقَه) إدراجٌ لا upsert: السُؤالُ أَعلاه ظَنٌّ، ومَن كَتَبَ المُعَرِّفَ بَعدَه كانَ يُدهَسُ
        // ويُعَدُّ لِهذا المُنادي مَتجَرُه — والآنَ يُرَدُّ بِرِسالَةِ «مَوجود» نَفسِها ولا يُعَدّ.
        void Insert(IDocumentSession s) => s.Insert(new Tenant
        {
            Id = slug, Name = name, BrandColor = color, TagLine = tagline,
            City = city, AuthChannel = channel, Categories = cats,
            Roles = Services.TenantConfig.TenantAdminRolePolicy.Include(new[]
            {
                ACommerce.Kit.Roles.RoleCatalog.InstantiateRole(ACommerce.Kit.Roles.RoleCatalog.Find("customer")!, 0),
                ACommerce.Kit.Roles.RoleCatalog.InstantiateRole(ACommerce.Kit.Roles.RoleCatalog.Find("vendor")!, 1),
            }),
            // عِندَ إنشاء عَبر وَكيل ستوديو، اِكتُب المالِك مُباشَرَةً —
            // وإلّا أَيّ رائِد أَعمال يَستَطيع لاحِقاً «تَبَنّي» مَتجَر بِلا مالِك.
            // Guid.Empty = بِلا مالِك (سُلوك ادمن المَنصَّة الافتراضيّ).
            // ‏(‏2026-10-25، W8-3 — lens-security-14؛ يُلحَقُ ولا يُعادُ حَرفٌ فَوقَه) ومُشرِفُ المَنَصَّةِ بِاسمِه (`ExecuteAsPlatformAdminAsync`)
            // مالِكُ ما يَلِدُه — كَـ`/admin/tenants/create`؛ و`Guid.Empty` لِمُنادٍ لا يُسَمّي أَحَداً وَحدَه.
            OwnerUserId = ownerUserId ?? createdBy ?? Guid.Empty,
            CreatedAt = DateTime.UtcNow
        });

        // والعَدُّ **بَعدَ** الكِتابَةِ الناجِحَة — نَفسُ تَرتيبِ
        // `POST /studio/s/{id}/build` حَرفاً: لا يُحاسَبُ على مَتجَرٍ
        // لَم يوجَد.
        // ‏(‏2026-11-07، مُراجَعَةُ عَدَساتِ C1 · W13-1·SEC-C1-1 — يُلحَقُ ولا يُعادُ حَرفٌ فَوقَه) والكِتابَةُ والعَدُّ وسُؤالُ السَقفِ حِفظٌ واحِدٌ لِمَن يُعَدُّ
        // عَلَيه — وَحدَةُ بابِ الاستوديو نَفسُها (`RecordStoreBuiltAsync`): كانَت البَوّابَةُ أَعلاه ثُمَّ إدراجٌ ثُمَّ عَدٌّ بِلا قُفل، فَاثنا عَشَرَ نِداءً مُتَزامِناً
        // مِن صاحِبٍ عَدّادُه 39 (السَقفُ 40) كَتَبَت 12 مَتجَراً والعَدّادُ 43، وثَمانِيَةٌ مِنها رُدَّت «خَطَأ في تَنفيذ الأَداة» بَعدَ أَن كُتِبَ مَتجَرُها.
        // وسُلطَةُ المُشرِفِ (`ownerUserId == null`) لا تُعَدُّ فَتَكتُبُ وَحدَها كَما كانَت.
        if (ownerUserId is Guid counted)
        {
            var birth = await tierService.RecordStoreBuiltAsync(counted, Insert, ct, countAgentWork: true);
            if (birth.Outcome == Services.Incubator.StudioTierService.StoreBirthOutcome.SlugTaken) return (false, taken);
            if (birth.Outcome == Services.Incubator.StudioTierService.StoreBirthOutcome.PaymentPending) return (false, LocaleCatalog.Text(LocaleCatalog.Arabic, PaymentPendingRefusalKey));
            if (birth.Outcome == Services.Incubator.StudioTierService.StoreBirthOutcome.QuotaReached)
                return await SlugTakenAsync(slug, ct) ? (false, taken) : LimitRefusal(birth.Gate);
            if (birth.Outcome == Services.Incubator.StudioTierService.StoreBirthOutcome.WorkBudgetReached)
                return (false, birth.Budget is null
                    ? LocaleCatalog.Text(LocaleCatalog.Arabic, "studio.agent.work_exhausted")
                    : Services.Incubator.AgentBudgetPolicy.RefusalText(birth.Budget));
            if (birth.Outcome == Services.Incubator.StudioTierService.StoreBirthOutcome.Born)
            {
                await tierService.EnsureTrialPlanAsync(counted, slug, ct);
                await Services.Migrations.RegionsCatalogProvisioner.EnsureNewStoreAsync(_store, slug, ct);
            }
        }
        else
        {
            Insert(s);
            try { await s.SaveChangesAsync(ct); }
            catch (JasperFx.DocumentAlreadyExistsException) { return (false, taken); }
            await Services.Migrations.RegionsCatalogProvisioner.EnsureNewStoreAsync(_store, slug, ct);
        }

        return (true, $"تَمّ إنشاء «{slug}» بِـ {cats.Count} فِئَات.");

        // نَصُّ الحَدِّ لِسُؤالِ الحِفظِ بِالوَسيطَينِ اللَذَينِ رَآهُما — وهُوَ نَصُّ البَوّابَةِ أَعلاه بِحَرفِه: تِلكَ يَقرَؤُها في سَطرِها
        // `UpgradePromptNextStepTests` و`AgentStoreLimitRefusalTests`، وهذِه يَقيسُها بايتاً `LiveStoreQuotaRaceProofTests` — فَلا تَنجَرِفُ واحِدَةٌ صامِتَة.
        static (bool, string) LimitRefusal(Services.Incubator.StudioTierService.GateCheck gate)
            => (false, string.Join(" ", new[] { string.Format(
                    LocaleCatalog.Text(LocaleCatalog.Arabic, StoreLimitRefusalKey), gate.Used, gate.Limit),
                    Services.Incubator.StudioLimitNextStep.Contact(k => LocaleCatalog.Text(LocaleCatalog.Arabic, k)) }
                    .Where(x => !string.IsNullOrEmpty(x))));
    }

    private async Task<bool> SlugTakenAsync(string slug, CancellationToken ct)
    {
        await using var s = _store.LightweightSession();
        return await s.LoadAsync<Tenant>(slug, ct) is not null
            || await Services.TenantConfig.RoleHostCollision.FirstTakenForNewStoreAsync(s, slug, ct) is not null;
    }

    private async Task<(bool, string)> SetCategoriesAsync(
        JsonElement root, Guid? ownerUserId, int inputChars, CancellationToken ct)
    {
        var slug = Str(root, "slug").ToLowerInvariant();
        var cats = ParseCategories(root);
        if (cats.Count == 0) return (false, "يَجِب فِئَة واحِدَة عَلى الأَقَلّ.");
        if (KindRefusal(cats) is { } kindRefused) return (false, kindRefused);

        await using var s = _store.LightweightSession();
        var t = await s.LoadAsync<Tenant>(slug, ct);
        if (t is null) return (false, "المَتجَر غَير مَوجود.");
        if (await RefuseAgentEditAsync(ownerUserId, inputChars, ct) is { } budgetRefused)
            return (false, budgetRefused);
        t.Categories = cats;
        s.Store(t);
        await s.SaveChangesAsync(ct);
        return (true, $"تَمّ تَحديث «{slug}» إلى {cats.Count} فِئَات.");
    }

    private async Task<(bool, string)> SetBrandingAsync(
        JsonElement root, Guid? ownerUserId, int inputChars, CancellationToken ct)
    {
        var slug = Str(root, "slug").ToLowerInvariant();
        await using var s = _store.LightweightSession();
        var t = await s.LoadAsync<Tenant>(slug, ct);
        if (t is null) return (false, "المَتجَر غَير مَوجود.");

        if (TryStr(root, "name", out var name))       t.Name = name;
        if (TryStr(root, "tagline", out var tagline)) t.TagLine = tagline;
        if (TryStr(root, "city", out var city))       t.City = city;
        // ‏(‏2026-11-07، مُراجَعَةُ عَدَساتِ C1 الجَولَةُ الثانِيَة · W13-1·SEC2-C1-2 — يُلحَقُ ولا يُعادُ حَرفٌ فَوقَه) حُدودُ «الهُوِيَّة» نَفسُها قَبلَ الحِفظ:
        // كانَت الأَداةُ تَكتُبُ اسماً بِلا حَدٍّ — البابُ الثالِثُ إلى صَفحَةٍ عامَّةٍ بِعَشَراتِ المَلايين. ويُسأَلُ المُرسَلُ وَحدَه (الغائِبُ فارِغ):
        // مَتجَرٌ قَديمٌ فَوقَ الحَدِّ لا تُرَدُّ عَنه أَداةٌ تُغَيِّرُ لَونَه — وما فيه قَرارُ المالِك («ب»).
        if (LengthRefused(name, tagline, city) is { } tooLong) return (false, tooLong);
        if (TryStr(root, "color", out var color))
        {
            if (!System.Text.RegularExpressions.Regex.IsMatch(color, "^#[0-9A-Fa-f]{6}$"))
                return (false, "لَون غَير صالِح.");
            t.BrandColor = color;
        }
        if (TryStr(root, "channel", out var channel))
        {
            if (!ACommerce.Kit.Auth.AuthChannels.IsSupported(channel))
                return (false, "channel غَير صالِح.");
            t.AuthChannel = channel;
        }
        if (await RefuseAgentEditAsync(ownerUserId, inputChars, ct) is { } budgetRefused)
            return (false, budgetRefused);
        s.Store(t);
        await s.SaveChangesAsync(ct);
        return (true, $"تَمّ تَحديث هُويَّة «{slug}».");
    }

    /// <summary>مِفتاحُ نَصِّ تَصادُمِ مُضيفِ الدَور — نَفسُه في سَطحَي الحِفظ (‏2026-11-11، C2b-P3-03).</summary>
    public const string RoleHostTakenKey = "roles.save.err_role_host_taken";
    public const string RoleLimitTrialKey = "roles.save.err_role_limit_trial";

    /// <summary>
    /// <para><b>مَوضِع التِقاط</b>: البَحث صارَ في لَقطَة أَدوار
    /// المُستَأجِر لا في الكاتالوج السّاكِن — فَدَور أَلَّفَه هذا المَتجَر
    /// واعتُمِدَ يُمكِن تَسكينُه بِـ <c>set_roles</c>. وبِلا وَثيقَة
    /// واحِدَة اللَقطَة <b>هي</b> الكاتالوج، فَالسُلوك لَم يَتَغَيَّر
    /// بِحَرف.</para>
    /// </summary>
    private async Task<(bool, string)> SetRolesAsync(
        JsonElement root, TenantRoleSet roleSet, Guid? ownerUserId, int inputChars, CancellationToken ct)
    {
        var slug = Str(root, "slug").ToLowerInvariant();
        if (!root.TryGetProperty("roles", out var arr) || arr.ValueKind != JsonValueKind.Array)
            return (false, "roles مَطلوب (قائِمَة catalog slugs).");

        var defaultRole = Str(root, "default_role").ToLowerInvariant();
        var roles = new List<ACommerce.Kit.Roles.Role>();
        var i = 0;
        foreach (var r in arr.EnumerateArray())
        {
            var rslug = r.ValueKind == JsonValueKind.String
                ? r.GetString()?.Trim().ToLowerInvariant() ?? ""
                : "";
            if (string.IsNullOrEmpty(rslug)) continue;
            var tmpl = roleSet.Find(rslug);
            if (tmpl is null) continue;  // تَجاهُل slugs خارِج اللَقطَة
            var role = ACommerce.Kit.Roles.RoleCatalog.InstantiateRole(tmpl, i++);
            role.IsDefault = defaultRole == rslug;
            roles.Add(role);
        }
        if (roles.Count == 0)
            return (false, "أَيّ مِن الـ slugs لَم تُطابِق الكاتالوج.");
        roles = Services.TenantConfig.TenantAdminRolePolicy.Include(roles);

        await using var s = _store.LightweightSession();
        var t = await s.LoadAsync<Tenant>(slug, ct);
        if (t is null) return (false, "المَتجَر غَير مَوجود.");
        if (await Services.Incubator.StudioTrialPolicy.RoleLimitForTenantAsync(_store, slug, ct) is int maxRoles
            && Services.TenantConfig.TenantAdminRolePolicy.NonAdminCount(roles) > maxRoles)
            return (false, $"{Services.TenantConfig.TenantConfigCodes.RoleLimitTrial}: {LocaleCatalog.Text(LocaleCatalog.Arabic, RoleLimitTrialKey)}");
        // ‏(‏2026-11-07، W13-4·C2b·4) دَورٌ يَدخُلُ ومُضيفُه اسمُ مَتجَرٍ قائِم — يُرَدُّ بِرَمزِه كَحِفظِ الأَدوارِ في السَطحَين.
        var held = t.Roles.Select(x => x.CatalogSlug).ToHashSet(StringComparer.Ordinal);
        if (await Services.TenantConfig.RoleHostCollision.FirstTakenAsync(s, slug, roles.Select(x => x.CatalogSlug).Where(c => !held.Contains(c)), ct) is { } takenHost)
            // ‏(‏2026-11-11، مُراجَعَةُ إغلاقِ W13-4 · C2b-P3-03 — يُلحَقُ) النَصُّ مِن مِفتاحِ السَطحَينِ القائِم (القاعِدَة ١١) — كانَ جُملَةً حَرفِيَّةً جَديدَة.
            return (false, $"{Services.TenantConfig.TenantConfigCodes.RoleHostTaken}: {LocaleCatalog.Text(LocaleCatalog.Arabic, RoleHostTakenKey)}");
        if (await RefuseAgentEditAsync(ownerUserId, inputChars, ct) is { } budgetRefused)
            return (false, budgetRefused);
        t.Roles = roles;
        s.Store(t);
        await s.SaveChangesAsync(ct);
        return (true, $"تَمّ تَحديث «{slug}» إلى {roles.Count} أَدوار مِن الكاتالوج: "
                    + string.Join(", ", roles.Select(r => r.Slug)));
    }

    private async Task<(bool, string)> SetRegionsAsync(
        JsonElement root, Guid? ownerUserId, int inputChars, CancellationToken ct)
    {
        var slug = Str(root, "slug").ToLowerInvariant();
        if (!root.TryGetProperty("cities", out var citiesArr) ||
            citiesArr.ValueKind != JsonValueKind.Array)
            return (false, "cities مَطلوب.");

        await using var sgl = _store.QuerySession();
        var t = await sgl.LoadAsync<Tenant>(slug, ct);
        if (t is null) return (false, "المَتجَر غَير مَوجود.");

        var parsed = new List<TenantConfig.ParsedCity>();
        var distCount = 0;
        foreach (var c in citiesArr.EnumerateArray())
        {
            var cname = Str(c, "name").Trim();
            if (string.IsNullOrEmpty(cname)) continue;
            var districts = new List<string>();
            if (c.TryGetProperty("districts", out var distArr) &&
                distArr.ValueKind == JsonValueKind.Array)
            {
                foreach (var d in distArr.EnumerateArray())
                {
                    var dname = d.GetString()?.Trim();
                    if (string.IsNullOrEmpty(dname)) continue;
                    districts.Add(dname);
                    distCount++;
                }
            }
            parsed.Add(new TenantConfig.ParsedCity(cname, districts));
        }
        if (!TenantConfig.RegionsCoverage.IsProductionReady(parsed))
            return (false, $"{TenantConfig.TenantConfigCodes.RegionsSparse}: {LocaleCatalog.Text(LocaleCatalog.Arabic, "studio.app_regions.err_sparse")}");

        if (await RefuseAgentEditAsync(ownerUserId, inputChars, ct) is { } budgetRefused)
            return (false, budgetRefused);

        await using var s = _store.LightweightSession(slug);
        var existing = await s.Query<ImportedRecord>()
            .Where(r => r.Table == "DiscoveryRegions").ToListAsync(ct);
        foreach (var r in existing) s.Delete(r);

        foreach (var rec in TenantConfig.RegionsSaveService.ToRecords(parsed, DateTime.UtcNow))
            s.Store(rec);
        await s.SaveChangesAsync(ct);
        return (true, $"تَمّ تَحديث «{slug}» إلى {parsed.Count} مُدُن، {distCount} أَحياء.");
    }

    private async Task<(bool, string)> SetPwaAsync(
        JsonElement root, Guid? ownerUserId, int inputChars, CancellationToken ct)
    {
        var slug = Str(root, "slug").ToLowerInvariant();
        var roleSlug = Str(root, "role").ToLowerInvariant();
        if (string.IsNullOrEmpty(slug) || string.IsNullOrEmpty(roleSlug))
            return (false, "slug وَ role مَطلوبان.");

        await using var s = _store.LightweightSession();
        var t = await s.LoadAsync<Tenant>(slug, ct);
        if (t is null) return (false, "المَتجَر غَير مَوجود.");
        var role = t.Roles.FirstOrDefault(r => r.Slug == roleSlug);
        if (role is null) return (false, $"الدَور «{roleSlug}» غَير مَوجود.");

        var changed = new List<string>();
        if (TryStr(root, "pwa_name", out var pwaName))
        {
            role.PwaName = string.IsNullOrEmpty(pwaName) ? null : pwaName;
            changed.Add("الاسم");
        }
        if (TryStr(root, "pwa_icon_url", out var iconUrl))
        {
            if (string.IsNullOrEmpty(iconUrl))
            {
                role.PwaIconDataUrl = null;
                changed.Add("الأَيقونَة (حُذِفَت)");
            }
            else
            {
                if (!iconUrl.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase))
                    return (false, "pwa_icon_url يَجِب أَن يَكون data:image/…");
                // سَقف ٢٥٦ كيلوبايت بَعد فَكّ base64 (نَحسِبُه تَقريباً بِـ length * 3/4).
                if (iconUrl.Length > 350_000)
                    return (false, "الأَيقونَة أَكبَر مِن ٢٥٦ كيلوبايت.");
                // ‏(‏2026-11-07، مُراجَعَةُ C2a الجَولَةُ الأُولى · SEC-C2a-1) PNG أَو WebP بِبايتاتِهِما وَحدَهُما — كانَ أَيُّ data:image/… يُخزَن، ومِنه SVG بِسكربت.
                // والنَصُّ نَصُّ رَمزِ النَوعِ في القاموسِ الَّذي تَقولُه صَفحَتا الحِفظ.
                if (TenantConfig.PwaSaveService.RasterDataUrl(iconUrl) is not { } raster)
                    return (false, LocaleCatalog.Text(LocaleCatalog.Arabic, "studio.app_pwa.err_icon_type"));
                role.PwaIconDataUrl = raster;
                changed.Add("الأَيقونَة");
            }
        }
        if (changed.Count == 0) return (true, "لا تَغيير.");

        if (await RefuseAgentEditAsync(ownerUserId, inputChars, ct) is { } budgetRefused)
            return (false, budgetRefused);
        s.Store(t);
        await s.SaveChangesAsync(ct);
        return (true, $"تَمّ تَحديث PWA «{roleSlug}»: {string.Join("، ", changed)}.");
    }

    private async Task<(bool, string)> SetFeaturesAsync(
        JsonElement root, Guid? ownerUserId, int inputChars, CancellationToken ct)
    {
        var slug = Str(root, "slug").ToLowerInvariant();
        if (string.IsNullOrEmpty(slug))
            return (false, "slug مَطلوب.");
        if (!root.TryGetProperty("features", out var featuresArr) ||
            featuresArr.ValueKind != JsonValueKind.Array)
            return (false, "features مَطلوب.");

        await using var qs = _store.QuerySession();
        if (await qs.LoadAsync<Tenant>(slug, ct) is null)
            return (false, "المَتجَر غَير مَوجود.");

        var selections = new List<(string FeatureKey, IReadOnlyList<string> ProviderSlugs)>();
        foreach (var item in featuresArr.EnumerateArray())
        {
            var key = Str(item, "key");
            var feature = ACommerce.Modules.Capabilities.FeatureCatalog.Find(key);
            if (feature is null || feature.ManagedCanonically)
                return (false, $"المَيزَة «{key}» غَيرُ قابِلَةٍ لِلضَبطِ مِنَ الوَكيل.");

            var providers = new List<string>();
            if (item.TryGetProperty("providers", out var providersArr) &&
                providersArr.ValueKind == JsonValueKind.Array)
            {
                foreach (var p in providersArr.EnumerateArray())
                {
                    var providerSlug = p.GetString() ?? "";
                    if (ACommerce.Modules.Capabilities.FeatureCatalog.FindProvider(key, providerSlug) is null)
                        return (false, $"المُزَوِّد «{providerSlug}» لا يَتبَعُ المَيزَة «{key}».");
                    if (!providers.Contains(providerSlug)) providers.Add(providerSlug);
                }
            }
            if (providers.Count == 0)
                return (false, $"اِختَر مُزَوِّداً واحِداً عَلى الأَقَلّ لِمَيزَة «{key}».");
            selections.Add((key, providers));
        }
        if (selections.Count == 0)
            return (false, "اِختَر مَيزَةً واحِدَةً عَلى الأَقَلّ.");

        if (await RefuseAgentEditAsync(ownerUserId, inputChars, ct) is { } budgetRefused)
            return (false, budgetRefused);

        var service = new Services.Features.TenantFeatureService(_store);
        var result = await service.ApplySelectionsAsync(slug, selections,
            ownerUserId?.ToString() ?? "agent", ct);
        if (!result.Ok)
            return (false, result.Message);

        return (true,
            "تَمَّ اختِيارُ المَيَزاتِ وَمُزَوِّديها. المَفَاتيحُ وَالحُقولُ المَطلوبَةُ "
          + "تُدخَلُ مِن شاشَةِ التَكامُلاتِ المَحمِيَّةِ لَدى صاحِبِ المَتجَر.");
    }

    private async Task<(bool, string)> SetAttributesAsync(
        JsonElement root, Guid? ownerUserId, int inputChars, CancellationToken ct)
    {
        var slug = Str(root, "slug").ToLowerInvariant();
        var scopeStr = Str(root, "scope_id");
        if (!Guid.TryParse(scopeStr, out var scopeId))
            return (false, "scope_id غَير صالِح.");
        if (!root.TryGetProperty("definitions", out var defsArr) ||
            defsArr.ValueKind != JsonValueKind.Array)
            return (false, "definitions مَطلوب.");

        await using var sgl = _store.QuerySession();
        var t = await sgl.LoadAsync<Tenant>(slug, ct);
        if (t is null) return (false, "المَتجَر غَير مَوجود.");
        if (await RefuseAgentEditAsync(ownerUserId, inputChars, ct) is { } budgetRefused)
            return (false, budgetRefused);

        await using var s = _store.LightweightSession(slug);
        var allMappings = await s.Query<ImportedRecord>()
            .Where(r => r.Table == "CategoryAttributeMappings").ToListAsync(ct);
        var allDefs = await s.Query<ImportedRecord>()
            .Where(r => r.Table == "AttributeDefinitions").ToListAsync(ct);
        var allValues = await s.Query<ImportedRecord>()
            .Where(r => r.Table == "AttributeValues").ToListAsync(ct);

        var scopeMappings = allMappings
            .Where(m => GuidFromData(m, "CategoryId") == scopeId).ToList();
        var defIdsInScope = scopeMappings
            .Select(m => GuidFromData(m, "AttributeDefinitionId"))
            .Where(g => g != Guid.Empty).Distinct().ToList();
        foreach (var m in scopeMappings) s.Delete(m);

        var stillUsed = allMappings
            .Where(m => GuidFromData(m, "CategoryId") != scopeId)
            .Select(m => GuidFromData(m, "AttributeDefinitionId")).ToHashSet();
        var orphans = defIdsInScope.Where(id => !stillUsed.Contains(id)).ToHashSet();
        if (orphans.Count > 0)
        {
            foreach (var d in allDefs)
                if (orphans.Contains(GuidFromData(d, "Id"))) s.Delete(d);
            foreach (var v in allValues)
                if (orphans.Contains(GuidFromData(v, "AttributeDefinitionId"))) s.Delete(v);
        }

        var now = DateTime.UtcNow;
        var order = 0; var defCount = 0; var valCount = 0;
        foreach (var def in defsArr.EnumerateArray())
        {
            var code = Str(def, "code");
            var name = Str(def, "name");
            var type = Str(def, "type");
            if (string.IsNullOrEmpty(code) || string.IsNullOrEmpty(name) ||
                string.IsNullOrEmpty(type)) continue;
            var req = def.TryGetProperty("required", out var rEl) &&
                      rEl.ValueKind == JsonValueKind.True;

            var defId = Guid.NewGuid();
            s.Store(new ImportedRecord
            {
                Id = $"AttributeDefinitions/{defId}",
                Table = "AttributeDefinitions",
                SourceId = defId.ToString(),
                ImportedAt = now,
                Data = new Dictionary<string, object?>
                {
                    ["Id"] = defId.ToString(), ["Code"] = code, ["Name"] = name,
                    ["Type"] = type, ["IsRequired"] = req ? "true" : "false"
                }
            });
            s.Store(new ImportedRecord
            {
                Id = $"CategoryAttributeMappings/{defId}-{scopeId}",
                Table = "CategoryAttributeMappings",
                SourceId = $"{defId}-{scopeId}",
                ImportedAt = now,
                Data = new Dictionary<string, object?>
                {
                    ["CategoryId"] = scopeId.ToString(),
                    ["AttributeDefinitionId"] = defId.ToString(),
                    ["SortOrder"] = order.ToString()
                }
            });
            if (def.TryGetProperty("options", out var optsArr) &&
                optsArr.ValueKind == JsonValueKind.Array)
            {
                var voi = 0;
                foreach (var op in optsArr.EnumerateArray())
                {
                    var val = Str(op, "value");
                    var lbl = Str(op, "label");
                    if (string.IsNullOrEmpty(val)) continue;
                    var vid = Guid.NewGuid();
                    s.Store(new ImportedRecord
                    {
                        Id = $"AttributeValues/{vid}",
                        Table = "AttributeValues",
                        SourceId = vid.ToString(),
                        ImportedAt = now,
                        Data = new Dictionary<string, object?>
                        {
                            ["Id"] = vid.ToString(),
                            ["AttributeDefinitionId"] = defId.ToString(),
                            ["Value"] = val, ["DisplayName"] = lbl,
                            ["SortOrder"] = voi.ToString()
                        }
                    });
                    voi++; valCount++;
                }
            }
            order++; defCount++;
        }
        await s.SaveChangesAsync(ct);
        return (true, $"تَمّ تَعريف {defCount} حُقول و {valCount} خِيارات لِنِطاق «{scopeId}».");
    }

    /// <summary>
    /// <para><b>تَأليف دَور — المَسار الكامِل في ثَلاث خُطوات</b>:
    /// <c>ParseDefinition</c> (نَفس القارِئ الَّذي يَقرَأ مِلَفّات
    /// الكاتالوج المَضمونَة، بِنَفس خِياراتِه) ثُمَّ
    /// <c>ValidateTenantDefinition</c> (نَفس المُصادِق، زائِدَ قاعِدَة
    /// عَدَم الظِلّ) ثُمَّ <b>تَخزين مُعَلَّق</b>.</para>
    ///
    /// <para><b>ولا يَصير حَيّاً هُنا بِحال</b>: الوَثيقَة تُكتَب
    /// <c>pending</c>، ولا سَطح لاعِب يَقرَأ إلّا <c>approved</c>. القَرار
    /// البَشَريّ في <c>/admin/tenants/{slug}/roles</c> هو ما يُحييها،
    /// وهو يُعيد المُصادَقَة عَلى النَّصّ المُخَزَّن قَبل أَن يَفعَل.</para>
    ///
    /// <para><b>والرَّفض يَعود بِرَمزِه</b> لا بِرِسالَة حُرَّة — لِأَنّ
    /// الوَكيل يُصَحِّح عَلى الرَّمز: <c>permission_out_of_vocabulary</c>
    /// يَقول «بَدِّل الصَلاحِيَّة»، و<c>slug_shadows_platform_catalog</c>
    /// يَقول «بَدِّل الاسم». هذا هو نَفس عَقد بَقِيَّة الأَدَوات.</para>
    /// </summary>
    private async Task<(bool, string)> DefineRoleAsync(JsonElement root, Guid? ownerUserId, int inputChars, CancellationToken ct)
    {
        var slug = Str(root, "slug").ToLowerInvariant();
        if (!root.TryGetProperty("definition", out var defEl) ||
            defEl.ValueKind != JsonValueKind.Object)
            return (false, "definition مَطلوب (كائِن تَعريف دَور).");

        // النَّصّ كَما كَتَبَه الوَكيل حَرفِيّاً — هو ما يُخزَّن، فَلا
        // شَكل ثانٍ لِلتَعريف يَنحَرِف عَن الأَوَّل.
        var definitionJson = defEl.GetRawText();

        ACommerce.Kit.Roles.RoleDefinition parsed;
        try
        {
            parsed = ACommerce.Kit.Roles.RoleDefinitionLoader.ParseDefinition(definitionJson);
        }
        catch (Exception ex)
        {
            _log?.LogError(ex, "Agent role definition could not be parsed.");
            return (false, AgentErrorPresentation.ToolFailed);
        }

        // ‏(‏2026-11-13، الموجَة ١٣ W13-6·١٧ — ‏ADR-051 §٢١) **ومِفتاحُ المِترِ يُرَدُّ هُنا** (`meter_authored_by_tenant`): مِترُ الدَورِ المُؤَلَّفِ تُسنِدُه المَنَصَّة
        // (`TenantRoleSet.MeterOf`)، ووَثيقَةٌ تَحمِلُ المِفتاحَ يُسقِطُها ثُنائِيٌّ أَقدَم. دالَّةٌ مُنفَصِلَةٌ عَلى النَصِّ كَما كُتِب، وخُروقُ الاثنَينِ في رِسالَةٍ واحِدَة.
        var violations = ACommerce.Kit.Roles.RoleDefinitionValidator
            .ValidateTenantDefinition(parsed)
            .Concat(ACommerce.Kit.Roles.RoleMeterValidator.ValidateTenantMeter(definitionJson)
                .Select(m => new ACommerce.Kit.Roles.RoleDefinitionViolation(m.Code, m.MessageAr)))
            .ToList();
        if (violations.Count > 0)
            return (false, $"رُفِضَ تَعريف الدَور «{parsed.Slug}»: " +
                           string.Join(" | ", violations.Select(v => $"{v.Code}: {v.MessageAr}")));

        await using (var qs = _store.QuerySession())
        {
            var t = await qs.LoadAsync<Tenant>(slug, ct);
            if (t is null) return (false, $"المَتجَر «{slug}» غَير مَوجود.");
        }

        if (await RefuseAgentEditAsync(ownerUserId, inputChars, ct) is { } budgetRefused)
            return (false, budgetRefused);

        var (ok, msg) = await _roles.ProposeAsync(
            slug, parsed.Slug, definitionJson, by: "agent:define_role", ct);
        if (!ok) return (false, msg);

        return (true,
            $"سُجِّلَ تَعريف الدَور «{parsed.Slug}» ({parsed.Label.Current}) لِلمَتجَر «{slug}» " +
            "مُعَلَّقاً. لا يَظهَر لِأَيّ مُستَخدِم حَتَّى يَعتَمِدَه مُشرِف المَنصَّة " +
            $"مِن /admin/tenants/{slug}/roles.");
    }

    /// <summary>سلاج المَتجَر مِن حُمولَة أَداة، أَو <c>null</c> إن
    /// تَعَذَّرَ. <b>مُتَسامِحَة عَمداً</b>: مُهِمَّتُها اختِيار لَقطَة
    /// الأَدوار الَّتي يُصادَق بِها، لا الحُكم عَلى الحُمولَة — الحُكم
    /// لِلمُصادِق بَعدَها.</summary>
    private static string? TryReadTenantSlug(string inputJson)
    {
        try
        {
            using var doc = JsonDocument.Parse(inputJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return null;
            var s = Str(doc.RootElement, "slug").Trim().ToLowerInvariant();
            return string.IsNullOrEmpty(s) ? null : s;
        }
        catch { return null; }
    }

    /// <summary><b>تَجميعٌ خارِجَ المَعجَمِ يُرَدُّ قَبلَ أَيِّ قِراءَةٍ أَو كِتابَة</b> (‏2026-10-29، قَرارُ المالِك د25): المُصادِقُ نَفسُه الَّذي يَمُرُّ بِه
    /// المُحَرِّرانِ وصَفحَةُ الإنشاءِ (<see cref="Patterns.CategoryKinds.Validate"/>)، والرَدُّ رَمزُه الثابِتُ ونَصُّه — يَقرَؤُه النَموذَجُ فَيُصَحِّحُ عَلَيه.</summary>
    internal static string? KindRefusal(IReadOnlyList<Category> cats)
    {
        var v = Patterns.CategoryKinds.Validate(cats);
        return v.Count == 0 ? null : string.Join(" | ", v.Select(x => $"{x.Code}: {x.MessageAr}"));
    }

    private static List<Category> ParseCategories(JsonElement root)
    {
        var cats = new List<Category>();
        if (!root.TryGetProperty("categories", out var arr) ||
            arr.ValueKind != JsonValueKind.Array) return cats;
        var i = 0;
        foreach (var c in arr.EnumerateArray())
        {
            var cslug = Str(c, "slug").ToLowerInvariant();
            var clabel = Str(c, "label");
            if (string.IsNullOrEmpty(cslug) || string.IsNullOrEmpty(clabel)) continue;
            cats.Add(new Category
            {
                Slug = cslug,
                Label = clabel,
                Icon  = TryStr(c, "icon", out var ic) && !string.IsNullOrEmpty(ic) ? ic : "🏠",
                Kind  = TryStr(c, "kind", out var k) ? k.ToLowerInvariant() : "",
                SortOrder = i++
            });
        }
        return cats;
    }

    /// <summary>‏(‏2026-11-07، W13-1·SEC2-C1-2) نَصُّ أَوَّلِ حَقلِ هُوِيَّةٍ فاتَ حَدَّه، مِن القامُوسِ بِالعَرَبِيَّة — أَو <c>null</c>.</summary>
    private static string? LengthRefused(string name, string tagline, string city)
        => Services.Incubator.StudioStoreCreate.LengthRefusal(name, tagline, city) is { } code
            ? LocaleCatalog.Text(LocaleCatalog.Arabic, Services.Incubator.StudioStoreCreate.LengthMessageKey(code))
            : null;

    private static string Str(JsonElement e, string key) =>
        e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString() ?? "" : "";

    private static bool TryStr(JsonElement e, string key, out string value)
    {
        if (e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String)
        { value = v.GetString() ?? ""; return true; }
        value = ""; return false;
    }

    private static Guid GuidFromData(ImportedRecord r, string key)
    {
        if (!r.Data.TryGetValue(key, out var v) || v is null) return Guid.Empty;
        string? str = v is JsonElement el
            ? (el.ValueKind == JsonValueKind.String ? el.GetString() : el.ToString())
            : v.ToString();
        return Guid.TryParse(str, out var g) ? g : Guid.Empty;
    }
}
