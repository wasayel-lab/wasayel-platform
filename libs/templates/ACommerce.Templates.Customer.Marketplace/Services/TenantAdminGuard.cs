using ACommerce.Kit.Auth;
using ACommerce.Kit.Auth.Server;
using ACommerce.Kit.Roles;
using ACommerce.Kit.Tenants;
using ACommerce.Platform.Shared.Metering;
using ACommerce.Templates.Customer.Marketplace.Services.Incubator;
using ACommerce.Templates.Customer.Marketplace.Services.Scopes;
using Marten;
using Microsoft.AspNetCore.Http;

namespace ACommerce.Templates.Customer.Marketplace.Services;

/// <summary>
/// بَوّابَة إدارَة المَتجَر — <b>التَّعريف الوَحيد</b> لِقَرار «يَجوز لَه
/// إدارَة هذا المَتجَر» في المُستَودَع. تَقرَؤُه نِقاط الـ POST تَحت
/// <c>/admin/tenants/{slug}/*</c> وَصَفَحات Razor المُقابِلَة مَعاً، فَلا
/// يَنفَرِد طَرَف القِراءَة بِتَعريف ثانٍ يَنجَرِف عَن طَرَف الكِتابَة.
///
/// <para><b>لِماذا وُجِدَت:</b> كانَ القَرار دالَّةً مَحَلِّيَّة داخِل
/// <c>MarketplaceTemplateExtensions.MapCustomerMarketplaceTemplate</c> لا
/// تَراها الصَفَحات أَصلاً، فَحُرِسَت الكِتابَة وَبَقِيَت القِراءَة
/// مَفتوحَة: طَلَب <c>curl</c> مَجهول بِلا أَيّ cookie كانَ يَستَخرِج مِن
/// ثَماني صَفَحات لِكُلّ مَتجَر اسمَه وَكاتالوج أَدوارِه بِصَلاحِيّاتِها
/// وَفِئاتِه وَمُدُنَه وَخَصائِصَه وَهُوِيَّتَه البَصَرِيَّة وَقائِمَة
/// مُستَخدِميه بِهَواتِفِهم وَأَرقام هُوِيّاتِهم.</para>
///
/// <para><b>القَرار لَم يُمَسّ بِحَرف عِندَ النَّقل</b> — هُوَ ذاتُه:
/// (أ) مالِك المَتجَر مُسَجَّل دُخولاً عَبر Studio، أَو (ب) مُستَخدِم
/// مُسَجَّل دُخولاً في نَفس المَتجَر دَورُه الفَعّال يَحمِل
/// <c>tenant.manage</c>. وَما عَدا ذلكَ رَفض.</para>
///
/// <para><b>(‏2026-10-28، ‏ADR-040، قَرارُ المالِك د62 — يُلحَقُ ولا يُعادُ حَرفٌ فَوقَه)</b>: (ب) في مَتجَرٍ <b>بِلا أَدوار</b> لا يَقَعُ لِأَحَد —
/// <c>RolePermissions.Has</c> لا تُعطي <c>tenant.manage</c> لِصِفرِ الأَدوار، وكانَت تُعطيها لِكُلِّ مَن سَجَّل. فَمالِكُ ذلكَ المَتجَرِ يُديرُه
/// بِـ(أ) مِن الاستوديو، ومَن أَرادَ مُديراً داخِلَ المَتجَرِ أَضافَ دَورَ <c>tenant_admin</c> ثُمَّ مَنَحَه مِن صَفحَةِ المُستَخدِمين.</para>
///
/// <para><b>(‏2026-11-12، الموجَة ١٣ W13-6·٨ — ADR-051 §١٥؛ يُلحَقُ ولا يُعادُ حَرفٌ فَوقَه) والقَبولُ يَملَأُ حامِلَ العَدّ</b> (التَصميم §5.4): مَسارُ
/// <c>/admin/tenants/{slug}/*</c> لا يُحَلُّ فيه مَتجَر (<c>admin</c> مَحجوز)، فَالحامِلُ فارِغٌ حَتّى هُنا — والحارِسُ يَحمِلُ القيمَ أَصلاً: المَتجَرُ مِن
/// مَسارِه، ورائِدُ الأَعمالِ مالِكُه مِن الوَثيقَةِ الَّتي حَمَّلَها، والدَورُ <c>_entrepreneur</c> لِلمالِكِ مِن الاستوديو أَو دَورُ المَتجَرِ الَّذي قَرَأَه
/// (<c>ActiveRole</c>) لِمَن يَحمِلُ <c>tenant.manage</c>. وبِلا قَبولٍ لا يُكتَبُ شَيء، والقَرارُ نَفسُه لَم يُمَسّ.</para>
/// </summary>
public sealed class TenantAdminGuard
{
    private readonly IDocumentStore _store;
    private readonly StudioAuth _studioAuth;
    private readonly IHttpContextAccessor _http;
    private readonly UseCasePipeline _pipeline;

    // ذاكِرَة القَرار لِلطَّلَب الواحِد. صَفحَة الإدارَة تَسأَل مَرَّتَين
    // (مَرَّة في @code لِتَمنَع تَحميل البَيانات، وَمَرَّة في
    // RequireTenantAdmin لِتَمنَع التَّصيير) — فَنُوَفِّر الاستِعلام
    // الثاني بِلا تَغيير القَرار.
    //
    // المِفتاح هُوَ الـ HttpContext نَفسُه لا مُجَرَّد الـ slug: لَو حُقِنَت
    // الخِدمَة يَوماً في circuit تَفاعُليّ (‏InteractiveServer) فَإنّ
    // HttpContext يُصبِح null بَعد أَوَّل تَصيير — فَنَرفُض عِندَئِذٍ بَدَل
    // أَن نُسَلِّم قَراراً قَديماً. الصَفَحات المَحروسَة كُلُّها SSR ثابِت.
    private HttpContext? _cachedContext;
    private readonly Dictionary<string, bool> _cache = new(StringComparer.Ordinal);

    public TenantAdminGuard(
        IDocumentStore store, StudioAuth studioAuth, IHttpContextAccessor http,
        UseCasePipeline? pipeline = null)
    {
        _store = store;
        _studioAuth = studioAuth;
        _http = http;
        _pipeline = pipeline ?? new UseCasePipeline();
    }

    /// <summary>نُسخَة الحَقن — تَقرَأ الطَّلَب الحاليّ مِن
    /// <see cref="IHttpContextAccessor"/>. تَستَخدِمها صَفَحات Razor.
    /// بِلا طَلَب حاليّ → رَفض (الافتِراض الآمِن).</summary>
    public async Task<bool> CanAdministerAsync(string slug)
    {
        var ctx = _http.HttpContext;
        if (ctx is null) return false;

        if (!ReferenceEquals(ctx, _cachedContext))
        {
            _cachedContext = ctx;
            _cache.Clear();
        }
        if (_cache.TryGetValue(slug, out var cached)) return cached;

        var evaluation = await EvaluateAsync(_store, _studioAuth, ctx.Request, slug);
        RecordShadow(evaluation, slug);
        var allowed = evaluation.Allowed;
        _cache[slug] = allowed;
        return allowed;
    }

    /// <summary>نُسخَةٌ ساكِنَة لِنِقاط النِهاياتِ الَّتي تَحقِنُ الحارِسَ
    /// بِلا <c>IDocumentStore</c> في تَوقيعِ اللامبدا.</summary>
    public static Task<bool> CanAdministerAsync(TenantAdminGuard guard, string slug)
        => guard.CanAdministerAsync(slug);

    /// <summary>القَرار نَفسُه، صَريح الطَّلَب — تَستَخدِمه نِقاط الـ POST
    /// الَّتي تَستَلِم <c>HttpRequest</c> مِن minimal API مُباشَرَةً.
    ///
    /// <para>يَقبَل: (أ) مالِك المَتجَر مِن Studio (‏auth cookie لِلـ studio)،
    /// (ب) مُستَخدِم مُسَجَّل دُخولُه بِدَور لَه <c>tenant.manage</c>.
    /// يَرفُض كُلّ شَيء آخَر.</para></summary>
    public static async Task<bool> CanAdministerAsync(
        IDocumentStore docStore, StudioAuth studioAuth, HttpRequest req, string slug)
    {
        var evaluation = await EvaluateAsync(docStore, studioAuth, req, slug);
        return evaluation.Allowed;
    }

    private sealed record TenantAdminEvaluation(
        bool Allowed,
        Tenant? Tenant,
        Guid? StudioUserId,
        Guid? UserId,
        string? ActiveRole,
        bool HasManage,
        bool IsOwner);

    private static async Task<TenantAdminEvaluation> EvaluateAsync(
        IDocumentStore docStore, StudioAuth studioAuth, HttpRequest req, string slug)
    {
        await using var globalQs = docStore.QuerySession();
        var tenant = await globalQs.LoadAsync<Tenant>(slug);
        if (tenant is null)
            return new(false, null, null, null, null, false, false);

        // (أ) مالِك المَتجَر مُسَجَّل دُخولاً عَبر Studio.
        studioAuth.Load();
        var studioUserId = studioAuth.UserId;
        if (IsStudioOwner(tenant, studioUserId))
            return new(Admit(tenant, MeterSentinels.Entrepreneur),
                tenant, studioUserId, null, MeterSentinels.Entrepreneur, false, true);

        // (ب) مُستَخدِم مُسَجَّل دُخولاً في نَفس المَتجَر بِدَور إداريّ.
        var token = AuthSession.ResolveToken(req, slug);
        var parsed = AuthHandlers.ParseToken(token);
        if (parsed is null)
            return new(false, tenant, studioUserId, null, null, false, false);
        var (userId, tenantSlug, _) = parsed.Value;
        if (tenantSlug != slug)
            return new(false, tenant, studioUserId, userId, null, false, false);

        await using var tenantQs = docStore.QuerySession(slug);
        var me = await tenantQs.LoadAsync<User>(userId);
        if (!HasTenantManage(tenant, me))
            return new(false, tenant, studioUserId, userId, me?.ActiveRole, false, false);
        return new(Admit(tenant, me!.ActiveRole),
            tenant, studioUserId, userId, me.ActiveRole, true, false);
    }

    private void RecordShadow(TenantAdminEvaluation evaluation, string slug)
    {
        var principal = evaluation.IsOwner && evaluation.StudioUserId is { } ownerStudio
            ? ScopePrincipal.StoreOwner(ownerStudio)
            : evaluation.HasManage && evaluation.UserId is { } memberUser
                ? ScopePrincipal.StoreMember(memberUser, evaluation.ActiveRole, new[] { "tenant.manage" })
                : evaluation.StudioUserId is { } otherStudio
                    ? ScopePrincipal.User(otherStudio)
                    : evaluation.UserId is { } otherMember
                        ? ScopePrincipal.StoreMember(otherMember, evaluation.ActiveRole)
                        : ScopePrincipal.Anonymous;

        var norm = ScopeRef.NormalizeSlug(slug);
        var scopeKey = $"store:{norm}";
        var legacy = evaluation.Allowed
            ? LegacyScopeDecision.Allow(scopeKey)
            : LegacyScopeDecision.Deny(
                principal.IsAuthenticated ? ScopeRefusalCodes.Forbidden : ScopeRefusalCodes.Unauthenticated,
                scopeKey);

        var signals = new ScopeSignals(
            TenantSlug: slug,
            RequestedKind: ScopeKind.Store,
            StoreOwnerUserId: evaluation.Tenant?.OwnerUserId,
            Principal: principal);

        _pipeline.Evaluate(
            new UseCaseDescriptor(
                "tenant.admin",
                ScopeRequirement.StoreScope("tenant.manage", allowPlatformAdmin: false),
                ScopeMode.Shadow),
            signals,
            legacy);
    }

    /// <summary>‏(‏2026-11-12، W13-6·٨) القَبولُ يَملَأُ حامِلَ العَدِّ بِما في يَدِ الحارِس — المَتجَرُ، ومالِكُه، والدَورُ الَّذي قُبِلَ بِه — ثُمَّ يُعيدُ
    /// <c>true</c>. والحامِلُ يُطَبِّقُ قَواعِدَه: الكاتِبُ الأَوَّلُ يَفوز، والمَتجَرُ لا يُكتَبُ فَوقَه.</summary>
    private static bool Admit(Tenant tenant, string? role)
    {
        MeterScope.Current?.Fill(tenant.Id, entrepreneur: MeterScope.OwnerOf(tenant.OwnerUserId), role: role);
        return true;
    }

    // ─── نِصفا القَرار، نَقِيَّان بِلا I/O — عَلَيهِما تَقَع الوَحَدات ──────

    /// <summary>(أ) هَل صاحِب جَلسَة الـ studio هُوَ مالِك هذا المَتجَر؟
    /// <c>null</c> = لا جَلسَة studio → لا.</summary>
    public static bool IsStudioOwner(Tenant tenant, Guid? studioUserId)
        => studioUserId.HasValue && tenant.OwnerUserId == studioUserId.Value;

    /// <summary>(ب) هَل هذا المُستَخدِم — داخِل نَفس المَتجَر — دَورُه
    /// الفَعّال يَحمِل <c>tenant.manage</c>؟ <c>null</c> = لا مُستَخدِم
    /// بِذلكَ المُعَرِّف في المَتجَر → لا.</summary>
    public static bool HasTenantManage(Tenant tenant, User? user)
        => user is not null
        && RolePermissions.Has(tenant.Roles, user.ActiveRole, "tenant.manage");
}
