using ACommerce.Kit.Auth;
using ACommerce.Kit.Auth.Server;
using ACommerce.Kit.Chat;
using ACommerce.Kit.Favorites;
using ACommerce.Kit.Listings;
using ACommerce.Platform.I18n;
using ACommerce.Platform.Shared;
using ACommerce.Platform.Shared.Metering;
using ACommerce.Templates.Customer.Marketplace.Api;
using ACommerce.Templates.Customer.Marketplace.Billing;
using ACommerce.Templates.Customer.Marketplace.Gates;
using ACommerce.Templates.Customer.Marketplace.Services.Deals.Chains;
using ACommerce.Templates.Customer.Marketplace.Services.Features;
using ACommerce.Modules.Capabilities;
using ACommerce.Templates.Customer.Marketplace.Services.TenantConfig;
using ACommerce.Templates.Customer.Marketplace.Services.Mobile;
using ACommerce.Templates.Customer.Marketplace.Shipping;
using Marten;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace ACommerce.Templates.Customer.Marketplace;

/// <summary>
/// نُقطَة دُخول واحِدَة للتَطبيق: <c>services.AddCustomerMarketplaceTemplate()</c>
/// + <c>app.MapCustomerMarketplaceTemplate()</c>. يَجمَع AuthSession +
/// كلّ form endpoints (auth/logout/chat send/listing-chat-start) في
/// مَكان واحِد. التَطبيق لا يَكتُب أيّ منها.
/// </summary>
public static class MarketplaceTemplateExtensions
{
    public static IServiceCollection AddCustomerMarketplaceTemplate(this IServiceCollection services)
    {
        services.AddHttpContextAccessor();
        // ‏(‏2026-11-07، ADR-050 §٤ · W13-4·C2b·4) قَوالِبُ صَفَحاتِ الدَورِ لِحاقِنِ المُضيف: يَضَعُ دَورَ مُضيفِ الدَورِ في مَسارِ GET ما يُطابِقُها وَحدَه.
        services.AddSingleton(Services.Ux.RoleHostPages.Templates);
        services.AddScoped<AuthSession>();
        services.AddScoped<L>();
        services.AddScoped<ACommerce.Kit.Realtime.Client.RealtimeClient>();
        // ‏(‏2026-10-24، تَدقيقُ الإطلاق lens-security-4) الهُبُّ يَقرَأُ الجَلسَةَ مِن كوكي الطَلَبِ بِالقَرارِ الواحِد — لا رَمزَ في رابِط.
        services.AddSingleton<ACommerce.Kit.Realtime.Server.RealtimeHub.SessionCookieReader>(AuthSession.ResolveToken);
        services.AddScoped<ACommerce.Templates.Customer.Marketplace.Services.DynamicAttributesService>();
        // قِراءَةُ إعلانٍ واحِد — يَسأَلُها **مُستَهلِكان**: شاشَةُ
        // التَحرير (فَلا تَفتَح جَلسَةً بِيَدِها، والطَبَقَة الثامِنَة
        // تَبقى عِندَ ‏55) والمُرَشِّح `ListingOwnerFilter`.
        services.AddScoped<ACommerce.Templates.Customer.Marketplace.Services.ListingLookupService>();
        // ═══ خِدماتُ الاستِعلام — المَوجَة ٥ ══════════════════════════
        // كُلُّ واحِدَةٍ مِنها تَنزِع صَفحَةً (أَو أَكثَر) مِن سِجِلّ
        // الطَبَقَة الثامِنَة: الصَفحَةُ تَحقِن الخِدمَةَ ولا تَعرِف
        // `IDocumentStore`. وهذا بِعَينِه شَرطُ تَشغيلِها في MAUI
        // Blazor Hybrid حَيثُ لا قاعِدَةَ بَيانات على الهاتِف.
        services.AddScoped<Services.Queries.TenantDirectory>();
        // ‏(‏2026-11-07، W13-1·C1D-3) واجِهَةُ المَنَصَّة — الصَفحَةُ الأُولى تَقرَؤُها بِاسمِها، وخَريطَةُ المَوقِعِ في العُدَّةِ بِواجِهَتِها.
        services.AddScoped<Services.Queries.TenantShowcase>();
        services.AddScoped<ACommerce.Kit.Tenants.ITenantShowcase>(sp => sp.GetRequiredService<Services.Queries.TenantShowcase>());
        services.AddScoped<Services.Queries.AuditLogQueries>();
        services.AddScoped<Services.Queries.ShellQueries>();
        services.AddScoped<Services.Queries.AccountQueries>();
        // ‏(‏2026-10-29، قَرارُ المالِك د53) «بَياناتي»: استِعلامٌ واحِدٌ تَقرَؤُه الصَفحَةُ والتَنزيل.
        services.AddScoped<Services.Queries.UserDataQueries>();
        services.AddScoped<Services.Queries.StorefrontQueries>();
        services.AddScoped<Services.Queries.StudioQueries>();
        services.AddScoped<Services.Queries.PlatformStatsQueries>();
        services.AddScoped<Services.Queries.TenantAdminQueries>();
        services.AddScoped<Services.Queries.PlatformBillingQueries>();
        // ‏(‏2026-11-12، W13-6·٥ — ADR-051 §١٣) قارِئُ صَفحَتَي العَدِّ لِمُشرِفِ المَنَصَّة: المَجموعُ مَعَ الذَيلِ الخامّ في لَقطَةٍ واحِدَة.
        services.AddScoped<Services.Queries.MeterQueries>();
        // ‏(‏2026-12-23) طَلَباتُ الدَعمِ والشَكاوى ومَيزاتُ العُمَلاء — خِدمَةُ قِراءَةٍ وَكِتابَةٍ
        // واحِدَةٌ لِصَفَحاتِ المَنَصَّةِ وَنِقاطِها، وَلا جَلسَةَ Marten في صَفحَةٍ.
        services.AddScoped<Services.Feedback.PlatformFeedbackService>();
        services.AddScoped<Services.Subscriptions.OperatingPricingService>();
        services.AddScoped<Services.RuntimeBilling.RuntimeBillingService>();
        services.AddScoped<Services.RuntimeBilling.RuntimeAlertService>();
        // ‏(‏2026-11-13، W13-6·٢٠ — ADR-051 §٢٤) مُطابَقَةُ المَتجَرِ في صَفحَتِه: المَصادِرُ والنِيّاتُ والمَجاميعُ في لَقطَةٍ واحِدَة — الدالَّةُ الَّتي يُناديها السكربت.
        services.AddScoped<Services.Metering.MeterReconciliation>();
        // مُزَوِّد الخَلفيّات المُسَمّى: كُلّ وَكيل مَنطِقيّ (Studio / Analysis)
        // يَطلُب مِلَفَّه بِاسمِه، والمُزَوِّد يَحُلّه ويُخَزِّن خَلفيَّة واحِدَة
        // لِكُلّ مِلَفّ مُتَمايِز. تَسجيل واحِد بَدَل الخَلفيَّة المُشتَرَكَة.
        services.AddSingleton<
            ACommerce.Templates.Customer.Marketplace.Services.IAgentBackendProvider,
            ACommerce.Templates.Customer.Marketplace.Services.AgentBackendProvider>();
        // ‏(‏2026-11-12، الموجَة ١٣ W13-6·١٥ — ADR-051 §١٩؛ التَصميم §6.1) عَميلُ الخَلفِيّاتِ الثَلاثِ واحِدٌ مِن المَصنَعِ بِالمُستَدعي المَعدود — كانَت تَبني ثَلاثَةً بِـ`new`.
        // **بِلا مُهلَةِ عَميل**: المُهلَةُ مِن الطَلَب (`AgentCallBound`، ‏2026-10-24) كَما كانَت عَلى العُمَلاءِ الثَلاثَة.
        ACommerce.Platform.Shared.Metering.ProviderHttpExtensions.AddProviderHttp<ACommerce.Templates.Customer.Marketplace.Services.IAgentBackend>(services,
            (_, client) => client.Timeout = System.Threading.Timeout.InfiniteTimeSpan);
        // ‏(‏2026-11-07، W13-1·٦ — ADR-049 §٦) مِفتاحُ وَكيلِ التَصميم — مُطفَأٌ ما لَم يُضَأ `Studio:Agent:Enabled`؛ ويَسأَلُه الوَكيلُ قَبلَ أَيِّ نِداء.
        services.AddSingleton(sp => Services.Incubator.StudioAgentSwitch.From(
            sp.GetRequiredService<Microsoft.Extensions.Configuration.IConfiguration>()));
        services.AddSingleton<ACommerce.Templates.Customer.Marketplace.Services.AgentService>();
        services.AddSingleton<ACommerce.Templates.Customer.Marketplace.Services.AgentToolExecutor>();

        // أَدوار المُستَأجِر وَقتَ التَّشغيل — Singleton لِأَنّ الكاش
        // فيه (بِمِفتاح المُستَأجِر) يَجِب أَن يَعبُر الطَلَبات، وإلّا
        // لَما كانَ كاشاً. والعَزل لا يَعتَمِد عَلى عُمر الخِدمَة بَل
        // عَلى أَنّ كُلّ قِراءَة تُفتَح بِجَلسَة سلاج المُستَأجِر.
        services.AddSingleton<ACommerce.Templates.Customer.Marketplace.Services.TenantRoleService>();

        // ثيم المُستَأجِر وَقتَ التَّشغيل — Singleton بِنَفس المُبَرِّر
        // حَرفاً: الكاش بِمِفتاح المُستَأجِر يَجِب أَن يَعبُر الطَلَبات،
        // والعَزل يَقَع في جَلسَة السلاج لا في عُمر الخِدمَة.
        services.AddSingleton<ACommerce.Templates.Customer.Marketplace.Services.TenantThemeService>();

        // باقات المُستَأجِر وَقتَ التَّشغيل — Singleton بِنَفس المُبَرِّر
        // حَرفاً: الكاش بِمِفتاح المُستَأجِر يَجِب أَن يَعبُر الطَلَبات.
        services.AddSingleton<ACommerce.Templates.Customer.Marketplace.Services.TenantPlanService>();

        // مُزَوِّدو المُستَأجِرِ وَقتَ التَشغيل — Singleton بِنَفس
        // المُبَرِّرِ حَرفاً: الكاشُ بِمِفتاحِ المُستَأجِرِ يَجِب أَن
        // يَعبُرَ الطَلَبات، والعَزلُ يَقَع في جَلسَةِ السلاجِ لا في
        // عُمرِ الخِدمَة.
        services.AddSingleton<ACommerce.Templates.Customer.Marketplace.Services.TenantProviderService>();
        services.AddSingleton<ACommerce.Templates.Customer.Marketplace.Services.CapabilityBindingService>();

        // تَركيبُ المَتجَرِ الطَبَقِيّ (‏ADR-052 المَرحَلَةُ 5): مَفتوحٌ
        // لِمُستَدعٍ واحِدٍ الآن — كي تُبنى فَوقَه المَراحِلُ التالِيَة.
        // وفي المَرحَلَةِ 8 يُسجَّلُ صُندوقُ الأَحداثِ الصادِرُ مَعَه إن وُجِدَ
        // وَقتُ التَشغيل، فَتَكتُبُ مُراجَعاتُ التَركيبِ حَدَثَها في المُعامَلَةِ نَفسِها.
        services.AddSingleton<ACommerce.Templates.Customer.Marketplace.Services.StoreCompositionService>(sp =>
        {
            var runtime = sp.GetService(typeof(Wolverine.Runtime.IWolverineRuntime))
                as Wolverine.Runtime.IWolverineRuntime;
            return new ACommerce.Templates.Customer.Marketplace.Services.StoreCompositionService(
                sp.GetRequiredService<IDocumentStore>(),
                runtime is null
                    ? null
                    : new Services.MartenDomainEventOutboxFactory(runtime));
        });
        services.AddSingleton<Services.Projections.StoreActivityQueries>();

        // المَيَزاتُ المَرِنَة: خِدمَةُ الرَبطِ والتَّنفيذِ الآنيّ — كُلُّ مَيَزَةٍ
        // تُشغِّلُ مُزَوِّداً أَو أَكثَرَ بِحَسَبِ عَدَدِها (مُزَوِّدٌ واحِدٌ
        // لِلدَفعِ، واحِدٌ لِكُلِّ عَمَلِيَّةِ شَحنٍ، وَعِدَّةٌ مَعاً لِلرَسائِلِ).
        services.AddSingleton<ACommerce.Templates.Customer.Marketplace.Services.Features.TenantFeatureService>();
        services.AddSingleton<ACommerce.Modules.Capabilities.CapabilityDispatcher>();

        // نَموذَجُ النِّطاقاتِ (‏ADR-052 المَرحَلَةُ 4): مُحَلِّلٌ نَقِيّ،
        // وَسِجلُّ ظِلٍّ يُنَبِّهُ عَلى أَوَّلِ اختِلافٍ، وَخَطُّ أَنابيبَ
        // تُشَغَّلُ في وَضعِ الظِلِّ فَلا تَغلِبُ القَرارَ القائِم.
        services.AddSingleton<ACommerce.Modules.Scopes.IScopeResolver, ACommerce.Modules.Scopes.ScopeResolver>();
        services.AddSingleton<ACommerce.Modules.Scopes.IScopeShadowSink, Services.ScopeShadowRecorder>();
        services.AddSingleton<ACommerce.Modules.Scopes.UseCasePipeline>();

        // الوَكيلُ المَنطِقيُّ وَسِجلُّ الأَدَواتِ (‏ADR-052 المَرحَلَةُ 7):
        // سِجلٌّ واحِدٌ لِأَدَواتِ الاستوديو وَالتَركيبِ المَحصورَةِ بِالنِّطاق،
        // وَمُشَغِّلٌ واحِدٌ يُنادِي حالاتِ الاستِخدامِ تَحتَ ScopeContext.
        services.AddSingleton<ACommerce.Modules.Agents.AgentToolRegistry>(sp =>
        {
            var studioHandler = new Services.RegisteredStudioToolHandler(
                sp.GetRequiredService<ACommerce.Templates.Customer.Marketplace.Services.AgentToolExecutor>());
            var storeTools = ACommerce.Modules.Agents.ScopedStoreAgentTools.Registrations(
                sp.GetRequiredService<ACommerce.Templates.Customer.Marketplace.Services.StoreCompositionService>());
            return Services.StudioAgentToolCatalog.CreateRegistry(studioHandler, storeTools);
        });
        services.AddSingleton<ACommerce.Modules.Agents.ScopedAgentRuntime>();
        services.AddSingleton<ACommerce.Modules.Capabilities.ICapabilityHandler, Services.Features.Adapters.SmsCapabilityHandler>();
        services.AddSingleton<ACommerce.Modules.Capabilities.ICapabilityHandler, Services.Features.Adapters.EmailCapabilityHandler>();
        services.AddSingleton<ACommerce.Modules.Capabilities.ICapabilityHandler, Services.Features.Adapters.NotificationCapabilityHandler>();
        services.AddSingleton<ACommerce.Modules.Capabilities.ICapabilityHandler, Services.Features.Adapters.ShippingCapabilityHandler>();
        services.AddSingleton<ACommerce.Modules.Capabilities.ICapabilityHandler, Services.Features.Adapters.PaymentCapabilityHandler>();
        ACommerce.Platform.Shared.Metering.ProviderHttpExtensions.AddProviderHttp<ACommerce.Templates.Customer.Marketplace.Services.Features.FeatureDispatchService>(services);
        services.AddSingleton<ACommerce.Templates.Customer.Marketplace.Services.Features.FeatureDispatchService>();
        ACommerce.Platform.Shared.Metering.ProviderHttpExtensions.AddProviderHttp<ACommerce.Kit.Auth.Providers.Twilio.TwilioSmsChannel>(services);
        ACommerce.Platform.Shared.Metering.ProviderHttpExtensions.AddProviderHttp<ACommerce.Kit.Auth.Providers.Brevo.BrevoEmailChannel>(services);
        ACommerce.Platform.Shared.Metering.ProviderHttpExtensions.AddProviderHttp<ACommerce.Kit.Auth.Providers.Smtp.SmtpEmailChannel>(services);

        // خِزانَةُ أَسرارِ المُستَأجِر (‏ADR-032 الخُطوَتانِ 4 و7) — Singleton: المِفتاحُ
        // الرَئيسُ يُقرَأُ مَرَّةً مِن التَهيئَة (`Providers__Kek__v1`). وغِيابُه أَو
        // تَلَفُه **خِزانَةٌ غَيرُ مُتاحَةٍ لا إقلاعٌ يَسقُط** (الخُطوَة 11): بِطاقَةُ
        // المُزَوِّدِ الَّذي يَحتاجُها تُخفى، ورَبطُه يُرَدُّ بِـ`vault_unavailable`.
        services.AddSingleton(sp => ACommerce.Platform.Providers.ProviderVault.FromKek(
            sp.GetRequiredService<Microsoft.Extensions.Configuration.IConfiguration>()[ACommerce.Platform.Providers.ProviderVault.KekConfigKey]));

        // عَميلُ بَوّابَةِ المُستَأجِر (‏ADR-032 الخُطوَة 8) — يُسَجَّلُ دائِماً بِجِوارِ الخِزانَةِ الَّتي تَفُكُّ مِفتاحَه: لا يَحمِلُ سِرّاً،
        // ومِفتاحُ المُستَأجِرِ يُفَكُّ لِكُلِّ نِداءٍ ويُمَرَّرُ إلَيه. وبابُ البِطاقَةِ يُرسَمُ حَيثُ يُحَلُّ مِفتاحٌ مَختومٌ وتَفُكُّه الخِزانَة.
        ACommerce.Kit.Payments.MoyasarClientExtensions.AddMoyasarGateway(services);
        ACommerce.Kit.Payments.StoreGatewayExtensions.AddStoreGateways(services);

        // ─── الاستِحقاق ──────────────────────────────────────────────────
        // Scoped لا Singleton: بِلا كاش — الرَصيد حالَة تَتَغَيَّر بِكُلّ
        // عَمَلِيَّة، وكاشُها هو بِعَينِه ما يَجعَل الفَحص يَكذِب. والقِراءَة
        // تُفتَح بِجَلسَة سلاج المُستَأجِر كَغَيرِها.
        services.AddScoped<ACommerce.Kit.Subscriptions.IEntitlements,
                           ACommerce.Kit.Subscriptions.SubscriptionEntitlements>();

        // وتَنفيذٌ ثانٍ بِمَصدَرِ حَقيقَةٍ آخَر: وَثيقَةُ باقَةِ المُستَأجِر
        // (‏ADR-003). يُقرَآنِ بِـ`http.Entitlements(capability)` الَّذي
        // يَسأَل `Handles` — لا بِـ`GetRequiredService` الَّذي يُعيد آخِرَ
        // مُسَجَّلٍ صامِتاً.
        services.AddScoped<ACommerce.Kit.Subscriptions.IEntitlements,
                           ACommerce.Kit.Subscriptions.TenantPlanEntitlements>();

        // ─── مُصادَقَة عُدَّة المَظهَر عِندَ الإقلاع ──────────────────────
        // مَسّ صَريح لِلكاتالوجَين هُنا — لا انتِظاراً لِأَوَّل طَلَب.
        // الثيم الافتِراضيّ يُصادَق مُكتَمِلاً، والحُزَم الثَلاث تُقرَأ
        // وتُصادَق بِبَوّابَة المُستَأجِر (وهي بِالضَبط ما تَصيرُه عِندَ
        // التَطبيق). خَرقٌ في أَيٍّ مِنها يَرمي **قَبل أَن يَستَمِع
        // الخادِم**، فَلا يُكتَشَف بِنَقرَة «تَطبيق» في عَرضٍ أَمامَ
        // مُستَثمِر.
        _ = ACommerce.Kit.Theme.ThemeCatalog.Default;
        _ = ACommerce.Kit.Theme.ThemePresetCatalog.Preload();
        // ‏(‏2026-11-12، الموجَة ١٣ W13-6·١٣ — ADR-051 §١٩) المُستَدعي المَعدودُ المُفرَدُ بِكاتِبِ المُضيف، فَتَحُلُّ الحاوِيَةُ باني الخِدمَةِ الأَطوَلَ (ثَلاثَةُ وُسَطاءَ
        // كُلُّها مُسَجَّلَة) لا مَقعَدَ الاختِبار — يَحرُسُه `MeterCompositionTests` (G6d). والسَطرُ الَّذي تَحتَه بِحَرفِه (يَقرَؤُه `WebPushVapidKeysTests`).
        ACommerce.Platform.Shared.Metering.ProviderCallsExtensions.AddProviderCalls(services);
        services.AddSingleton<ACommerce.Templates.Customer.Marketplace.Services.WebPushService>();
        services.AddScoped<Gates.GatePipeline>();
        services.AddScoped<Commands.AcceptTermsHandler>();

        // بَوّابَة إدارَة المَتجَر — تَعريف واحِد يَقرَؤُه طَرَفا القِراءَة
        // (صَفَحات /admin/tenants/{slug}/*) وَالكِتابَة (نِقاط الـ POST).
        services.AddScoped<Services.TenantAdminGuard>();
        services.AddScoped<Services.PlatformAdminGuard>();

        // جامِعُ لَقطَةِ الامتِثال — يَقرَأُ قامُوسَ النُصوصِ وجَدوَلَ
        // نِهاياتِ التَطبيقِ الحَيّ، ولا يَحكُم. والحُكمُ في
        // `ComplianceInspector` وَحدَه، دالَّةً نَقِيَّة.
        services.AddScoped<Services.Compliance.ComplianceProbe>();

        // ─── طبقة الحاضنة (قراءة/تصدير فقط — وَكيلُ التَحليلِ مُعَطَّل) ─────
        services.AddSingleton<Services.Incubator.SaudiDataProvider>();
        services.AddSingleton<Services.Incubator.FeasibilityPromptBuilder>();
        services.AddScoped<Services.Incubator.StudioAuth>();
        services.AddSingleton<Services.Incubator.StudioGoogleConfig>();
        services.AddSingleton<Services.Incubator.StudioGoogleStateStore>();
        ACommerce.Platform.Shared.Metering.ProviderHttpExtensions.AddProviderHttp<Services.Incubator.StudioGoogleAuth>(services);
        services.AddScoped<Services.Incubator.StudioGoogleAuth>();
        services.AddSingleton<Services.Incubator.StudioDesignDraftStore>();
        services.AddScoped<Services.Incubator.TenantFromAnalysisFactory>();
        services.AddScoped<Services.Incubator.StudioTierService>();
        services.AddSingleton<Services.Incubator.FeasibilityExcelExporter>();

        // خَدَمات الـ Deals (تَدَفُّق العَمَلِيّات المُوَحَّد).
        services.AddScoped<Services.Deals.DealsService>();
        services.AddScoped<Services.Deals.Chains.DealChainConfigService>();
        services.AddScoped<Services.Deals.Chains.DealChainStartService>();
        services.AddScoped<Services.Manifests.StoreManifestRuntime>();
        services.AddScoped<Services.Deals.Chains.DealChainProcessService>();
        // إشعاراتُ الصَفقَةِ عَلى الأُنبوبِ القائِم (P1-5) — تَحقِنُ المَخزَنَ والجَرَسَ والدَفعَ.
        services.AddScoped<Services.Deals.DealNotices>();
        // تَنبيهُ انتِهاءِ باقَةِ المَتجَرِ بِالبَريد — خَدمَةٌ scoped تُشَغِّلُها
        // `PlanReminderWorker` الدَورِيَّةُ في التَطبيق.
        services.AddScoped<Services.PlanNotices.PlanReminderService>();
        // تَقييمُ الطَرَفِ الآخَرِ خَلفَ بَوّابَتِه (‏ADR-033 §٦‑ح) — عَلى خِدمَتَي الصَفَقاتِ والتَقييماتِ القائِمَتَين.
        services.AddScoped<Services.Deals.DealReviews>();
        // شَحنُ الصَفَقاتِ عَبرَ OTO (‏ADR-033 الخُطوَة 3) — عَلى خِدمَةِ الصَفَقاتِ القائِمَةِ وعَميلِ OTO
        // الَّذي يُسَجِّلُه المُضيف (`AddOtoShipping`)، فَلا أُنبوبَ ثانِيَ لِلانتِقال.
        services.AddScoped<Services.Deals.DealShipping>();
        ACommerce.Platform.Shared.Metering.ProviderHttpExtensions.AddProviderHttp<Services.Deals.FeatureShippingService>(services);
        services.AddScoped<Services.Deals.FeatureShippingService>();
        // حِسابُ الشَحنِ لِلبائِعِ داخِلَ المَتجَر (‏ADR-033 الخُطوَة 7، تَيّارُ S8، ‏2026-10-12) — عَلى خِدمَةِ المُزَوِّدينَ والخِزانَةِ
        // وعَميلِ OTO القائِمَة؛ والمَدخَلُ وَثيقَةُ الرَبطِ نَفسُها بِمُعَرِّفٍ مُرَكَّب، فَلا خِزانَةَ ثانِيَةَ ولا وَثيقَةَ ثانِيَة.
        services.AddScoped<Services.Shipping.VendorShippingService>();
        // التَحَقُّقُ مِن دَفعِ المُشتَري عِندَ بَوّابَةِ المَتجَر (‏ADR-032 الخُطوَة 9، تَيّارُ S9، ‏2026-10-12) — عَلى خِدمَةِ الصَفَقاتِ وخِدمَةِ
        // المُزَوِّدينَ والخِزانَةِ وعَميلِ البَوّابَةِ القائِمَة؛ مُستَهلِكُها نُقطَةُ `/{slug}/payments/verify` في `Billing/TenantGatewayEndpoints.cs`.
        services.AddScoped<Services.Deals.GatewayPayments>();
        // وإلغاءُ الطَلَبِ عِندَ انتِهاءِ مُهلَةِ فاتورَتِه رِسالَةٌ مُجَدوَلَةٌ في Wolverine المُرَكَّبِ أَصلاً (‏2026-10-29، قَرارُ المالِك د5 (٤)؛ ‏ADR-046) — مُعالِجُها
        // يُكتَشَفُ بِنَوعِه وطابورُها بِصُندوقٍ مُستَديم؛ والسَطرانِ في `GatewayInvoiceExpiry.Configure` يَقرَؤُهُما البُرهانُ الحَيُّ نَفسُهُما.
        Wolverine.HostBuilderExtensions.ConfigureWolverine(services, Services.Deals.GatewayInvoiceExpiry.Configure);
        // وإلغاءُ الفاتورَةِ عِندَ البَوّابَةِ بَعدَ إلغاءِ آخِرِ صَفقَةٍ قائِمَةٍ تَدفَعُ لَها (‏2026-10-12، مُراجَعَةُ تَيّارِ S9 الثانِيَة؛ ‏ADR-032 §٨‑ز) —
        // عَلى خِدمَةِ المُزَوِّدينَ والخِزانَةِ وعَميلِ البَوّابَةِ القائِمَة؛ مُستَهلِكُه `DealsService` بِحَقنِه، فَكُلُّ بابِ إلغاءٍ يَمُرُّ بِه.
        services.AddScoped<Services.Deals.GatewayInvoiceCloser>();

        // التَّقييمات (تَقييم مُتَبادَل بَعد اكتِمال صَفقَة).
        services.AddScoped<ACommerce.Kit.Reviews.ReviewsService>();

        // سِجِلّ التَّدقيق (مَن فَعَل ماذا، مَتى).
        services.AddScoped<Services.Audit.AuditWriter>();

        // ─── التَخارُج — الحَقيبَةُ الَّتي يَخرُجُ بِها العَميل ──────────
        // ‏Scoped كَجاراتِها: تَقرَأُ حالَةً تَتَغَيَّر، ولا كاشَ لَها.
        // ومُستَهلِكاها قائِمانِ: نُقطَةُ `‏/studio/apps/{slug}/export.zip`
        // وشاشَةُ `‏/studio/apps/{slug}/export` الَّتي تَعرِضُ الأَعدادَ
        // **مِن هذِه الخِدمَةِ نَفسِها** — وإلّا انجَرَفَ المَعروضُ عَن
        // المُسَلَّم.
        services.AddScoped<Services.Export.TenantExportService>();

        // ─── سَطحُ الـAPI — المَوجَةُ الأولى ─────────────────────────────
        // ثَلاثُ خِدماتٍ لِثَلاثَةِ مُستَهلِكينَ قائِمين: المُرَشِّح،
        // ونُقطَتا الاستوديو، وشاشَةُ المَفاتيح. ولا رابِعَة تُبنى
        // «لِأَنَّها قَد تَلزَم».
        services.AddScoped<Services.Api.ApiKeyService>();
        services.AddScoped<Api.ApiIdempotencyService>();
        // وِعاءُ العَرضِ مَرَّةً واحِدَة — Singleton لِأَنَّه يَعبُر
        // طَلَبَين (‏POST ثُمَّ تَحويلٌ ثُمَّ تَصيير)، والكاش تَحتَه
        // هُوَ نَفسُ `IMemoryCache` المُسَجَّل في المِنَصَّة.
        services.AddSingleton<Services.Api.ApiKeyRevealStore>();
        // ‏(‏2026-11-12، الموجَة ١٣ W13-6·١١ — ADR-051 §١٨) **كاتِبُ الصادِر** هُنا لا في العُدَد: يَملِكُ القاعِدَةَ وذاكِرَةَ المَتاجِر، والعُدَدُ تَعرِفُ
        // مُستَدعيها المَعدودَ وَحدَه (`ProviderCalls` يَسأَلُ الحاوِيَةَ عَنه). مُضيفٌ بِلا القالِبِ يَبقى بِلا كاتِب — ويُحَمِّرُه G6d عَلى المُضيفِ المُرَكَّب.
        services.AddSingleton<ACommerce.Platform.Shared.Metering.OutboundRecorder, Services.Metering.UsageLedgerWriter>();
        // ‏(‏2026-11-12، W13-6·١٣) وذاكِرَتُه مَعَه: الكاتِبُ يَقرَأُ `IMemoryCache` وكانَ يَأتيه مِن `AddPlatformMultiTenancy` وَحدَه — فَلَمّا صارَت خِدمَةُ الإشعارِ
        // (مُفرَدُ القالِبِ الَّذي يَبلُغُه `DealNotices` في مُعالِجاتِ Wolverine) تَطلُبُ المُستَدعيَ المَعدود، صارَ مُضيفٌ بِتَركيبِ القالِبِ وَحدَه بِلا ذاكِرَةٍ لا يَبني
        // مُعالِجَ المُهلَة (مَقيس: `LiveScheduledExpiryProofTests` «Unable to resolve service for type 'IMemoryCache' while attempting to activate
        // 'UsageLedgerWriter'» ومُحاوَلاتٌ 0). و`AddMemoryCache` يُضيفُ إن غابَ ولا يَستَبدِل — فَفي مُضيفِ الإنتاجِ هِيَ ذاكِرَةُ الحَلّالِ نَفسُها.
        services.AddMemoryCache();

        // ─── شَكلُ وَثيقَتَي الـAPI في Marten ────────────────────────────
        // <b>هُنا لا في `HostingExtensions`</b>: الاعتِمادُ يَمشي مِن
        // القالَب إلى النَواة لا العَكس، فَتَسجيلُ وَثيقَةٍ يَملِكُها
        // القالَبُ في مِلَفّ النَواة يَقلِبُ الاتِّجاه.
        services.ConfigureMarten(opts =>
        {
            // مِفتاحُ الـAPI <b>عامّ</b> — يُحمَّل قَبلَ أَن يُعرَف
            // المُستَأجِر، فَلا سَبيلَ إلى حَصرِه بِـ`tenant_id`.
            // نَفسُ استِثناء وَثيقَة `Tenant` ولِنَفس السَبَب.
            opts.Schema.For<Services.Api.ApiKeyDocument>()
                .SingleTenanted()
                .Identity(x => x.Id);

            // وسِجِلُّ مَرَّة-واحِدَة <b>مَحصورٌ بِالمُستَأجِر</b>
            // بِالسِياسَة العامَّة — والعَزلُ مَجّانيّ: مِفتاحُ
            // مُستَأجِرٍ لا يُصادِف مِفتاحَ آخَر.
            opts.Schema.For<Api.ApiIdempotencyRecord>().Identity(x => x.Id);

            // الوَثيقَةُ الوَحيدَةُ لِرَبطِ القُدُراتِ — مَحصورَةٌ بِالمُستَأجِرِ
            // كَجاراتِها، ومُعَرِّفُها ثابِتٌ واحِدٌ لِكُلِّ مَتجَر (‏ADR-052، المَرحَلَة 3).
            opts.Schema.For<ACommerce.Modules.Capabilities.CapabilityBindingDocument>()
                .Identity(x => x.Id);

            opts.Schema.For<ACommerce.Modules.Composition.CompositionLedger>()
                .Identity(x => x.Id);

            // قِراءَةٌ مُسَقَّطَةٌ لِنَشاطِ تَركيبِ المَتجَرِ (‏ADR-052 المَرحَلَة 8):
            // وَثيقَةٌ واحِدَةٌ لِكُلِّ مُستَأجِرٍ بِالسِياسَةِ العامَّة.
            opts.Schema.For<ACommerce.Modules.ReadModels.StoreActivityReadModel>()
                .Identity(x => x.Id);

            opts.Schema.For<Services.Deals.Chains.DealChainConfigDocument>()
                .Identity(x => x.Id);

            opts.Schema.For<Services.Deals.Chains.DealChainProcessDocument>()
                .Identity(x => x.Id);

            // والصَفقَةُ <b>بِتَزامُنٍ تَفاؤُلِيّ</b> (‏ADR-036، ‏2026-10-12): كِتابَتانِ قَرَأَتا النُسخَةَ نَفسَها لا تَمحو
            // أَخيرَتُهُما الأُولى — تُرَدُّ بِرَمزٍ. والتَسجيلُ دالَّةُ الخِدمَةِ الكاتِبَةِ نَفسِها، يُناديها البُرهانُ الحَيُّ أَيضاً.
            Services.Deals.DealsService.RegisterDocument(opts);

            // وحِسابُ الاستوديو — ومِنه مُشرِفُ المَنَصَّة — <b>بِتَزامُنٍ تَفاؤُلِيٍّ</b> كَحِسابِ المَتجَر (‏2026-10-29، تَدقيقُ الموجَة ١١ G-1 —
            // ADR-041 §٣): إصدارُ جَلسَتِه لا يُعيدُه حِفظٌ قَرَأَ قَبلَ الرَفع. ونَظيرُه `User` في `HostingExtensions`. وبِهذا يَخرُجُ مِن
            // قائِمَةِ غَيرِ المُسَجَّلِ (`MartenSchemaVerbTests.PinnedUnregistered`) فَيَدخُلُ عَرضَ المُخَطَّطِ وتَوكيدَه.
            opts.Schema.For<Services.Incubator.StudioUser>().Identity(x => x.Id).UseOptimisticConcurrency(true);

            // ‏(‏2026-12-23) طَلَباتُ الدَعمِ والشَكاوى ومَيزاتُ العُمَلاء — في نِطاقِ المَنَصَّةِ (`_platform`)
            // وَمَحصورةٌ بِالمُستَأجِرِ بِالسِياسَةِ العامَّة، فَلا استِعلامَ عابِراً بَينَها.
            opts.Schema.For<Services.Feedback.PlatformSupportRequest>().Identity(x => x.Id);
            opts.Schema.For<Services.Feedback.PlatformFeatureRequest>().Identity(x => x.Id);

            // ‏(‏2026-11-12، الموجَة ١٣ W13-6·٣ — ADR-051) **دَفتَرُ العَدِّ ومُستَمِعُه** هُنا لا في `HostingExtensions`: المُستَمِعُ يَعرِفُ وَثائِقَ القالِب
            // (الصَفقَة)، والاعتِمادُ يَمشي مِن القالِبِ إلى النَواة. جَداوِلُ `meter.*` ميزَةُ Weasel يَراها فِعلُ المُخَطَّطِ بِهذا النِداء، والمُستَمِعُ
            // واحِدٌ يَبلُغُ كُلَّ جَلسَة (`MeterListenerShapeTests` يَعُدُّه)؛ ونَقضُه سَطرُه وَحدَه (ADR-051 §٨).
            opts.Storage.Add(new Services.Metering.UsageLedgerFeature(opts.Advanced.Migrator));
            opts.Listeners.Add(new Services.Metering.UsageListener());
        });

        return services;
    }

    public static IEndpointRouteBuilder MapCustomerMarketplaceTemplate(this IEndpointRouteBuilder app)
    {
        // ─── Phone OTP ──────────────────────────────────────────────────
        // ‏`IOtpChannel?` **اختِياريَّةٌ في التَوقيع** لا مَفحوصَةٌ في الجِسم:
        // خارِجَ التَطوير بِلا `Auth__Sms__Provider` لا تُسَجَّلُ قَناةٌ
        // أَصلاً (‏`AuthChannelSelection`)، فَلَو بَقِيَت إلزامِيَّةً
        // لَارتَدَّ الطَلَبُ **‏500** — عُطلاً يَبدو خَلَلاً لا سِياسَة.
        // والفَشَلُ المُغلَقُ يُقال بِرِسالَةٍ مِن القامُوس.
        app.MapPost("/{slug}/auth/phone/login",
            async (string slug, HttpRequest req, IDocumentStore store,
                   ITenantContext tenant,
                   [FromServices] IOtpChannel? channel) =>
        {
            if (!tenant.IsResolved) return Results.NotFound();
            // ‏(‏2026-10-29، تَدقيقُ الموجَة ١١ A2) قَناةٌ لا يَعرِضُها المَتجَرُ تُرَدُّ قَبلَ كُلِّ شَيء (`LoginChannels`) — كانَ البابُ لا يَسأَلُ قَناةَ المَتجَر.
            if (!Services.LoginChannels.Offers(tenant.AuthChannel, AuthChannels.Phone, channel is not null))
                return Results.Redirect(Link(req, slug, $"login?err={Services.LoginChannels.NotOffered}"));
            var phone = req.Form["phone"].ToString().Trim();
            var asRole = req.Form["as"].ToString().Trim();
            // وتُبقي التَحويلاتُ الجَوّالَ مَعروضاً حينَ لَيسَ قَناةَ المَتجَر (`via=phone`) — رابِطُ القَناةِ الأُولى بايتاتُه كَما كانَت.
            var via = Services.LoginChannels.ViaSuffix(tenant.AuthChannel, AuthChannels.Phone);
            if (channel is null)
                return Results.Redirect(Link(req, slug,
                    $"login?err=phone_unavailable" +
                    (string.IsNullOrEmpty(asRole) ? "" : $"&as={Uri.EscapeDataString(asRole)}")));
            if (string.IsNullOrEmpty(phone))
                return Results.Redirect(Link(req, slug,
                    $"login?err=phone_required" +
                    (string.IsNullOrEmpty(asRole) ? "" : $"&as={Uri.EscapeDataString(asRole)}") + via));
            var asParam = (string.IsNullOrEmpty(asRole) ? "" : $"&as={Uri.EscapeDataString(asRole)}") + via;
            // ‏(‏2026-10-24، تَدقيقُ الإطلاق lens-security-9) رَدُّ الحِصَّةِ أَو عُطلُ القَناةِ رِسالَةٌ لا صَفحَةُ ‏500 — كَبابَي البَريدِ والاستوديو.
            string attemptId;
            try { attemptId = (await AuthHandlers.RequestPhoneOtpHandler(new RequestPhoneOtp(phone), tenant, channel, default)).AttemptId; }
            catch (Exception) { return Results.Redirect(Link(req, slug, $"login?err=send_failed{asParam}")); }
            // ‏(‏2026-10-24، تَدقيقُ الإطلاق lens-security-13) الرابِطُ يَحمِلُ مُعَرِّفَ المُحاوَلَةِ لا الرَقَم — والصَفحَةُ تَقرَأُ الرَقَمَ مِنه.
            return Results.Redirect(Link(req, slug, $"login?stage=verify&attempt={Uri.EscapeDataString(attemptId)}{asParam}"));
        }).RequireFormBody().DisableAntiforgery();

        app.MapPost("/{slug}/auth/phone/verify",
            async (string slug, HttpRequest req, HttpResponse res, IDocumentStore store, ITenantContext tenant,
                   [FromServices] IOtpChannel? channel) =>
        {
            if (!tenant.IsResolved) return Results.NotFound();
            // ‏(‏2026-10-29، A2) القَرارُ نَفسُه الَّذي يَسأَلُه بابُ الإرسال — فَرَمزٌ لا يَفتَحُ قَناةً لا يَعرِضُها المَتجَر.
            if (!Services.LoginChannels.Offers(tenant.AuthChannel, AuthChannels.Phone, channel is not null))
                return Results.Redirect(Link(req, slug, $"login?err={Services.LoginChannels.NotOffered}"));
            // اقبَل HTML form (واجِهَة المُستَخدِم) أَو JSON (الـ APIs والفُحوصات).
            string phone = "", code = "", asRoleEarly = "";
            if (req.HasFormContentType)
            {
                phone = req.Form["phone"].ToString().Trim();
                code  = req.Form["code"].ToString().Trim();
                asRoleEarly = req.Form["as"].ToString().Trim();
            }
            else
            {
                try
                {
                    var body = await req.ReadFromJsonAsync<Dictionary<string, string>>();
                    if (body is not null)
                    {
                        body.TryGetValue("Phone", out phone!); phone = (phone ?? "").Trim();
                        body.TryGetValue("Code",  out code!);  code  = (code  ?? "").Trim();
                        body.TryGetValue("As",    out asRoleEarly!); asRoleEarly = (asRoleEarly ?? "").Trim();
                    }
                } catch { /* بِنيَة غَير مُتَوَقَّعَة → نَترُك الحُقول فارِغَة، يَفشَل verify بِشَكل صَريح */ }
            }
            // ‏(‏2026-10-30، مُراجَعَةُ الموجَة ١١ لِلمَسار F1 — A2) القَناةُ الثانِيَةُ تُدخِلُ مَن رَبَطَها ولا تُسَجِّل (`LoginChannels.Registers`) —
            // كانَ هذا السَطرُ يُنادي المُعالِجَ الَّذي يُنشِئ، فَجَوّالٌ لا يَحمِلُه حِسابٌ في مَتجَرِ بَريدٍ صارَ حِساباً ثانِياً. والرَدُّ بَعدَ الرَمز.
            var (result, refusal) = await AuthHandlers.VerifyPhoneOtpAsync(new VerifyPhoneOtp(phone, code), tenant, store, Services.LoginChannels.Registers(tenant.AuthChannel, AuthChannels.Phone));
            if (refusal is not null) return Results.Redirect(Link(req, slug, $"login?err={refusal}"));
            if (result is null)
                return Results.Redirect(Link(req, slug,
                    $"login?{Services.LoginStageQuery.Retry(tenant.Slug, req.HasFormContentType ? req.Form["attempt"].ToString() : null, phone, AuthHandlers.AuthKind.PhoneOtp, "code_invalid")}"
                    + Services.LoginChannels.ViaSuffix(tenant.AuthChannel, AuthChannels.Phone)));
            var asRole = await HeldAdminClaimOrNoneAsync(store, slug, result.UserId, (asRoleEarly ?? "").ToLowerInvariant());   // ‏2026-11-11، SEC-C2b-R2-5
            // ‏(‏2026-11-11، مُراجَعَةُ إغلاقِ W13-4 الجَولَةُ الأُولى · SEC-C2z-R1-3) عَلى مُضيفِ الإدارَةِ دُخولٌ لا يَحمِلُ دَورَها لا يُكتَب (`AdminHostSignIn`).
            if (Services.Ux.AdminHostSignIn.Refusal(Services.Ux.StoreUrl.ViewOf(req.HttpContext), slug, asRole) is { } refusedHere) return Results.Redirect(refusedHere);
            // كَتابَة cookie باسم يَتَضَمَّن الدَور — يَسمَح بِجَلَسات مُتَوازِيَة
            // (راكِب في تَبويب، سائِق في آخَر) في نَفس المُتَصَفِّح.
            AuthSession.WriteCookie(res, slug, result,
                role: string.IsNullOrEmpty(asRole) ? null : asRole);
            await AssignClaimedRoleAsync(slug, result.UserId, asRole, store);
            // إن كانَ المُستَخدِم أُنشِئ تَوّاً، أَخطِر مُديري المَتجَر.
            var needsName = false;
            await using (var qs = store.QuerySession(slug))
            {
                var user = await qs.LoadAsync<User>(result.UserId);
                needsName = user is not null && Services.Queries.ActorName.NeedsName(user);
                if (user is not null && (DateTime.UtcNow - user.CreatedAt).TotalMinutes < 1)
                    await NotifyAdminsAsync(store, slug, "new_user",
                        "مُستَخدِم جَديد سَجَّل",
                        // ‏(‏2026-10-29، قَرارُ المالِك د52 (٣) «أ») الاسمُ وَحدَه — كُلُّ نُسخَةٍ مِن الهاتِفِ في صَناديقِ المُديرينَ خَطَرُ تَسريبٍ بِلا فائِدَة،
                        // والتَفاصيلُ في صَفحَةِ المُستَخدِمينَ لِمَن يَملِكُ صَلاحِيَّتَها.
                        $"{user.FullName}",
                        $"/admin/tenants/{slug}/users");
            }
            // ‏(2026-10-29، قَرارُ المالِك د40 «ج») الاسمُ يُطلَبُ عِندَ أَوَّلِ دُخول: ما دامَ «عُضو جَديد» تَسبِقُ خُطوَةُ الاسمِ مَسارَ ما بَعدَ الدُخول.
            return Results.Redirect(Services.Queries.MemberNameStep.Route(needsName, await PostLoginRouteAsync(req, slug, result.UserId, asRole, store), p => Link(req, slug, p)));
        }).DisableAntiforgery();

        // ─── Email OTP ──────────────────────────────────────────────────
        // نَفس بِنيَة مَساري الهاتِف حَرفيّاً (نَفس الـ redirects، نَفس
        // أَسماء الـ query، نَفس كَتابَة الـ cookie) — المُختَلِف الحَقل
        // والقَناة المَحقونَة فَقَط.
        app.MapPost("/{slug}/auth/email/login",
            async (string slug, HttpRequest req, IDocumentStore store,
                   ITenantContext tenant,
                   [FromServices] IEmailOtpChannel? channel) =>
        {
            if (!tenant.IsResolved) return Results.NotFound();
            // ‏(‏2026-10-29، تَدقيقُ الموجَة ١١ A2) قَناةٌ لا يَعرِضُها المَتجَرُ تُرَدُّ قَبلَ كُلِّ شَيء — كانَ بَريدٌ مَزروعٌ يُدخِلُ مَتجَرَ جَوّالٍ أَو نَفاذ (A3).
            if (!Services.LoginChannels.Offers(tenant.AuthChannel, AuthChannels.Email, channel is not null))
                return Results.Redirect(Link(req, slug, $"login?err={Services.LoginChannels.NotOffered}"));
            var email = EmailAddress.Normalize(req.Form["email"].ToString());
            var asRole = req.Form["as"].ToString().Trim();
            // وتُبقي التَحويلاتُ البَريدَ مَعروضاً حينَ لَيسَ قَناةَ المَتجَر (`via=email`) — ورابِطُ مَتجَرِ البَريدِ بايتاتُه كَما كانَت.
            var asParam = (string.IsNullOrEmpty(asRole) ? "" : $"&as={Uri.EscapeDataString(asRole)}")
                          + Services.LoginChannels.ViaSuffix(tenant.AuthChannel, AuthChannels.Email);
            // نَفسُ الفَشَلِ المُغلَقِ — راجِع مَسارَ الهاتِف أَعلاه.
            if (channel is null)
                return Results.Redirect(Link(req, slug, $"login?err=email_unavailable{asParam}"));
            if (string.IsNullOrEmpty(email))
                return Results.Redirect(Link(req, slug, $"login?err=email_required{asParam}"));
            if (!EmailAddress.IsValid(email))
                return Results.Redirect(Link(req, slug, $"login?err=email_invalid{asParam}"));
            string attemptId;
            try
            {
                attemptId = (await AuthHandlers.RequestEmailOtpHandler(new RequestEmailOtp(email), tenant, channel, default)).AttemptId;
            }
            catch (InvalidOperationException)
            {
                // فَشَل الإرسال أَو تَجاوُز حَدّ المُعَدَّل — لا نَدفَع
                // المُستَخدِم إلى شاشَة كود لَن يَصِلَه أَبَداً.
                return Results.Redirect(Link(req, slug, $"login?err=send_failed{asParam}"));
            }
            // ‏(‏2026-10-24، lens-security-13) المُحاوَلَةُ لا العُنوان — والعُنوانُ لا يُعادُ في رابِطِ خَطَإٍ أَيضاً (كانَ يَملَأُ الحَقل).
            return Results.Redirect(Link(req, slug, $"login?stage=verify&attempt={Uri.EscapeDataString(attemptId)}{asParam}"));
        }).RequireFormBody().DisableAntiforgery();

        app.MapPost("/{slug}/auth/email/verify",
            async (string slug, HttpRequest req, HttpResponse res, IDocumentStore store, ITenantContext tenant,
                   [FromServices] IEmailOtpChannel? channel) =>
        {
            if (!tenant.IsResolved) return Results.NotFound();
            // ‏(‏2026-10-29، A2) القَرارُ نَفسُه الَّذي يَسأَلُه بابُ الإرسال.
            if (!Services.LoginChannels.Offers(tenant.AuthChannel, AuthChannels.Email, channel is not null))
                return Results.Redirect(Link(req, slug, $"login?err={Services.LoginChannels.NotOffered}"));
            // اقبَل HTML form (واجِهَة المُستَخدِم) أَو JSON (الـ APIs والفُحوصات).
            string email = "", code = "", asRoleEarly = "";
            if (req.HasFormContentType)
            {
                email = req.Form["email"].ToString();
                code  = req.Form["code"].ToString().Trim();
                asRoleEarly = req.Form["as"].ToString().Trim();
            }
            else
            {
                try
                {
                    var body = await req.ReadFromJsonAsync<Dictionary<string, string>>();
                    if (body is not null)
                    {
                        body.TryGetValue("Email", out email!); email = email ?? "";
                        body.TryGetValue("Code",  out code!);  code  = (code  ?? "").Trim();
                        body.TryGetValue("As",    out asRoleEarly!); asRoleEarly = (asRoleEarly ?? "").Trim();
                    }
                } catch { /* بِنيَة غَير مُتَوَقَّعَة → نَترُك الحُقول فارِغَة، يَفشَل verify بِشَكل صَريح */ }
            }
            email = EmailAddress.Normalize(email);
            // ‏(‏2026-10-30، A2) القَرارُ نَفسُه: بَريدٌ لا يَحمِلُه حِسابٌ مُتَحَقَّقاً مِنه في مَتجَرِ جَوّالٍ يُرَدُّ بِـ`contact_not_linked` ولا يُنشِئُ حِساباً.
            var (result, refusal) = await AuthHandlers.VerifyEmailOtpAsync(new VerifyEmailOtp(email, code), tenant, store, Services.LoginChannels.Registers(tenant.AuthChannel, AuthChannels.Email));
            if (refusal is not null) return Results.Redirect(Link(req, slug, $"login?err={refusal}"));
            if (result is null)
                return Results.Redirect(Link(req, slug,
                    $"login?{Services.LoginStageQuery.Retry(tenant.Slug, req.HasFormContentType ? req.Form["attempt"].ToString() : null, email, AuthHandlers.AuthKind.EmailOtp, "code_invalid")}"
                    + Services.LoginChannels.ViaSuffix(tenant.AuthChannel, AuthChannels.Email)));
            var asRole = await HeldAdminClaimOrNoneAsync(store, slug, result.UserId, (asRoleEarly ?? "").ToLowerInvariant());   // ‏2026-11-11، SEC-C2b-R2-5
            // ‏(‏2026-11-11، مُراجَعَةُ إغلاقِ W13-4 الجَولَةُ الأُولى · SEC-C2z-R1-3) عَلى مُضيفِ الإدارَةِ دُخولٌ لا يَحمِلُ دَورَها لا يُكتَب (`AdminHostSignIn`).
            if (Services.Ux.AdminHostSignIn.Refusal(Services.Ux.StoreUrl.ViewOf(req.HttpContext), slug, asRole) is { } refusedHere) return Results.Redirect(refusedHere);
            AuthSession.WriteCookie(res, slug, result,
                role: string.IsNullOrEmpty(asRole) ? null : asRole);
            await AssignClaimedRoleAsync(slug, result.UserId, asRole, store);
            // إن كانَ المُستَخدِم أُنشِئ تَوّاً، أَخطِر مُديري المَتجَر.
            var needsName = false;
            await using (var qs = store.QuerySession(slug))
            {
                var user = await qs.LoadAsync<User>(result.UserId);
                needsName = user is not null && Services.Queries.ActorName.NeedsName(user);
                if (user is not null && (DateTime.UtcNow - user.CreatedAt).TotalMinutes < 1)
                    await NotifyAdminsAsync(store, slug, "new_user",
                        "مُستَخدِم جَديد سَجَّل",
                        // ‏(د52 (٣) «أ») الاسمُ وَحدَه — والبَريدُ في صَفحَةِ المُستَخدِمين.
                        $"{user.FullName}",
                        $"/admin/tenants/{slug}/users");
            }
            // ‏(2026-10-29، د40 «ج») خُطوَةُ الاسمِ أَوَّلاً ما دامَ الاسمُ افتِراضِيّاً — كَبابِ الهاتِف.
            return Results.Redirect(Services.Queries.MemberNameStep.Route(needsName, await PostLoginRouteAsync(req, slug, result.UserId, asRole, store), p => Link(req, slug, p)));
        }).DisableAntiforgery();

        // ─── Nafath ─────────────────────────────────────────────────────
        app.MapPost("/{slug}/auth/nafath/login",
            async (string slug, HttpRequest req, ITenantContext tenant,
                   [FromServices] INafathChannel? channel) =>
        {
            if (!tenant.IsResolved) return Results.NotFound();
            // ‏(‏2026-10-30، الموجَة ١٢ F1 A-SESS-1) قَناةُ المَتجَرِ وَحدَها تُسَجِّل (ADR-042 §٥) — كانَ بابا نَفاذٍ لا يَسأَلانِها فَمَتجَرُ جَوّالٍ أَو بَريدٍ يُنشِئُ حِسابَ هُوِيَّةٍ ثانِياً.
            if (!Services.LoginChannels.Offers(tenant.AuthChannel, AuthChannels.Nafath, channel is not null))
                return Results.Redirect(Link(req, slug, $"login?err={Services.LoginChannels.NotOffered}"));
            var nid = req.Form["nid"].ToString().Trim();
            // نَفسُ الفَشَلِ المُغلَقِ — راجِع مَسارَ الهاتِف أَعلاه.
            if (channel is null)
                return Results.Redirect(Link(req, slug, $"login?err=nafath_unavailable"));
            if (string.IsNullOrEmpty(nid) || nid.Length != 10)
                return Results.Redirect(Link(req, slug, $"login?err=nid_required"));
            // ‏(‏2026-10-24، تَدقيقُ الإطلاق lens-security-3) لِلبَدءِ حِصَّةٌ الآن — والرَدُّ (أَو عُطلُ القَناة) رِسالَةٌ لا صَفحَةُ ‏500، كَبابِ الاستوديو.
            NafathPending pending;
            try { pending = await AuthHandlers.RequestNafathHandler(new RequestNafath(nid), tenant, channel, default); }
            catch (Exception) { return Results.Redirect(Link(req, slug, "login?err=send_failed")); }
            // ‏(‏2026-10-24، lens-security-13) المُحاوَلَةُ تَكفي — الصَفحَةُ تَقرَأُ الهُوِيَّةَ مِنها، ولا هُوِيَّةَ في الرابِط.
            return Results.Redirect(Link(req, slug,
                $"login?stage=verify&attempt={Uri.EscapeDataString(pending.AttemptId)}&code={pending.DisplayCode}"));
        }).RequireFormBody().DisableAntiforgery();

        app.MapPost("/{slug}/auth/nafath/verify",
            async (string slug, HttpRequest req, HttpResponse res,
                   ITenantContext tenant, [FromServices] INafathChannel? channel,
                   IDocumentStore store) =>
        {
            if (!tenant.IsResolved) return Results.NotFound();
            // ‏(‏2026-10-30، A-SESS-1) القَرارُ نَفسُه الَّذي يَسأَلُه بابُ البَدء — فَتَأكيدٌ لا يُنشِئُ حِساباً في مَتجَرٍ لا يَعرِضُ نَفاذاً.
            if (!Services.LoginChannels.Offers(tenant.AuthChannel, AuthChannels.Nafath, channel is not null))
                return Results.Redirect(Link(req, slug, $"login?err={Services.LoginChannels.NotOffered}"));
            var nid = req.Form["nid"].ToString().Trim();
            var attempt = req.Form["attempt"].ToString();
            if (channel is null)
                return Results.Redirect(Link(req, slug, $"login?err=nafath_unavailable"));
            var result = await AuthHandlers.VerifyNafathHandler(
                new VerifyNafath(attempt, nid), tenant, channel, store, default);
            if (result is null)
                return Results.Redirect(Link(req, slug,
                    $"login?stage=verify&attempt={Uri.EscapeDataString(attempt)}&code=00&err=not_approved"));
            var asRole = await HeldAdminClaimOrNoneAsync(store, slug, result.UserId, req.Form["as"].ToString().Trim().ToLowerInvariant());   // ‏2026-11-11، SEC-C2b-R2-5
            // ‏(‏2026-11-11، مُراجَعَةُ إغلاقِ W13-4 الجَولَةُ الأُولى · SEC-C2z-R1-3) عَلى مُضيفِ الإدارَةِ دُخولٌ لا يَحمِلُ دَورَها لا يُكتَب (`AdminHostSignIn`).
            if (Services.Ux.AdminHostSignIn.Refusal(Services.Ux.StoreUrl.ViewOf(req.HttpContext), slug, asRole) is { } refusedHere) return Results.Redirect(refusedHere);
            AuthSession.WriteCookie(res, slug, result,
                role: string.IsNullOrEmpty(asRole) ? null : asRole);
            await AssignClaimedRoleAsync(slug, result.UserId, asRole, store);
            return Results.Redirect(await PostLoginRouteAsync(req, slug, result.UserId, asRole, store));
        }).RequireFormBody().DisableAntiforgery();

        // ─── Language toggle ─────────────────────────────────────────────
        app.MapPost("/lang/{lang}", (string lang, HttpRequest req, HttpResponse res) =>
        {
            var l = lang == "en" ? "en" : "ar";
            res.Cookies.Append(L.CookieName, l, new CookieOptions
            {
                Expires = DateTimeOffset.UtcNow.AddYears(1),
                IsEssential = true, Path = "/", SameSite = SameSiteMode.Lax
            });
            // الوِجهَة تَأتي مِن الفورم — فَتَمُرّ بِـ Services.LocalRedirect
            // لا بِشَرط مَحَلِّيّ. كانَت تُمَرَّر كَما هي: تَحويل مَفتوح.
            return Results.Redirect(
                Services.LocalRedirect.Resolve(req.Form["return"].ToString(), "/"));
        }).RequireFormBody().DisableAntiforgery();

        // ─── Logout ─────────────────────────────────────────────────────
        app.MapPost("/{slug}/auth/logout",
            async (string slug, HttpContext http, IDocumentStore store, Microsoft.Extensions.Logging.ILoggerFactory logs) =>
        {
            // ‏(‏2026-10-30، الموجَة ١٢ F1 البَند ٨) الخُروجُ مِن هذا الجِهازِ يَسحَبُ اشتِراكاتِ مُتَصَفِّحِه الَّتي يُرسِلُها سكربتُ `App.razor` — لِحِسابِ الجَلسَةِ
            // وَحدَه وبِشَرطِها؛ وبِلا جَلسَةٍ يَمسَحُ الكوكيّاتِ كَما كانَ ولا يَكتُب.
            // ‏(‏2026-11-05، الموجَة ١٢ G2 · ٢ — مُراجَعَةُ F1 عَلى `bcd83f7`؛ تَوصيفُه `c368e9d`) **وبِأَفضَلِ جُهد**: عَطَبُ قاعِدَةٍ أَو تَعارُضٌ أَو استِمارَةٌ مَكسورَةٌ
            // كانَ يُسقِطُ الخُروجَ ‏500 بِلا كوكيٍّ مَمحُوّ؛ صارَ سَطراً في السِجِلّ، ومَسحُ الكوكيّاتِ والتَحويلُ بَعدَه يَجريانِ دائِماً.
            var log = logs.CreateLogger("ACommerce.Logout");
            var token = AuthSession.ResolveToken(http.Request, slug);
            if (http.Request.HasFormContentType && AuthHandlers.ParseToken(token) is { } session && session.TenantSlug == slug)
                try
                {
                    await Services.SessionVersionGate.ForgetDeviceAsync(store, slug, session.UserId, (await http.Request.ReadFormAsync())["push_endpoint"].ToArray(),
                        admit: u => Services.SessionVersionGate.StillOpen(u, token));
                }
                catch (Exception ex) { Microsoft.Extensions.Logging.LoggerExtensions.LogWarning(log, ex, "الخُروج: تَعَذَّرَ سَحبُ اشتِراكاتِ هذا المُتَصَفِّحِ في {Slug} ({Kind}) — تُمسَحُ الكوكيّاتُ كَما هي", slug, ex.GetType().Name); }
            // اِجلِب أَدوار المَتجَر لِنَمسَح cookies كُلّ الأَدوار المُمكِنَة
            // (المُستَخدِم قَد يَكون مَفتوحاً بِأَكثَر مِن دَور). كانَ يَمسَح
            // cookie واحِد فَيَتَسَرَّب /r/{role}/.
            // ‏(‏2026-11-05، G2 · ٢) والأَدوارُ مِن كوكيّاتِ هذا المُتَصَفِّحِ نَفسِها (`AuthSession.RoleCookiesIn`) لا مِن وَثيقَةِ المَتجَر: تُمحى بِتَهجِئَتِها الَّتي يَحمِلُها
            // (والمُتَصَفِّحُ يُفَرِّقُ بَينَ الحالات)، ودَورٌ حُذِفَ مِن المَتجَرِ لا يُبقي كوكيَّه، والقاعِدَةُ الغائِبَةُ لا تُبقي الجَلسَة. والكوكيّاتُ كُلُّها بِـ`Path=/` فَيَحمِلُها الطَلَب.
            AuthSession.ClearAllCookiesForTenant(http.Response, slug, AuthSession.RoleCookiesIn(http.Request.Cookies.Keys, slug));
            // ‏(‏2026-11-07، مُراجَعَةُ C2b الجَولَةُ الثانِيَة · SEC-C2b-R2-2 — يُلحَقُ ولا يُعادُ حَرفٌ فَوقَه) والكَعكاتُ مَقصورَةٌ عَلى مُضيفِها، فَعَلى مُضيفٍ لِلمَتجَرِ
            // يَمُرُّ الخُروجُ بِمُضيفاتِه الأُخرى (`LogoutHops`) — كانَ عُضوٌ يَخرُجُ عَلى مُضيفِ المَتجَرِ يَبقى داخِلاً عَلى مُضيفِ دَورِه. وفي وَضعِ المَسارِ كَما كان.
            if (Services.Ux.LogoutHops.Begin(http, slug, token, DateTimeOffset.UtcNow) is { } hop) return Results.Redirect(hop);
            return Results.Redirect(Home(http.Request, slug));
        }).DisableAntiforgery();

        // ─── مَحَطَّةُ مُرورِ الخُروجِ عَلى مُضيفٍ آخَرَ لِلمَتجَر (‏2026-11-07، مُراجَعَةُ C2b الجَولَةُ الثانِيَة · SEC-C2b-R2-2؛ ADR-050 §١٤) ─────
        // `GET` بِتَذكِرَةٍ مُوَقَّعَةٍ لِلحِسابِ الَّذي خَرَج: يَمحو جَرَّةَ هذا المُضيفِ لِلمَتجَر (إلّا جَلسَةَ حِسابٍ آخَر) ويُحَوِّلُ إلى المَحَطَّةِ التالِيَةِ مِن أَدوارِ
        // المَتجَرِ لا مِن الطَلَب. ولا يَقرَأُ القاعِدَةَ ولا يَكتُبُها؛ وبِلا تَذكِرَةٍ صالِحَةٍ لا يَمحو شَيئاً.
        app.MapGet("/{slug}/auth/logout/continue", (string slug, HttpContext http) =>
        {
            var (clear, next) = Services.Ux.LogoutHops.Continue(http, slug, DateTimeOffset.UtcNow);
            if (clear) AuthSession.ClearAllCookiesForTenant(http.Response, slug, AuthSession.RoleCookiesIn(http.Request.Cookies.Keys, slug));
            return Results.Redirect(next ?? Home(http.Request, slug));
        });

        // ─── اخرج من كل الأجهزة (‏2026-10-28، قَرارُ المالِك د28) ──────────
        // يَرفَعُ إصدارَ جَلسَةِ الحِسابِ فَيَسقُطُ كُلُّ رَمزٍ صَدَرَ لَه — عَلى هذا الجِهازِ وغَيرِه — عِندَ `SessionVersionGate`. والخُروجُ أَعلاه
        // يَبقى لِلجِهازِ وَحدَه. وكوكيّاتُ الأَدوارِ عَلى هذا الجِهازِ تَسقُطُ عِندَ البَوّابَةِ في الطَلَبِ التالي بِلا قائِمَةِ أَدوار.
        app.MapPost("/{slug}/me/sessions/revoke",
            async (string slug, HttpContext http, HttpRequest req, IDocumentStore store, IMemoryCache cache) =>
        {
            var parsed = AuthHandlers.ParseToken(AuthSession.ResolveToken(req, slug));
            if (parsed is null || parsed.Value.TenantSlug != slug) return Results.Redirect(Link(req, slug, "login"));
            await Services.SessionVersionGate.RevokeTenantAsync(store, cache, slug, parsed.Value.UserId);
            AuthSession.ClearAllCookiesForTenant(http.Response, slug, Array.Empty<string>());
            return Results.Redirect(Home(req, slug));
        }).RequireFormBody().DisableAntiforgery();

        // ─── أَضِف بَريدَك / أَضِف جَوّالَك (‏2026-10-28، قَرارُ المالِك د27 «ج»؛ NIST 800-63B) ──────────
        // وَسيلَةُ دُخولٍ ثانِيَةٌ تُضافُ مِن جَلسَةٍ مُثبَتَةٍ وبَعدَ رَمزٍ يَصِلُها — ولا دَمجَ تِلقائِيّ: وَسيلَةٌ في حِسابٍ آخَرَ تُرفَضُ بِرَمزٍ يَشرَحُ الحَلّ.
        // والرابِطُ يَحمِلُ مُعَرِّفَ المُحاوَلَةِ لا الوَسيلَة (نَسَقُ أَبوابِ الدُخول)؛ والقَرارُ والأَثَرُ في `AccountContacts` و`ContactLink`.
        app.MapPost("/{slug}/me/contact/start",
            async (string slug, HttpRequest req, IDocumentStore store, ITenantContext tenant,
                   [FromServices] IOtpChannel? phoneChannel, [FromServices] IEmailOtpChannel? emailChannel) =>
        {
            var parsed = AuthHandlers.ParseToken(AuthSession.ResolveToken(req, slug));
            if (parsed is null || parsed.Value.TenantSlug != slug) return Results.Redirect(Link(req, slug, "login"));
            // ‏(‏2026-10-29، A2) لا يُربَطُ نَوعٌ لا تَعرِضُه صَفحَةُ الدُخول — نَصُّ «فَتَدخُلُ بَعدَها بِه» صادِقٌ بِالبِناء.
            var outcome = await Services.AccountContacts.StartAsync(store, slug, parsed.Value.UserId,
                req.Form["kind"].ToString(), req.Form["value"].ToString(), phoneChannel, emailChannel,
                Services.LoginChannels.Offered(tenant.AuthChannel, phoneChannel is not null, emailChannel is not null), req.HttpContext.RequestAborted);
            return Results.Redirect(Link(req, slug, outcome.AttemptId is { } id
                ? $"me?contact=verify&attempt={Uri.EscapeDataString(id)}" : $"me?err={outcome.Refusal}"));
        }).RequireFormBody().DisableAntiforgery();

        app.MapPost("/{slug}/me/contact/verify", async (string slug, HttpRequest req, IDocumentStore store,
                   [FromServices] IOtpChannel? phoneChannel, [FromServices] IEmailOtpChannel? emailChannel) =>
        {
            var parsed = AuthHandlers.ParseToken(AuthSession.ResolveToken(req, slug));
            if (parsed is null || parsed.Value.TenantSlug != slug) return Results.Redirect(Link(req, slug, "login"));
            var attempt = req.Form["attempt"].ToString();
            // ‏(‏2026-10-29، A3) والقَناتانِ لِإشعارِ الوَسيلَةِ الأُخرى المُتَحَقَّقِ مِنها — والإشعارُ والتَدقيقُ في `AccountContacts.NoticeLinkedAsync`.
            // ‏(‏2026-10-30، مُراجَعَةُ الموجَة ١١ لِلمَسار F1) والرَبطُ يَسأَلُ الجَلسَةَ عَلى القِراءَةِ الجَديدَة — كانَ تَأكيدٌ عَبَرَ البَوّابَةَ قَبلَ الرَفعِ يَربِطُ بَعدَه.
            var refusal = await Services.AccountContacts.VerifyAsync(store, slug, parsed.Value.UserId, attempt,
                req.Form["code"].ToString(), DateTime.UtcNow, phoneChannel, emailChannel, req.HttpContext.RequestAborted, admit: u => Services.SessionVersionGate.StillOpen(u, AuthSession.ResolveToken(req, slug)));
            return Results.Redirect(Link(req, slug, Services.AccountContacts.AfterVerify(slug, parsed.Value.UserId, attempt, refusal)));
        }).RequireFormBody().DisableAntiforgery();

        // ─── احذِف الوَسيلَةَ المُضافَة (‏2026-10-29، تَدقيقُ الموجَة ١١ A3) ──────────
        // وَسيلَةٌ زُرِعَت بِجَلسَةٍ مُستَعارَةٍ كانَت تَبقى تُدخِلُ بَعدَ «اخرج من كل الأجهزة» ولا تُرى. يَحذِفُها صاحِبُ الحِسابِ بِرَمزٍ إلى الوَسيلَةِ
        // الباقِيَة، والمُضافُ وَحدَه يُحذَف (`ContactLink.ValidateUnlink`) — والقَرارُ والأَثَرُ في `AccountContacts`.
        app.MapPost("/{slug}/me/contact/remove/start",
            async (string slug, HttpRequest req, IDocumentStore store,
                   [FromServices] IOtpChannel? phoneChannel, [FromServices] IEmailOtpChannel? emailChannel) =>
        {
            var parsed = AuthHandlers.ParseToken(AuthSession.ResolveToken(req, slug));
            if (parsed is null || parsed.Value.TenantSlug != slug) return Results.Redirect(Link(req, slug, "login"));
            var outcome = await Services.AccountContacts.StartRemoveAsync(store, slug, parsed.Value.UserId,
                req.Form["kind"].ToString(), phoneChannel, emailChannel, req.HttpContext.RequestAborted);
            return Results.Redirect(Link(req, slug, outcome.AttemptId is { } id
                ? $"me?contact=remove&attempt={Uri.EscapeDataString(id)}" : $"me?err={outcome.Refusal}"));
        }).RequireFormBody().DisableAntiforgery();

        app.MapPost("/{slug}/me/contact/remove/verify", async (string slug, HttpRequest req, IDocumentStore store) =>
        {
            var parsed = AuthHandlers.ParseToken(AuthSession.ResolveToken(req, slug));
            if (parsed is null || parsed.Value.TenantSlug != slug) return Results.Redirect(Link(req, slug, "login"));
            var attempt = req.Form["attempt"].ToString();
            var refusal = await Services.AccountContacts.VerifyRemoveAsync(store, slug, parsed.Value.UserId, attempt,
                req.Form["code"].ToString(), DateTime.UtcNow, req.HttpContext.RequestAborted, admit: u => Services.SessionVersionGate.StillOpen(u, AuthSession.ResolveToken(req, slug)));
            return Results.Redirect(Link(req, slug, Services.AccountContacts.AfterRemove(slug, parsed.Value.UserId, attempt, refusal)));
        }).RequireFormBody().DisableAntiforgery();

        // ─── عَدّادات الـ unread لِـ realtime-nav.js ───────────────────────
        // الـ JS عَلى المُتَصَفِّح يُنادي هذا عِندَ كُلّ <c>unread_changed</c>
        // مِن SignalR ويُحَدِّث الـ DOM badges بِلا full reload.
        app.MapGet("/{slug}/api/me/unread",
            async (string slug, HttpRequest req, IDocumentStore store) =>
        {
            var parsed = AuthHandlers.ParseToken(AuthSession.ResolveToken(req, slug));
            if (parsed is null || parsed.Value.TenantSlug != slug)
                return Results.Json(new { messages = 0, notifications = 0 });
            var uid = parsed.Value.UserId;

            await using var s = store.QuerySession(slug);
            var convs = await s.Query<ACommerce.Kit.Chat.Conversation>()
                .Where(c => c.OwnerId == uid || c.PartnerId == uid)
                .ToListAsync();
            var msgs = convs.Count(c =>
                (c.OwnerId   == uid && c.OwnerUnread   > 0) ||
                (c.PartnerId == uid && c.PartnerUnread > 0));
            var notifs = await s.Query<ACommerce.Kit.Notifications.Notification>()
                .CountAsync(n => n.UserId == uid && !n.IsRead);
            return Results.Json(new { messages = msgs, notifications = notifs });
        });

        // ─── Favorite toggle ────────────────────────────────────────────
        app.MapPost("/{slug}/listings/{id:guid}/favorite",
            async (string slug, Guid id, HttpRequest req, IDocumentStore store) =>
        {
            var token = AuthSession.ResolveToken(req, slug);
            var parsed = AuthHandlers.ParseToken(token);
            if (parsed is null) return Results.Redirect(Link(req, slug, $"login"));
            var (userId, _, _) = parsed.Value;

            await using var s = store.LightweightSession(slug);
            var favId = Favorite.MakeId(userId, id);
            var existing = await s.LoadAsync<Favorite>(favId);
            if (existing is null)
            {
                s.Store(new Favorite { Id = favId, UserId = userId, ListingId = id });
            }
            else
            {
                s.Delete(existing);
            }
            await s.SaveChangesAsync();
            return Results.Redirect(Services.LocalRedirect.Resolve(
                req.Form["return"].ToString(), Home(req, slug, $"listings/{id}")));
        }).DisableAntiforgery().RequireFormBody()
          .RequireStoreWritable();

        // ─── عَدّادُ المُشاهَدَة — أَثَرٌ جانِبيّ خارِجَ مَسار العَرض ────
        // كانَ `TenantListingDetail.razor` يُلحِق `ListingViewed` ويُودِع
        // في طَلَب `GET`، فَكانَت **فَتحَتانِ مُتَتالِيَتانِ تُعطِيانِ
        // صَفحَتَينِ مُختَلِفَتَين**. ومِن هُنا جاءَت قاعِدَةُ «لا تُفتَح
        // صَفَحاتُ تَفصيل إعلانات ashare».
        //
        // **ولا حارِسَ هُنا عَمداً، والصَراحَةُ أَولى مِن الإيهام**:
        // مُشاهَدَةُ الزائِر المَجهول هي أَغلَبُ المُشاهَدات، فَحَصرُ
        // العَدّاد في المُوَثَّقين يُبَدِّل مَعناه. و`ResolveToken` أَدناه
        // تُقرَأ **لِنِسبَة المُشاهَدَة لا لِمَنعِها** — وهي رَمزٌ
        // يَعُدُّه `WriteEndpointGuardTests` حارِساً، وذاكَ حَدٌّ مُعلَنٌ
        // في تَوثيقِه («لا يُثبِت أَنّ الحارِس يَرُدّ»). والحارِسُ
        // الحَقيقيّ هُنا على **المَفعول بِه**: إعلانٌ غَير مَوجود أَو
        // مَحذوف يُرَدّ ‏404 قَبلَ أَيّ كِتابَة.
        //
        // ‏(‏2026-10-24، تَدقيقُ الإطلاق lens-security-5) **والحَدُّ هُنا الآن، لا الحارِس**: كانَ كُلُّ طَلَبٍ يُلحِقُ حَدَثاً بِلا حَدّ، وكانَ
        // `ResolveToken` في الجِسمِ يَجعَلُ الفاحِصَ يَعُدُّها مَحروسَة. صارَت النِسبَةُ في `ListingViews.ViewerOf`، والنُقطَةُ مُثَبَّتَةً عامَّةً
        // بِسَبَبِها في `WriteEndpointGuardTests.PinnedPublic`، ومُشاهَدَةٌ واحِدَةٌ لِكُلِّ زائِرٍ في الإعلانِ في السّاعَةِ تُعَدُّ قَبلَ أَيِّ قِراءَة.
        // ‏(‏2026-10-28، قَرارُ المالِك د58) «في السّاعَةِ» صارَ «في اليَوم»، ولِلعَدّادِ سَقفُ مَفاتيح؛ و`logs` لِسَطرِ التَحذيرِ حينَ يَمتَلِئ (`ListingViews.Counts`).
        app.MapPost("/{slug}/listings/{id:guid}/view",
            async (string slug, Guid id, HttpRequest req, IDocumentStore store, Microsoft.Extensions.Logging.ILoggerFactory logs) =>
        {
            var viewerId = Services.ListingViews.ViewerOf(req, slug);
            if (!Services.ListingViews.Counts(slug, id, viewerId, Services.ListingViews.ClientIp(req), logs))
                return Results.NoContent();

            await using var s = store.LightweightSession(slug);
            var listing = await s.Events.AggregateStreamAsync<Listing>(id);
            // ‏(‏2026-10-29، I-SEC-3) مُعَرِّفٌ لا مَجرى لَه يُعيدُ مِفتاحَ مُشاهَدَتِه — وإلّا مَلَأَت المُعَرِّفاتُ العَشوائِيَّةُ سَقفَ المَفاتيح.
            if (listing is null || listing.IsDeleted) return Services.ListingViews.NotFound(req, slug, id, viewerId, existed: listing is not null);

            s.Events.Append(id, new ListingViewed(id, viewerId, DateTime.UtcNow));
            await s.SaveChangesAsync();
            return Results.NoContent();
        }).DisableAntiforgery();

        // ─── Start chat from listing ────────────────────────────────────
        app.MapPost("/{slug}/listings/{id:guid}/chat",
            async (string slug, Guid id, HttpRequest req, IDocumentStore store, Services.Queries.AccountQueries actorNames) =>
        {
            var token = AuthSession.ResolveToken(req, slug);
            var parsed = AuthHandlers.ParseToken(token);
            if (parsed is null) return Results.Redirect(Link(req, slug, $"login?returnUrl=/{slug}/listings/{id}"));
            var (userId, tenantSlug, _) = parsed.Value;
            if (tenantSlug != slug) return Results.Redirect(Link(req, slug, $"login"));
            var userName = await actorNames.ActorNameAsync(slug, userId) ?? "أنا";

            await using var s = store.LightweightSession(slug);
            var listing = await s.Events.AggregateStreamAsync<Listing>(id);
            if (listing is null) return Results.Redirect(Home(req, slug));

            // ‏(‏2026-10-30، الموجَة ١٢ F2 · ٥؛ تَوصيفُه 9dc8354) الطَرَفُ مالِكُ الإعلانِ بِالمِفتاحِ الَّذي يَقرَؤُه كُلُّ بابٍ يَسأَلُ المِلكِيَّة (`CheckoutCart.OwnerOf`) — كانَ
            // `Guid.NewGuid()` «صاحِب الإعلان» بِلا وَثيقَة فَلا تَصِلُ المُحادَثَةُ أَحَداً. وإعلانٌ بِلا مالِكٍ أَو مالِكُه غائِبٌ (`AccountErasure.PartnerGone`) يُرَدُّ إلى صَفحَتِه
            // بِـ`partner_missing` قَبلَ أَيِّ كِتابَة؛ ومالِكُه يَعودُ إلَيها بِلا مُحادَثَةٍ مَعَ نَفسِه.
            var origin = Link(req, slug, $"listings/{id}");
            var ownerId = Services.Deals.CheckoutCart.OwnerOf(listing);
            if (ownerId == userId) return Results.Redirect(origin);
            var owner = ownerId is { } oid ? await s.LoadAsync<User>(oid) : null;
            if (Services.Identity.AccountErasure.PartnerGone(owner)) return Results.Redirect(Services.ChatStartReturn.Failure(origin, Services.ChatStartReturn.PartnerMissing));

            var existing = await s.Query<Conversation>()
                .Where(c => c.ListingId == id && ((c.OwnerId == userId && c.PartnerId == owner.Id) || (c.OwnerId == owner.Id && c.PartnerId == userId)))
                .FirstOrDefaultAsync();
            Guid convId;
            if (existing is not null) convId = existing.Id;
            else
            {
                var conv = new Conversation
                {
                    Id = Guid.NewGuid(),
                    OwnerId = userId, OwnerName = userName,
                    PartnerId = owner.Id, PartnerName = Services.Queries.ActorName.Of(owner) ?? "",
                    Subject = listing.Title, ListingId = id, LastAt = DateTime.UtcNow
                };
                s.Store(conv);
                await s.SaveChangesAsync();
                convId = conv.Id;
            }
            return Results.Redirect(Link(req, slug, $"chats/{convId}"));
        }).DisableAntiforgery()
          .RequireStoreWritable();

        // ─── Pick role (after first login or via switch) ────────────────
        app.MapPost("/{slug}/me/role/save",
            async (string slug, HttpRequest req, IDocumentStore store) =>
        {
            var token = AuthSession.ResolveToken(req, slug);
            var parsed = AuthHandlers.ParseToken(token);
            if (parsed is null) return Results.Redirect(Link(req, slug, $"login"));
            var (userId, _, _) = parsed.Value;

            var role = req.Form["role"].ToString().Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(role))
                return Results.Redirect(Link(req, slug, $"me/role"));

            // مَوضِع الالتِقاط (التَسجيل): الدَور المُؤَلَّف المُعتَمَد
            // قابِل لِلاختِيار كَدَور الكاتالوج تَماماً.
            var tenant = await LoadTenantWithRolesAsync(store, slug);
            if (tenant is null) return Results.Redirect("/admin");
            var picked = tenant.Roles.FirstOrDefault(r => r.Slug == role);
            if (picked is null) return Results.Redirect(Link(req, slug, $"me/role?err=invalid_role"));
            // أَدوار إداريَّة لا يُمكِن مَنحُها ذاتيّاً — يُجَهَّز التَّعيين
            // مِن قِبَل إداريّ آخَر أَو DB seed. **والقَرارُ هُنا هُوَ
            // المَرجِع**: كانَ مَكتوباً في هذا الجِسمِ وَحدَه، فَانحَرَفَت
            // عَنه أُختُه `POST /{slug}/me/save` وبَقِيَت مَفتوحَة. صارَ
            // السَطرُ يُنادي السِياسَةَ نَفسَها الَّتي تُنادِيها الشاشَة
            // وسائِرُ نِقاطِ الكِتابَة (‏ADR-028) — بِلا تَغييرِ سُلوكٍ
            // هُنا بِحَرف.
            if (Gates.SelfGrantPolicy.IsAdminRole(picked))
                return Results.Redirect(Link(req, slug, $"me/role?err={Gates.SelfGrantPolicy.RefusalCode}"));

            // ‏(‏2026-10-29، G-1) تَغييرُ هذا البابِ وَحدَه عَلى قِراءَةٍ جَديدَة، ويُعادُ مَرَّةً إن سَبَقَه كاتِب (`AccountWrites.UpdateAsync`).
            // ‏(‏2026-10-30، مُراجَعَةُ الموجَة ١١ لِلمَسار F1) والجَلسَةُ عَلى القِراءَةِ الجَديدَةِ (`StillOpen`) — نَسَقُ أَبوابِ «حِسابي» كُلِّها.
            var user = await AccountWrites.UpdateAsync<User>(store, slug, userId, u =>
            {
                u.ActiveRole = role;
                u.UpdatedAt = DateTime.UtcNow;
                return true;
            }, admit: u => Services.SessionVersionGate.StillOpen(u, token));
            if (user is null) return Results.Redirect(Link(req, slug, $"me"));

            // إن كانَ لِلدَور حُقول بَيانات مَطلوبَة غَير مَملوءَة، حَوِّل
            // إلى onboarding. لَو البَيانات مَوجودَة (مَثَلاً المُستَخدِم
            // عَبَّأَها سابِقاً ثُمّ بَدَّلَ الدَور)، اِذهَب مُباشَرَة إلى
            // HomeRoute بِلا إعادَة طَلَب.
            var roleValues = user.RoleAttributesJson.TryGetValue(picked.Slug, out var rv)
                ? rv : new Dictionary<string, string>();
            var needsOnboarding = picked.Fields
                .Where(f => f.IsRequired)
                .Any(f => !roleValues.TryGetValue(f.Code, out var v) || string.IsNullOrEmpty(v));
            if (needsOnboarding)
                return Results.Redirect(Link(req, slug, $"me/role/onboarding"));
            return Results.Redirect(RoleHome(req, slug, picked.Slug, picked.HomeRoute));
        }).DisableAntiforgery().RequireFormBody()
          .RequireStoreWritable();

        app.MapPost("/{slug}/me/role/onboarding/save",
            async (string slug, HttpRequest req, IDocumentStore store) =>
        {
            var token = AuthSession.ResolveToken(req, slug);
            var parsed = AuthHandlers.ParseToken(token);
            if (parsed is null) return Results.Redirect(Link(req, slug, $"login"));
            var (userId, _, _) = parsed.Value;

            // مَوضِع الالتِقاط (onboarding): مَسار الدَور المُؤَلَّف بَعد
            // الحِفظ يُقرَأ مِن تَعريفِه.
            var tenant = await LoadTenantWithRolesAsync(store, slug);
            if (tenant is null) return Results.Redirect(Home(req, slug));

            // ‏(‏2026-10-29، G-1) حُقولُ الاستِمارَةِ وَحدَها عَلى قِراءَةٍ جَديدَة، ويُعادُ تَطبيقُها مَرَّةً إن سَبَقَه كاتِب.
            var user = await AccountWrites.UpdateAsync<User>(store, slug, userId, u =>
            {
                foreach (var (key, vals) in req.Form)
                {
                    if (!key.StartsWith("role_", StringComparison.Ordinal)) continue;
                    var rest = key["role_".Length..];
                    var attrIdx = rest.IndexOf("_attr_", StringComparison.Ordinal);
                    if (attrIdx <= 0) continue;
                    var roleSlug = rest[..attrIdx];
                    var attrCode = rest[(attrIdx + "_attr_".Length)..];
                    if (!u.RoleAttributesJson.TryGetValue(roleSlug, out var dict))
                    {
                        dict = new Dictionary<string, string>();
                        u.RoleAttributesJson[roleSlug] = dict;
                    }
                    dict[attrCode] = vals.ToString();
                }
                u.UpdatedAt = DateTime.UtcNow;
                return true;
            }, admit: u => Services.SessionVersionGate.StillOpen(u, token));
            if (user is null) return Results.Redirect(Link(req, slug, $"me"));

            var active = tenant.Roles.FirstOrDefault(r => r.Slug == user.ActiveRole);
            // ‏(‏2026-11-07، مُراجَعَةُ C2b الجَولَةُ الأُولى · SEC-C2b-1) كانَ الفَرعُ الفارِغُ يَبني بِـ`active.Slug` حَيثُ `active` قَد يَكونُ null (عُضوٌ بِلا دَورٍ
            // فَعّال، أَو دَورُه المُخَزَّنُ لَيسَ مِن أَدوارِ المَتجَر) ← 500 بَعدَ الكِتابَة. والجَوابُ الآنَ جَوابُ الأَساسِ 50d6293 بِحَرفِه: جَذرُ المَتجَر.
            // والمُتَرجِمُ يَحرُسُه: CS8602 خَطَأٌ في هذا المِلَفّ (`.editorconfig` القالِب).
            if (active is null) return Results.Redirect(Home(req, slug));
            // ‏(‏2026-11-07، مُراجَعَةُ C2b الجَولَةُ الأُولى · SEC-C2b-2) وبَيتُ الدَورِ عَلى المُضيفِ الَّذي يَحمِلُ الجَلسَة (`Home` ← `StoreUrl.For`) لا مُضيفِ الدَور:
            // كانَ `RoleHome` — عُضوٌ دَخَلَ بِـ`as=vendor` عَلى مُضيفِ المَتجَرِ يُحَوَّلُ إلى `{slug}-vendor.R/me/listings` فَيُرسَمُ بِلا جَلسَة (لا `Domain=`).
            // والإعدادُ لَيسَ تَبديلاً لِلدَور — المُنتَقي (`/me/role/save`) هُوَ العابِرُ المُعلَن. وفي وَضعِ المَسارِ `/{slug}{home}` بِحَرفِه.
            return Results.Redirect(Home(req, slug, active.HomeRoute ?? ""));
        }).DisableAntiforgery()
          .RequireStoreWritable();

        // ─── Profile save ───────────────────────────────────────────────
        app.MapPost("/{slug}/me/save",
            async (string slug, HttpRequest req, IDocumentStore store,
                   ACommerce.Kit.Files.IFileStorage files) =>
        {
            var token = AuthSession.ResolveToken(req, slug);
            var parsed = AuthHandlers.ParseToken(token);
            if (parsed is null) return Results.Redirect(Link(req, slug, $"login"));
            var (userId, _, _) = parsed.Value;

            // ─── التَخويلُ يَسبِقُ تَحَقُّقَ الحُقولِ وكُلَّ أَثَر ─────────
            // **كانَ هذا الجِسمُ يَكتُب `user.ActiveRole` مِن الاستِمارَةِ
            // بِلا حارِسٍ إطلاقاً**، وأُختُه `POST /{slug}/me/role/save`
            // تَمنَعُ التَرَقِّيَ صَراحَةً — فَالتَناقُضُ بَينَ الأُختَينِ
            // كانَ هُوَ الثَغرَة. وأُثبِتَ أَثَرُها فِعلاً: عُضوٌ عادِيٌّ
            // رَفَعَ نَفسَه إلى `tenant_admin` بِطَلَبٍ واحِد، ثُمَّ قَرَأَ
            // صَفحَةَ الأَعضاءِ وفيها رَقمُ هاتِف، وكَتَبَ في هُوِيَّةِ
            // المَتجَرِ بِنَجاح. (‏ADR-028)
            //
            // **ومَوضِعُه هُنا لا أَسفَل** (القاعِدَة ٦): تَحتَه رَفعُ صورَةٍ
            // إلى المَخزَنِ الدائِم — أَثَرٌ يَقَعُ خارِجَ القاعِدَة. فَحارِسٌ
            // بَعدَه يَترُكُ المُتَرَقِّيَ يَكتُبُ مِلَفّاً قَبلَ أَن يُرَدّ.
            var activeRole = req.Form["activeRole"].ToString().Trim();
            if (await RefusesSelfGrantAsync(store, slug, activeRole))
                return Results.Redirect(Link(req, slug, $"me/edit?err={Gates.SelfGrantPolicy.RefusalCode}"));

            var fullName = req.Form["fullName"].ToString().Trim();
            if (fullName.Length == 0) return Results.Redirect(Link(req, slug, $"me/edit"));

            // رَفع صورَة المَلَفّ الشَخصيّ إن أُرسِلَت (≤ ٢ MB، صُوَر فَقَط).
            string? newAvatarUrl = null;
            var avatar = req.Form.Files["avatar"];
            if (avatar is { Length: > 0 })
            {
                var ct = avatar.ContentType.ToLowerInvariant();
                if (ct is "image/png" or "image/jpeg" or "image/webp" && avatar.Length <= 2 * 1024 * 1024)
                {
                    // فَشَلُ الصورَةِ لا يُسقِط حِفظَ الاسم — **نَفسُ ما
                    // يَفعَلُه جِسمُ إنشاءِ الإعلانِ مُنذُ كُتِب**، وكانَ
                    // هذا المَوضِعُ وَحدَه بِلا الْتِقاطٍ فَيَرُدُّ ‏500
                    // على تَعديلِ اسمٍ لا عَلاقَةَ لَه بِالصورَة. صارَ
                    // لَه مَعنىً حَقيقيٌّ مُنذُ ADR-017: خارِجَ التَطويرِ
                    // بِلا مَخزَنٍ دائِمٍ تَرمي `UnavailableFileStorage`
                    // عَمداً — والرَفضُ عِندَ الكِتابَةِ هُوَ ما يَمنَع
                    // رابِطاً مُعَلَّقاً مِن الوُجود.
                    try
                    {
                        var ext = ct.Split('/')[1].Replace("jpeg", "jpg");
                        var key = $"tenants/{slug}/avatars/{userId}.{ext}";
                        await using var stream = avatar.OpenReadStream();
                        // ‏(‏2026-11-12، W13-6·١٣ — ADR-051 §١٩) الرَفعُ نِداءٌ مَعدود: المَتجَرُ ومُعَرِّفُ نِداءٍ جَديد (رَفعٌ ثانٍ رَفعٌ آخَر)؛ والمِفتاحُ لا يَدخُلُ الدَفتَرَ إلّا مُستَعاراً.
                        var stored = await files.UploadAsync(ProviderCall.ForChannel(OutboundUnits.FileUpload, slug, ProviderCall.FreshRequestId()), key, stream, ct);
                        newAvatarUrl = stored.PublicUrl;
                    }
                    catch (ACommerce.Kit.Files.FileStorageException) { /* الاسمُ يُحفَظ، والصورَةُ لا */ }
                }
            }

            // الخَصائِص الديناميكِيَّة: كُلّ حَقل بِالـ form بِالبادِئَة
            // attr_<Code> يُحَدِّث user.AttributesJson. لا نَمسَح المَفاتيح
            // غَير المَوجودَة (سَلوك upsert: نُحَدِّث المُمَرَّر، نَتُرك الباقي).
            // ‏(‏2026-10-29، G-1) ما تَحمِلُه الاستِمارَةُ وَحدَه عَلى قِراءَةٍ جَديدَة (`AccountWrites.UpdateAsync`) — كانَ يُحفَظُ فَوقَ ما كَتَبَه
            // غَيرُه بَينَ القِراءَةِ والحِفظ، ومِنه إصدارُ الجَلسَة.
            var user = await AccountWrites.UpdateAsync<User>(store, slug, userId, u =>
            {
                u.FullName = fullName;
                if (newAvatarUrl is not null) u.AvatarUrl = newAvatarUrl;
                u.UpdatedAt = DateTime.UtcNow;

                // الدَور النَّشِط (يَظهَر فَقَط لَو المَتجَر يُعَرِّف أَدواراً).
                // قُرِئَ وحُسِمَ أَعلى الجِسمِ قَبلَ أَيِّ أَثَر — فَما يَبلُغُ
                // هُنا دَورٌ مَرَّ بِـ`SelfGrantPolicy` وَحدَه.
                if (!string.IsNullOrEmpty(activeRole)) u.ActiveRole = activeRole;

                // خَصائِص ديناميكِيَّة: attr_<Code> = بروفايل عامّ،
                // role_<roleSlug>_attr_<Code> = خاصّ بِدَور.
                foreach (var (key, vals) in req.Form)
                {
                    if (key.StartsWith("attr_", StringComparison.Ordinal))
                    {
                        u.AttributesJson[key["attr_".Length..]] = vals.ToString();
                    }
                    else if (key.StartsWith("role_", StringComparison.Ordinal))
                    {
                        // role_{slug}_attr_{code}
                        var rest = key["role_".Length..];
                        var attrIdx = rest.IndexOf("_attr_", StringComparison.Ordinal);
                        if (attrIdx <= 0) continue;
                        var roleSlug = rest[..attrIdx];
                        var attrCode = rest[(attrIdx + "_attr_".Length)..];
                        if (string.IsNullOrEmpty(roleSlug) || string.IsNullOrEmpty(attrCode)) continue;
                        if (!u.RoleAttributesJson.TryGetValue(roleSlug, out var dict))
                        {
                            dict = new Dictionary<string, string>();
                            u.RoleAttributesJson[roleSlug] = dict;
                        }
                        dict[attrCode] = vals.ToString();
                    }
                }
                return true;
            }, admit: u => Services.SessionVersionGate.StillOpen(u, token));
            if (user is null) return Results.Redirect(Link(req, slug, $"me"));

            AuthSession.UpdateNameCookie(req.HttpContext.Response, slug, fullName);
            // عُد إلى returnUrl إن أُرسِل (يَحفَظ سِياق الدَّور /r/{role}/me).
            // كانَ الشَرط StartsWith("/") وَحدَه — يُمَرِّر //evil.com.
            return Results.Redirect(Services.LocalRedirect.Resolve(
                req.Form["returnUrl"].ToString(), Link(req, slug, $"me")));
        }).DisableAntiforgery().RequireFormBody()
          .RequireStoreWritable();

        // ─── حَذفُ الحِسابِ داخِلَ التَطبيق ──────────────────────────────
        //
        // **المُخالَفَةُ الَّتي بَنَت هذِه النُقطَة**: شَرطُ المَتجَر
        // ‏5.1.1(v) يوجِبُ حَذفَ الحِسابِ داخِلَ التَطبيق، وكانَ الوُرودُ
        // الوَحيدُ لِعِبارَةِ حَذفِ الحِسابِ في المُستودَعِ كُلِّه هُوَ
        // الجُملَةَ الَّتي تُحيلُ المُستَخدِمَ إلى صَفحَةِ الدَعم.
        //
        // **والقَرارُ كُلُّه في دالَّةٍ نَقِيَّة** (القاعِدَة ٦):
        // `AccountDeletion.Validate` تُخَوِّل، و`Erase` تُحدِثُ الأَثَر —
        // فَالجِسمُ هُنا يُطَبِّقُهُما ولا يَحمِلُ سَطرَ قَرارٍ واحِد،
        // ويُقاسُ القَرارُ بِلا قاعِدَةِ بَيانات.
        //
        // **والتَرتيبُ مَقصود**: يُمحى المُحتَوى الشَخصيّ، ثُمَّ يُحفَظ،
        // ثُمَّ تُمسَح كوكيزُ كُلِّ الأَدوار. جَلسَةٌ تَبقى بَعدَ حَذفٍ
        // تَعرِض شاشاتٍ لِحِسابٍ لَم يَعُد.
        //
        // **ويَأخُذُ `IDocumentStore` ويَفتَحُ الجَلسَةَ بِالسلاج — وهذا
        // تَصحيحٌ مَقيسٌ لا تَفضيل** (‏سَطرٌ في `PinnedRoutes.StoreTakers`
        // بِسَبَبِه). كُتِبَت هذِه النُقطَةُ أَوَّلَ مَرَّةٍ تَحقِنُ
        // `IDocumentSession` على أَنَّ «الجَلسَةَ المَحقونَةَ تَحمِلُ
        // مُستَأجِرَ المَسار» — وذلكَ صَحيحٌ لِسَلاسِلِ **Wolverine.Http**
        // وَحدَها، فَـ`opts.TenantId.IsRouteArgumentNamed("slug")` لا يَبلُغُ
        // Minimal API (‏`HostingExtensions` يَقولُها، والقِياسُ الحَيُّ في
        // `LiveOutboxTenantProofTests`: ‏`[minimal/detect=on] *DEFAULT*`).
        // و`User` وَثيقَةٌ مُتَعَدِّدَةُ الإيجار، فَكانَت
        // `LoadAsync<User>` تَرُدُّ `null` **صامِتَةً** فَتَرتَدُّ النَقرَةُ
        // بِـ`err=user_not_found` ولا يُحذَفُ حِساب: **شاشَةُ حَذفٍ لا
        // تَحذِف**، وهي أَسوَأُ مِن غِيابِ الشاشَة.
        //
        // والسِجِلُّ وُجِدَ لِيَتَقَلَّص — ويُضافُ إلَيه هُنا سَطرٌ لِأَنَّ
        // هذا **الشَكلُ الوَحيدُ المُمكِنُ اليَوم**: يَومَ تُرَحَّلُ
        // النُقطَةُ إلى Wolverine.Http يُرفَعُ السَطرُ وتَعودُ الجَلسَةُ
        // مَحقونَةً بِمُستَأجِرِها.
        app.MapPost("/{slug}/me/delete/confirm",
            async (string slug, HttpContext http, HttpRequest req, IDocumentStore store,
                   Services.Queries.TenantDirectory tenants, L l, IMemoryCache cache,
                   Services.Deals.DealsService deals, Services.Deals.DealNotices notices, ACommerce.Kit.Files.IFileStorage files, Microsoft.Extensions.Logging.ILoggerFactory logs) =>
        {
            var token = AuthSession.ResolveToken(req, slug);
            var parsed = AuthHandlers.ParseToken(token);
            if (parsed is null) return Results.Redirect(Link(req, slug, $"login"));
            var (userId, tenantSlug, _) = parsed.Value;
            if (tenantSlug != slug) return Results.Redirect(Link(req, slug, $"login"));

            // ‏(‏2026-10-30، تَدقيقُ الموجَة ١١ G-1 — F1 جَعَلَ `User` بِتَزامُنٍ تَفاؤُلِيّ) الحَذفُ كُلُّه يُعادُ مَرَّةً مِن قِراءَةٍ جَديدَة إن كَتَبَ غَيرُه الحِسابَ بَينَ القِراءَةِ
            // والحِفظ — نَسَقُ `AccountWrites.UpdateAsync` بِعَدَدِ مُحاوَلاتِه — والجَلسَةُ تُسأَلُ عَلى كُلِّ قِراءَة (`StillOpen`)؛ والثانِيَةُ إن رُدَّت تَرمي: يَفشَلُ مُغلَقاً.
            Services.Identity.AccountErasure.Counts? done = null;   // ‏ما مَحاه الحِفظُ الناجِح — وارِداتُه ومِلَفّاتُه لِما بَعدَه
            for (var attempt = 1; ; attempt++)
            {
                await using var session = store.LightweightSession(slug);
                var user = await session.LoadAsync<User>(userId);
                if (user is { DeletedAt: null } && !Services.SessionVersionGate.StillOpen(user, token)) return Results.Redirect(Link(req, slug, $"login"));

                // كَلِمَةُ التَأكيدِ مِن القامُوسِ لا حَرفِيَّةً في بَوّابَة
                // (القاعِدَة ١١) — والمَعروضُ عَلى الشاشَةِ هُوَ المُقارَنُ بِه.
                // ‏(‏2026-10-29، قَرارُ المالِك د52) والصَفَقاتُ الجارِيَةُ تُعَدُّ بِالجَلسَةِ نَفسِها وتَبلُغُ البَوّابَةَ قَبلَ كَلِمَةِ التَأكيد — `AccountErasure.OpenDealsAsync`
                // سُؤالُ صَفحَةِ الحَذفِ بِعَينِه.
                // ‏(‏2026-10-30، الموجَة ١٢ F2 · ٣ — F2B-1) والرِحلاتُ الجارِيَةُ بَعدَها بِالجَلسَةِ نَفسِها — `AccountErasure.OpenTripsAsync` سُؤالُ صَفحَةِ الحَذفِ بِعَينِه.
                var violation = ACommerce.Kit.Auth.AccountDeletion.Validate(
                    user, await Services.Identity.AccountErasure.OpenDealsAsync(session, userId),
                    (await Services.Identity.AccountErasure.OpenTripsAsync(session, userId)).Count,
                    req.Form["confirm"].ToString(), l["account.delete.confirm_word"]);

                if (violation is not null)
                    return Results.Redirect(Link(req, slug, $"me/delete?err={violation.Code}"));

                var now = DateTime.UtcNow;
                // ‏(2026-10-29، د40) والأَسماءُ قَبلَ Erase لا الاسمُ وَحدَه: اسمُ نَشاطِه صارَ يُكتَبُ في نُسَخٍ عِندَ غَيرِه (إشعارُ القَبولِ مَثَلاً).
                var nameBefore = Services.Queries.ActorName.NamesOf(user!);
                var contactsBefore = Services.Identity.AccountErasure.ContactsOf(user!);   // ‏(مُراجَعَةُ S2 الجَولَة ١) وإشعارُ التَسجيلِ القَديمِ يَحمِلُ وَسيلَتَه
                ACommerce.Kit.Auth.AccountDeletion.Erase(user!, now);
                session.Store(user!);
                // ‏(د60) والسَلَّةُ تَحمِلُ اسمَه وجَوّالَه وعُنوانَه مِن خُطُواتِ الإتمام — تُحذَفُ مَعَه.
                session.Delete<ACommerce.Kit.Cart.Cart>(userId);
                // ‏(د56) مَفاتيحُ الرَبطِ بِاسمِه تُبطَلُ في المُعامَلَةِ نَفسِها — لا يَبقى مِفتاحٌ يَتَكَلَّمُ بِاسمِ حِسابٍ مَحذوف.
                await Services.Api.ApiKeyService.RevokeActorKeysAsync(session, slug, userId, now);
                // ‏(د52 «أ») ونُسَخُ اسمِه القابِلَةُ لِلتَعديلِ في المُعامَلَةِ نَفسِها — والقَرارُ والأَثَرُ في `AccountErasure`؛ ‏(‏2026-10-30، B-PRIV-1) ومَعَها إعلاناتُه
                // تُسحَبُ والعُروضُ المُعَلَّقَةُ عَلَيها تُرفَض، وتَعودُ الصَفَقاتُ الوارِدَةُ الَّتي لَم يَقبَلْها.
                var erased = await Services.Identity.AccountErasure.EraseCopiesAsync(session, slug, userId, nameBefore, contactsBefore);
                try { await session.SaveChangesAsync(); done = erased; break; }
                catch (JasperFx.ConcurrencyException) when (attempt < ACommerce.Kit.Auth.Server.AccountWrites.Attempts) { }
            }
            Services.SessionVersionGate.Forget(cache, slug, userId);   // ‏(د28) Erase رَفَعَ الإصدار — لا يَنتَظِرُ دَقيقَةَ الحِفظ
            // ‏(‏2026-10-30، B-PRIV-1) الوارِدَةُ تُلغيها المَنصَّةُ بَعدَ الحِفظِ (`CancelAsync` تَفتَحُ جَلسَتَها) بِسَبَبٍ مِن القامُوس، ويُخبَرُ صاحِبُ كُلٍّ بِالأُنبوبِ القائِم
            // بِاسمِ «حِسابٌ مَحذوف» — والمَحذوفُ هُوَ المُلغي فَلا يُكتَبُ في صُندوقِه شَيء.
            // ‏(‏2026-10-30، الموجَة ١٢ F2 · ٤ — XS-1 و8357c95 (ب)) والشَرطُ عَلى قِراءَةٍ جَديدَةٍ قَبلَ كُلِّ مُحاوَلَة، والتَعارُضُ يُعادُ مَرَّة (`AccountErasure.CloseIncomingAsync`).
            // ‏(‏2026-11-04، الموجَة ١٢ G1 · ٢؛ تَوصيفُه 6610358) والمُشتَري يُخبَرُ بِنَصٍّ لا يُسَمّي مُلغياً ويَقولُ السَبَبَ كَسَطرِ الصَفقَة (`NotifyClosedByErasureAsync`) —
            // كانَ «حِسابٌ مَحذوف أَلغى طَلَبَكَ» والسِجِلُّ يَقولُ المَنصَّة.
            foreach (var closed in await Services.Identity.AccountErasure.CloseIncomingAsync(deals, slug, userId, done!.IncomingDeals, l["account.delete.cancel_reason"]))
                await notices.NotifyClosedByErasureAsync(slug, closed, userId, l);
            // ‏(‏2026-11-04، الموجَة ١٢ G1 · ٣ — H-SEC-W12-1؛ تَوصيفُه 7f2f776) ومِلَفّاتُه بَعدَ الحِفظ: صورَتُه بِمِفتاحِها الحَتمِيِّ وصُوَرُ إعلاناتِه — كانَ `Erase` يُفرِغُ
            // الرابِطَ وَحدَه والمِلَفُّ عامٌّ يَحمِلُ رابِطَه شُرَكاءُ مُحادَثَتِه. بِأَفضَلِ جُهد: ما يَتَعَذَّرُ يُكتَبُ في السِجِلِّ ولا يُعيدُ الحِساب (`AccountErasure.DeleteFilesAsync`).
            await Services.Identity.AccountErasure.DeleteFilesAsync(files, done.Files.Keys, logs.CreateLogger("ACommerce.AccountErasure"));

            var tenant = await tenants.FindAsync(slug);
            AuthSession.ClearAllCookiesForTenant(http.Response, slug,
                tenant?.Roles.Select(r => r.Slug) ?? Array.Empty<string>());

            return Results.Redirect(Home(req, slug) + "?deleted=1");
        }).DisableAntiforgery().RequireFormBody();
        // ‏(‏2026-11-04، الموجَة ١٢ G1 · ٦ — XS-3؛ تَوصيفُه 365dfdc) **وبِلا `RequireStoreWritable`** — مُثَبَّتٌ بِسَبَبِه في `PinnedUngatedStoreWrites`: الحَذفُ بابٌ يَفتَحُه
        // صاحِبُ الحِسابِ فَيُنفَّذُ دونَ انتِظار (د53)، وأَمانُ حِسابٍ لا مُحتَوىً في المَتجَر — كانَ «السَماحُ» و«التَعليقُ» يَرُدّانِه بِـ`store_locked` ولا يُمحى شَيء.

        // ─── «بَياناتي» — تَنزيلُ المِلَفِّ الآليّ (‏2026-10-29، قَرارُ المالِك د53 «ج») ─────────────────────
        // قِراءَةٌ لا كِتابَة: الاستِعلامُ نَفسُه الَّذي تَرسُمُه صَفحَةُ `/{slug}/me/data` (`UserDataQueries.ExportAsync`)، بِصيغَةِ JSON.
        // والحارِسُ في التَوقيع (`.RequireAuth()` — جَلسَةُ صاحِبِ البَيانات، ومُعَرِّفُه مِنها لا مِن الطَلَب)، و`no-store` لِأَنَّ المِلَفَّ
        // بَياناتٌ شَخصِيَّةٌ لا تُحفَظُ في وَسيطٍ ولا في ذاكِرَةِ المُتَصَفِّحِ المُشتَرَكَة.
        app.MapGet("/{slug}/me/data/download",
            async (string slug, HttpContext http, Services.Queries.UserDataQueries data, ACommerce.Kit.Culture.ICultureContext culture) =>
        {
            var export = await data.ExportAsync(slug, http.UserId(), DateTime.UtcNow, http.RequestAborted);
            if (export is null) return Results.Redirect(Link(http.Request, slug, "me"));
            http.Response.Headers.CacheControl = "no-store";
            return Results.File(Services.Queries.UserDataExport.ToJsonBytes(export), "application/json; charset=utf-8",
                Services.Queries.UserDataExport.FileName(slug, export.GeneratedAt, culture.TimeZone));
        }).RequireAuth();

        // ─── Plans subscribe ────────────────────────────────────────────
        // **الباقَةُ بِسِعرٍ لا تُباعُ مِن هُنا إطلاقاً.** كانَ الجِسمُ
        // يُحَمِّل الباقَةَ **ويَتَجاهَل `Price`** فَيَمنَح الحِصَّةَ
        // بِنَقرَة (تَسريبُ إيراد)، ثُمَّ صارَ يَفتَح طَلَباً مُعَلَّقاً
        // بِتَعليمات حَوالَةٍ إلى **حِساب التاجِر** — وذاكَ جَوابٌ صَحيحٌ
        // عَن سُؤالٍ خَطَأ: قَرارُ المالِك (‏2026-08-23) «لا تَسمَح
        // لِلتاجِر بِاستِلام حَوالات». فَالمَدفوعَةُ تُرَدّ بِرَمز خَرقٍ
        // مِن `PlanPurchasePolicy` حَتّى يوجَدَ لِلمَتجَر مُزَوِّدُ
        // دَفعٍ خاصٌّ بِه.
        //
        // **والمَجّانِيَّة لَم تُمَسّ**: `Price == 0` تُمنَح ذاتِيّاً
        // بِنَفس الحَدَث ونَفس المَجرى.
        //
        // **والمُدخَلُ رابِطٌ تُصَيِّرُه `PlanPay` لا «يَقبِض»** (‏ADR-032 الخُطوَة 8، ‏2026-10-12 — ولا يُعادُ حَرفٌ فَوقَ ما سَبَق): كانَ
        // `Tenant.PaymentProviderConfigured`، وصارَ يَصدُقُ لِمِفتاحٍ مَختومٍ بِلا رابِط — فَتُحالُ الباقَةُ إلى صَفحَةٍ بِلا رابِط.
        app.MapPost("/{slug}/plans/{planId}/subscribe",
            async (string slug, string planId, HttpRequest req, IDocumentStore store,
                   Services.TenantProviderService providers) =>
        {
            var token = AuthSession.ResolveToken(req, slug);
            var parsed = AuthHandlers.ParseToken(token);
            if (parsed is null) return Results.Redirect(Link(req, slug, $"login?returnUrl=/{slug}/plans"));
            var (userId, _, _) = parsed.Value;
            var configured = (await providers.ForAsync(slug)).PlansPayable;

            await using var s = store.LightweightSession(slug);
            var outcome = await Services.Subscriptions.PlanSubscribeService.SubscribeAsync(
                s, planId, userId, configured, DateTime.UtcNow, Guid.NewGuid());
            if (outcome.Refusal is not null)
                return Results.Redirect(Link(req, slug, $"plans?err={outcome.Refusal}"));
            if (outcome.PayAtProvider)
                return Results.Redirect(Link(req, slug, $"plans/{planId}/pay"));
            await s.SaveChangesAsync();
            return Results.Redirect(Link(req, slug, $"me"));
        }).DisableAntiforgery()
          .RequireStoreWritable();

        // ─── Support open ticket ────────────────────────────────────────
        app.MapPost("/{slug}/support/open",
            async (string slug, HttpRequest req, IDocumentStore store, Services.Queries.AccountQueries actorNames) =>
        {
            var token = AuthSession.ResolveToken(req, slug);
            var parsed = AuthHandlers.ParseToken(token);
            if (parsed is null) return Results.Redirect(Link(req, slug, $"login"));
            var (userId, _, _) = parsed.Value;
            var userName = await actorNames.ActorNameAsync(slug, userId) ?? "—";
            var subject = req.Form["subject"].ToString().Trim();
            var body    = req.Form["body"].ToString().Trim();
            if (subject.Length == 0 || body.Length == 0) return Results.Redirect(Link(req, slug, $"support"));

            await using var s = store.LightweightSession(slug);
            var ev = new ACommerce.Kit.Support.TicketCreated(
                Guid.NewGuid(), userId, userName, subject, body, DateTime.UtcNow);
            s.Events.StartStream<ACommerce.Kit.Support.Ticket>(ev.Id, ev);
            await s.SaveChangesAsync();
            return Results.Redirect(Link(req, slug, $"support"));
        }).DisableAntiforgery().RequireFormBody()
          .RequireStoreWritable();

        // ─── Report listing — يَفتَح طَلَب دَعم مُسبَق التَعبِئَة ─────────
        app.MapPost("/{slug}/listings/{id:guid}/report",
            async (string slug, Guid id, HttpRequest req, IDocumentStore store, Services.Queries.AccountQueries actorNames) =>
        {
            var token = AuthSession.ResolveToken(req, slug);
            var parsed = AuthHandlers.ParseToken(token);
            if (parsed is null) return Results.Redirect(Link(req, slug, $"login?returnUrl=/{slug}/listings/{id}"));
            var (userId, tenantSlug, _) = parsed.Value;
            if (tenantSlug != slug) return Results.Redirect(Link(req, slug, $"login"));
            var userName = await actorNames.ActorNameAsync(slug, userId) ?? "—";

            var reason = req.Form["reason"].ToString().Trim();
            var note   = req.Form["note"].ToString().Trim();
            if (string.IsNullOrEmpty(reason)) reason = "غَير مُحَدَّد";

            await using var s = store.LightweightSession(slug);
            // ‏(‏2026-10-29، مُراجَعَةُ تَيّارِ S2 الجَولَة ٢) النُصوصُ الثَلاثَةُ بِحَرفِها مِن `ListingReport` — المَحوُ يَربِطُ الإشعارَ بِتَذكِرَتِه بِها.
            var ev = new ACommerce.Kit.Support.TicketCreated(
                Guid.NewGuid(), userId, userName,
                Subject: Services.Listings.ListingReport.TicketSubject(reason),
                Body:    $"الإعلان: /{slug}/listings/{id}\nالسَّبَب: {reason}\n\n{note}",
                At:      DateTime.UtcNow);
            s.Events.StartStream<ACommerce.Kit.Support.Ticket>(ev.Id, ev);
            await s.SaveChangesAsync();
            await NotifyAdminsAsync(store, slug, "report",
                Services.Listings.ListingReport.NoticeTitle(reason),
                Services.Listings.ListingReport.NoticeBody(userName),
                Services.Listings.ListingReport.NoticeUrl(slug, id));
            return Results.Redirect(Link(req, slug, $"listings/{id}?reported=1"));
        }).DisableAntiforgery().RequireFormBody()
          .RequireStoreWritable();

        // ─── Create listing — gates: auth + terms + permission ──────────
        // الـ filters تَتَكَفَّل بِالتَّوثيق وَالشُروط وَ "listing.create".
        app.MapPost("/{slug}/listings/create",
            async (string slug, HttpContext http, HttpRequest req, IDocumentStore store, L l,
                   Microsoft.AspNetCore.SignalR.IHubContext<ACommerce.Kit.Realtime.Server.RealtimeHub> hub,
                   ACommerce.Templates.Customer.Marketplace.Services.WebPushService push,
                   ACommerce.Kit.Files.IFileStorage files) =>
        {
            var userId = http.UserId();

            // ─── الاستِحقاقُ يُطلَب بِقُدرَتِه، لا يُحقَن ────────────────
            //
            // **العِلَّةُ المَقيسَةُ حَيّاً (‏2026-08-31)**: كانَ
            // `IEntitlements ents` مَحقوناً في التَوقيع — وذاكَ
            // `GetRequiredService<IEntitlements>()` حَرفاً، **فَيُعيدُ
            // آخِرَ مُسَجَّلٍ صامِتاً**. ومُنذُ `2782d1ab` (‏2026-08-23)
            // صارَ الآخِرُ `TenantPlanEntitlements` الَّذي يَخدِم
            // `tenant.write` وَحدَها — فَكُلُّ نَشرِ إعلانٍ في **كُلِّ
            // مَتجَر** يَرتَدُّ **‏500** بِـ`NotSupportedException`.
            // ‏110 كوميتاتٍ وثَمانِيَةُ أَيّامٍ مَرَّت عَلَيها.
            //
            // **والتَعليقُ فَوقَ التَسجيلِ نَفسِه كانَ قَد تَنَبَّأَ بِها
            // بِالاسم**: «يُقرَآنِ بِـ`http.Entitlements(capability)` —
            // لا بِـ`GetRequiredService` الَّذي يُعيدُ آخِرَ مُسَجَّلٍ
            // صامِتاً». فَالعِلاجُ لَيسَ قَراراً جَديداً بَل **الرُجوعُ
            // إلى المُوَجِّهِ القائِمِ** الَّذي يَقرَؤُهُ
            // `EntitlementFilter` و`ApiKeyFilter` (القاعِدَة ٨).
            var ents = http.Entitlements(ACommerce.Kit.Subscriptions.CapabilityCatalog.ListingCreate);

            var title       = req.Form["title"].ToString().Trim();
            var description = req.Form["description"].ToString().Trim();
            var category    = req.Form["category"].ToString().Trim();
            var city        = req.Form["city"].ToString().Trim();
            var district    = req.Form["district"].ToString().Trim();
            var priceStr    = req.Form["price"].ToString().Trim();
            var acceptsOffers = req.Form["attr_accepts_offers"].ToString()
                .Equals("true", StringComparison.OrdinalIgnoreCase);

            // الحَدّ الأَدنَى لِلسِعر = ١، إلّا لَو الإعلان طَلَب مَفتوح لِلعُروض
            // (الراكِب يَترُك السِعر صِفراً، السائِق يُحَدِّدُه في عَرضِه).
            decimal.TryParse(priceStr, out var price);
            var priceOk = acceptsOffers ? price >= 0 : price > 0;
            if (title.Length < 3 || string.IsNullOrEmpty(category) || !priceOk)
            {
                return Results.Redirect(Link(req, slug, $"create-listing?err=invalid"));
            }

            // الخَصائِص الديناميكِيَّة: كُلّ حَقل بِالـ form بِالبادِئَة
            // attr_<Code> يَدخُل في Listing.Attributes.
            var dynAttrs = req.Form
                .Where(kv => kv.Key.StartsWith("attr_", StringComparison.Ordinal))
                .ToDictionary(
                    kv => kv.Key["attr_".Length..],
                    kv => kv.Value.ToString());
            // اِحفَظ مالِك الإعلان كَخاصِّيَّة لِأَنّ Listing event مازال
            // بِلا OwnerId مُهَيكَل. صَفحَة /me/listings تَستَعمِلها لِلفَلتَرَة.
            dynAttrs["owner_id"] = userId.ToString();

            // ـ رَفع الصُّوَر (إن وُجِدَت) — حَتَّى ٦، ٥ MB لِكُلّ واحِدَة،
            //   أَنواع آمِنَة فَقَط. الـ URLs تُخزَّن JSON-array في
            //   Attributes["photos"] لِيَقرَأها كُلّ مُستَهلِك (بِطاقات
            //   البَحث، صَفحَة التَّفصيل، إلخ). فَشَل رَفع صورَة واحِدَة
            //   لا يَكسِر الإعلان — يُتَجاهَل ويُتابِع.
            var id = Guid.NewGuid();
            var photoUrls = new List<string>(6);
            var photoFiles = req.Form.Files.GetFiles("photos");
            var allowed = new[] { "image/jpeg", "image/png", "image/webp" };
            foreach (var f in photoFiles.Take(6))
            {
                if (f.Length == 0 || f.Length > 5 * 1024 * 1024) continue;
                if (Array.IndexOf(allowed, f.ContentType) < 0) continue;
                var ext = f.ContentType switch
                {
                    "image/png"  => "png",
                    "image/webp" => "webp",
                    _            => "jpg"
                };
                try
                {
                    await using var stream = f.OpenReadStream();
                    var key = $"tenants/{slug}/listings/{id}/{photoUrls.Count}.{ext}";
                    // ‏(‏2026-11-12، W13-6·١٣) كُلُّ صورَةٍ رَفعٌ مَعدودٌ بِمُعَرِّفِ نِداءٍ جَديد.
                    var stored = await files.UploadAsync(ProviderCall.ForChannel(OutboundUnits.FileUpload, slug, ProviderCall.FreshRequestId()), key, stream, f.ContentType);
                    photoUrls.Add(stored.PublicUrl);
                }
                catch { /* صَورَة فاشِلَة لا تَكسِر الإعلان */ }
            }
            // ─── الكِتابَة: الإعلان والحِصَّة في جَلسَة واحِدَة ──────────
            //
            // الاستِهلاك يَقَع <b>داخِل</b> هذه الجَلسَة وبِـ
            // SaveChangesAsync واحِدَة تَكتُب تَيار الإعلان وإشعارات
            // البَحث المَحفوظ وحَدَث QuotaConsumed مَعاً. فَإمّا يُنشَر
            // الإعلان وتُستَهلَك الحِصَّة، أَو لا يَقَع أَيُّهُما — بِلا
            // نِداء ثانٍ يُمكِن أَن يَفشَل بَعدَ نَجاح الأَوَّل.
            //
            // ومُحاوَلَة واحِدَة لا حَلقَة: مُستَخدِمانِ يَستَهلِكانِ آخِر
            // وَحدَة يَجعَل أَحَدَهُما يَفشَل عِندَ الحِفظ بِتَضارُب نُسخَة
            // (الإلحاق بِنُسخَة مُتَوَقَّعَة). الخاسِر يُعيد القِراءَة
            // مَرَّةً واحِدَة، فَإن نَفِدَ الرَصيد فَالجَواب <b>مَنع
            // صَريح بِرِسالَتِه</b> لا فَشَل غامِض ولا خَمسُمِئَة.
            // ‏(‏2026-11-12، W13-6·١٣ — ADR-051 §١٩) لِكُلِّ مُستَخدِمٍ أَوَّلُ إشعارٍ كُتِبَ لَه — مُعَرِّفُه مِفتاحُ الإرسالِ المَعدود (كانَ `HashSet<Guid>` بِالمُستَخدِمِ وَحدَه).
            var nudged = new Dictionary<Guid, Guid>();
            var quotaExhausted = false;

            async Task<bool> AttemptAsync()
            {
                await using var s = store.LightweightSession(slug);

                var gate = await ents.ConsumeAsync(
                    s, slug, userId,
                    ACommerce.Kit.Subscriptions.CapabilityCatalog.ListingCreate,
                    ct: http.RequestAborted);
                if (!gate.Allowed) { quotaExhausted = true; return true; }

                var ev = new ListingCreated(
                    id, slug, title,
                    string.IsNullOrEmpty(description) ? null : description,
                    price, category,
                    string.IsNullOrEmpty(city) ? null : city,
                    string.IsNullOrEmpty(district) ? null : district,
                    dynAttrs,
                    DateTime.UtcNow);
                if (photoUrls.Count > 0)
                {
                    // Stream يَبدَأ بِـ Created + Media مَعاً، فَيُسَجَّل
                    // الإعلان كامِلاً بِصُوَرِه في كِتابَة واحِدَة.
                    s.Events.StartStream<Listing>(id, ev,
                        new ListingMediaSet(id, photoUrls, DateTime.UtcNow));
                }
                else
                {
                    s.Events.StartStream<Listing>(id, ev);
                }

                // مُطابَقَة البَحوث المَحفوظَة — لِكُلّ SavedSearch مَفعَّل
                // يَنطَبِق عَلى هذا الإعلان، أَنشِئ Notification لِصاحِبه.
                // المُطابَقَة في الذاكِرَة (مِئات الـ searches لِلتَّينَنت كَحَدّ
                // أَعلى مَعقول).
                var newListing = new Listing
                {
                    Id = id, TenantSlug = slug, Title = title, Description = description,
                    Price = price, CategorySlug = category, City = city, District = district,
                    Attributes = new(dynAttrs), MediaUrls = new(photoUrls), CreatedAt = ev.At
                };
                var savedSearches = await s.Query<ACommerce.Kit.SavedSearches.SavedSearch>()
                    .Where(ss => ss.IsEnabled).ToListAsync();
                nudged.Clear();
                foreach (var ss in savedSearches)
                {
                    if (!ss.Matches(newListing)) continue;
                    var matchNotice = Guid.NewGuid();
                    s.Store(new ACommerce.Kit.Notifications.Notification
                    {
                        Id = matchNotice,
                        UserId = ss.UserId,
                        Type = "saved_search_match",
                        Title = l.Format("notifications.saved_search.title", ss.Label),
                        Body = title,
                        RelatedUrl = $"/{slug}/listings/{id}",
                        At = DateTime.UtcNow
                    });
                    nudged.TryAdd(ss.UserId, matchNotice);
                }

                try
                {
                    await s.SaveChangesAsync();
                    return true;
                }
                catch (Exception ex) when (IsStreamVersionConflict(ex))
                {
                    // خَسِرَ السِباق — ولَم يُكتَب إعلانُه. المُعامَلَة
                    // ارتَدَّت كامِلَةً، فَلا إعلان يَتيم بِلا حِصَّة.
                    return false;
                }
            }

            if (!await AttemptAsync() && !await AttemptAsync())
            {
                // تَضارَبَ مَرَّتَين — يُرفَع بِرِسالَتِه ولا يُبتَلَع.
                return Results.Redirect(Link(req, slug, $"create-listing?err=busy"));
            }

            if (quotaExhausted)
                return Results.Redirect(Link(req, slug, $"create-listing?err=quota"));

            foreach (var (uid, matchNotice) in nudged)
            {
                await NudgeAsync(hub, slug, uid);
                await push.SendAsync(store, slug, uid, matchNotice,
                    l["notifications.saved_search.push_title"],
                    title,
                    url: $"/{slug}/listings/{id}",
                    tag: $"ss-{id}");
            }
            await NotifyAdminsAsync(store, slug, "new_listing",
                "إعلان جَديد",
                title,
                $"/{slug}/listings/{id}", hub);
            return Results.Redirect(Link(req, slug, $"listings/{id}"));
        }).DisableAntiforgery().RequireFormBody().RequireAuth().RequireTerms()
          .RequirePermission("listing.create")
          // الحارِس مُعلَن في التَوقيع لا في الجِسم (القاعِدَة ٦): يَرُدّ
          // قَبل رَفع الصُوَر، والحَسم الذَرِّيّ في ConsumeAsync داخِل
          // الجَلسَة. الفَحص الآليّ يَربِط الطَرَفَين فَلا يَفتَرِقان.
          .RequireEntitlement(
              ACommerce.Kit.Subscriptions.CapabilityCatalog.ListingCreate,
              redirectPath: "create-listing", errCode: "quota")
          .RequireStoreWritable();

        // ─── Edit listing — الفَجوَة الَّتي كَشَفَها إغلاقُ الثَغرَة ─────
        //
        // ‏`POST /{slug}/api/listings/{id}/edit` حُذِفَت في `a7e0352d`
        // لِأَنَّها كانَت تَقبَل أَيّ طَلَبٍ مَجهول، فَصارَ
        // `ListingEdited` يَتيماً — أَي أَنّ المُنتَج **بِلا شاشَةِ
        // تَحرير إعلانٍ إطلاقاً**، وكانَت الثَغرَةُ تَستُر الفَجوَة.
        // وهذِه هي النُقطَة الشَرعِيَّة: نَفسُ المَسار، وهُوِيَّةُ
        // الفاعِل مِن **الجَلسَة** لا مِن جِسم الطَلَب، وحارِسانِ
        // مُعلَنانِ في التَوقيع — تَوثيقٌ ثُمَّ مِلكِيَّة.
        //
        // والجِسمُ يَقرَأ النَموذَجَ ويَعرِض، والمَنطِقُ في
        // `ListingEditService` (تَأخُذ الجَلسَة ولا تَفتَحُها)،
        // والحَدَثُ يُلحَق في **نَفس** الجَلسَة الَّتي تُودِع.
        app.MapPost("/{slug}/listings/{id:guid}/edit",
            async (string slug, Guid id, HttpContext http, HttpRequest req, IDocumentStore store) =>
        {
            await using var s = store.LightweightSession(slug);
            var result = await Services.Listings.ListingEditService.EditAsync(s,
                new Services.Listings.ListingEditRequest(
                    id, http.UserId(),
                    req.Form["title"].ToString(),
                    req.Form["description"].ToString(),
                    req.Form["price"].ToString(),
                    req.Form["city"].ToString(),
                    req.Form["district"].ToString()),
                http.RequestAborted);

            if (result.Status == Services.Listings.ListingEditStatus.Missing)
                return Results.Redirect(Link(req, slug, "me/listings"));
            if (!result.Ok)
                return Results.Redirect(Link(req, slug, $"edit-listing/{id}?err={result.Code}"));

            await s.SaveChangesAsync();
            return Results.Redirect(Link(req, slug, $"listings/{id}?saved=1"));
        }).DisableAntiforgery().RequireFormBody().RequireAuth().RequireListingOwner()
          .RequireStoreWritable();

        // ─── Delete listing — نَفسُ الحارِسَين ونَفسُ الخِدمَة ──────────
        // الحَذفُ لَيِّن (`IsDeleted`)، فَهو قابِلٌ لِلعَكس بِحَدَثٍ
        // مُقابِل. و`ListingDeleted` لَه باعِثٌ مَحروسٌ سَلَفاً في
        // إشراف الاستوديو — فَهذا **سَطحُ المالِك** لا باعِثٌ أَوَّل.
        app.MapPost("/{slug}/listings/{id:guid}/delete",
            async (string slug, Guid id, HttpContext http, HttpRequest req, IDocumentStore store) =>
        {
            await using var s = store.LightweightSession(slug);
            var result = await Services.Listings.ListingEditService.DeleteAsync(s,
                new Services.Listings.ListingDeleteRequest(id, http.UserId()),
                http.RequestAborted);

            if (result.Status == Services.Listings.ListingEditStatus.Rejected)
                return Results.Redirect(Link(req, slug, $"edit-listing/{id}?err={result.Code}"));

            if (result.Ok) await s.SaveChangesAsync();
            return Results.Redirect(Link(req, slug, "me/listings"));
        }).DisableAntiforgery().RequireAuth().RequireListingOwner()
          .RequireStoreWritable();

        // ─── Saved Searches — create/delete/toggle ──────────────────────
        app.MapPost("/{slug}/searches/save",
            async (string slug, HttpRequest req, IDocumentStore store) =>
        {
            var token = AuthSession.ResolveToken(req, slug);
            var parsed = AuthHandlers.ParseToken(token);
            if (parsed is null) return Results.Redirect(Link(req, slug, $"login"));
            var (userId, _, _) = parsed.Value;

            var label = req.Form["label"].ToString().Trim();
            if (string.IsNullOrEmpty(label)) label = "بَحث جَديد";

            var ss = new ACommerce.Kit.SavedSearches.SavedSearch
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                Label = label,
                CategorySlug = NullIfEmpty(req.Form["category"].ToString()),
                City         = NullIfEmpty(req.Form["city"].ToString()),
                District     = NullIfEmpty(req.Form["district"].ToString())
            };
            if (decimal.TryParse(req.Form["min"].ToString(), out var min) && min > 0) ss.MinPrice = min;
            if (decimal.TryParse(req.Form["max"].ToString(), out var max) && max > 0) ss.MaxPrice = max;

            foreach (var (key, vals) in req.Form)
            {
                if (!key.StartsWith("attr_", StringComparison.Ordinal)) continue;
                var v = vals.ToString();
                if (!string.IsNullOrEmpty(v)) ss.Criteria[key["attr_".Length..]] = v;
            }

            await using var s = store.LightweightSession(slug);
            s.Store(ss);
            await s.SaveChangesAsync();
            return Results.Redirect(Link(req, slug, $"me/searches?saved=1"));

            static string? NullIfEmpty(string s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
        }).DisableAntiforgery().RequireFormBody()
          .RequireStoreWritable();

        app.MapPost("/{slug}/searches/{id:guid}/delete",
            async (string slug, Guid id, HttpRequest req, IDocumentStore store) =>
        {
            var token = AuthSession.ResolveToken(req, slug);
            var parsed = AuthHandlers.ParseToken(token);
            if (parsed is null) return Results.Redirect(Link(req, slug, $"login"));
            var (userId, _, _) = parsed.Value;

            await using var s = store.LightweightSession(slug);
            var ss = await s.LoadAsync<ACommerce.Kit.SavedSearches.SavedSearch>(id);
            if (ss is null || ss.UserId != userId)
                return Results.Redirect(Link(req, slug, $"me/searches"));
            s.Delete(ss);
            await s.SaveChangesAsync();
            return Results.Redirect(Link(req, slug, $"me/searches"));
        }).DisableAntiforgery()
          .RequireStoreWritable();

        app.MapPost("/{slug}/searches/{id:guid}/toggle",
            async (string slug, Guid id, HttpRequest req, IDocumentStore store) =>
        {
            var token = AuthSession.ResolveToken(req, slug);
            var parsed = AuthHandlers.ParseToken(token);
            if (parsed is null) return Results.Redirect(Link(req, slug, $"login"));
            var (userId, _, _) = parsed.Value;

            await using var s = store.LightweightSession(slug);
            var ss = await s.LoadAsync<ACommerce.Kit.SavedSearches.SavedSearch>(id);
            if (ss is null || ss.UserId != userId)
                return Results.Redirect(Link(req, slug, $"me/searches"));
            ss.IsEnabled = !ss.IsEnabled;
            s.Store(ss);
            await s.SaveChangesAsync();
            return Results.Redirect(Link(req, slug, $"me/searches"));
        }).DisableAntiforgery()
          .RequireStoreWritable();

        // ─── Submit offer on a listing ──────────────────────────────────
        app.MapPost("/{slug}/listings/{id:guid}/offers",
            async (string slug, Guid id, HttpRequest req, IDocumentStore store, Services.Queries.AccountQueries actorNames) =>
        {
            var token = AuthSession.ResolveToken(req, slug);
            var parsed = AuthHandlers.ParseToken(token);
            if (parsed is null) return Results.Redirect(Link(req, slug, $"login?returnUrl=/{slug}/listings/{id}"));
            var (userId, tenantSlug, _) = parsed.Value;
            if (tenantSlug != slug) return Results.Redirect(Link(req, slug, $"login"));

            if (!await HasPermissionAsync(req.HttpContext, slug, userId, "offer.submit", store))
                return Results.Redirect(Link(req, slug, $"listings/{id}?err=forbidden"));
            var userName = await actorNames.ActorNameAsync(slug, userId) ?? "—";

            var priceStr = req.Form["price"].ToString().Trim();
            var message  = req.Form["message"].ToString().Trim();
            var latStr   = req.Form["lat"].ToString().Trim();
            var lngStr   = req.Form["lng"].ToString().Trim();
            var ttlStr   = req.Form["ttl_minutes"].ToString().Trim();

            // فَلتَرَة صارِمَة: سِعر مَوجَب فَقَط، وَ مَوقِع غَير-صِفر مَطلوب.
            if (!decimal.TryParse(priceStr, out var price) || price <= 0)
                return Results.Redirect(Link(req, slug, $"listings/{id}?err=offer_price"));
            _ = double.TryParse(latStr, System.Globalization.NumberStyles.Float,
                                System.Globalization.CultureInfo.InvariantCulture, out var lat);
            _ = double.TryParse(lngStr, System.Globalization.NumberStyles.Float,
                                System.Globalization.CultureInfo.InvariantCulture, out var lng);
            if (lat == 0 && lng == 0)
                return Results.Redirect(Link(req, slug, $"listings/{id}?err=offer_geo"));
            _ = int.TryParse(ttlStr, out var ttl);
            if (ttl <= 0) ttl = 15;

            await using var s = store.LightweightSession(slug);
            var listing = await s.Events.AggregateStreamAsync<Listing>(id);
            if (listing is null) return Results.Redirect(Home(req, slug));
            // ‏(‏2026-10-30، تَدقيقُ الموجَة ١١ B-PRIV-1) ولا عَرضَ عَلى إعلانٍ مَحذوفٍ أَو أَغلَقَ مالِكُه حِسابَه: الحَذفُ يَسحَبُ إعلاناتِه (`ListingDeleted`)، وكانَ
            // هذا البابُ لا يَسأَلُ `IsDeleted` فَيولَدُ عَرضٌ عَلى إعلانٍ لا يَراه أَحَد؛ ولِحِسابٍ حُذِفَ قَبلَ ذلك `CheckoutCart.OwnerGone` القاعِدَةُ نَفسُها لِلسَلَّة.
            if (listing.IsDeleted || await Services.Deals.CheckoutCart.OwnerGoneAsync(s, listing))
                return Results.Redirect(Link(req, slug, $"listings/{id}?err={Services.Deals.CheckoutCart.OwnerGoneCode}"));
            // مَنع صاحِب الإعلان مِن تَقديم عَرض عَلى نَفسه.
            if (listing.Attributes.TryGetValue("owner_id", out var ownerStr2) &&
                ownerStr2 == userId.ToString())
                return Results.Redirect(Link(req, slug, $"listings/{id}?err=self_offer"));

            // مَنع تَقديم عَرض جَديد إن كانَ السائِق في رِحلَة نَشِطَة، أَو
            // إن قَطَع رِحلَة في آخِر ٥ دَقائِق (تَهدِئَة لِمَنع الاستِغلال).
            var matches = await s.Query<ACommerce.Kit.Offers.ListingMatch>().ToListAsync();
            // ‏(‏2026-10-30، الموجَة ١٢ F2 · ٣ — F2B-1) والرِحلَةُ عَلى إعلانٍ مَحذوفٍ لَيسَت نَشِطَة (`AccountErasure.LiveTrip`): صَفحَتُه لا تَرسُمُ استِمارَةَ إنهاءٍ ولا إلغاء،
            // فَكانَ السائِقُ يُحَوَّلُ إلَيها عَن كُلِّ عَرضٍ جَديدٍ ولا نَقرَةَ تُخرِجُه — ويُحَرِّرُ هذا مَن عَلِقَ بِحَذفٍ صَريحٍ أَو بِحَذفِ حِسابٍ قَبلَ مَنعِ الحَذفِ بِالرِحلَة.
            ACommerce.Kit.Offers.ListingMatch? active = null;
            foreach (var m in matches.Where(m => m.OffererId == userId && m.Status == ACommerce.Kit.Offers.TripStatus.Active))
                if (Services.Identity.AccountErasure.LiveTrip(m, await s.LoadAsync<Listing>(m.Id))) { active = m; break; }
            if (active is not null)
                return Results.Redirect(Link(req, slug, $"listings/{active.Id}?err=active_trip"));
            var lastAbort = matches
                .Where(m => m.OffererId == userId &&
                            m.Status == ACommerce.Kit.Offers.TripStatus.Aborted &&
                            m.ResolvedBy == "offerer" &&
                            m.ResolvedAt.HasValue)
                .OrderByDescending(m => m.ResolvedAt).FirstOrDefault();
            if (lastAbort is not null &&
                (DateTime.UtcNow - lastAbort.ResolvedAt!.Value).TotalMinutes < 5)
                return Results.Redirect(Link(req, slug, $"listings/{id}?err=cooldown"));

            // اِجمَع خَصائِص العَرض الديناميكِيَّة مِن أَيّ حَقل بِالبادِئَة
            // attr_ (مَثَلاً attr_seats=4 أَو attr_eta_minutes=8).
            var offerAttrs = req.Form
                .Where(kv => kv.Key.StartsWith("attr_", StringComparison.Ordinal))
                .ToDictionary(kv => kv.Key["attr_".Length..], kv => kv.Value.ToString());

            var oid = Guid.NewGuid();
            var ev = new ACommerce.Kit.Offers.OfferSubmitted(
                oid, id, userId, userName, price,
                string.IsNullOrEmpty(message) ? null : message,
                lat, lng,
                DateTime.UtcNow.AddMinutes(ttl), DateTime.UtcNow,
                offerAttrs.Count > 0 ? offerAttrs : null);
            s.Events.StartStream<ACommerce.Kit.Offers.Offer>(oid, ev);
            await s.SaveChangesAsync();
            return Results.Redirect(Link(req, slug, $"listings/{id}?offer=submitted"));
        }).DisableAntiforgery().RequireFormBody()
          .RequireStoreWritable();

        // ─── Accept an offer (listing owner) ────────────────────────────
        app.MapPost("/{slug}/offers/{id:guid}/accept",
            async (string slug, Guid id, HttpRequest req, IDocumentStore store, L l, Services.Queries.AccountQueries actorNames,
                   Microsoft.AspNetCore.SignalR.IHubContext<ACommerce.Kit.Realtime.Server.RealtimeHub> hub,
                   ACommerce.Templates.Customer.Marketplace.Services.WebPushService push) =>
        {
            var token = AuthSession.ResolveToken(req, slug);
            var parsed = AuthHandlers.ParseToken(token);
            if (parsed is null) return Results.Redirect(Link(req, slug, $"login"));
            var (acceptorId, tenantSlug, _) = parsed.Value;
            if (tenantSlug != slug) return Results.Redirect(Link(req, slug, $"login"));

            await using var s = store.LightweightSession(slug);
            var offer = await s.Events.AggregateStreamAsync<ACommerce.Kit.Offers.Offer>(id);
            if (offer is null || offer.Status != ACommerce.Kit.Offers.OfferStatus.Pending)
                return Results.Redirect(Link(req, slug, $"listings/{(offer?.ListingId ?? Guid.Empty)}"));

            // مالِك الإعلان فَقَط يَقبَل العَرض — التَّحَقُّق عَبر خاصِّيَّة
            // owner_id المَحفوظَة عِندَ الإنشاء. الـ UI أَيضاً يُخفي زِرّ
            // القَبول عَن غَير المالِك لكِنّ التَّحَقُّق هُنا هو الحاجِز
            // الفِعليّ.
            var listing = await s.Events.AggregateStreamAsync<Listing>(offer.ListingId);
            if (listing is null) return Results.Redirect(Home(req, slug));
            if (!listing.Attributes.TryGetValue("owner_id", out var ownerStr) ||
                ownerStr != acceptorId.ToString())
                return Results.Redirect(Link(req, slug, $"listings/{offer.ListingId}?err=not_owner"));
            // ‏(‏2026-10-29، مُراجَعَةُ تَيّارِ S2 الجَولَة ٢؛ د52 (١)) عَرضُ حِسابٍ حُذِفَ لا يُقبَل — بَعدَ المالِكِ لا قَبلَه (القاعِدَة ٦): الحَذفُ يَسحَبُ المُعَلَّق
            // (`AccountErasure.EraseEvents`)، وهذا لِعَرضٍ سَبَقَ حَذفُه ذلك؛ وإلّا وُلِدَت مُطابَقَةٌ ومُحادَثَةٌ مَعَ حِسابٍ لا وُجودَ لَه.
            if (Services.Identity.AccountErasure.OffererGone(await s.LoadAsync<User>(offer.OffererId)))
                return Results.Redirect(Link(req, slug, $"listings/{offer.ListingId}?err={Services.Identity.AccountErasure.OffererGoneCode}"));
            // ‏(‏2026-10-30، تَدقيقُ الموجَة ١١ CO8) وعَرضٌ انتَهَت مُدَّتُه لا يُقبَل — بَعدَ المالِكِ وقَبلَ أَيِّ كِتابَة؛ وصَفحَتا الإعلانِ و«عُروضي» تَسأَلانِ الدالَّةَ نَفسَها.
            if (ACommerce.Kit.Offers.OfferExpiry.ExpiredAt(offer, DateTime.UtcNow))
                return Results.Redirect(Link(req, slug, $"listings/{offer.ListingId}?err={ACommerce.Kit.Offers.OfferExpiry.Code}"));

            var now = DateTime.UtcNow;
            s.Events.Append(id, new ACommerce.Kit.Offers.OfferAccepted(id, now));

            // اِكتُب ListingMatch لِيَعرِف الواجِهَة أَنّ الإعلان مُتَطابِق.
            s.Store(new ACommerce.Kit.Offers.ListingMatch
            {
                Id = offer.ListingId,
                AcceptedOfferId = id,
                OffererId = offer.OffererId,
                OffererName = offer.OffererName,
                AcceptedPrice = offer.Price,
                OffererLat = offer.Lat,
                OffererLng = offer.Lng,
                MatchedAt = now
            });

            // أَغلِق العُروض الأُخرى عَلى نَفس الإعلان تِلقائيّاً.
            var siblings = await s.Query<ACommerce.Kit.Offers.Offer>()
                .Where(o => o.ListingId == offer.ListingId
                         && o.Id != id
                         && o.Status == ACommerce.Kit.Offers.OfferStatus.Pending)
                .ToListAsync();
            foreach (var sib in siblings)
                s.Events.Append(sib.Id, new ACommerce.Kit.Offers.OfferRejected(sib.Id, now));

            // افتَح مُحادَثَة مُؤَقَّتَة لِلتَنسيق — تَنتَهي بَعد 24 ساعَة.
            // الـ Owner هُنا = المُتَّصِل (مالِك الإعلان)، Partner = مُقَدِّم العَرض.
            var acceptorName = await actorNames.ActorNameAsync(slug, acceptorId) ?? "أنا";
            var conv = new Conversation
            {
                Id = Guid.NewGuid(),
                OwnerId = acceptorId, OwnerName = acceptorName,
                PartnerId = offer.OffererId, PartnerName = offer.OffererName,
                Subject = l.Format("chats.offer.subject", offer.Price),
                ListingId = offer.ListingId,
                LastAt = now,
                ExpiresAt = now.AddHours(24),
                LinkedOfferId = id
            };
            s.Store(conv);

            // إشعار لِلسائِق بِأَنّ عَرضَه قُبِلَ.
            var acceptedNotice = Guid.NewGuid();
            s.Store(new ACommerce.Kit.Notifications.Notification
            {
                Id = acceptedNotice,
                UserId = offer.OffererId,
                Type = "offer_accepted",
                Title = l["notifications.offer_accepted.title"],
                Body  = l.Format("notifications.offer_accepted.body", acceptorName, offer.Price),
                RelatedUrl = $"/{slug}/chats/{conv.Id}",
                At = now
            });

            await s.SaveChangesAsync();
            // أَخطِر السائِق فَوراً — الإشعار + المُحادَثَة ظَهَرا.
            await NudgeAsync(hub, slug, offer.OffererId);
            await push.SendAsync(store, slug, offer.OffererId, acceptedNotice,
                l["notifications.offer_accepted.title"],
                l.Format("notifications.offer_accepted.push_body", acceptorName, offer.Price),
                url: $"/{slug}/chats/{conv.Id}",
                tag: $"offer-{id}");
            return Results.Redirect(Link(req, slug, $"chats/{conv.Id}"));
        }).DisableAntiforgery()
          .RequireStoreWritable();

        // ─── Reject / Withdraw offer ────────────────────────────────────
        app.MapPost("/{slug}/offers/{id:guid}/reject",
            async (string slug, Guid id, HttpRequest req, IDocumentStore store) =>
        {
            var token = AuthSession.ResolveToken(req, slug);
            var parsed = AuthHandlers.ParseToken(token);
            if (parsed is null) return Results.Redirect(Link(req, slug, $"login"));
            var (rejectorId, _, _) = parsed.Value;

            await using var s = store.LightweightSession(slug);
            var offer = await s.Events.AggregateStreamAsync<ACommerce.Kit.Offers.Offer>(id);
            if (offer is null || offer.Status != ACommerce.Kit.Offers.OfferStatus.Pending)
                return Results.Redirect(Home(req, slug));

            // فَقَط مالِك الإعلان يَستَطيع رَفض عَرض (مَن أَرادَ سَحب
            // عَرضِه يَستَخدِم /withdraw).
            var listing = await s.Events.AggregateStreamAsync<Listing>(offer.ListingId);
            if (listing is null ||
                !listing.Attributes.TryGetValue("owner_id", out var ownerStr) ||
                ownerStr != rejectorId.ToString())
                return Results.Redirect(Link(req, slug, $"listings/{offer.ListingId}?err=not_owner"));

            s.Events.Append(id, new ACommerce.Kit.Offers.OfferRejected(id, DateTime.UtcNow));
            await s.SaveChangesAsync();
            return Results.Redirect(Link(req, slug, $"listings/{offer.ListingId}"));
        }).DisableAntiforgery()
          .RequireStoreWritable();

        // ─── Trip lifecycle — driver marks "arrived at pickup" ───────────
        // فَحص قُرب: السائِق يُرسِل مَوقِعَه الحاليّ، نُقارِنه مَع
        // pickup_lat/pickup_lng. لَو > 1 كم يُرفَض الادِّعاء.
        app.MapPost("/{slug}/trips/{listingId:guid}/arrived",
            async (string slug, Guid listingId, HttpRequest req, IDocumentStore store, L l,
                   Microsoft.AspNetCore.SignalR.IHubContext<ACommerce.Kit.Realtime.Server.RealtimeHub> hub,
                   ACommerce.Templates.Customer.Marketplace.Services.WebPushService push) =>
        {
            var token = AuthSession.ResolveToken(req, slug);
            var parsed = AuthHandlers.ParseToken(token);
            if (parsed is null) return Results.Redirect(Link(req, slug, $"login"));
            var (userId, _, _) = parsed.Value;

            _ = double.TryParse(req.Form["lat"].ToString(),
                System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var lat);
            _ = double.TryParse(req.Form["lng"].ToString(),
                System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var lng);
            if (lat == 0 && lng == 0)
                return Results.Redirect(Link(req, slug, $"listings/{listingId}?err=arrived_geo"));

            await using var s = store.LightweightSession(slug);
            var match = await s.LoadAsync<ACommerce.Kit.Offers.ListingMatch>(listingId);
            if (match is null || match.Status != ACommerce.Kit.Offers.TripStatus.Active)
                return Results.Redirect(Link(req, slug, $"listings/{listingId}"));
            if (match.OffererId != userId)
                return Results.Redirect(Link(req, slug, $"listings/{listingId}?err=not_driver"));

            var listing = await s.Events.AggregateStreamAsync<Listing>(listingId);
            if (listing is null) return Results.Redirect(Home(req, slug));

            // قارِن المَسافَة بَين مَوقِع السائِق وَ نُقطَة الانطِلاق.
            if (listing.Attributes.TryGetValue("pickup_lat", out var plat) &&
                listing.Attributes.TryGetValue("pickup_lng", out var plng) &&
                double.TryParse(plat, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var pLat) &&
                double.TryParse(plng, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var pLng))
            {
                var dKm = ACommerce.Kit.Offers.OfferHelpers.DistanceKm(lat, lng, pLat, pLng);
                if (dKm > 1.0)   // عَتَبَة 1 كم — يُمكِن جَعلُها قابِلَة لِلتَكوين
                    return Results.Redirect(
                        Home(req, slug, $"listings/{listingId}?err=too_far&dist={dKm:0.#}"));
            }

            match.ArrivedAt = DateTime.UtcNow;
            match.ArrivedLat = lat;
            match.ArrivedLng = lng;
            s.Store(match);

            // أَخطِر الراكِب — السائِق وَصَل.
            var arrivedNotice = Guid.NewGuid();
            s.Store(new ACommerce.Kit.Notifications.Notification
            {
                Id = arrivedNotice,
                UserId = ParseListingOwnerId(listing) ?? Guid.Empty,
                Type = "driver_arrived",
                Title = l["notifications.driver_arrived.title"],
                Body  = l.Format("notifications.driver_arrived.body", match.OffererName),
                RelatedUrl = $"/{slug}/listings/{listingId}",
                At = DateTime.UtcNow
            });

            await s.SaveChangesAsync();
            var ownerGuid = ParseListingOwnerId(listing);
            if (ownerGuid.HasValue)
            {
                await NudgeAsync(hub, slug, ownerGuid.Value);
                await push.SendAsync(store, slug, ownerGuid.Value, arrivedNotice,
                    l["notifications.driver_arrived.title"],
                    l.Format("notifications.driver_arrived.body", match.OffererName),
                    url: $"/{slug}/listings/{listingId}",
                    tag: $"arrived-{listingId}");
            }
            return Results.Redirect(Link(req, slug, $"listings/{listingId}?trip=arrived"));
        }).DisableAntiforgery().RequireFormBody()
          .RequireStoreWritable();

        // ─── Trip lifecycle — complete / abort ──────────────────────────
        // كِلاهُما عَلى مُستَوى الإعلان (ListingId)، لِأَنّ ListingMatch
        // doc بِالـ Id = ListingId. مَن يُؤَكِّد: owner (الراكِب) أَو
        // offerer (السائِق المَقبول).
        app.MapPost("/{slug}/trips/{listingId:guid}/complete",
            async (string slug, Guid listingId, HttpRequest req, IDocumentStore store) =>
        {
            var token = AuthSession.ResolveToken(req, slug);
            var parsed = AuthHandlers.ParseToken(token);
            if (parsed is null) return Results.Redirect(Link(req, slug, $"login"));
            var (userId, _, _) = parsed.Value;

            await using var s = store.LightweightSession(slug);
            var match = await s.LoadAsync<ACommerce.Kit.Offers.ListingMatch>(listingId);
            if (match is null || match.Status != ACommerce.Kit.Offers.TripStatus.Active)
                return Results.Redirect(Link(req, slug, $"listings/{listingId}"));

            var listing = await s.Events.AggregateStreamAsync<Listing>(listingId);
            var isOwner = listing is not null &&
                          listing.Attributes.TryGetValue("owner_id", out var oid) &&
                          oid == userId.ToString();
            var isOfferer = match.OffererId == userId;
            if (!isOwner && !isOfferer)
                return Results.Redirect(Link(req, slug, $"listings/{listingId}?err=not_party"));

            match.Status = ACommerce.Kit.Offers.TripStatus.Completed;
            match.ResolvedAt = DateTime.UtcNow;
            match.ResolvedBy = isOwner ? "owner" : "offerer";
            s.Store(match);

            // أَنهِ المُحادَثَة المُؤَقَّتَة المُرتَبِطَة بِالعَرض المَقبول.
            var conv = (await s.Query<Conversation>()
                .Where(c => c.LinkedOfferId == match.AcceptedOfferId).ToListAsync())
                .FirstOrDefault();
            if (conv is not null)
            {
                conv.ExpiresAt = DateTime.UtcNow;   // = انتَهَت فَوراً
                s.Store(conv);
            }
            await s.SaveChangesAsync();
            return Results.Redirect(Link(req, slug, $"listings/{listingId}?trip=completed"));
        }).DisableAntiforgery()
          .RequireStoreWritable();

        app.MapPost("/{slug}/trips/{listingId:guid}/abort",
            async (string slug, Guid listingId, HttpRequest req, IDocumentStore store) =>
        {
            var token = AuthSession.ResolveToken(req, slug);
            var parsed = AuthHandlers.ParseToken(token);
            if (parsed is null) return Results.Redirect(Link(req, slug, $"login"));
            var (userId, _, _) = parsed.Value;
            var reason = req.Form["reason"].ToString().Trim();

            await using var s = store.LightweightSession(slug);
            var match = await s.LoadAsync<ACommerce.Kit.Offers.ListingMatch>(listingId);
            if (match is null || match.Status != ACommerce.Kit.Offers.TripStatus.Active)
                return Results.Redirect(Link(req, slug, $"listings/{listingId}"));

            var listing = await s.Events.AggregateStreamAsync<Listing>(listingId);
            var isOwner = listing is not null &&
                          listing.Attributes.TryGetValue("owner_id", out var oid) &&
                          oid == userId.ToString();
            var isOfferer = match.OffererId == userId;
            if (!isOwner && !isOfferer)
                return Results.Redirect(Link(req, slug, $"listings/{listingId}?err=not_party"));

            match.Status = ACommerce.Kit.Offers.TripStatus.Aborted;
            match.ResolvedAt = DateTime.UtcNow;
            match.ResolvedBy = isOwner ? "owner" : "offerer";
            match.AbortReason = string.IsNullOrEmpty(reason) ? null : reason;
            s.Store(match);

            var conv = (await s.Query<Conversation>()
                .Where(c => c.LinkedOfferId == match.AcceptedOfferId).ToListAsync())
                .FirstOrDefault();
            if (conv is not null)
            {
                conv.ExpiresAt = DateTime.UtcNow;
                s.Store(conv);
            }
            await s.SaveChangesAsync();
            return Results.Redirect(Link(req, slug, $"listings/{listingId}?trip=aborted"));
        }).DisableAntiforgery().RequireFormBody()
          .RequireStoreWritable();

        app.MapPost("/{slug}/offers/{id:guid}/withdraw",
            async (string slug, Guid id, HttpRequest req, IDocumentStore store) =>
        {
            var token = AuthSession.ResolveToken(req, slug);
            var parsed = AuthHandlers.ParseToken(token);
            if (parsed is null) return Results.Redirect(Link(req, slug, $"login"));
            var (offererId, _, _) = parsed.Value;

            await using var s = store.LightweightSession(slug);
            var offer = await s.Events.AggregateStreamAsync<ACommerce.Kit.Offers.Offer>(id);
            if (offer is null || offer.Status != ACommerce.Kit.Offers.OfferStatus.Pending)
                return Results.Redirect(Home(req, slug));
            // فَقَط مُقَدِّم العَرض يَسحَب عَرضَه.
            if (offer.OffererId != offererId)
                return Results.Redirect(Link(req, slug, $"me/offers"));
            s.Events.Append(id, new ACommerce.Kit.Offers.OfferWithdrawn(id, DateTime.UtcNow));
            await s.SaveChangesAsync();
            return Results.Redirect(Link(req, slug, $"me/offers"));
        }).DisableAntiforgery()
          .RequireStoreWritable();

        // ─── PWA — Service Worker على الجَذر ──────────────────────────
        // الـ wwwroot لِلمَكتَبَة يُقَدَّم تَحت /_content/<lib>/، لكِنّ SW
        // scope مَحدود تَحت مَسار المَلَفّ نَفسه. فَلِيَستَطيع تَسجيله بِـ
        // scope /{slug}/ يَجِب تَقديمه مِن جَذر المَوقِع.
        // نَستَخدِم WebRootFileProvider الَّذي يَجمَع static assets كُلّ
        // المَكتَبات؛ ابحَث أَوَّلاً في /sw.js لِلتَطبيق المُستَهلِك (تَجاوُز
        // اختِياريّ)، ثُمَّ في /_content/<this-lib>/sw.js.
        app.MapGet("/sw.js", (HttpResponse res, Microsoft.AspNetCore.Hosting.IWebHostEnvironment env) =>
        {
            var fp = env.WebRootFileProvider;
            var candidates = new[]
            {
                "/sw.js",
                "/_content/ACommerce.Templates.Customer.Marketplace/sw.js"
            };
            foreach (var path in candidates)
            {
                var fi = fp.GetFileInfo(path);
                if (fi.Exists)
                {
                    using var s = fi.CreateReadStream();
                    using var ms = new MemoryStream();
                    s.CopyTo(ms);
                    // Service-Worker-Allowed يُوَسِّع الـ scope المَسموح بِه
                    // فَوق مَسار المَلَفّ — نَسمَح بِالجَذر "/".
                    res.Headers["Service-Worker-Allowed"] = "/";
                    return Results.File(ms.ToArray(), "application/javascript",
                        lastModified: fi.LastModified);
                }
            }
            return Results.NotFound();
        });

        // offline.html عَلى الجَذر أَيضاً (لِيَستَطيع SW الوُصول إلَيها).
        app.MapGet("/offline.html", (Microsoft.AspNetCore.Hosting.IWebHostEnvironment env) =>
        {
            var fp = env.WebRootFileProvider;
            foreach (var path in new[] { "/offline.html",
                "/_content/ACommerce.Templates.Customer.Marketplace/offline.html" })
            {
                var fi = fp.GetFileInfo(path);
                if (fi.Exists)
                {
                    using var s = fi.CreateReadStream();
                    using var ms = new MemoryStream();
                    s.CopyTo(ms);
                    return Results.File(ms.ToArray(), "text/html; charset=utf-8");
                }
            }
            return Results.NotFound();
        });

        // ─── PWA — manifest + icons لِكُلّ تَطبيق فَرعيّ ──────────────────
        // كُلّ (slug, role) لَه manifest مُستَقِلّ بِاسم وَلَون وَأَيقونَة
        // مُلائِمَة. الـ scope يُحدِّد حَدّ الـ PWA — تَنَقُّل المُستَخدِم
        // خارِجَه يَفتَحه المُتَصَفِّح كَ صَفحَة عاديَّة. لِمَتاجِر بِلا
        // أَدوار (ashare/ejar) نَعرِض manifest عَلى /{slug} بِلا role.
        // ‏(‏2026-11-07، ADR-050 §٩ المَرحَلَةُ الثانِيَة · W13-4·C2b·2 — يُلحَقُ ولا يُعادُ حَرفٌ فَوقَه) والبَيانُ يَتبَعُ المُضيفَ الَّذي يُطلَبُ عَلَيه —
        // `PwaManifestDecision.AppBase`: عَلى مُضيفِ المَتجَرِ `/` و`/r/{role}/`، وفي وَضعِ المَسارِ كَما كان (`LivePwaManifestCharacterizationTests`).
        app.MapGet("/api/{slug}/manifest.json", async (
            string slug, HttpRequest req, IDocumentStore store) =>
            await BuildManifestAsync(slug, role: null, store, Services.Ux.StoreUrl.ViewOf(req.HttpContext)));

        app.MapGet("/api/{slug}/r/{role}/manifest.json", async (
            string slug, string role, HttpRequest req, IDocumentStore store) =>
            await BuildManifestAsync(slug, role, store, Services.Ux.StoreUrl.ViewOf(req.HttpContext)));

        // أَيقونَة تِلقائيَّة SVG — تَستَخدِم لَون المَتجَر + الحَرف الأَوَّل
        // مِن اسم الدَور (أَو إيموجي الدَور إن كانَ مَضبوطاً). إذا كانَ
        // المُصَمِّم رَفَعَ أَيقونَة مُخَصَّصَة (Role.PwaIconUrl) نُحَوِّل لَها.
        app.MapGet("/api/{slug}/icon.svg", async (
            string slug, IDocumentStore store, HttpResponse res) =>
            await BuildIconAsync(slug, role: null, store, res));

        app.MapGet("/api/{slug}/r/{role}/icon.svg", async (
            string slug, string role, IDocumentStore store, HttpResponse res) =>
            await BuildIconAsync(slug, role, store, res));

        // أَيقونَة PNG بِمَقاسَي التَثبيت — Chrome/Android يَطلُبُ 192 و512
        // نُقَطِيَّتَين لِيَعتَبِرَ التَطبيق قابِلاً لِلتَّثبيت.
        app.MapGet("/api/{slug}/icon-{size:int}.png", async (
            string slug, int size, IDocumentStore store, HttpResponse res) =>
            await BuildIconPngAsync(slug, role: null, size, store, res));

        app.MapGet("/api/{slug}/r/{role}/icon-{size:int}.png", async (
            string slug, string role, int size, IDocumentStore store, HttpResponse res) =>
            await BuildIconPngAsync(slug, role, size, store, res));

        // ─── بِطاقَة المُشارَكَة — PNG نُقَطِيّ ──────────────────────────
        // أَيقونَة الـ PWA أَعلاه SVG، وأَكثَر مِنَصّات المُشارَكَة
        // (واتساب، فيسبوك، تويتر، لينكدإن) تَرفُض SVG في og:image فَتَعرِض
        // الرابِط بِلا صورَة. هذه النُقطَة تُعطي نَفس الهُوِيَّة نُقَطِيَّةً
        // بِالمَقاس العُرفيّ 1200×630، بِلا أَيّ حُزمَة رُسوم (المُرَمِّز
        // في ACommerce.Kit.Tenants.Png فَوق ZLibStream المَكتَبيّ).
        app.MapGet("/api/{slug}/og.png", async (
            string slug, IDocumentStore store) =>
        {
            await using var s = store.QuerySession();
            var tenant = await s.LoadAsync<ACommerce.Kit.Tenants.Tenant>(slug);
            if (tenant is null) return Results.NotFound();

            var png = ACommerce.Kit.Tenants.SocialCard.RenderPng(tenant.BrandColor);
            // الرَسم حَتميّ مِن لَون واحِد، فَالكاش الطَويل آمِن: تَغيير
            // لَون المَتجَر نادِر، وزَواحِف المُشارَكَة تُعيد الجَلب بِنَفسِها.
            return Results.File(png, "image/png", lastModified: null, entityTag: null);
        });

        // ─── PWA — VAPID public key (لِـ JS لِبَناء PushSubscription) ─────
        // الـ public key لَيس سِرّاً — يَكفي أَن يَكون مُتاحاً لِأَيّ client.
        // الـ private key يَبقى فَقَط في السيرفر.
        app.MapGet("/api/push/vapid-key",
            (ACommerce.Templates.Customer.Marketplace.Services.WebPushService push)
                => Results.Text(push.PublicKey, "text/plain"));

        // ─── PWA — Web Push subscribe endpoint ───────────────────────────
        // الـ client (sw.js) يَستَلِم رِسالَة Push مِن السيرفر. هذا الـ
        // endpoint يَحفَظ subscription المُستَخدِم لِيَستَطيع السيرفر
        // إرسال push لاحِقاً.
        app.MapPost("/api/{slug}/push/subscribe",
            async (string slug, HttpRequest req, IDocumentStore store) =>
        {
            // مَسار الـ push تَحتَ /api/{slug}/… — بادِئَتُه "api" فَـ
            // ExtractRoleFromPath تُعيد null دائِماً هُنا، وَالسُقوط اليَدَويّ
            // القَديم عَلى الدَور كانَ مَيتاً. ResolveToken يُغَطّيه: عامّ ثُمَّ
            // أَيّ دَور.
            var token = AuthSession.ResolveToken(req, slug);
            var parsed = AuthHandlers.ParseToken(token);
            if (parsed is null) return Results.Unauthorized();
            var (userId, _, _) = parsed.Value;

            // ‏(‏2026-10-24، تَدقيقُ الإطلاق lens-security-12) كانَ الشَرطُ «عُنوانٌ غَيرُ فارِغ» وَحدَه — فَأَيُّ عُنوانٍ يُحفَظُ ويَطرُقُه الخادِمُ
            // بِـPOST، والقائِمَةُ بِلا حَدّ. ما يُقبَلُ قَرارُ `PushSubscriptionDoor` (‏https عَلى مُضيفي خِدماتِ الإشعار، ومَفتاحا المُتَصَفِّح)، وحَقلٌ
            // ناقِصٌ ‏400 لا ‏500؛ و`Keep` يَحِلُّ مَحَلَّ صَفِّ الجِهازِ نَفسِه ويُبقي الأَحدَث.
            var sub = await Services.PushSubscriptionDoor.ReadAsync(req.Body, DateTime.UtcNow);
            if (sub is null) return Results.BadRequest();

            // ‏(‏2026-10-29، G-1) يُنادى في كُلِّ صَفحَة، وكانَ حِفظُه الكامِلُ يُعيدُ إصدارَ جَلسَةٍ رُفِعَ بَينَ قِراءَتِه وحِفظِه — والآن الاشتِراكُ
            // وَحدَه عَلى قِراءَةٍ جَديدَة، ويُعادُ مَرَّةً إن سَبَقَه كاتِب.
            // ‏(‏2026-10-30، مُراجَعَةُ الموجَة ١١ لِلمَسار F1) والجَلسَةُ تُسأَلُ عَلى القِراءَةِ الجَديدَةِ (`StillOpen`) — كانَ طَلَبٌ عَبَرَ البَوّابَةَ قَبلَ
            // «اخرج من كل الأجهزة» وقَرَأَ بَعدَه يَكتُبُ عُنوانَ السارِقِ عَلى الحِسابِ المَرفوع؛ والجَلسَةُ المُغلَقَةُ ‏401 كَالرَمزِ الغائِب.
            var saved = await AccountWrites.UpdateAsync<User>(store, slug, userId, user =>
            {
                Services.PushSubscriptionDoor.Keep(user.PushSubscriptions, sub);
                return true;
            }, admit: u => Services.SessionVersionGate.StillOpen(u, token));
            if (saved is null) return Results.Unauthorized();
            return Results.Ok();
        }).DisableAntiforgery();

        // ─── Terms acceptance — Phase 2 demo: command + pipeline pattern ───
        // الـ adapter يَجمَع المُدخَلات مِن HTTP، يُنشِئ command، يُمَرِّره
        // لِلـ pipeline. الـ pipeline يَفحَص IRequireAuth + IRequireTenant
        // ثُمَّ يَستَدعي الـ handler. لا boilerplate cookie هُنا.
        app.MapPost("/{slug}/terms/accept", async (
            string slug, HttpRequest req, HttpContext http,
            Gates.GatePipeline pipeline, Commands.AcceptTermsHandler handler) =>
        {
            var userId = http.UserId();
            var role   = http.Role();
            // ‏(‏2026-11-07، مُراجَعَةُ C2b الجَولَةُ الأُولى · C2b-P-01) تَحويلاتُ هذا البابِ الثَلاثَةُ عَلى المُضيفِ الَّذي يَخدِمُ الطَلَب (`StoreUrl.For` — ADR-050 §١٤)
            // لا رابِطُ تَنَقُّل (`LinkFor`): القَبولُ يُرسَلُ مِن صَفحَةِ الشُروطِ عَلى المُضيفِ الَّذي يَحمِلُ الجَلسَة، وما بَعدَه هُناك.
            // نَفس القَرار الواحِد — كانَ StartsWith("/") وَحدَه هُنا أَيضاً.
            var returnUrl = Services.LocalRedirect.Resolve(
                req.Query["returnUrl"].ToString(), Services.Ux.StoreUrl.For(Services.Ux.StoreUrl.ViewOf(http), slug, role, ""));

            var cmd = new Commands.AcceptTermsCommand(userId, slug, TermsPolicy.CurrentVersion);
            // ‏(‏2026-10-30، الموجَة ١٢ F1 البَند ٦) قَبولُ الشُروطِ سِجِلٌّ يَبقى بَعدَ الجَلسَة — فَيُكتَبُ مِن جَلسَةٍ مَفتوحَةٍ عَلى القِراءَةِ الجَديدَةِ وَحدَها.
            var token = AuthSession.ResolveToken(req, slug);
            bool accepted;
            try
            {
                accepted = await pipeline.ExecuteAsync(cmd, () => handler.HandleAsync(cmd, admit: u => Services.SessionVersionGate.StillOpen(u, token)));
            }
            catch (Gates.GateDeniedException ex)
            {
                return Results.Redirect(Services.Ux.StoreUrl.For(Services.Ux.StoreUrl.ViewOf(http), slug, role, $"login?err={ex.GateName}"));
            }
            if (!accepted) return Results.Redirect(Services.Ux.StoreUrl.For(Services.Ux.StoreUrl.ViewOf(http), slug, role, "login?err=auth"));
            return Results.Redirect(returnUrl);
        }).DisableAntiforgery().RequireAuth();

        // ─── Live unread counts — polled by JS in App.razor كُلّ ٢٠ ث ─────
        // يُحَدِّث الـ badges في الـ nav بِلا إعادَة تَحميل. مَنطِق العَدّ:
        //   - الرَسائِل: عَدَد المُحادَثات الَّتي فيها OwnerUnread/PartnerUnread
        //     لِلطَّرَف الَّذي = userId. الرَسائِل الَّتي أَرسَلَها المُستَخدِم
        //     لا تُحسَب لِأَنّ /send يَزيد عَدّاد الطَّرَف الآخَر فَقَط.
        //   - الإشعارات: عَدَد Notification بِـ IsRead=false.
        app.MapGet("/api/{slug}/unread-counts",
            async (string slug, HttpRequest req, IDocumentStore store) =>
        {
            var token = AuthSession.ResolveToken(req, slug);
            var parsed = AuthHandlers.ParseToken(token);
            if (parsed is null) return Results.Json(new { messages = 0, notifications = 0 });
            var (userId, tenantSlug, _) = parsed.Value;
            if (tenantSlug != slug) return Results.Json(new { messages = 0, notifications = 0 });

            await using var s = store.QuerySession(slug);
            var convs = await s.Query<Conversation>()
                .Where(c => c.OwnerId == userId || c.PartnerId == userId).ToListAsync();
            var messages = convs.Count(c =>
                (c.OwnerId == userId && c.OwnerUnread > 0) ||
                (c.PartnerId == userId && c.PartnerUnread > 0));
            var notifications = await s.Query<ACommerce.Kit.Notifications.Notification>()
                .CountAsync(n => n.UserId == userId && !n.IsRead);
            return Results.Json(new { messages, notifications });
        });

        // ─── Save driver area (anchor + radius) ─────────────────────────
        app.MapPost("/{slug}/me/area/save",
            async (string slug, HttpRequest req, IDocumentStore store) =>
        {
            var token = AuthSession.ResolveToken(req, slug);
            var parsed = AuthHandlers.ParseToken(token);
            if (parsed is null) return Results.Redirect(Link(req, slug, $"login"));
            var (userId, _, _) = parsed.Value;

            _ = double.TryParse(req.Form["anchor_lat"].ToString(),
                System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var lat);
            _ = double.TryParse(req.Form["anchor_lng"].ToString(),
                System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var lng);
            _ = int.TryParse(req.Form["radius"].ToString(), out var radius);
            if (radius < 0) radius = 0;
            if (radius > 500) radius = 500;

            // ‏(‏2026-10-29، G-1) المِنطَقَةُ وَحدَها عَلى قِراءَةٍ جَديدَة، ويُعادُ تَطبيقُها مَرَّةً إن سَبَقَه كاتِب.
            var user = await AccountWrites.UpdateAsync<User>(store, slug, userId, u =>
            {
                u.AnchorLat = lat;
                u.AnchorLng = lng;
                u.RadiusKm  = radius;
                u.UpdatedAt = DateTime.UtcNow;
                return true;
            }, admit: u => Services.SessionVersionGate.StillOpen(u, token));
            if (user is null) return Results.Redirect(Link(req, slug, $"me"));
            return Results.Redirect(Link(req, slug, $"me/area?saved=1"));
        }).DisableAntiforgery().RequireFormBody()
          .RequireStoreWritable();

        // ─── Start direct chat with another user ────────────────────────
        // مُستَهلِكان: صَفحَةُ /{slug}/drivers — مَولِدُه — (العَميل يَفتَح مُحادَثَة
        // مُباشَرَة مَع سائِق بِلا حاجَة لِنَشر طَلَب مِشوار)، وزِرُّ «تَواصَل مَع
        // البائِع» عَلى صَفحَةِ الصَفقَة `MyDealDetail.razor` (‏S1·٧). كانَ يُسقِطُ
        // كُلَّ فَشَلٍ عَلى `/drivers` — فَمُشتَرٍ حُذِفَ حِسابُ بائِعِه يُقذَفُ إلى
        // صَفحَةِ السائِقينَ بِلا كَلِمَة. فَصارَ يَقرَأُ مَنشَأَه مِن `returnUrl`
        // (بِـ`LocalRedirect.Resolve` القائِمَة — القاعِدَة ٨ — وإلّا مَسقَطُ الرَأس)
        // ويَعودُ إلَيه عِندَ الطَرَفِ المَحذوفِ بِرَمزِه (`ChatStartReturn.Failure`).
        // ‏(‏2026-10-30، الموجَة ١٢ F2 · ٥؛ تَوصيفُه 9dc8354) **وكانَ ذلك كاذِباً لِلمَحذوفِ بِالحَذف**: السُؤالُ كانَ `partner is null`، والحَذفُ يُبقي الوَثيقَةَ
        // بِـ`DeletedAt` (`AccountDeletion.Erase`) فَتُفتَحُ المُحادَثَةُ مَعَه. فَصارَ يَسأَلُ `AccountErasure.PartnerGone` — غائِبٌ أَو مَحذوف — قَبلَ أَيِّ قِراءَةٍ أُخرى.
        app.MapPost("/{slug}/users/{userId:guid}/chat",
            async (string slug, Guid userId, HttpRequest req, IDocumentStore store, L l, Services.Queries.AccountQueries actorNames) =>
        {
            var origin = Services.LocalRedirect.Resolve(req.Form["returnUrl"].ToString(), Link(req, slug, $"drivers"));
            var token = AuthSession.ResolveToken(req, slug);
            var parsed = AuthHandlers.ParseToken(token);
            if (parsed is null) return Results.Redirect(Link(req, slug, Services.ChatStartReturn.Login(origin)));
            var (meId, tenantSlug, _) = parsed.Value;
            if (tenantSlug != slug) return Results.Redirect(Link(req, slug, $"login"));
            if (meId == userId) return Results.Redirect(origin);
            var meName = await actorNames.ActorNameAsync(slug, meId) ?? "أنا";

            await using var s = store.LightweightSession(slug);
            var partner = await s.LoadAsync<User>(userId);
            if (Services.Identity.AccountErasure.PartnerGone(partner)) return Results.Redirect(Services.ChatStartReturn.Failure(origin, Services.ChatStartReturn.PartnerMissing));

            // ابحَث عَن مُحادَثَة قائِمَة بَين الاثنَين (بِلا ListingId).
            var existing = (await s.Query<Conversation>()
                .Where(c => c.ListingId == null &&
                            ((c.OwnerId == meId && c.PartnerId == userId) ||
                             (c.OwnerId == userId && c.PartnerId == meId)))
                .ToListAsync()).FirstOrDefault();
            if (existing is not null)
                return Results.Redirect(Link(req, slug, $"chats/{existing.Id}"));

            // ‏(‏2026-10-30، تَدقيقُ الموجَة ١١ B-PRIV-3؛ د40 «ج») واسمُ الطَرَفِ بِالقاعِدَةِ الَّتي يُكتَبُ بِها كُلُّ اسمِ فاعِل — اسمُ النَشاطِ حَيثُ وُجِد (`ActorName.Of`)
            // كَـ`meName` أَعلاه — وكانَ `partner.FullName` فَيَظهَرُ البائِعُ «عُضو جَديد» في المُحادَثَةِ الَّتي تُفتَحُ مِن صَفحَةِ الصَفقَة.
            var conv = new Conversation
            {
                Id = Guid.NewGuid(),
                OwnerId = meId, OwnerName = meName,
                PartnerId = partner.Id, PartnerName = Services.Queries.ActorName.Of(partner),
                Subject = l.Format("chats.direct.subject", Services.Queries.ActorName.Of(partner)),
                ListingId = null,
                LastAt = DateTime.UtcNow,
                // مُحادَثَة عامَّة بِلا TTL — لَيسَت مُؤَقَّتَة كَالمَشوار.
                ExpiresAt = null
            };
            s.Store(conv);
            await s.SaveChangesAsync();
            return Results.Redirect(Link(req, slug, $"chats/{conv.Id}"));
        }).DisableAntiforgery().RequireFormBody()
          .RequireStoreWritable();

        // ─── تَعليمُ مُحادَثَةٍ مَقروءَة — أَمرٌ صَريح لا أَثَرٌ في عَرض ──
        // كانَ هذا التَصفيرُ يَقَع داخِلَ `ChatRoom.razor` في طَلَب `GET`:
        // كِتابَةٌ خارِجَ المُعامَلَة وخارِجَ الصُندوق الصادِر، **ويَرفَعُها
        // كُلُّ مَن يَفتَح الصَفحَة بِلا قِراءَة** — زاحِفٌ أَو جالِبٌ
        // مُسبَق أَو أَداةُ تَحَقُّقٍ بَصَريّ. وصارَ نُقطَةً يُنادِيها
        // العَميلُ **بَعدَ** التَصيير (`realtime-nav.js`).
        //
        // و`RequireAuthApi` لا `RequireAuth`: المُنادي `fetch` لا نَموذَج،
        // فَالرَدُّ ‏401 أَصدَقُ مِن تَحويلٍ إلى صَفحَة دُخول لا يَراها أَحَد.
        app.MapPost("/{slug}/chats/{conversationId:guid}/read",
            async (string slug, Guid conversationId, HttpContext http,
                   IDocumentStore store) =>
        {
            var userId = http.UserId();

            await using var s = store.LightweightSession(slug);
            var conv = await s.LoadAsync<Conversation>(conversationId);
            if (conv is null) return Results.NotFound();
            if (conv.OwnerId != userId && conv.PartnerId != userId) return Forbidden();

            // نَفسُ الشَرطَين حَرفاً كَما كانا في الصَفحَة — والإيداعُ
            // مَشروطٌ بِتَبَدُّلٍ فِعليّ، فَنِداءٌ مُكَرَّرٌ لا يَكتُب.
            var changed = false;
            if (conv.OwnerId   == userId && conv.OwnerUnread   > 0) { conv.OwnerUnread   = 0; changed = true; }
            if (conv.PartnerId == userId && conv.PartnerUnread > 0) { conv.PartnerUnread = 0; changed = true; }
            if (changed) { s.Store(conv); await s.SaveChangesAsync(); }
            return Results.NoContent();
        }).DisableAntiforgery().RequireAuthApi();

        // ─── تَعليمُ الإشعارات مَقروءَة — أَمرٌ صَريح لا أَثَرٌ في عَرض ──
        // نَفسُ عِلَّةِ نُقطَةِ المُحادَثَة أَعلاه. و**نَفسُ الخَمسين
        // حَرفاً**: تُقرَأ بِنَفس التَرتيب والسَقف الَّذي تَعرِضُه
        // الصَفحَة، فَما يُعَلَّم مَقروءاً هُوَ بِالضَبط ما رَآه
        // صاحِبُه — لا كُلُّ ما في المَخزَن.
        app.MapPost("/{slug}/notifications/read",
            async (string slug, HttpContext http, IDocumentStore store) =>
        {
            var userId = http.UserId();

            await using var s = store.LightweightSession(slug);
            var shown = await s.Query<ACommerce.Kit.Notifications.Notification>()
                .Where(n => n.UserId == userId)
                .OrderByDescending(n => n.At).Take(50).ToListAsync();

            var unread = shown.Where(n => !n.IsRead).ToList();
            if (unread.Count == 0) return Results.NoContent();

            foreach (var n in unread) { n.IsRead = true; s.Store(n); }
            await s.SaveChangesAsync();
            return Results.NoContent();
        }).DisableAntiforgery().RequireAuthApi();

        // ─── Send chat message — gates: auth + terms ─────────────────────
        // boilerplate التَّوثيق المُتَكَرِّر استُبدِل بِـ .RequireAuth().RequireTerms()
        // — الـ filter يَكتُب userId إلى HttpContext.Items وَنَقرَأها هُنا.
        app.MapPost("/{slug}/chats/{conversationId:guid}/send",
            async (string slug, Guid conversationId, HttpContext http, HttpRequest req,
                   IDocumentStore store, L l,
                   Microsoft.AspNetCore.SignalR.IHubContext<ACommerce.Kit.Realtime.Server.RealtimeHub> hub,
                   ACommerce.Templates.Customer.Marketplace.Services.WebPushService push) =>
        {
            var userId = http.UserId();

            var body = req.Form["body"].ToString().Trim();
            if (string.IsNullOrEmpty(body)) return Results.Redirect(Link(req, slug, $"chats/{conversationId}"));

            await using var s = store.LightweightSession(slug);
            var conv = await s.LoadAsync<Conversation>(conversationId);
            if (conv is null) return Results.Redirect(Link(req, slug, $"chats"));
            if (conv.OwnerId != userId && conv.PartnerId != userId) return Forbidden();
            if (conv.IsExpired) return Results.Redirect(Link(req, slug, $"chats/{conversationId}?err=expired"));
            // ‏(‏2026-10-30، الموجَة ١٢ F2 · ٥؛ تَوصيفُه da21e91) الطَرَفُ الآخَرُ غائِبٌ أَو أَغلَقَ حِسابَه (`AccountErasure.PartnerGone`) — يُرَدُّ قَبلَ الرِسالَةِ والإشعار،
            // وكانَ يُحفَظانِ ويَصِلُ الإشعارُ حِساباً مَمحُوّاً. والغُرفَةُ لا تَرسُمُ الاستِمارَةَ لَه بِالسُؤالِ نَفسِه.
            var recipientId = userId == conv.OwnerId ? conv.PartnerId : conv.OwnerId;
            if (Services.Identity.AccountErasure.PartnerGone(await s.LoadAsync<User>(recipientId))) return Results.Redirect(Link(req, slug, $"chats/{conversationId}?err={Services.ChatStartReturn.PartnerMissing}"));

            var msg = new Message
            {
                Id = Guid.NewGuid(), ConversationId = conversationId,
                SenderId = userId, Body = body, SentAt = DateTime.UtcNow
            };
            // ‏(‏2026-11-12، W13-6·٩ — تَوصيفُه 09859e2) `Insert` لا `Store`: الرِسالَةُ تولَدُ هُنا بِمُعَرِّفٍ جَديدٍ في كُلِّ إرسال، وعَدُّها (`chat.message`)
            // يَقرَأُ وِلادَتَها مِن `Inserts` وَحدَها — و`Store` إدراجٌ-أَو-تَحديثٌ لا يُمَيِّزُها. وما يَكتُبُه البابُ بِحَرفِه (التَوصيفُ أَخضَرُ بِلا مَسّ).
            s.Insert(msg);
            conv.LastMessage = body.Length > 100 ? body[..100] : body;
            conv.LastAt = msg.SentAt;
            // أَنشِئ إشعاراً لِلطَّرَف الآخَر — يَظهَر في /notifications +
            // عَلى جَرَس الـ topnav. تَحَقُّق سَريع: لا تُكَرِّر إشعاراً عَلى
            // نَفس المُحادَثَة في آخِر ٣٠ ثانِيَة لِتَفادي السپام لَو أَرسَل
            // المُستَخدِم رَسائِل مُتَتالِيَة.
            var senderName  = userId == conv.OwnerId ? conv.OwnerName  : conv.PartnerName;
            // ‏(‏2026-10-30، الموجَة ١٢ F2 · ٥؛ تَوصيفُه 9dc8354) الحَدُّ بِلا `Kind=Utc` (`ModelCallRecord.Instant`): Marten يُقارِنُ `At` عَموداً بِلا مِنطَقَة، وكانَ Npgsql
            // يَرُدُّ `DateTime.UtcNow…` فَيَرمي البابُ قَبلَ أَيِّ حِفظٍ لِكُلِّ رِسالَة.
            var since = Services.Metering.ModelCallRecord.Instant(DateTime.UtcNow.AddSeconds(-30));
            var hasRecent = await s.Query<ACommerce.Kit.Notifications.Notification>()
                .AnyAsync(n => n.UserId == recipientId &&
                               n.Type == "chat_message" &&
                               n.RelatedUrl == $"/{slug}/chats/{conversationId}" &&
                               n.At > since);
            var chatNotice = Guid.NewGuid();
            if (!hasRecent)
            {
                s.Store(new ACommerce.Kit.Notifications.Notification
                {
                    Id = chatNotice,
                    UserId = recipientId,
                    Type = "chat_message",
                    Title = l.Format("notifications.chat_message.title", senderName),
                    Body = conv.LastMessage ?? "—",
                    RelatedUrl = $"/{slug}/chats/{conversationId}",
                    At = msg.SentAt
                });
            }
            if (userId == conv.OwnerId) conv.PartnerUnread++;
            else if (userId == conv.PartnerId) conv.OwnerUnread++;
            s.Store(conv);
            await s.SaveChangesAsync();
            await NudgeAsync(hub, slug, recipientId);
            if (!hasRecent)
                await push.SendAsync(store, slug, recipientId, chatNotice,
                    l.Format("notifications.chat_message.title", senderName),
                    conv.LastMessage ?? "—",
                    url: $"/{slug}/chats/{conversationId}",
                    tag: $"chat-{conversationId}");
            return Results.Redirect(Link(req, slug, $"chats/{conversationId}"));
        }).DisableAntiforgery().RequireFormBody().RequireAuth().RequireTerms()
          .RequireStoreWritable();

        // ─── Admin: create tenant ───────────────────────────────────────
        // نَموذَج SSR على /admin/tenants/new يُرسِل لِهُنا. عَلى الفَشَل نُعيد
        // إلى نَفس الصَفحَة مَع ?err=X و القِيَم المُدخَلَة لِيَحفَظها الـ form.
        app.MapPost("/admin/tenants/create",
            async (HttpRequest req, IDocumentStore store,
                   Services.Incubator.StudioAuth auth) =>
        {
            // التَّخويل قَبل قِراءَة الحُقول: كانَ الطَّلَب المَجهول يَصِل
            // إلى الفَلتَرَة فَيَرتَدّ بِـ 302 عَن حَقل ناقِص — فَبَدا
            // مَحروساً وَهُوَ مَكشوف. بِجِسم صَحيح كانَ يُنشِئ مُستَأجِراً.
            var creator = await Services.PlatformAdminGuard.EvaluateAsync(store, auth);
            if (!creator.Allowed)
                return Forbidden();

            var f = req.Form;
            var slug    = f["slug"].ToString().Trim().ToLowerInvariant();
            var name    = f["name"].ToString().Trim();
            var tagline = f["tagline"].ToString().Trim();
            var color   = f["color"].ToString().Trim();
            var city    = f["city"].ToString().Trim();
            var channel = f["channel"].ToString().Trim();
            channel = AuthChannels.IsSupported(channel) ? channel : AuthChannels.Email;
            var catsRaw = f["categories"].ToString();

            // ── سَلاسِل الإعادَة في حالَة الخَطَأ ──
            // ‏(‏2026-11-07، مُراجَعَةُ عَدَساتِ C1 الجَولَةُ الثانِيَة · W13-1·SEC2-C1-2 — يُلحَقُ ولا يُعادُ حَرفٌ فَوقَه) وما فاتَ حَدَّه يَعودُ فارِغاً — كَـ`StudioStoreCreate.Refused`:
            // نَسخُه يَجعَلُ العُنوانَ بِطولِه فَيَضيعُ `Location`؛ وما في حَدِّه يُنسَخُ بِحَرفِه كَما كان.
            static string Within(string v, int max) => v.Length <= max ? v : "";
            string Back(string err) => "/admin/tenants/new" + "?err=" + err
                + "&slug="     + Uri.EscapeDataString(slug)
                + "&name="     + Uri.EscapeDataString(Within(name, Services.Incubator.StudioStoreCreate.NameMax))
                + "&tagline="  + Uri.EscapeDataString(Within(tagline, Services.Incubator.StudioStoreCreate.TagLineMax))
                + "&color="    + Uri.EscapeDataString(color)
                + "&city="     + Uri.EscapeDataString(Within(city, Services.Incubator.StudioStoreCreate.CityMax))
                + "&channel="  + Uri.EscapeDataString(channel)
                + "&categories=" + Uri.EscapeDataString(catsRaw);

            // ── فَلتَرَة ──
            // ‏(‏2026-11-07، مُراجَعَةُ عَدَساتِ C1 · W13-1·SEC-C1-2 — يُلحَقُ ولا يُعادُ حَرفٌ فَوقَه) بِشَكلِ المُعَرِّفِ الواحِد (`SlugRefusal`): كانَ
            // `^[a-z0-9_-]+$` بِلا قائِمَةِ مَحجوز، فَيَقبَلُ `_studio` و`_platform` (أَقسامَ القاعِدَة) و`pricing`. والفارِغُ والشَكلُ رَمزُهُما القائِمُ هُنا.
            if (Services.Incubator.TenantFromAnalysisFactory.SlugRefusal(slug) is { } slugRefused)
                return Results.Redirect(Back(slugRefused == Services.Incubator.TenantFromAnalysisFactory.SlugReserved ? slugRefused : "slug_required"));
            if (string.IsNullOrEmpty(name))   return Results.Redirect(Back("name_required"));
            if (!System.Text.RegularExpressions.Regex.IsMatch(color, "^#[0-9A-Fa-f]{6}$"))
                return Results.Redirect(Back("color_invalid"));
            // ‏(‏2026-11-07، W13-1·SEC2-C1-2) حُدودُ الاستِمارَةِ في الخادِمِ بِأَرقامِ بابِ الإنشاءِ نَفسِها — كانَت في المُتَصَفِّحِ وَحدَه.
            if (Services.Incubator.StudioStoreCreate.LengthRefusal(name, tagline, city) is { } tooLong)
                return Results.Redirect(Back(tooLong));

            // ── الفِئات: كُلّ صَفّ "slug | label | icon | kind" — بِالمُحَلِّلِ المُشتَرَكِ نَفسِه ──
            // (‏2026-10-29، قَرارُ المالِك د25 (٢-أ)): كانَت تُحَلَّلُ هُنا في الجِسمِ بِأَربَعَةِ فُروقٍ عَن
            // `CategoriesSaveService.Parse` (الأَيقونَةُ 🏠، وعَمودُ أَيقونَةٍ فارِغٌ يُكتَبُ فارِغاً، وسَطرُ المَسافاتِ يُرَدّ، ورَمزا
            // `bad_categories`/`no_categories`) — فَمُصادِقُ قيَمِ التَجميعِ لا يَبلُغُها. صارَت تَمُرُّ بِه، فَالكُتّابُ الثَلاثَةُ واحِد.
            var (categories, catsCode) = CategoriesSaveService.Parse(catsRaw);
            if (catsCode is not null) return Results.Redirect(Back(catsCode));

            // ── تَحَقُّق مِن عَدَم تَكرار الـ slug ──
            await using var s = store.LightweightSession();
            var existing = await s.LoadAsync<ACommerce.Kit.Tenants.Tenant>(slug);
            if (existing is not null) return Results.Redirect(Back("slug_taken"));
            // ‏(‏2026-11-07، W13-4·C2b·4) ومُضيفُ دَورٍ مُمكِنٍ لَه اسمُ مَتجَرٍ قائِم — الرَمزُ نَفسُه (`RoleHostCollision`).
            if (await Services.TenantConfig.RoleHostCollision.FirstTakenForNewStoreAsync(s, slug) is not null) return Results.Redirect(Back("slug_taken"));

            // ── إنشاء ──
            // ‏(‏2026-11-07، مُراجَعَةُ C1 · W13-1·F2) إدراجٌ لا upsert: مُشرِفانِ بِمُعَرِّفٍ واحِدٍ مَعاً كانَ يُقالُ لِكِلَيهِما «أُنشِئ» ويَبقى مَتجَرُ آخِرِهِما
            // (‏4/4 جَولاتٍ مَقيسَة) — والآنَ الثاني يُرَدُّ بِـ`slug_taken` كَمَن جاءَ بَعدَ الكِتابَة.
            s.Insert(new ACommerce.Kit.Tenants.Tenant
            {
                Id          = slug,
                Name        = name,
                BrandColor  = color,
                TagLine     = tagline,
                City        = city,
                AuthChannel = channel,
                Categories  = categories!, Roles = Services.TenantConfig.TenantAdminRolePolicy.Include(Array.Empty<ACommerce.Kit.Roles.Role>()),
                CreatedAt   = DateTime.UtcNow,
                // المُنشِئ هُوَ المالِك: كانَ المُستَأجِر يولَد يَتيماً
                // (OwnerUserId = Guid.Empty)، فَيَرُدّ TenantAdminGuard
                // مُنشِئَه نَفسَه بِـ 403 عَن إعداد ما أَنشَأ، ثُمَّ يَتَبَنّاه
                // StudioOwnershipSeeder لِأَوَّل مُستَخدِم — أَيّاً كانَ.
                OwnerUserId = creator.User!.Id
            });
            try { await s.SaveChangesAsync(); await Services.Migrations.RegionsCatalogProvisioner.EnsureNewStoreAsync(store, slug); }
            catch (JasperFx.DocumentAlreadyExistsException) { return Results.Redirect(Back("slug_taken")); }
            return Results.Redirect($"/admin");
        }).DisableAntiforgery();

        // ─── Admin: grant / revoke tenant_admin to a user ──────────────
        app.MapPost("/admin/tenants/{slug}/users/{userId:guid}/grant-admin",
            async (string slug, Guid userId, HttpRequest req, IDocumentStore store,
                   Services.Incubator.StudioAuth auth,
                   Services.Audit.AuditWriter audit, Services.Queries.StudioQueries studioNames) =>
        {
            if (!await Services.TenantAdminGuard.CanAdministerAsync(store, auth, req, slug))
                return Forbidden();
            await using var g = store.QuerySession();
            var tenant = await g.LoadAsync<ACommerce.Kit.Tenants.Tenant>(slug);
            if (tenant is null ||
                !tenant.Roles.Any(r => r.CatalogSlug == "tenant_admin"))
                return Results.Redirect($"/admin/tenants/{slug}/users");
            await using var s = store.LightweightSession(slug);
            var user = await s.LoadAsync<User>(userId);
            if (user is null) return Results.Redirect($"/admin/tenants/{slug}/users");
            var before = user.ActiveRole;
            user.ActiveRole = "tenant_admin";
            user.UpdatedAt = DateTime.UtcNow;
            s.Store(user);
            await s.SaveChangesAsync();
            // تَصعيد صَلاحِيّات — يُسَجَّل دائِماً (نَفس scope الـ tenant).
            await audit.WriteAsync(slug, auth.UserId, await studioNames.ActorNameAsync(auth.UserId) ?? "admin",
                // ‏(‏2026-10-30، تَدقيقُ الموجَة ١١ B-PRIV-4) بِلا اسمِ الهَدَفِ في الحاشِيَة — المُعَرِّفُ يُسَمّي الصَفّ، والاسمُ يَبقى بَعدَ حَذفِ حِسابِه في سِجِلٍّ لا يُعَدَّل.
                "user.grant_admin", "User", userId.ToString(), ip: req.HttpContext.Connection.RemoteIpAddress?.ToString(),
                before: before, after: "tenant_admin");
            return Results.Redirect($"/admin/tenants/{slug}/users?saved=1");
        }).DisableAntiforgery();

        app.MapPost("/admin/tenants/{slug}/users/{userId:guid}/revoke-admin",
            async (string slug, Guid userId, HttpRequest req, IDocumentStore store,
                   Services.Incubator.StudioAuth auth,
                   Services.Audit.AuditWriter audit, Services.Queries.StudioQueries studioNames) =>
        {
            if (!await Services.TenantAdminGuard.CanAdministerAsync(store, auth, req, slug))
                return Forbidden();
            await using var g = store.QuerySession();
            var tenant = await g.LoadAsync<ACommerce.Kit.Tenants.Tenant>(slug);
            if (tenant is null) return Results.Redirect($"/admin/tenants/{slug}/users");
            await using var s = store.LightweightSession(slug);
            var user = await s.LoadAsync<User>(userId);
            if (user is null) return Results.Redirect($"/admin/tenants/{slug}/users");
            // اِرجِع لِأَوَّل دَور غَير-إداريّ كَ افتراضي.
            var fallback = tenant.Roles.FirstOrDefault(r => r.CatalogSlug != "tenant_admin");
            var before = user.ActiveRole;
            user.ActiveRole = fallback?.Slug ?? "";
            user.UpdatedAt = DateTime.UtcNow;
            s.Store(user);
            await s.SaveChangesAsync();
            await audit.WriteAsync(slug, auth.UserId, await studioNames.ActorNameAsync(auth.UserId) ?? "admin",
                // ‏(‏2026-10-30، B-PRIV-4) ولا اسمَ الهَدَفِ هُنا أَيضاً.
                "user.revoke_admin", "User", userId.ToString(), ip: req.HttpContext.Connection.RemoteIpAddress?.ToString(),
                before: before, after: user.ActiveRole);
            return Results.Redirect($"/admin/tenants/{slug}/users?saved=1");
        }).DisableAntiforgery();

        // ─── Admin: save roles ──────────────────────────────────────────
        // الـ form يُرسِل role_{catalogSlug}=1 لِكُلّ دَور مَختار + default_role
        // لِتَحديد الافتراضي. الـ Role يُنشَأ بِنَسخ القالِب مِن RoleCatalog
        // (Label/Icon/Permissions/Fields). إذا كانَ الدَور مَوجوداً مُسبَقاً
        // نَحتَفِظ بِالتَخصيصات (Label/Icon) لكِنّ نُحَدِّث Permissions/Fields
        // مِن الكاتالوج (لِيَستَفيد المَتجَر مِن تَحديثات الكاتالوج).
        app.MapPost("/admin/tenants/{slug}/roles/save",
            async (string slug, HttpRequest req, IDocumentStore store,
                   Services.Incubator.StudioAuth auth,
                   Services.Audit.AuditWriter audit) =>
        {
            if (!await Services.TenantAdminGuard.CanAdministerAsync(store, auth, req, slug))
                return Forbidden();
            await LogTenantConfigChangeAsync(audit, req, slug, auth, RolesSaveService.AuditAction);

            await using var s = store.LightweightSession();
            var result = await RolesSaveService.SaveAsync(s, slug, TenantConfigSurface.ReadRoles(req), maxRoles: await Services.Incubator.StudioTrialPolicy.RoleLimitForTenantAsync(store, slug));
            if (result.Ok) await s.SaveChangesAsync();

            return TenantConfigSurface.Outcome(result,
                $"/admin/tenants/{slug}/roles", $"/admin/tenants/{slug}/roles", "/admin");
        }).RequireFormBody().DisableAntiforgery();

        app.MapPost("/admin/tenants/{slug}/domain/save",
            async (string slug, HttpRequest req, IDocumentStore store,
                   Services.Incubator.StudioAuth auth,
                   Services.Audit.AuditWriter audit,
                   ACommerce.Kit.Domains.Cloudflare.CloudflareDomainsGateway gateway,
                   IConfiguration config) =>
        {
            if (!await Services.TenantAdminGuard.CanAdministerAsync(store, auth, req, slug))
                return Forbidden();
            await LogTenantConfigChangeAsync(audit, req, slug, auth, CustomDomainSaveService.AuditAction);
            var baseDomain = config["MultiTenancy:BaseDomain"] ?? config["ACOMMERCE_BASE_DOMAIN"]
                ?? Environment.GetEnvironmentVariable("ACOMMERCE_BASE_DOMAIN");

            await using var s = store.LightweightSession();
            var result = await CustomDomainSaveService.SaveAsync(
                s, slug, TenantConfigSurface.ReadDomain(req), gateway, baseDomain);
            if (result.Ok || result.Code == TenantConfigCodes.DomainCloudflareError) await s.SaveChangesAsync();

            return TenantConfigSurface.Outcome(result,
                $"/admin/tenants/{slug}/domain", $"/admin/tenants/{slug}/domain", "/admin");
        }).RequireFormBody().DisableAntiforgery();

        // ─── Admin: decide a tenant-authored role definition ────────────
        // القَرار البَشَريّ الَّذي يُحيي تَعريفاً أَلَّفَه الوَكيل. مُعَلَّق
        // ← مُعتَمَد أَو مَرفوض، ولا ثالِث.
        //
        // **البَوّابَة هي بَوّابَة مُشرِف المَنصَّة** لا مُشرِف المَتجَر،
        // وذلك مَقصود ومُعلَن: التَعريف يُضيف دَوراً <b>خارِج كاتالوج
        // المَنصَّة</b> بِصَلاحِيّاتِه وتَركيبِه، وهو قَرار مُستَوى مَنصَّة.
        // مُشرِف المَتجَر يَرى التَعريفات المُعَلَّقَة في صَفحَة أَدوارِه
        // (قِراءَةً) ولا يَعتَمِدُها.
        app.MapPost("/admin/tenants/{slug}/roles/definitions/{roleSlug}/decide",
            async (string slug, string roleSlug, HttpRequest req, IDocumentStore store,
                   Services.Incubator.StudioAuth auth,
                   Services.TenantRoleService roles,
                   Services.Audit.AuditWriter audit) =>
        {
            var decision = await Services.PlatformAdminGuard.EvaluateAsync(store, auth);
            if (!decision.Allowed) return Forbidden();

            var verdict = req.Form["decision"].ToString().Trim() == "approve"
                ? ACommerce.Kit.Roles.TenantRoleStatuses.Approved
                : ACommerce.Kit.Roles.TenantRoleStatuses.Rejected;

            var by = decision.User is { } u ? $"{u.FullName} · {u.Phone}" : "platform-admin";
            var (ok, msg) = await roles.DecideAsync(slug, roleSlug, verdict, by);

            await LogTenantConfigChangeAsync(audit, req, slug, auth, "tenant.role_definition_decide");

            return Results.Redirect(ok
                ? $"/admin/tenants/{slug}/roles?saved=1"
                : $"/admin/tenants/{slug}/roles?err={Uri.EscapeDataString(msg)}");
        }).RequireFormBody().DisableAntiforgery();

        // ─── Admin: باقَةُ المُستَأجِر في وَسايِل ───────────────────────
        // **الحارِسُ حارِسُ مُشرِفِ المَنَصَّة** — بِخِلاف نُقطَةِ
        // الاشتِراك المَحذوفَة أَمس (‏ADR-002 §٤ عَلَّلَت `TenantAdminGuard`
        // بِأَنّ «مَن يَقبِض هُوَ مَن يُقِرّ»). والقابِضُ الآنَ **وَسايِل**،
        // فَالحارِسُ عادَ إلى جارَتَيه: تَعريفُ الدَور والثيم. ولا
        // انحِرافَ يُعلَن لِأَنَّه لَم يَعُد.
        //
        // ولا دَورَةَ اعتِمادٍ هُنا: المُشرِفُ لا يَطلُب مِن نَفسِه
        // ويَعتَمِد لِنَفسِه. تَعيينٌ واحِدٌ يَخدِم التَمديدَ أَيضاً —
        // فِعلانِ لِشَيءٍ واحِدٍ يَنجَرِفانِ في التَحَقُّق.
        app.MapPost("/admin/tenants/{slug}/plan/save",
            async (string slug, HttpRequest req, IDocumentStore store,
                   Services.Incubator.StudioAuth auth,
                   Services.Audit.AuditWriter audit) =>
        {
            var decision = await Services.PlatformAdminGuard.EvaluateAsync(store, auth);
            if (!decision.Allowed) return Forbidden();
            await LogTenantConfigChangeAsync(audit, req, slug, auth,
                Services.Subscriptions.TenantPlanAdminService.SetAuditAction);

            var by = decision.User is { } pu ? $"studio · {pu.Id}" : "platform-admin";
            var f = ACommerce.Kit.Subscriptions.TenantPlanPolicy.ReadSetting(
                req.Form["plan"], req.Form["starts"], req.Form["expires"],
                req.Form["grace"], req.Form["price"], DateTime.UtcNow);

            await using var s = store.LightweightSession();
            var violations = await Services.Subscriptions.TenantPlanAdminService.SetAsync(
                s, slug, f.PlanId, f.StartsAt, f.ExpiresAt,
                f.GraceDays, f.Price, by, DateTime.UtcNow);
            if (violations.Count > 0)
                return Results.Redirect($"/admin/tenants/{slug}/plan" +
                    $"?err={Uri.EscapeDataString(violations[0].Code)}");
            await s.SaveChangesAsync();
            return Results.Redirect($"/admin/tenants/{slug}/plan?saved=1");
        }).RequireFormBody().DisableAntiforgery();

        app.MapPost("/admin/tenants/{slug}/plan/status",
            async (string slug, HttpRequest req, IDocumentStore store,
                   Services.Incubator.StudioAuth auth,
                   Services.Audit.AuditWriter audit) =>
        {
            var decision = await Services.PlatformAdminGuard.EvaluateAsync(store, auth);
            if (!decision.Allowed) return Forbidden();
            await LogTenantConfigChangeAsync(audit, req, slug, auth,
                Services.Subscriptions.TenantPlanAdminService.StopAuditAction);

            var by = decision.User is { } pu ? $"studio · {pu.Id}" : "platform-admin";
            var resume = req.Form["action"].ToString().Trim() == "resume";

            await using var s = store.LightweightSession();
            var plan = await s.LoadAsync<ACommerce.Kit.Subscriptions.TenantPlan>(slug);
            var ok = resume
                ? Services.Subscriptions.TenantPlanAdminService.Resume(s, plan, by, DateTime.UtcNow)
                : Services.Subscriptions.TenantPlanAdminService.Stop(s, plan, by, DateTime.UtcNow);
            if (!ok) return Results.Redirect($"/admin/tenants/{slug}/plan?err=tenant_plan_missing");
            await s.SaveChangesAsync();
            return Results.Redirect($"/admin/tenants/{slug}/plan?saved=1");
        }).RequireFormBody().DisableAntiforgery();

        // وتَعليماتُ التَحويلِ إلى وَسايِل — نَصٌّ واحِدٌ لِلمَنَصَّة
        // كُلِّها، يَراه رائِدُ الأَعمال في الاستوديو. حَرفِيَّةٌ في
        // الكود كانَت سَتَجعَل تَغييرَ آيبانٍ إصداراً.
        app.MapPost("/admin/pricing/save",
            async (HttpRequest req, IDocumentStore store,
                   Services.Incubator.StudioAuth auth,
                   Services.Subscriptions.OperatingPricingService pricing) =>
        {
            var decision = await Services.PlatformAdminGuard.EvaluateAsync(store, auth);
            if (!decision.Allowed) return Forbidden();
            await using var s = store.LightweightSession();
            var error = await pricing.PublishAsync(s, req.Form["unit"].ToString().Trim(),
                req.Form["cost"].ToString().Trim(), req.Form["margin"].ToString().Trim(),
                req.Form["free"].ToString().Trim() == "1", req.Form["effective_from"].ToString().Trim(),
                decision.User!.Id, DateTime.UtcNow, req.HttpContext.RequestAborted);
            if (error is null)
            {
                try { await s.SaveChangesAsync(req.HttpContext.RequestAborted); }
                catch (JasperFx.ConcurrencyException) { error = "conflict"; }
            }
            return Results.Redirect(error is null ? "/admin/pricing?saved=1"
                : $"/admin/pricing?err={Uri.EscapeDataString(error)}");
        }).RequireFormBody().DisableAntiforgery();

        app.MapPost("/admin/transfer/save",
            async (HttpRequest req, IDocumentStore store,
                   Services.Incubator.StudioAuth auth,
                   Services.Audit.AuditWriter audit) =>
        {
            var decision = await Services.PlatformAdminGuard.EvaluateAsync(store, auth);
            if (!decision.Allowed) return Forbidden();
            await LogTenantConfigChangeAsync(audit, req, "-", auth,
                Services.Subscriptions.TenantPlanAdminService.SettingsAuditAction);

            var by = decision.User is { } pu ? $"studio · {pu.Id}" : "platform-admin";
            await using var s = store.LightweightSession();
            var settings = await s.LoadAsync<ACommerce.Kit.Subscriptions.PlatformSettings>(
                                ACommerce.Kit.Subscriptions.PlatformSettings.SingletonId)
                           ?? new ACommerce.Kit.Subscriptions.PlatformSettings();
            Services.Subscriptions.TenantPlanAdminService.SaveTransferInstructions(
                s, settings, req.Form["instructions"].ToString(), by, DateTime.UtcNow);
            try { await s.SaveChangesAsync(); }
            catch (JasperFx.ConcurrencyException) { return Results.Redirect("/admin/transfer?err=conflict"); }
            return Results.Redirect("/admin/transfer?saved=1");
        }).RequireFormBody().DisableAntiforgery();

        // ─── Admin: propose / decide a tenant theme ─────────────────────
        // نَفس عَقد تَعريفات الأَدوار حَرفاً: اقتِراح يَكتُب **مُعَلَّقاً**،
        // ثُمَّ قَرار بَشَريّ يُحييه أَو يَرفُضُه — ولا ثالِث. والبَوّابَة
        // بَوّابَة **مُشرِف المَنصَّة**، لِلسَبَب نَفسِه: الثيم يُبَثّ في
        // <head> لِكُلّ زائِر، فَهو قَرار مُستَوى مَنصَّة لا تَفضيل
        // مَتجَر.
        //
        // **ولِماذا نُقطَتان في مَوجَة بِلا واجِهَة**: بِدونِهِما تَبقى
        // طَبَقَة البَيانات كامِلَةً و**لا سَبيل إلى تَفعيلِها في خادِم
        // يَعمَل** — وثيمٌ لا يُبلَغ لا يُثبِت شَيئاً. لا سَطح لاعِب هُنا
        // ولا مُبَدِّل: ذلك المَوجَة التالِيَة.
        app.MapPost("/admin/tenants/{slug}/theme/propose",
            async (string slug, HttpRequest req, IDocumentStore store,
                   Services.Incubator.StudioAuth auth,
                   Services.TenantThemeService themes,
                   Services.Audit.AuditWriter audit) =>
        {
            var decision = await Services.PlatformAdminGuard.EvaluateAsync(store, auth);
            if (!decision.Allowed) return Forbidden();

            var themeSlug = req.Form["theme_slug"].ToString().Trim();
            var json      = req.Form["definition"].ToString();
            var by = decision.User is { } u ? $"{u.FullName} · {u.Phone}" : "platform-admin";

            var (ok, msg) = await themes.ProposeAsync(slug, themeSlug, json, by);
            await LogTenantConfigChangeAsync(audit, req, slug, auth, "tenant.theme_propose");
            return ok ? Results.Ok(msg) : Results.BadRequest(msg);
        }).RequireFormBody().DisableAntiforgery();

        app.MapPost("/admin/tenants/{slug}/theme/{themeSlug}/decide",
            async (string slug, string themeSlug, HttpRequest req, IDocumentStore store,
                   Services.Incubator.StudioAuth auth,
                   Services.TenantThemeService themes,
                   Services.Audit.AuditWriter audit) =>
        {
            var decision = await Services.PlatformAdminGuard.EvaluateAsync(store, auth);
            if (!decision.Allowed) return Forbidden();

            var verdict = req.Form["decision"].ToString().Trim() == "approve"
                ? ACommerce.Kit.Theme.TenantThemeStatuses.Approved
                : ACommerce.Kit.Theme.TenantThemeStatuses.Rejected;

            var by = decision.User is { } u ? $"{u.FullName} · {u.Phone}" : "platform-admin";
            var (ok, msg) = await themes.DecideAsync(slug, themeSlug, verdict, by);

            await LogTenantConfigChangeAsync(audit, req, slug, auth, "tenant.theme_decide");
            return ok ? Results.Ok(msg) : Results.BadRequest(msg);
        }).RequireFormBody().DisableAntiforgery();

        // ─── Admin: apply a curated preset (the live switcher) ──────────
        // نُقطَة الزِرّ الواحِد في /admin/tenants/{slug}/theme. لا تُضيف
        // عَقداً جَديداً: تُنادي ProposeAsync ثُمَّ DecideAsync — نَفس
        // المُصادِق مَرَّتَين ونَفس الإبطال — والجَديد الوَحيد أَنّ
        // **جِسم التَعريف يُقرَأ مِن كاتالوج المَنصَّة لا مِن الطَلَب**.
        // فَما يَصِل قاعِدَة البَيانات مَكتوب في هذا المُستودَع.
        //
        // والبَوّابَة بَوّابَة مُشرِف المَنصَّة، لِأَنّ العَمَلِيَّة
        // تَنتَهي بِـ«اعتِماد» — وهي القَرار الَّذي يَجعَل الثيم مَبثوثاً
        // لِكُلّ زائِر. لا يُخَفَّف الحارِس لِأَنّ الواجِهَة صارَت زِرّاً.
        app.MapPost("/admin/tenants/{slug}/theme/apply",
            async (string slug, HttpRequest req, IDocumentStore store,
                   Services.Incubator.StudioAuth auth,
                   Services.TenantThemeService themes,
                   Services.Audit.AuditWriter audit) =>
        {
            var decision = await Services.PlatformAdminGuard.EvaluateAsync(store, auth);
            if (!decision.Allowed) return Forbidden();

            var presetSlug = req.Form["preset"].ToString().Trim();
            var by = decision.User is { } u ? $"{u.FullName} · {u.Phone}" : "platform-admin";

            var (ok, msg) = await themes.ApplyPresetAsync(slug, presetSlug, by);
            await LogTenantConfigChangeAsync(audit, req, slug, auth, "tenant.theme_apply_preset");

            return Results.Redirect(ok
                ? $"/admin/tenants/{slug}/theme?saved={Uri.EscapeDataString(msg)}"
                : $"/admin/tenants/{slug}/theme?err={Uri.EscapeDataString(msg)}");
        }).RequireFormBody().DisableAntiforgery();

        // ─── Admin: save categories ─────────────────────────────────────
        // إعادَة كِتابَة قائِمَة الفِئات بِالكامِل (overwrite). الإعلانات
        // المَوجودَة بِفِئَة مَحذوفَة تَبقى في الـ events لكِن تَختَفي مِن
        // الواجِهَة — هذا قَرار صَريح في النَّص التَوضيحي.
        app.MapPost("/admin/tenants/{slug}/categories/save",
            async (string slug, HttpRequest req, IDocumentStore store,
                   Services.Incubator.StudioAuth auth,
                   Services.Audit.AuditWriter audit) =>
        {
            if (!await Services.TenantAdminGuard.CanAdministerAsync(store, auth, req, slug))
                return Forbidden();
            await LogTenantConfigChangeAsync(audit, req, slug, auth, CategoriesSaveService.AuditAction);

            await using var s = store.LightweightSession();
            var result = await CategoriesSaveService.SaveAsync(s, slug, TenantConfigSurface.ReadCategories(req));
            if (result.Ok) await s.SaveChangesAsync();

            return TenantConfigSurface.Outcome(result,
                $"/admin/tenants/{slug}", $"/admin/tenants/{slug}/categories", "/admin");
        }).RequireFormBody().DisableAntiforgery();

        // ─── Admin: save branding ───────────────────────────────────────
        // المَنطِق في BrandingSaveService — تَعريفٌ واحِد يُنادِيه هذا
        // المَسار ونَظيرُه في /studio. وما بَقِيَ هُنا أَربَعَة أَشياء
        // لا خامِسَ لَها: الحارِس، والتَدقيق، والمُعامَلَة، والعَرض.
        app.MapPost("/admin/tenants/{slug}/branding/save",
            async (string slug, HttpRequest req, IDocumentStore store,
                   Services.Incubator.StudioAuth auth,
                   Services.Audit.AuditWriter audit) =>
        {
            if (!await Services.TenantAdminGuard.CanAdministerAsync(store, auth, req, slug))
                return Forbidden();
            await LogTenantConfigChangeAsync(audit, req, slug, auth, BrandingSaveService.AuditAction);

            await using var s = store.LightweightSession();
            var result = await BrandingSaveService.SaveAsync(s, slug, TenantConfigSurface.ReadBranding(req));
            if (result.Ok) await s.SaveChangesAsync();

            return TenantConfigSurface.Outcome(result,
                $"/admin/tenants/{slug}", $"/admin/tenants/{slug}/branding", "/admin");
        }).RequireFormBody().DisableAntiforgery();

        // ─── Admin: save PWA per-role (name + custom icon) ──────────────
        // مُتَعَدِّد الـ parts (file upload). لِكُلّ دَور: name_{slug} +
        // icon_{slug} (مَلَفّ) + clear_{slug} (checkbox). الأَيقونَة تُحَوَّل
        // لِـ data: URL وَتُخزَّن مَعَ الدَور. سَقف ٢٥٦ كيلوبايت لِلحِفاظ
        // عَلى حَجم Tenant doc مَعقولاً.
        app.MapPost("/admin/tenants/{slug}/pwa/save",
            async (string slug, HttpRequest req, IDocumentStore store,
                   Services.Incubator.StudioAuth auth,
                   Services.Audit.AuditWriter audit) =>
        {
            if (!await Services.TenantAdminGuard.CanAdministerAsync(store, auth, req, slug))
                return Forbidden();
            await LogTenantConfigChangeAsync(audit, req, slug, auth, PwaSaveService.AuditAction);

            await using var s = store.LightweightSession();
            var result = await PwaSaveService.SaveAsync(s, slug, TenantConfigSurface.ReadPwa(req));
            if (result.Ok) await s.SaveChangesAsync();

            return TenantConfigSurface.Outcome(result,
                $"/admin/tenants/{slug}/pwa", $"/admin/tenants/{slug}/pwa", "/admin");
        }).RequireFormBody().DisableAntiforgery();

        // ─── Admin: save regions ────────────────────────────────────────
        // اِحذِف كُلّ DiscoveryRegions الحالِيَّة لِلتَّينَنت ثُمّ أَعِد البِناء.
        // المَدينَة Level=1 (ParentId=null)، الحَيّ Level=2 (ParentId=cityId).
        app.MapPost("/admin/tenants/{slug}/regions/save",
            async (string slug, HttpRequest req, IDocumentStore store,
                   Services.Incubator.StudioAuth auth,
                   Services.Audit.AuditWriter audit) =>
        {
            if (!await Services.TenantAdminGuard.CanAdministerAsync(store, auth, req, slug))
                return Forbidden();
            await LogTenantConfigChangeAsync(audit, req, slug, auth, RegionsSaveService.AuditAction);

            // جَلسَةٌ مَحصورَةٌ بِالمُستَأجِر: الوَثيقَةُ مُتَعَدِّدَةُ
            // الإيجار، والحَصرُ هُنا لا في نِداء الخِدمَة.
            await using var s = store.LightweightSession(slug);
            var result = await RegionsSaveService.SaveAsync(s, TenantConfigSurface.ReadRegions(req));
            if (result.Ok) await s.SaveChangesAsync();

            return TenantConfigSurface.Outcome(result,
                $"/admin/tenants/{slug}/regions", $"/admin/tenants/{slug}/regions", "/admin");
        }).RequireFormBody().DisableAntiforgery();

        // ─── Admin: save attribute definitions for a scope ──────────────
        // الـ scope إمّا CategoryId (لِإعلانات تِلك الفِئَة) أَو
        // 00000000-0000-0000-0000-000000000F01 (sentinel البروفايل).
        // نُعيد كِتابَة CategoryAttributeMappings لِهذا الـ scope كامِلَة،
        // ونَنشُر AttributeDefinitions + AttributeValues جَديدَة. الـ defs
        // اليَتيمَة (لا scope آخَر يَستَخدِمها) تُحذَف لِتَنظيف الجَدول.
        app.MapPost("/admin/tenants/{slug}/attributes/save",
            async (string slug, HttpRequest req, IDocumentStore store,
                   Services.Incubator.StudioAuth auth,
                   Services.Audit.AuditWriter audit) =>
        {
            if (!await Services.TenantAdminGuard.CanAdministerAsync(store, auth, req, slug))
                return Forbidden();
            await LogTenantConfigChangeAsync(audit, req, slug, auth, AttributesSaveService.AuditAction);

            var request = TenantConfigSurface.ReadAttributes(req);
            await using var s = store.LightweightSession(slug);
            var result = await AttributesSaveService.SaveAsync(s, request);
            if (result.Ok) await s.SaveChangesAsync();

            // النِطاقُ يَدخُل رابِطَ العَودَة حينَ يُحَلَّل، ويَسقُط
            // مِنه حينَ لا يُحَلَّل — وهذا هُوَ فَرقُ no_scope عَن
            // بَقِيَّة الرُموز.
            var page = $"/admin/tenants/{slug}/attributes" +
                       (request.Scope is { } id ? $"?scope={id}" : "");
            return TenantConfigSurface.Outcome(result, page, page, "/admin");
        }).RequireFormBody().DisableAntiforgery();

        // ─── Admin: Agent — ask ─────────────────────────────────────────
        // ‏(‏2026-11-07، W13-1·٦ — ADR-049 §٦) النِقاطُ الأَربَعُ تَسأَلُ مِفتاحَ الوَكيلِ بَعدَ حارِسِ المُشرِفِ وقَبلَ أَيِّ قِراءَةٍ أَو نِداء:
        // مُطفَأٌ ⇐ إلى الصَفحَةِ وهي تَقولُ النَصَّ المُغلَق.
        app.MapPost("/admin/agent/ask",
            async (HttpRequest req, IDocumentStore store,
                   Services.Incubator.StudioAuth auth,
                   Services.Incubator.StudioAgentSwitch agentSwitch,
                   ACommerce.Templates.Customer.Marketplace.Services.AgentService agent) =>
        {
            if (!(await Services.PlatformAdminGuard.EvaluateAsync(store, auth)).Allowed)
                return Forbidden();
            if (!agentSwitch.Enabled) return Results.Redirect("/admin/agent");
            var msg = req.Form["message"].ToString().Trim();
            if (string.IsNullOrEmpty(msg))
                return Results.Redirect("/admin/agent?err=empty#composer");
            await agent.AskAsync(msg);
            return Results.Redirect("/admin/agent#latest");
        }).RequireFormBody().DisableAntiforgery();

        // ─── Admin: Agent — apply a pending tool call ───────────────────
        app.MapPost("/admin/agent/tool/{toolId}/apply",
            async (string toolId, IDocumentStore store,
                   Services.Incubator.StudioAuth auth,
                   Services.Incubator.StudioAgentSwitch agentSwitch,
                   ACommerce.Templates.Customer.Marketplace.Services.AgentService agent,
                   ACommerce.Templates.Customer.Marketplace.Services.AgentToolExecutor exec) =>
        {
            var admin = await Services.PlatformAdminGuard.EvaluateAsync(store, auth);
            if (!admin.Allowed)
                return Forbidden();
            if (!agentSwitch.Enabled) return Results.Redirect("/admin/agent");
            var session = await agent.LoadSessionAsync();
            var turn = session.Turns.LastOrDefault(t => t.Tool?.Id == toolId);
            if (turn?.Tool is null)
                return Results.Redirect("/admin/agent?err=tool_missing#latest");

            // ‏(‏2026-10-25، W8-3 — lens-security-14) بِاسمِ المُشرِف: ما يَلِدُه create_tenant مِلكُه — كَـ`/admin/tenants/create`.
            var (ok, msg) = await exec.ExecuteAsPlatformAdminAsync(turn.Tool.Name, turn.Tool.InputJson, admin.User!.Id);
            await agent.UpdateToolStatusAsync(toolId, ok ? "applied" : "error", msg);
            await agent.ContinueAfterToolAsync();
            return Results.Redirect("/admin/agent#latest");
        }).DisableAntiforgery();

        // ─── Admin: Agent — reject a pending tool call ──────────────────
        app.MapPost("/admin/agent/tool/{toolId}/reject",
            async (string toolId, IDocumentStore store,
                   Services.Incubator.StudioAuth auth,
                   Services.Incubator.StudioAgentSwitch agentSwitch,
                   ACommerce.Templates.Customer.Marketplace.Services.AgentService agent) =>
        {
            if (!(await Services.PlatformAdminGuard.EvaluateAsync(store, auth)).Allowed)
                return Forbidden();
            if (!agentSwitch.Enabled) return Results.Redirect("/admin/agent");
            await agent.UpdateToolStatusAsync(toolId, "rejected", null);
            await agent.ContinueAfterToolAsync();
            return Results.Redirect("/admin/agent#latest");
        }).DisableAntiforgery();

        // ─── Admin: Agent — reset conversation ──────────────────────────
        app.MapPost("/admin/agent/reset",
            async (IDocumentStore store, Services.Incubator.StudioAuth auth,
                   Services.Incubator.StudioAgentSwitch agentSwitch,
                   ACommerce.Templates.Customer.Marketplace.Services.AgentService agent) =>
        {
            if (!(await Services.PlatformAdminGuard.EvaluateAsync(store, auth)).Allowed)
                return Forbidden();
            if (!agentSwitch.Enabled) return Results.Redirect("/admin/agent");
            await agent.ResetAsync();
            return Results.Redirect("/admin/agent");
        }).DisableAntiforgery();

        // ─── Admin: عُنوانُ الزائِرِ كَما يَراه الخادِم — قِياسٌ مُؤَقَّت (‏2026-10-28، قَرارُ المالِك د57 «ب») ──────────
        // قِراءَةٌ خالِصَة لِمُشرِفِ المَنَصَّةِ وَحدَه: هَل يُلحِقُ الـSpace عُنوانَ الزائِرِ الحَقيقيَّ أَم يُمَرِّرُ رَأسَه؟ — شَرطُ حَدِّ العُنوانِ
        // وشَرطُ حَذفِ هذِه النُقطَةِ في `Services.ClientAddressProbe`. ولا يُخَزَّنُ الجَوابُ في وَسيطٍ (`no-store`). والحارِسُ نُسخَةُ الحَقنِ مِن
        // `PlatformAdminGuard` (قَرارُ `RequirePlatformAdmin` بِعَينِه) — فَلا تَأخُذُ النُقطَةُ `IDocumentStore` (‏`EndpointStoreInjectionTests`).
        app.MapGet("/admin/diagnostics/client-address",
            async (HttpRequest req, HttpResponse res, Services.PlatformAdminGuard admin) =>
        {
            if (!(await admin.EvaluateAsync()).Allowed)
                return Forbidden();
            res.Headers.CacheControl = "no-store";
            return Results.Json(Services.ClientAddressProbe.Of(req));
        });

        // ‏(‏2026-11-07، الموجَة ١٣ W13-1·٥ — ADR-049 §٢) خَرَجَ مِن هُنا `POST /studio/begin` (استِمارَةُ الفِكرَةِ وكَعكَتُها) — التَحليلُ لَيسَ في رِحلَةِ رائِدِ الأَعمال؛ والمَتجَرُ يُنشَأُ بِـ`/studio/apps/create`.

        // ─── مِن صَفحَةِ الهُبوطِ إلى وَكيلِ التَّصميم ────────────────────
        // نَصُّ الزائِرِ يُحفَظُ حِفظاً واحِداً مُؤَقَّتاً (لا حِسابَ ولا كِتابَةَ في
        // قاعِدَةٍ لِزائِرٍ لَم يُسَجِّل)، ثُمَّ يُوَجهُ إلى الدُخولِ والقَبولِ
        // ثُمَّ إلى مُحادَثَةِ الوَكيلِ حَيثُ يُرسَلُ مَرَّةً واحِدَةً.
        app.MapPost("/studio/design/start", async (
            HttpRequest req, Services.Incubator.StudioAuth auth,
            Services.Incubator.StudioDesignDraftStore drafts,
            Services.Queries.StudioQueries studio) =>
        {
            var prompt = req.Form["prompt"].ToString().Trim();
            if (prompt.Length == 0)
                return Results.Redirect("/?design=empty");
            if (prompt.Length > Services.Incubator.AgentBudgetCatalog.Spark.UserMessageChars)
                prompt = prompt[..Services.Incubator.AgentBudgetCatalog.Spark.UserMessageChars];

            var brief = new Services.Incubator.StudioDesignBrief(
                prompt,
                req.Form["store_name"].ToString(),
                req.Form["kind"].ToString(),
                req.Form["city"].ToString(),
                req.Form["color"].ToString(),
                req.Form["tagline"].ToString(),
                req.Form["audience"].ToString(),
                req.Form["goal"].ToString());
            var token = drafts.Put(brief);
            var target = Services.Incubator.StudioAgentDoor.PageWithDraft(token);
            auth.Load();
            if (!auth.IsAuthenticated)
                return Results.Redirect("/studio/summary?draft=" + Uri.EscapeDataString(token));
            var userId = auth.UserId!.Value;
            if (!await studio.HasConsentedAsync(userId, Services.Incubator.ConsentPolicy.CurrentVersion))
                return Results.Redirect("/studio/consent?returnUrl=" + Uri.EscapeDataString(target));
            return Results.Redirect(target);
        }).RequireFormBody().DisableAntiforgery();

        // ─── بابُ الاستوديو — عَبر القَناة المُسَجَّلَة، والغِيابُ إغلاق ──
        // ‏`IOtpChannel?` **اختِياريَّةٌ في التَوقيع** — نَفسُ شَكل نِقاط
        // المُستَأجِرين: خارِجَ التَطوير بِلا `Auth__Sms__Provider` لا
        // تُسَجَّلُ قَناةٌ أَصلاً، فَالإلزامُ يَرتَدُّ **500**. والرَفضُ
        // يُقال بِرِسالَةٍ مِن القامُوس.
        app.MapPost("/studio/auth/login", async (
            HttpRequest req, [FromServices] IOtpChannel? channel, CancellationToken ct) =>
        {
            var phone = req.Form["phone"].ToString().Trim();
            var next = Services.LocalRedirect.Resolve(req.Form["next"].ToString(), "");
            var suffix = next.Length == 0 ? "" : "&next=" + Uri.EscapeDataString(next);
            if (channel is null) return Results.Redirect(StudioDoorClosed(Services.Incubator.StudioAuthMethod.Phone));
            if (string.IsNullOrEmpty(phone)) return Results.Redirect("/studio/auth?err=phone" + suffix);
            try { await Services.Incubator.StudioAuth.SendPhoneCodeAsync(channel, phone, ct); }
            catch (Exception) { return Results.Redirect("/studio/auth?err=send_failed" + suffix); }
            // ‏(‏2026-10-24، lens-security-13) مُعَرِّفُ المُحاوَلَةِ لا رَقَمُ مُشرِفِ المَنَصَّة.
            return Results.Redirect("/studio/auth?method=phone&" + (Services.LoginStageQuery.Verify(
                Services.Incubator.StudioAuth.Tenant, phone, Services.Incubator.StudioAuthDoor.Kind(Services.Incubator.StudioAuthMethod.Phone)) ?? "err=send_failed") + suffix);
        }).RequireFormBody().DisableAntiforgery();

        // نَظيرُه لِلبَريد — وهُوَ ما لَم يَكُن مَوجوداً إطلاقاً: المَمنوحُ
        // بِـ`PLATFORM_ADMIN_EMAIL` كانَ مُهَيَّأً بِلا بابٍ يَبلُغُه.
        app.MapPost("/studio/auth/email/login", async (
            HttpRequest req, [FromServices] IEmailOtpChannel? channel, CancellationToken ct) =>
        {
            var email = EmailAddress.Normalize(req.Form["email"].ToString());
            var next = Services.LocalRedirect.Resolve(req.Form["next"].ToString(), "");
            var suffix = next.Length == 0 ? "" : "&next=" + Uri.EscapeDataString(next);
            if (channel is null) return Results.Redirect(StudioDoorClosed(Services.Incubator.StudioAuthMethod.Email));
            if (string.IsNullOrEmpty(email)) return Results.Redirect("/studio/auth?err=email" + suffix);
            if (!EmailAddress.IsValid(email))
                return Results.Redirect("/studio/auth?err=email_invalid" + suffix);
            try { await Services.Incubator.StudioAuth.SendEmailCodeAsync(channel, email, ct); }
            catch (Exception) { return Results.Redirect("/studio/auth?err=send_failed" + suffix); }
            return Results.Redirect("/studio/auth?method=email&" + (Services.LoginStageQuery.Verify(
                Services.Incubator.StudioAuth.Tenant, email, Services.Incubator.StudioAuthDoor.Kind(Services.Incubator.StudioAuthMethod.Email)) ?? "err=send_failed") + suffix);
        }).RequireFormBody().DisableAntiforgery();

        app.MapPost("/studio/auth/verify", async (
            HttpRequest req, HttpResponse res, IDocumentStore store,
            Services.Queries.TenantDirectory tenants) =>
        {
            var method = Services.Incubator.StudioAuthDoor.Parse(req.Form["method"].ToString())
                         ?? Services.Incubator.StudioAuthMethod.Phone;
            var field = Services.Incubator.StudioAuthDoor.Slug(method);
            var subject = Services.Incubator.StudioAuth.NormalizeSubject(
                method, req.Form[field].ToString());
            var code  = req.Form["code"].ToString().Trim();
            var user = await Services.Incubator.StudioAuth.VerifyAsync(
                store, res, method, subject, code);
            var next = Services.LocalRedirect.Resolve(req.Form["next"].ToString(), "");
            var suffix = next.Length == 0 ? "" : "&next=" + Uri.EscapeDataString(next);
            if (user is null)
                return Results.Redirect($"/studio/auth?method={field}&" + Services.LoginStageQuery.Retry(
                    Services.Incubator.StudioAuth.Tenant, req.Form["attempt"].ToString(), subject, Services.Incubator.StudioAuthDoor.Kind(method), "code") + suffix);

            // ‏(‏2026-10-25، تَدقيقُ الإطلاق W8-3 — lens-security-14؛ يُلحَقُ ولا يُعادُ حَرفٌ فَوقَه) كانَ هُنا رَبطُ المَتاجِرِ اليَتيمَةِ بِأَقدَمِ
            // مُستَخدِمٍ عِندَ كُلِّ دُخول — فَأَوَّلُ مَن سَجَّلَ نَفسَه عَلى قاعِدَةٍ بِلا مُشرِفٍ مَلَكَ ashare وejar وorder عِندَ أَوَّلِ دُخولِه (مَقيس).
            // صارَ البَذّارُ عِندَ الإقلاعِ وَحدَه، ولِمُشرِفِ المَنَصَّةِ وَحدَه (`StudioOwnershipSeeder`).

            // مُطالَبَة مُعَلَّقَة؟ أَنشِئ جَلسَة وشَغِّل التَّحليل في الخَلفِيَّة.
            // الجِسمُ في `ResumeStudioPromptAsync` — ويُنادى مِن نُقطَةِ
            // قَبولِ الشُروطِ أَيضاً، وذاكَ ما رَفَعَ الـ405.
            // ‏(‏2026-11-07، W13-1·٤ — ADR-049 §٨) ومَن لا مَتجَرَ لَه يَبلُغُ استِمارَةَ الإنشاءِ لا لَوحَةً فارِغَة.
            // ‏(‏2026-11-07، W13-1·٥) والاستِئنافُ خَرَج — لا فِكرَةَ مُعَلَّقَةً تُبدَأُ بَعدَ الدُخول.
            if (next.Length > 0) return Results.Redirect(next);
            return Results.Redirect(Services.Incubator.StudioStoreCreate.AfterSignIn((await tenants.ListOwnedByAsync(user.Id)).Count));
        }).RequireFormBody().DisableAntiforgery();

        app.MapGet("/studio/auth/google/start", (
            HttpRequest req, Services.Incubator.StudioGoogleAuth google) =>
        {
            var url = google.Start(req.Query["next"].ToString(), req);
            if (url is null)
                return Results.Redirect("/studio/auth?err=" + Services.Incubator.StudioGoogleAuth.ErrorUnavailable);
            return Results.Redirect(url);
        });

        app.MapPost("/studio/auth/google/complete", async (
            HttpRequest req, HttpResponse res, CancellationToken ct,
            Services.Incubator.StudioGoogleAuth google,
            Services.Queries.TenantDirectory tenants) =>
        {
            var result = await google.CompleteAsync(
                req, res, req.Form["state"].ToString(), req.Form["code"].ToString(), ct);
            if (!result.Ok)
                return Results.Redirect("/studio/auth?err=" +
                    (result.Error ?? Services.Incubator.StudioGoogleAuth.ErrorFailed));
            var next = Services.LocalRedirect.Resolve(result.Next ?? "", "");
            if (next.Length > 0) return Results.Redirect(next);
            return Results.Redirect(Services.Incubator.StudioStoreCreate.AfterSignIn(
                (await tenants.ListOwnedByAsync(result.UserId!.Value)).Count));
        }).RequireFormBody().DisableAntiforgery();

        app.MapPost("/studio/logout", (HttpResponse res) =>
        {
            Services.Incubator.StudioAuth.DeleteCookie(res);
            return Results.Redirect("/");
        }).DisableAntiforgery();

        // ‏(‏2026-10-28، قَرارُ المالِك د28) نَظيرُ «اخرج من كل الأجهزة» لِحِسابِ الاستوديو — ومِنه مُشرِفُ المَنَصَّة، أَثمَنُ جَلسَةٍ تُسرَق.
        app.MapPost("/studio/me/sessions/revoke",
            async (HttpResponse res, IDocumentStore store, IMemoryCache cache, Services.Incubator.StudioAuth auth) =>
        {
            auth.Load();
            if (!auth.IsAuthenticated) return Results.Redirect("/studio/auth");
            await Services.SessionVersionGate.RevokeStudioAsync(store, cache, auth.UserId!.Value);
            Services.Incubator.StudioAuth.DeleteCookie(res);
            return Results.Redirect("/studio/auth");
        }).RequireFormBody().DisableAntiforgery();

        // قَبول الشُروط — يَحفَظ ConsentRecord، ثُمَّ **يَستَأنِف
        // المُطالَبَةَ المُعَلَّقَةَ إن وُجِدَت**، وإلّا حَوَّلَ لِـ
        // returnUrl.
        //
        // ‏**والاستِئنافُ هُنا لا إعادَةُ تَحويل**: كانَ
        // `/studio/auth/verify` يُرسِل إلى هذِه الصَفحَةِ بِـ
        // `returnUrl=/studio/auth/verify`، وتِلكَ النُقطَةُ `POST` فَقَط —
        // فَكانَ القَبولُ يَنتَهي بِـ**‏405** لِكُلّ مُستَخدِمٍ جَديدٍ
        // جاءَ بِفِكرَةٍ مِن صَفحَة الهُبوط.
        app.MapPost("/studio/consent/accept", async (
            HttpRequest req, IDocumentStore store,
            Services.Incubator.StudioAuth auth) =>
        {
            auth.Load();
            if (!auth.IsAuthenticated) return Results.Redirect("/studio/auth");
            var returnUrl = Services.LocalRedirect.Resolve(
                req.Form["returnUrl"].ToString(), "/studio");

            await using var s = store.LightweightSession(Services.Incubator.StudioAuth.Tenant);
            s.Store(new Services.Incubator.ConsentRecord
            {
                Id = Guid.NewGuid(),
                UserId = auth.UserId!.Value,
                Version = Services.Incubator.ConsentPolicy.CurrentVersion,
                At = DateTime.UtcNow,
                Ip = req.HttpContext.Connection.RemoteIpAddress?.ToString() ?? "",
                UserAgent = req.Headers.UserAgent.ToString()
            });
            await s.SaveChangesAsync();

            // ‏(‏2026-11-07، W13-1·٥) والاستِئنافُ خَرَج — العَودَةُ إلى الوِجهَةِ وَحدَها (استِمارَةُ الإنشاءِ حينَ جاءَ مِنها).
            return Results.Redirect(returnUrl);
        }).RequireFormBody().DisableAntiforgery();

        // ‏(‏2026-11-07، الموجَة ١٣ W13-1·٥ — ADR-049 §٢) خَرَجَ مِن هُنا `POST /studio/s/{id}/feedback` — لا تُكتَبُ في دِراسَةٍ قَديمَة؛ صَفحَتُها قِراءَةٌ فَقَط.

        // ─── اختِيارُ دَرَجَة — والمَدفوعَةُ لا تُمنَح ذاتِيّاً ──────
        //
        // **ما كانَ هُنا (‏حَتّى 2026-08-30)**: يُنادي
        // `payments.CreateSubscriptionAsync` — وجَوابُ المُحاكي «نَجَحَ»
        // دائِماً — ثُمَّ يَكتُب `u.Tier = tier` ويَحفَظ. أَي **تَرقِيَةٌ
        // إلى `scale` (‏999 ريالاً) بِنَقرَةٍ وبِلا دَفع**، ومَعَها
        // حُدودُ `int.MaxValue` عَلى مِفتاحِ نَموذَجِ لُغَةِ المالِك.
        //
        // **والقَرارُ لَيسَ جَديداً**: هُوَ بِحَرفِه ما عالَجَته ‏ADR-003
        // في `POST /{slug}/plans/{planId}/subscribe` — «باقَةٌ
        // `Price > 0` لا تُمنَح ذاتِيّاً، والمَجّانِيَّةُ تَبقى
        // ذاتِيَّة». فَنَفسُ الدالَّةِ ونَفسُ رَمزِ الخَرقِ ونَفسُ
        // المَعجَم، لا أُنبوبٌ ثانٍ (القاعِدَة ٨).
        //
        // **والحارِسُ أَوَّلُ سَطرٍ بَعدَ الهُوِيَّة، قَبلَ أَيّ
        // تَحميلٍ أَو نِداء** (القاعِدَة ٦): التَخويلُ يَسبِق تَحَقُّقَ
        // الحُقول، وإلّا صارَ خَطَأُ التَحَقُّقِ قِناعاً لِلثَغرَة.
        //
        // **ولا مُزَوِّدَ دَفعٍ في هذا الجِسمِ إطلاقاً**: ما يُمنَح هُنا
        // مَجّانيٌّ بِتَعريفِه، ولا يُقبَض عَلَيه شَيء. ونِداءُ مُزَوِّدٍ
        // لا يُقارَن جَوابُه بِقَبضٍ حَقيقيٍّ **هُوَ الثَغرَةُ نَفسُها**.
        app.MapPost("/studio/billing/select", async (
            string tier, HttpRequest req, IDocumentStore store,
            Services.Incubator.StudioAuth auth,
            Services.Audit.AuditWriter audit) =>
        {
            auth.Load();
            if (!auth.IsAuthenticated) return Results.Redirect("/studio/auth");

            var refusal = Services.Incubator.StudioTierPurchase.Refuse(tier);
            if (refusal is not null)
                return Results.Redirect($"/studio/billing?err={refusal}");

            var limits = Services.Incubator.TierCatalog.For(tier);

            await using var s = store.LightweightSession(Services.Incubator.StudioAuth.Tenant);
            var u = await s.LoadAsync<Services.Incubator.StudioUser>(auth.UserId!.Value);
            if (u is null) return Results.Redirect("/studio/billing");

            u.Tier = tier;
            s.Store(u);
            await s.SaveChangesAsync();

            await audit.WriteAsync(Services.Audit.AuditWriter.PlatformScope,
                u.Id, u.FullName,
                "billing.tier.self_grant", "studio_tier", tier,
                note: $"tier={tier} amount={limits.MonthlyPriceSar}",
                ip: req.HttpContext.Connection.RemoteIpAddress?.ToString());

            return Results.Redirect("/studio/billing?selected=1");
        }).DisableAntiforgery();

        // تَصدير دِراسَة Excel — يَتَطَلَّب tier فيه AllowExport.
        // ‏(‏2026-11-07، W13-1·٥ — ADR-049 §٢) تَصديرٌ لِبَياناتِ صاحِبِ الدِراسَةِ القَديمَةِ قِراءَةً — يَقرَؤُها مِن `StudioQueries` لا مِن خِدمَةِ التَحليل،
        // فَلا نُقطَةَ استوديو تَبلُغُ خِدمَةً تُنادي نَموذَجاً (`StudioAnalysisRetiredTests`).
        // ‏(‏2026-11-07، مُراجَعَةُ عَدَساتِ C1 الجَولَةُ الثانِيَة · W13-1·R2D-4 — يُلحَقُ ولا يُعادُ حَرفٌ فَوقَه) `/studio/ideas` كانَ مَدخَلَ «أَفكاري وتَحاليلي» في شَريطِ
        // كُلِّ صَفحَةِ استوديو حَتّى W13-1·٥ (`@page` ثانٍ عَلى `StudioHome`)، فَهُوَ في تاريخِ المُتَصَفِّحاتِ وعَلاماتِها — وصارَ 404 بِجِسمٍ فارِغٍ تَرسُمُه صَفحَةُ خَطَإِ
        // المُتَصَفِّحِ بِلا طَريقِ عَودَة. يُحَوَّلُ إلى اللَوحَة، ولا يَقرَأُ شَيئاً ولا يَكتُب.
        app.MapGet("/studio/ideas", () => Results.Redirect("/studio"));

        app.MapGet("/studio/s/{id:guid}/export.xlsx", async (
            Guid id, HttpContext http,
            Services.Incubator.StudioAuth auth,
            Services.Queries.StudioQueries studio,
            Services.Incubator.FeasibilityExcelExporter exporter) =>
        {
            auth.Load();
            if (!auth.IsAuthenticated) return Results.Redirect("/studio/auth");
            var session = await studio.LoadStudyAsync(id);
            if (session is null || session.OwnerUserId != auth.UserId!.Value)
                return Results.NotFound();
            if (session.AnalysisJson is null)
                return Results.Redirect($"/studio/s/{id}");

            // ‏(‏2026-11-07، W13-1·٧ — ADR-049 §٢ و§٧) كانَ هُنا حَجبُ «ميزَةِ التَصدير» بِـ`AllowExport`. والدِراسَةُ القَديمَةُ بَياناتُ صاحِبِها،
            // تُصَدَّرُ لَه قِراءَةً بِلا باقَة — والرَمزُ `export` لا تَكتُبُه بَوّابَةٌ بَعدَ اليَوم، والحَقلُ يَتيمٌ حَتّى ADR التَسعير.

            // ‏(‏2026-11-07، مُراجَعَةُ عَدَساتِ C1 الجَولَةُ الثانِيَة · W13-1·SEC2-C1-5 — يُلحَقُ ولا يُعادُ حَرفٌ فَوقَه) `no-store, private` كَتَنزيلِ «بَياناتي»:
            // كانَ الجَوابُ بِلا `Cache-Control`، والمَسارُ يَنتَهي بِـ`.xlsx` — امتِدادٌ تُخَزِّنُه طَبَقَةُ Cloudflare (W13-3) افتِراضاً، فَيَصدُقُ «صاحِبُها وَحدَه»
            // في الطَلَبِ الأَوَّلِ وَحدَه ويَأخُذُ الدِراسَةَ مِن الحافَّةِ مَن يَحمِلُ الرابِط.
            http.Response.Headers.CacheControl = "no-store, private";
            var bytes = exporter.Export(session);
            return Results.File(bytes,
                contentType: "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                fileDownloadName: $"feasibility-{id:N}.xlsx");
        });

        // ═══ التَخارُج — حَقيبَةُ بَياناتِ المَتجَرِ كامِلَةً (‏ADR-020) ═══
        //
        // **‏`POST` لا `GET`، والفَرقُ مَفروضٌ بِفاحِصٍ قائِم**:
        // ‏`WriteEndpointGuardTests.No_get_endpoint_writes_state` يُحمِرُّ
        // أَيَّ `MapGet` فيه رَمزُ كِتابَة — والتَصديرُ يَكتُبُ قَيدَ
        // تَدقيق. والفِعلُ المُعلَنُ يُطابِقُ الواقِع.
        //
        // **والتَخويلُ أَوَّلُ سَطرٍ بَعدَ الهُوِيَّة** (القاعِدَة ٦)،
        // ودالَّتُه هي نَفسُها الَّتي تَقرَؤُها الشاشَةُ والخِدمَة —
        // فَثَلاثَةُ مَواضِعَ لا تَنجَرِف.
        // **والمَنطِقُ كُلُّه في الخِدمَة**: الجِسمُ يَحُلُّ الهُوِيَّةَ
        // والمُستَأجِرَ ويَرُدّ، ولا يَجمَعُ ولا يُدَقِّقُ ولا يَبني
        // أَرشيفاً — فَما يَقَع في جِسمِ نُقطَةٍ لا يُختَبَرُ إلّا
        // بِطَلَبِ HTTP كامِل.
        app.MapPost("/studio/apps/{slug}/export.zip", async (
            string slug, HttpRequest req,
            Services.Incubator.StudioAuth auth,
            Services.Queries.TenantDirectory tenants,
            Services.Export.TenantExportService export, Services.Queries.StudioQueries studioNames,
            CancellationToken ct) =>
        {
            auth.Load();
            if (!auth.IsAuthenticated) return Results.Redirect("/studio/auth");

            var result = await export.ProduceAsync(
                slug, await tenants.FindAsync(slug, ct), auth.UserId, await studioNames.ActorNameAsync(auth.UserId, ct),
                req.HttpContext.Connection.RemoteIpAddress?.ToString(), ct);

            return result.Refusal != Services.Export.TenantExportRefusal.None
                ? Results.Redirect($"/studio/apps/{slug}/export?err=" +
                      Services.Export.TenantExportAuthorization.Code(result.Refusal))
                : Results.File(result.Zip!, "application/zip", result.FileName);
        }).DisableAntiforgery();

        // ‏(‏2026-11-07، الموجَة ١٣ W13-1·٥ — ADR-049 §٢) خَرَجَ مِن هُنا `POST /studio/s/{id}/refine` — لا نِداءَ نَموذَجٍ مِن الاستوديو؛ و`RefineSectionAsync` بِلا مُنادٍ مُثَبَّتٌ يَتيماً في `StudioAnalysisRetiredTests`.

        // ═══ Cart + Checkout (نَمَط Order.V2) ══════════════════════════════
        // POST /{slug}/listings/{id}/cart/add — أَضِف إلى السَّلَّة.
        app.MapPost("/{slug}/listings/{id:guid}/cart/add",
            async (string slug, Guid id, HttpRequest req, IDocumentStore store, Services.Queries.TenantDirectory tenants) =>
        {
            var parsed = AuthHandlers.ParseToken(AuthSession.ResolveToken(req, slug));
            if (parsed is null) return Results.Redirect(Link(req, slug, $"login?returnUrl=/{slug}/listings/{id}"));
            var (userId, _, _) = parsed.Value;
            // **وبابُ السَلَّةِ بابُ الصَفحَةِ نَفسُه** (‏2026-10-24، تَيّارُ S15 البَند L): مَتجَرٌ لا يَستَعمِلُ نَمَطُه السَلَّة لا تُرسَمُ فيه
            // استِمارَتُها، ويُرَدُّ هُنا قَبلَ أَيِّ قِراءَةٍ لِلسَلَّةِ أَو كِتابَة — كانَ طَلَبٌ مَصنوعٌ يَكتُبُ سَلَّةً لا تَعرِضُها الواجِهَة.
            if (!Services.Patterns.CartDoor.Opens(Services.Patterns.PatternProfileResolver.Of(await tenants.FindAsync(slug))))
                return Results.Redirect(Link(req, slug, $"listings/{id}?err={Services.Patterns.CartDoor.ClosedCode}"));
            await using var s = store.LightweightSession(slug);
            var listing = await s.LoadAsync<Listing>(id);
            // ولا يوضَعُ في السَلَّةِ إعلانٌ حُذِفَ أَو أَخفاه المُشرِف (‏2026-10-24، تَدقيقُ الإطلاق lens-money-integrity-3): الحَذفُ ناعِمٌ فَكانَ `listing is null` لا يُمسِكُه.
            if (!Services.Deals.CheckoutCart.Buyable(listing)) return Results.Redirect(Link(req, slug, "explore"));
            // ولا إعلانَ أَغلَقَ مالِكُه حِسابَه (‏2026-10-30، تَدقيقُ الموجَة ١١ B-PRIV-1): وُلِدَت عَلَيه صَفقَةٌ مَربوطَةٌ بِحِسابٍ مَمحُوٍّ لا يُنَفِّذُها أَحَد.
            if (await Services.Deals.CheckoutCart.OwnerGoneAsync(s, listing)) return Results.Redirect(Link(req, slug, $"listings/{id}?err={Services.Deals.CheckoutCart.OwnerGoneCode}"));
            // **ولا يَشتَري المَرءُ إعلانَه** (‏ADR-033 §٦‑ب‑١ مُلحَقاً، ‏2026-10-11): كانَ هذا البابُ يَأخُذُ أَيَّ
            // إعلانٍ — والشاشَةُ وَحدَها تُخفي زِرَّ السَلَّةِ عَن مالِكِه، و`curl` لا يَرى الشاشَة — فَتولَدُ صَفقَةٌ
            // يَطلُبُ فيها المالِكُ مِن نَفسِه. يُرَدُّ قَبلَ أَيِّ كِتابَةٍ بِرَمزِ مَسارِ العَرضِ نَفسِه (`?err=self`)
            // وتَقرَؤُه صَفحَةُ الإعلانِ مِن القامُوس؛ والهُوِيَّةُ بِقيمَةِ المُعَرِّفِ بِالمُحَلِّلِ القائِم.
            if (ParseListingOwnerId(listing) == userId) return Results.Redirect(Link(req, slug, $"listings/{id}?err=self"));
            int.TryParse(req.Form["qty"].ToString(), out var qty);
            if (qty <= 0) qty = 1;
            var cart = await s.LoadAsync<ACommerce.Kit.Cart.Cart>(userId)
                ?? new ACommerce.Kit.Cart.Cart { Id = userId };
            // ونَمَطُ سَلَّةِ المَتجَر (‏2026-10-29، قَرارُ المالِك د2؛ تَوصيفُه `0dbb2dd`): «لِكُلِّ بائِعٍ سَلَّة» يَرُدُّ بائِعاً ثانِياً قَبلَ أَيِّ كِتابَة، والصَفحَةُ تَعرِضُ الإكمالَ أَو الإفراغ.
            if (await Services.Patterns.CartModes.RefusalAsync(await tenants.FindAsync(slug), s, cart, listing) is { } mixedOut)
                return Results.Redirect(Link(req, slug, $"listings/{id}?err={mixedOut}"));
            var existing = cart.Items.FirstOrDefault(i => i.ListingId == id);
            if (existing is not null) existing.Quantity += qty;
            else cart.Items.Add(new ACommerce.Kit.Cart.CartItem
            {
                ListingId = id, Title = listing.Title,
                UnitPriceSar = listing.Price, Quantity = qty
            });
            cart.UpdatedAt = DateTime.UtcNow;
            s.Store(cart);
            await s.SaveChangesAsync();
            return Results.Redirect(Link(req, slug, "cart"));
        }).DisableAntiforgery().RequireFormBody()
          .RequireStoreWritable();

        // POST /{slug}/cart/{listingId}/qty — تَعديل كَمِّيَّة.
        app.MapPost("/{slug}/cart/{listingId:guid}/qty",
            async (string slug, Guid listingId, HttpRequest req, IDocumentStore store) =>
        {
            var parsed = AuthHandlers.ParseToken(AuthSession.ResolveToken(req, slug));
            if (parsed is null) return Results.Redirect(Link(req, slug, "login"));
            var (userId, _, _) = parsed.Value;
            int.TryParse(req.Form["qty"].ToString(), out var qty);
            await using var s = store.LightweightSession(slug);
            var cart = await s.LoadAsync<ACommerce.Kit.Cart.Cart>(userId);
            if (cart is null) return Results.Redirect(Link(req, slug, "cart"));
            var item = cart.Items.FirstOrDefault(i => i.ListingId == listingId);
            if (item is null) return Results.Redirect(Link(req, slug, "cart"));
            if (qty <= 0) cart.Items.Remove(item); else item.Quantity = qty;
            cart.UpdatedAt = DateTime.UtcNow;
            s.Store(cart);
            await s.SaveChangesAsync();
            return Results.Redirect(Link(req, slug, "cart"));
        }).DisableAntiforgery().RequireFormBody()
          .RequireStoreWritable();

        app.MapPost("/{slug}/cart/clear", async (string slug, HttpRequest req, IDocumentStore store) =>
        {
            var parsed = AuthHandlers.ParseToken(AuthSession.ResolveToken(req, slug));
            if (parsed is null) return Results.Redirect(Link(req, slug, "login"));
            var (userId, _, _) = parsed.Value;
            await using var s = store.LightweightSession(slug);
            s.Delete<ACommerce.Kit.Cart.Cart>(userId);
            await s.SaveChangesAsync();
            return Results.Redirect(Link(req, slug, "cart"));
        }).DisableAntiforgery()
          .RequireStoreWritable();

        // POST /{slug}/checkout/details — خُطوَتا الإتمامِ الأولى والثانِيَة (‏2026-10-28، قَرارُ المالِك د60 «ب»؛ OWASP وCWE-598): كانَتا
        // `method="get"` فَالاسمُ والجَوّالُ والعُنوانُ في رابِطِ الصَفحَة (تَوصيفُه `bddc7ae`). صارَتا تُرسِلانِ هُنا فَتُحفَظُ في السَلَّة
        // (`Cart.Checkout`) ويَمضي الرابِطُ بِرَقمِ الخُطوَةِ وَحدَه؛ والقَرارُ — ما يُقبَلُ وإلى أَينَ — في `CheckoutDetails.Apply` النَقِيَّة.
        app.MapPost("/{slug}/checkout/details", async (string slug, HttpRequest req, IDocumentStore store) =>
        {
            var parsed = AuthHandlers.ParseToken(AuthSession.ResolveToken(req, slug));
            if (parsed is null) return Results.Redirect(Link(req, slug, "login"));
            var (userId, _, _) = parsed.Value;
            await using var s = store.LightweightSession(slug);
            var cart = await s.LoadAsync<ACommerce.Kit.Cart.Cart>(userId);
            if (cart is null || cart.Items.Count == 0) return Results.Redirect(Link(req, slug, "cart"));
            var next = Services.Deals.CheckoutDetails.Apply(cart, req.Form);
            s.Store(cart);
            await s.SaveChangesAsync();
            return Results.Redirect(Link(req, slug, Services.Deals.CheckoutDetails.StepPath(next)));
        }).DisableAntiforgery().RequireFormBody()
          .RequireStoreWritable();

        // POST /{slug}/checkout/submit — تَحويل السَّلَّة إلى صَفقَة + إفراغ.
        // كُلّ بَند في السَّلَّة → Deal مُنفَصِل (لِأَنّ الـ Deal فيه الإعلان
        // وكُلّ بَند قَد يَكون مالِكُه مُختَلِف). تَدخُلُ الصَفقَةُ بِمَرحَلَة **Offered**
        // (‏`DealsService.StartAsync`) **ومالِكُ إعلانِها طَرَفٌ مُقابِلٌ مِن الوِلادَة** —
        // `BindListingOwnerAsync` أَدناه — إلّا أَن يَكونَ المُشتَري نَفسَه، أَو إعلاناً لا يَحمِلُ
        // `owner_id` مُعَرِّفاً (إعلاناتُ البَذر)، فَتولَدُ بِلا طَرَف. **ولا يُخرِجُها مِن `Offered` إلّا
        // الطَرَف**: قَبولُ البائِعِ عَبرَ `/deals/{id}/accept`، أَو المَسارُ الإداريُّ بِجانِبِ المَتجَر —
        // فاعِلُ `Booked` الطَرَفُ المُقابِل، والمُشتَري لا يَحجِزُ طَلَبَه (‏ADR-033 §٦‑ط). وتاريخُ هذا
        // التَعليقِ — «Booked مُباشَرَةً» ثُمَّ «بِلا طَرَفٍ» ثُمَّ «المُشتَري يُحَرِّكُ Offered» — في ‏ADR-033
        // §٢‑ج‑أ و§٦‑ب‑١ و§٦‑ط: كُلٌّ صَدَقَ يَومَه وأُعيدَت كِتابَتُه إلى الكودِ ‏2026-10-11.
        app.MapPost("/{slug}/checkout/submit",
            async (string slug, HttpRequest req, IDocumentStore store,
                   Services.Deals.DealsService deals, Services.Deals.GatewayPayments gateway,
                   ACommerce.Kit.Payments.IPaymentProvider payments, Services.Deals.DealNotices notices, L l) =>
        {
            var parsed = AuthHandlers.ParseToken(AuthSession.ResolveToken(req, slug));
            if (parsed is null) return Results.Redirect(Link(req, slug, "login"));
            var (userId, _, _) = parsed.Value;
            var name  = req.Form["name"].ToString().Trim();
            var phone = req.Form["phone"].ToString().Trim();
            var addr  = req.Form["addr"].ToString().Trim();
            var pay   = req.Form["pay"].ToString().Trim();

            await using var s = store.LightweightSession(slug);
            var cart = await s.LoadAsync<ACommerce.Kit.Cart.Cart>(userId);
            if (cart is null || cart.Items.Count == 0) return Results.Redirect(Link(req, slug, "cart"));
            // مُراجَعَةُ السَلَّة (‏2026-10-24؛ ADR-032 §٨‑ح‑١).
            if (await Services.Deals.CheckoutCart.RefreshAsync(s, cart)) return Results.Redirect(Link(req, slug, Services.Deals.CheckoutPaymentPolicy
                .RefusalPath(Services.Deals.CheckoutCart.Changed)));

            var tenant = await s.LoadAsync<ACommerce.Kit.Tenants.Tenant>(slug);

            // ─── طَريقَةُ الدَفع — قَرارٌ واحِدٌ تَقرَؤُه الشاشَةُ أَيضاً ──
            // كانَ الشَرطُ هُنا `pay != «cod»` والاستِمارَةُ تُرسِل
            // `card|cash` — فَلا يَكذِبُ أَبَداً، وكُلُّ طَلَبٍ يَستَدعي
            // المُزَوِّد، **والدَفعُ عِندَ الاستِلامِ أَوَّلُها**.
            //
            // وبِطاقَةٌ في مَتجَرٍ لا يَقبِضُ **تُرَدُّ ولا تُبَدَّلُ
            // صامِتَةً**: تَحويلُ طَلَبِ بِطاقَةٍ إلى نَقدٍ بِلا كَلِمَةٍ
            // تَبديلُ عَقدٍ مِن تَحتِ المُشتَري. والسَلَّةُ تَبقى.
            //
            // **والمُزَوِّدُ يُسأَلُ عَن قُدرَتِه قَبلَ أَن يُنادى** (‏ADR-032
            // §٢‑د، ‏2026-10-11): رابِطٌ مَلصوقٌ وَحدَه كانَ يَفتَحُ البِطاقَةَ
            // عَلى `UnavailablePaymentProvider` في الإنتاج — فَشَلٌ مُؤَكَّد.
            //
            // **ومَتجَرٌ رَبَطَ مِفتاحَه يَقبِضُ بِبَوّابَتِه** (‏ADR-032 الخُطوَة 8 — شَطرُ `CardOffered`، ‏2026-10-12؛ ولا يُعادُ حَرفٌ فَوقَ
            // ما سَبَق): المُدخَلانِ أَعلاه كَما كانا، وتُحسَبُ مَعَهُما مَرَّةً — بِالدالَّةِ الَّتي تُناديها الشاشَةُ بِحَرفِها — ثَلاثَةُ البَوّابَة
            // (مِفتاحٌ مَختومٌ مَربوط، خِزانَةٌ تَفُكّ، عَميلٌ مُسَجَّل)؛ والقَرارُ نَقِيٌّ في `CheckoutCardFacts`. فَفي الإنتاجِ البِطاقَةُ بِالثَلاثَةِ
            // لا بِغَيرِها، ومَتجَرٌ بِمِفتاحٍ لا يَقبِضُ بِمُزَوِّدِ النُسخَةِ في أَيِّ بيئَة.
            var pattern = PatternFromTenant(tenant);
            var card = await gateway.CardFactsAsync(slug, tenant?.PaymentProviderConfigured ?? false, ACommerce.Kit.Payments.PaymentChargeSurface.CanCharge(payments), cart, pattern);
            var (payMethod, payRefusal) = Services.Deals.CheckoutPaymentPolicy.Decide(pay, card.Collects, card.ChargerCanCharge);
            if (payRefusal is not null)
                return Results.Redirect(Link(req, slug, Services.Deals.CheckoutPaymentPolicy
                    .RefusalPath(card.GatewayRefusal ?? payRefusal)));

            // ─── بَوّابَةُ المَتجَر (‏ADR-032 الخُطوَة 10، تَيّارُ S9، ‏2026-10-12) ─────────────────────────────
            // البِطاقَةُ في مَتجَرٍ يَفُكُّ مِفتاحَ بَوّابَتِه تُدفَعُ عَلى صَفحَتِها المُستَضافَةِ بَعدَ أَن تولَدَ الصَفَقات: فاتورَةٌ واحِدَةٌ
            // لِلسَلَّةِ كُلِّها، ولا حَجزَ عِندَ الباب — فَنافِذَةُ ‏ADR-036 §٨‑٣ لا تَقَعُ لَها. ويُسأَلُ مَرَّةً قَبلَ الحَلقَة؛ وما سِواه كَما كان.
            // (‏2026-10-12، الخُطوَة 8: والسُؤالُ صارَ مُدخَلَ القَرارِ نَفسَه — `card.ThroughGateway` — لا فَكّاً ثانِياً لِلمِفتاح.)
            var viaGateway = Services.Deals.CheckoutPaymentPolicy.CallsProvider(payMethod) && card.ThroughGateway;
            Guid firstDealId = Guid.Empty;
            // الصَفَقاتُ الَّتي لَها مالِكٌ — يُشعَرُ بَعدَ الحَفظِ لا داخِلَ الحَلقَة (P1-5).
            var born = new List<Guid>();
            // ومالِكُ إعلانِ كُلِّ صَفقَةٍ وُلِدَت بِتَرتيبِها — مَجموعاتُ الشَحنِ بَعدَ الحَلقَة (‏2026-10-29، قَرارُ المالِك د13 «ب»).
            var bornVendors = new List<(Guid DealId, string Vendor)>();
            var created = new List<Guid>();
            // وتَعَذُّرُ الحَجزِ عِندَ مُزَوِّدِ النُسخَةِ يوقِفُ الحَلقَةَ ويُلغي ما وُلِدَ — كَفَشَلِ فَتحِ الفاتورَة (‏2026-10-29، قَرارُ المالِك د8 (٢)).
            var holdFailed = false;
            // **والسَلَّةُ يُطالَبُ بِها بِوِلادَةِ صَفقَةِ بَندِها الأَوَّل** (‏2026-10-24، تَدقيقُ الإطلاق lens-money-integrity-1؛ ‏ADR-036 §١٤): مُعَرِّفُ كُلِّ صَفقَةٍ مِن
            // نُسخَةِ السَلَّةِ الَّتي قُرِئَت (`CheckoutClaim.DealIdFor`)، فَإرسالٌ ثانٍ قَرَأَ النُسخَةَ نَفسَها يُرَدُّ حِفظُ بَندِه الأَوَّلِ قَبلَ أَيِّ حَجزٍ أَو فاتورَةٍ
            // أَو إشعار، ويَعودُ إلى «صَفقاتي» حَيثُ صَفَقاتُ الأَوَّل. كانَ يَلِدُ مَجموعَةً ثانِيَة (تَوصيفُه `94a7ef0`).
            var line = 0;
            foreach (var item in cart.Items)
            {
                var listing = await s.LoadAsync<Listing>(item.ListingId);
                // ودِفاعٌ أَخيرٌ بِالدالَّةِ نَفسِها: إعلانٌ حُذِفَ بَينَ المُراجَعَةِ والحَلقَةِ يُتَخَطّى (‏2026-10-24).
                if (!Services.Deals.CheckoutCart.Buyable(listing)) { line++; continue; }

                var amount = item.UnitPriceSar * item.Quantity;
                Services.Deals.Deal deal;
                try
                {
                    deal = await deals.StartAsync(slug, pattern,
                        initiatorId: userId, initiatorName: name,
                        listingId: item.ListingId, listingTitle: item.Title,
                        amountSar: amount,
                        id: Services.Deals.CheckoutClaim.DealIdFor(slug, userId, cart.UpdatedAt, line++, item.ListingId),
                        // وطَريقُ بَوّابَةِ المَتجَرِ يُعَلَّمُ في الوِلادَةِ نَفسِها — فَلا تَعلَقُ صَفقَتُه بِلا فاتورَةٍ وتَدخُلُ «دَفع» بِلا مال
                        // (‏2026-10-13، G5 (xvi-g)؛ `GatewayPayments.MarkedAtBirth` و`AwaitsPayment`). وما سِواه بِحَرفِه.
                        // (‏2026-11-05، الموجَة ١٢ G3 · ٨ — D-6): وتَجميعُ فِئَةِ الإعلانِ مِن فِئاتِ المَتجَرِ (`DealReturnRequest.CategoryKindOf`) — يَقرَؤُه «طَلَب استِرجاع»
                        // فَلا يُرسَمُ عَلى خِدمَةٍ أَو فَعّالِيَّة (د30)؛ وبِلا تَجميعٍ لا مِفتاح.
                        attributes: Services.Deals.DealReturnRequest.KindAtBirth(Services.Deals.GatewayPayments.MarkedAtBirth(new()
                        {
                            ["qty"] = item.Quantity.ToString(),
                            // بِالثابِتَينِ لا بِحَرفِيَّة: القارِئُ (تَفصيلُ الصَفقَةِ لِلبائِع)
                            // يَقرَأُ نَفسَ الحَرف (P1-4).
                            [Services.Deals.Deal.DeliveryAddressAttribute] = addr,
                            [Services.Deals.Deal.DeliveryPhoneAttribute] = phone,
                            // المُطَبَّعَةُ لا الخام — فَما يُقرَأُ مِن
                            // الصَفقَةِ بَعدَ سَنَةٍ قيمَةٌ مِن المَعجَم. وبِالثابِتِ الَّذي يَقرَأُ بِه
                            // `DealsPolicy` لا بِحَرفِيَّة — الكاتِبُ والقارِئُ حَرفٌ واحِد.
                            [Services.Deals.CheckoutPayMethods.AttributeKey] = payMethod
                        }, viaGateway), Services.Deals.DealReturnRequest.CategoryKindOf(tenant?.Categories, listing.CategorySlug)));
                }
                catch (JasperFx.ConcurrencyException) when (created.Count == 0)
                {
                    return Results.Redirect(Link(req, slug, "deals"));
                }
                if (firstDealId == Guid.Empty) firstDealId = deal.Id;
                created.Add(deal.Id);
                // **والحَجزُ ومَراجِعُه قَبلَ الرَبط** (‏ADR-036 §٨، ‏2026-10-12؛ مُراجَعَةُ تَيّارِ S6a الأولى — ولا
                // يُعادُ حَرفٌ فَوقَه): كانَت كُتلَةُ الدَفعِ بَعدَ رَبطِ البائِع، والصَفقَةُ بَعدَ الرَبطِ في قائِمَتِه وهو
                // طَرَفٌ يُلغي عِندَ `Offered` — فَإلغاؤُه أَثناءَ نِداءِ المُزَوِّدِ لا يَجِدُ `payment_id` فَلا يُستَرجَعُ شَيء،
                // ثُمَّ يُلحَقُ المَرجِعُ عَلى صَفقَةٍ مُلغاة (`DealCheckoutPaymentOrderTests`). فَيُحجَزُ المَبلَغُ ويُلحَقُ
                // مَرجِعُه ما دامَت الصَفقَةُ لا يَراها غَيرُ المُشتَري ومالِكِ التَطبيق، ثُمَّ يُربَطُ البائِع.
                // اِحجِز المَبلَغ عَبر مُزَوِّد الدَّفع (Authorize، لا
                // capture بَعد — يَتِمّ الـ capture عِندَ تَأكيد البائِع).
                // (و«عِندَ تَأكيدِ البائِع» لَم يَصدُق حَرفاً: القَبضُ عِندَ دُخولِ `Paid` في `MoveAsync`، وكانَ
                // يُدخِلُها أَيُّ الطَرَفَين؛ ومُنذُ ‏ADR-033 §٦‑ط (‏2026-10-11) يُدخِلُها المُشتَري وَحدَه — فاعِلُ
                // `Paid` — بِنَقرَةِ «تَأكيد: دَفع». يُصَحَّحُ ولا يُعادُ حَرفٌ فَوقَه.)
                // **والنَقدُ عِندَ الاستِلامِ لا يَستَدعي المُزَوِّد** —
                // والقَرارُ مِن الدالَّةِ النَقِيَّةِ لا مِن حَرفِيَّةٍ
                // في الجِسم.
                // idempotency-key بِـ dealId يَمنَع تَكرار الـ authorize
                // لَو أَعادَ المُستَخدِم submit بِنَفس النَّموذَج.
                // (‏2026-10-24، تَدقيقُ الإطلاق lens-money-integrity-1 — ولا يُعادُ حَرفٌ فَوقَه: لَم يَصدُق قَبلَ اليَوم — المُعَرِّفُ كانَ جَديداً في كُلِّ إرسال
                // فَالمِفتاحُ لا يَمنَعُ شَيئاً (تَوصيفُه `94a7ef0`). وصَدَقَ بِالمُطالَبَةِ أَعلاه: المُعَرِّفُ مِن نُسخَةِ السَلَّة، والإرسالُ الثاني يُرَدُّ قَبلَ هذا السَطر.)
                if (Services.Deals.CheckoutPaymentPolicy.CallsProvider(payMethod))
                {
                    // وبِبَوّابَةِ المَتجَرِ لا حَجزَ هُنا — الفاتورَةُ بَعدَ الحَلقَة (‏ADR-032 الخُطوَة 10).
                    if (!viaGateway)
                    try
                    {
                        var pr = await payments.AuthorizeAsync(new(
                            AmountSar: amount,
                            Description: $"{tenant?.Name ?? slug} — {item.Title}",
                            CustomerId: userId.ToString(),
                            CustomerPhone: phone,
                            Metadata: new() { ["deal_id"] = deal.Id.ToString() }),
                            idempotencyKey: $"deal_{deal.Id}");
                        await deals.AttachRefAsync(slug, deal.Id, "payment_id",     pr.PaymentId);
                        await deals.AttachRefAsync(slug, deal.Id, "payment_status", pr.Status.ToString());
                        // **ووَضعُ التَجرِبَةِ يُعلَنُ في القاعِدَةِ لا
                        // في الشاشَةِ وَحدَها** — بِالآلِيَّةِ نَفسِها
                        // الَّتي تَكتُبُ المَرجِعَينِ فَوقَه، بِلا حَقلٍ
                        // جَديدٍ ولا مَعجَمٍ ثانٍ. ADR-025.
                        if (ACommerce.Kit.Payments.PaymentSimulationSurface.IsSimulated(payments))
                            await deals.AttachRefAsync(slug, deal.Id,
                                ACommerce.Kit.Payments.SimulatedPaymentProvider.ModeRefKey,
                                ACommerce.Kit.Payments.SimulatedPaymentProvider.ConfiguredValue);
                    }
                    catch (Exception ex)
                    {
                        // فَشَل الدَّفع لا يَكسِر الـ POST بِأَكمَلِه — الصَّفقَة
                        // تَبقى في حالَة Offered لكِن مَعلَّمَة بِخَطَأ، والمالِك
                        // يَستَطيع رُؤيَتها يَدَويّاً.
                        await deals.AttachRefAsync(slug, deal.Id, "payment_error", ex.Message);
                        holdFailed = true;
                    }
                }
                // (‏2026-10-29، قَرارُ المالِك د8 (٢) — ولا يُعادُ حَرفٌ فَوقَ ما سَبَق: «الصَّفقَة تَبقى في حالَة Offered … والمالِك يَستَطيع رُؤيَتها» لَم يَعُد —
                // سُلوكٌ واحِدٌ في الطَريقَين: لا يولَدُ بَندٌ بَعدَه، وتُلغى صَفَقاتُ السَلَّةِ بَعدَ الحَلقَةِ ويُفَكُّ ما حُجِز، والسَلَّةُ كَما هي بِرَمزِها.)
                if (holdFailed) break;

                if (listing.Attributes.TryGetValue("owner_id", out var oid))
                {
                    await deals.AttachRefAsync(slug, deal.Id, "listing_owner", oid);
                    // **والبائِعُ طَرَفٌ مُقابِلٌ مِن الوِلادَة** (‏ADR-033 §٦،
                    // ‏2026-10-11): صُفوفُ `counterparty` في الكاتالوج (Booked ·
                    // Shipping · Delivered) تُسَمّيه مِن أَوَّلِ لَحظَة، و`/accept`
                    // يَبقى فِعلَه هُوَ — بِهُوِيَّتِه لا بِاستِعارَةِ المُبادِر.
                    await deals.BindListingOwnerAsync(slug, deal.Id, oid);
                    born.Add(deal.Id);
                    bornVendors.Add((deal.Id, oid));
                }
            }

            // **الفاتورَةُ الواحِدَةُ قَبلَ حَذفِ السَلَّة** (‏ADR-032 الخُطوَة 10): بِمَجموعِ الصَفَقاتِ ومُعَرِّفاتِها، ورابِطُ العَودَةِ صَفحَةُ
            // `pay/return` بِالصَفقَةِ الأولى. وإن لَم تُفتَح أَلغَت الخِدمَةُ الصَفَقاتِ بِاسمِ المُشتَري ولَم يُخصَم شَيء — فَتَعودُ الاستِمارَةُ
            // بِرَمزِها والسَلَّةُ كَما هي. وإن فُتِحَت حُوِّلَ المُشتَري إلى صَفحَةِ الدَفعِ المُستَضافَة.
            // **ولا يُشعَرُ بائِعٌ بِطَلَبٍ لَم تُفتَح فاتورَتُه — لا بِوِلادَتِه ولا بِإلغائِه** (‏2026-10-13، G5 (xv-g)؛ ‏ADR-032 §٨‑ح‑١٠؛ قَرارٌ لا تَرتيبُ
            // أَسطُر): الرُجوعُ أَدناه قَبلَ إشعارِ الوِلادَة، فَيَسمَعُ البائِعُ بِالطَلَبِ حينَ يَقدِرُ المُشتَري عَلى دَفعِه؛ والإلغاءُ بِاسمِ المُشتَري
            // لا يُخبِرُ أَحَداً (`DealNotices.TellsTheBuyer`، ولا إشعارَ إلغاءٍ لِبائِعٍ في الأُنبوبِ كُلِّه)، وسَبَبُه مَكتوبٌ عَلى الصَفقَةِ في قائِمَتِه.
            // ومُثَبَّتٌ في `GatewayOpenFailureNoticesTests`.
            // (‏2026-10-29، قَرارُ المالِك د8 — ولا يُعادُ حَرفٌ فَوقَه: «ولا إشعارَ إلغاءٍ لِبائِعٍ في الأُنبوبِ كُلِّه» لَم يَعُد يَصدُق — صارَ لِلبائِعِ إشعارُ إلغاءٍ
            // واحِدٌ (`DealNotices.NotifyVendorCancelledAsync`) تَمُرُّ بِه أَبوابُ الإلغاء؛ والقَرارُ نَفسُه يَستَثني هذا الفَرع: لَم يُخبَر بِالوِلادَةِ فَلا يُخبَرُ بِالإلغاء.)
            // والحَجزُ الَّذي تَعَذَّرَ يَمشي طَريقَ الفاتورَةِ الَّتي لَم تُفتَح بِحَرفِه: الإلغاءُ بِاسمِ المُشتَري، والسَلَّةُ بِنُسخَةٍ جَديدَة، والرُجوعُ بِرَمزِه قَبلَ أَيِّ إشعار.
            if (holdFailed)
            {
                await gateway.CancelUnsecuredAsync(slug, new Services.Deals.DealPayer(userId), created, l["checkout.payment.cancel_hold_failed"]);
                cart.UpdatedAt = DateTime.UtcNow; s.Store(cart); await s.SaveChangesAsync();
                return Results.Redirect(Link(req, slug, Services.Deals.CheckoutPaymentPolicy.RefusalPath(Services.Deals.CheckoutPayMethods.HoldFailed)));
            }
            var opened = viaGateway && created.Count > 0 ? await gateway.OpenInvoiceAsync(slug, new Services.Deals.DealPayer(userId), created,
                tenant?.Name ?? slug, Billing.PayPalOrderSurface.OriginFrom(req) + Link(req, slug, Services.Deals.GatewayReturn.PathFor(firstDealId, null)), l) : null;
            // والسَلَّةُ تَبقى — بِنُسخَةٍ جَديدَة (‏2026-10-24، ‏ADR-036 §١٤): صَفَقاتُ هذِه المُحاوَلَةِ أُلغِيَت بِمُعَرِّفاتِ نُسخَتِها، فَإعادَةُ المُشتَري تَلِدُ بِغَيرِها.
            if (opened is { Ok: false }) { cart.UpdatedAt = DateTime.UtcNow; s.Store(cart); await s.SaveChangesAsync(); }
            if (opened is { Ok: false }) return Results.Redirect(Link(req, slug, Services.Deals.CheckoutPaymentPolicy
                .RefusalPath(Services.Deals.CheckoutPayMethods.GatewayOpenFailed)));

            // **ومُنتَجاتُ البائِعِ الواحِدِ مِن هذِه السَلَّةِ تُشحَنُ بِطَلَبٍ واحِدٍ وبوليصَةٍ واحِدَة** (‏2026-10-29، قَرارُ المالِك د13 «ب»؛ تَوصيفُه `ee46c53`):
            // يُكتَبُ لِكُلِّ صَفقَةٍ مِن مَجموعَةِ بائِعٍ (اثنَتانِ فَأَكثَر) أَخَواتُها — نَسَقُ أَخَواتِ الفاتورَة — بَعدَ أَن نَجَحَ الطَلَب، ولا يُكتَبُ لِصَفقَةٍ وَحدَها لِبائِعِها.
            // والصَفقَةُ لِكُلِّ بَندٍ كَما كانَت: التَجميعُ عِندَ الشَحن (`DealShipping.ShipAsync`) لا في نَموذَجِ الصَفقَة.
            await Services.Deals.DealShipGroup.WriteAsync(deals, slug, bornVendors);

            s.Delete<ACommerce.Kit.Cart.Cart>(userId);
            await s.SaveChangesAsync();
            // **بَعدَ الحَفظ**: إشعارٌ لِمالِكِ إعلانِ كُلِّ صَفقَةٍ عَلى الأُنبوبِ القائِم
            // (وَثيقَةٌ ثُمَّ جَرَسٌ ثُمَّ دَفعٌ فَوريّ) — كانَ صِفراً، فَالبائِعُ لا يَعلَمُ
            // بِالطَلَبِ إلّا إن فَتَحَ «صَفقات» بِنَفسِه (P1-5). التَركيبُ في `DealNotices`.
            await notices.NotifyNewDealsAsync(slug, born, l);

            return Results.Redirect(opened?.Url ?? Link(req, slug, firstDealId == Guid.Empty ? "deals" : $"deals/{firstDealId}"));
        }).DisableAntiforgery().RequireFormBody()
          .RequireStoreWritable();

        // POST /{slug}/vendor/{vendorId}/chat — اِبدَأ مُحادَثَة مَع بائِع.
        //
        // كانَ يَرتَدُّ إلى `chat/{id}` — مَسارٌ **لا صَفحَةَ لَه**: صِفرُ `@page`
        // بِـ`/{slug}/chat/` في المُستَودَع (مَقيس ‏2026-10-11)، وغُرفَةُ
        // المُحادَثَةِ `chats/{conversationId}` (`ChatRoom.razor`). فَكانَ زِرُّ
        // «تَواصَل مَع البائِع» في `VendorProfile` يُنشِئُ المُحادَثَةَ **ثُمَّ
        // يُسقِطُ الناقِرَ عَلى «غَيرُ مَوجود»** — بابٌ يَفتَحُ عَلى لا شَيء
        // (القاعِدَة ١٢)؛ وأُنبوبا البَدءِ الآخَران (`listings/{id}/chat`،
        // `users/{userId}/chat`) يَرتَدّانِ إلى `chats/` أَصلاً. مُثَبَّتٌ في
        // `ChatStartRedirectTests`.
        app.MapPost("/{slug}/vendor/{vendorId:guid}/chat",
            async (string slug, Guid vendorId, HttpRequest req, IDocumentStore store) =>
        {
            var parsed = AuthHandlers.ParseToken(AuthSession.ResolveToken(req, slug));
            if (parsed is null) return Results.Redirect(Link(req, slug, "login"));
            var (userId, _, _) = parsed.Value;
            await using var s = store.LightweightSession(slug);
            var me = await s.LoadAsync<User>(userId);
            var vendor = await s.LoadAsync<User>(vendorId);
            // ‏(‏2026-10-30، الموجَة ١٢ F2 · ٥؛ تَوصيفُه 9dc8354) بائِعٌ غائِبٌ أَو أَغلَقَ حِسابَه (`AccountErasure.PartnerGone`) يُرَدُّ إلى صَفحَتِه قَبلَ أَيِّ كِتابَة — كانَ
            // البابُ لا يَسأَلُ شَيئاً فَتُفتَحُ مُحادَثَةٌ مَعَ حِسابٍ مَمحُوّ. والصَفحَةُ لا تَرسُمُ الزِرَّ لَه بِالسُؤالِ نَفسِه.
            if (Services.Identity.AccountErasure.PartnerGone(vendor)) return Results.Redirect(Services.ChatStartReturn.Failure(Link(req, slug, $"vendor/{vendorId}"), Services.ChatStartReturn.PartnerMissing));
            // اِبحَث مُحادَثَة قائِمَة بَين الطَّرَفَين (بِأَيّ اتِّجاه).
            var existing = await s.Query<ACommerce.Kit.Chat.Conversation>()
                .Where(c => (c.OwnerId == userId && c.PartnerId == vendorId)
                         || (c.OwnerId == vendorId && c.PartnerId == userId))
                .FirstOrDefaultAsync();
            if (existing is not null)
                return Results.Redirect(Link(req, slug, $"chats/{existing.Id}"));
            var convo = new ACommerce.Kit.Chat.Conversation
            {
                Id = Guid.NewGuid(),
                // ‏(‏2026-10-30، B-PRIV-3؛ د40 «ج») بِـ`ActorName.Of` لا `FullName` — اسمُ نَشاطِ البائِعِ حَيثُ وُجِد، كَصَفحَتِه وصَفحَةِ الصَفقَة.
                OwnerId = userId, OwnerName = Services.Queries.ActorName.Of(me) ?? "أَنا",
                PartnerId = vendorId, PartnerName = Services.Queries.ActorName.Of(vendor) ?? "البائِع",
                CreatedAt = DateTime.UtcNow, LastAt = DateTime.UtcNow
            };
            s.Store(convo);
            await s.SaveChangesAsync();
            return Results.Redirect(Link(req, slug, $"chats/{convo.Id}"));
        }).DisableAntiforgery()
          .RequireStoreWritable();

        // ─── لا «تَقييمَ نِيابَةً» مِن الاستوديو (‏2026-10-29، قَرارُ المالِك د39 «ب») ─────────
        // كانَت هُنا `POST /studio/apps/{slug}/deals/{id}/review`: تَسأَلُ مِلكِيَّةَ المَتجَرِ ثُمَّ تَكتُبُ بِاسمِ أَيِّ الطَرَفَينِ تَقييماً «مَوثوقاً» في أَيِّ
        // مَرحَلَةٍ بِلا `DealReviewAuthorization` ولا مُعَرِّفٍ حَتمِيّ (تَوصيفُها `DealStudioProxyReviewTests`). «لا يكتب التقييم إلا صاحبه بعد اكتمال
        // صفقته» — فَحُذِفَت هِيَ واستِمارَتُها ونَصُّ تَلميحِها، وبَقِيَ بابُ العُضوِ `/{slug}/deals/{id}/review` بِـ`DealReviews` الكاتِبَ الوَحيد.

        // ─── Studio Listings moderation (إخفاء/إظهار/حَذف إشرافيّ) ───────
        app.MapPost("/studio/apps/{slug}/listings/{id:guid}/moderate",
            async (string slug, Guid id, HttpRequest req, IDocumentStore store,
                   Services.Incubator.StudioAuth auth,
                   Services.Audit.AuditWriter audit) =>
        {
            if (!await StudioOwnsAsync(store, auth, slug)) return Results.Redirect("/studio");
            var action = req.Form["action"].ToString().Trim();   // hide | unhide | delete
            var reason = req.Form["reason"].ToString().Trim();
            await using var s = store.LightweightSession(slug);
            var modId = auth.UserId!.Value;
            switch (action)
            {
                case "hide":
                    s.Events.Append(id, new ACommerce.Kit.Listings.ListingModerated(
                        id, Hidden: true, Reason: string.IsNullOrEmpty(reason) ? "إشرافيّ" : reason,
                        ModeratorId: modId, At: DateTime.UtcNow));
                    break;
                case "unhide":
                    s.Events.Append(id, new ACommerce.Kit.Listings.ListingModerated(
                        id, Hidden: false, Reason: "", ModeratorId: modId, At: DateTime.UtcNow));
                    break;
                case "delete":
                    s.Events.Append(id, new ACommerce.Kit.Listings.ListingDeleted(id, DateTime.UtcNow));
                    break;
            }
            await s.SaveChangesAsync();
            await audit.WriteAsync(slug, modId, "مالِك التَّطبيق",
                $"listing.{action}", "listing", id.ToString(), note: reason,
                ip: req.HttpContext.Connection.RemoteIpAddress?.ToString());
            return Results.Redirect($"/studio/apps/{slug}/listings");
        }).RequireFormBody().DisableAntiforgery();

        // ─── Studio Tickets (دَعم فَنّيّ — رَدّ + إغلاق) ──────────────────
        app.MapPost("/studio/apps/{slug}/tickets/{id:guid}/reply",
            async (string slug, Guid id, HttpRequest req, IDocumentStore store,
                   Services.Incubator.StudioAuth auth,
                   Services.Audit.AuditWriter audit) =>
        {
            if (!await StudioOwnsAsync(store, auth, slug)) return Results.Redirect("/studio");
            var body = req.Form["body"].ToString().Trim();
            if (string.IsNullOrEmpty(body))
                return Results.Redirect($"/studio/apps/{slug}/tickets/{id}?err=empty");
            await using var s = store.LightweightSession(slug);
            var evt = new ACommerce.Kit.Support.TicketReplied(
                TicketId: id, ReplyId: Guid.NewGuid(),
                AuthorName: "دَعم التَّطبيق",
                FromStaff: true, Body: body, At: DateTime.UtcNow);
            s.Events.Append(id, evt);
            await s.SaveChangesAsync();
            await audit.WriteAsync(slug, auth.UserId, "مالِك التَّطبيق",
                "ticket.reply", "ticket", id.ToString(),
                note: body.Length > 80 ? body[..80] + "…" : body,
                ip: req.HttpContext.Connection.RemoteIpAddress?.ToString());
            return Results.Redirect($"/studio/apps/{slug}/tickets/{id}?replied=1");
        }).RequireFormBody().DisableAntiforgery();

        app.MapPost("/studio/apps/{slug}/tickets/{id:guid}/close",
            async (string slug, Guid id, HttpRequest req, IDocumentStore store,
                   Services.Incubator.StudioAuth auth,
                   Services.Audit.AuditWriter audit) =>
        {
            if (!await StudioOwnsAsync(store, auth, slug)) return Results.Redirect("/studio");
            await using var s = store.LightweightSession(slug);
            s.Events.Append(id, new ACommerce.Kit.Support.TicketClosed(id, DateTime.UtcNow));
            await s.SaveChangesAsync();
            await audit.WriteAsync(slug, auth.UserId, "مالِك التَّطبيق",
                "ticket.close", "ticket", id.ToString(),
                ip: req.HttpContext.Connection.RemoteIpAddress?.ToString());
            return Results.Redirect($"/studio/apps/{slug}/tickets/{id}?closed=1");
        }).DisableAntiforgery();

        // ═══ النَّمَط العامّ: عُروض → صَفقات بَين عِدَّة أَدوار (عميل) ═══
        // عميل يُقَدِّم عَرضاً على إعلان → يُنشِئ Deal(Offered).
        app.MapPost("/{slug}/listings/{id:guid}/deal",
            async (string slug, Guid id, HttpRequest req, IDocumentStore store, Services.Queries.AccountQueries actorNames,
                   Services.Deals.DealsService deals, Services.Deals.DealNotices notices, L l) =>
        {
            var parsed = AuthHandlers.ParseToken(AuthSession.ResolveToken(req, slug));
            if (parsed is null) return Results.Redirect(Link(req, slug, $"login?returnUrl=/{slug}/listings/{id}"));
            var (userId, tenantSlug, _) = parsed.Value;
            if (tenantSlug != slug) return Results.Redirect(Link(req, slug, "login"));
            var userName = await actorNames.ActorNameAsync(slug, userId) ?? "عميل";

            decimal.TryParse(req.Form["amount"].ToString(), out var amount);
            var note = req.Form["note"].ToString().Trim();

            await using var qs = store.QuerySession(slug);
            var listing = await qs.LoadAsync<Listing>(id);
            if (listing is null || listing.IsDeleted) return Results.Redirect(Link(req, slug, "explore"));
            // ‏(‏2026-10-30، الموجَة ١٢ F2 · ٨؛ تَوصيفُه 557b8e2) ولا عَرضَ عَلى إعلانٍ أَغلَقَ مالِكُه حِسابَه — سُؤالُ بابَي السَلَّةِ والعَرضِ بِعَينِه (`CheckoutCart.OwnerGoneAsync`)؛
            // كانَ يُولِدُ صَفقَةً مَربوطَةً بِحِسابٍ مَمحُوٍّ لا يُنَفِّذُها أَحَد. والصَفحَةُ لا تَرسُمُ الاستِمارَةَ لَه بِالسُؤالِ نَفسِه.
            if (await Services.Deals.CheckoutCart.OwnerGoneAsync(qs, listing)) return Results.Redirect(Link(req, slug, $"listings/{id}?err={Services.Deals.CheckoutCart.OwnerGoneCode}"));
            if (listing.Attributes.TryGetValue("owner_id", out var oid) && oid == userId.ToString())
                return Results.Redirect(Link(req, slug, $"listings/{id}?err=self"));

            var tenantDoc = await qs.LoadAsync<ACommerce.Kit.Tenants.Tenant>(slug);
            var pattern = PatternFromTenant(tenantDoc);
            var deal = await deals.StartAsync(slug, pattern,
                initiatorId: userId, initiatorName: userName,
                listingId: id, listingTitle: listing.Title,
                amountSar: amount > 0 ? amount : listing.Price,
                attributes: string.IsNullOrEmpty(note) ? null : new() { ["note"] = note });

            if (oid is not null && Guid.TryParse(oid, out var ownerGuid))
                await deals.AttachRefAsync(slug, deal.Id, "listing_owner", ownerGuid.ToString());
            // **ومالِكُ الإعلانِ يُشعَرُ بِالعَرض** — كانَ هذا المَسارُ يُولِدُ الصَفقَةَ بِصِفرِ إشعارٍ
            // و`/checkout/submit` يُشعِر (فَجوَةٌ تَرَكَتها P1-5): البائِعُ لا يَعلَمُ بِعَرضٍ يَنتَظِرُ قَبولَه
            // إلّا إن فَتَحَ «صَفقات». النِداءُ نَفسُه بَعدَ أَن حُفِظَت الصَفقَةُ ومَرجِعُها، والتَركيبُ في
            // `DealNotices` (عَرضٌ عَلى إعلانٍ بِلا مالِكٍ لا يُشعِرُ أَحَداً — تَقرَأُ المَرجِعَ المَحفوظ).
            await notices.NotifyNewDealsAsync(slug, new[] { deal.Id }, l);

            return Results.Redirect(Link(req, slug, $"deals/{deal.Id}"));
        }).DisableAntiforgery().RequireFormBody()
          .RequireStoreWritable();

        // مالِك الإعلان يَقبَل عَرضاً → Booked + يُصبِح الطَّرَف الثاني.
        // (ولِصَفقَةِ السَلَّةِ هُوَ الطَرَفُ مِن الوِلادَة — ‏ADR-033 §٦‑ب‑١ — فَالقَبولُ يُحَرِّكُها
        // ولا يُعَيِّنُه؛ وفي العَرضِ عَلى إعلانٍ يُعَيِّنُه ثُمَّ يُحَرِّك. صُحِّحَ ‏2026-10-11، مُراجَعَةٌ ثالِثَة.)
        //
        // **والحارِسُ في تَوقيعِ الخِدمَة** (القاعِدَة ٦؛ ‏ADR-033 §٢‑ج‑أ،
        // ‏2026-10-11): كانَت هذِه النُقطَةُ تُعَيِّنُ **الناقِرَ نَفسَه** طَرَفاً
        // مُقابِلاً لِأَيِّ صَفقَةٍ بِجَلسَةِ مَتجَرٍ وَحدَها (موجَزُ الفَجَوات
        // P0-3) — والشاشَةُ تُخفي الزِرَّ عَن غَيرِ المالِك، و`curl` لا يَرى
        // الشاشَة. القَرارُ كُلُّه في `DealAcceptAuthorization.Validate`
        // النَقِيَّة، وهذا المَسارُ يُصَرِّحُ بِهُوِيَّةِ القابِلِ فَقَط؛
        // والرَفضُ يَعودُ إلى الصَفحَةِ بِرَمزِه — نَسَقُ `/cancel` نَفسُه.
        app.MapPost("/{slug}/deals/{id:guid}/accept",
            async (string slug, Guid id, HttpRequest req, IDocumentStore store, Services.Queries.AccountQueries actorNames,
                   Services.Deals.DealsService deals, Services.Deals.DealNotices notices, L l) =>
        {
            var parsed = AuthHandlers.ParseToken(AuthSession.ResolveToken(req, slug));
            if (parsed is null) return Results.Redirect(Link(req, slug, "login"));
            var (userId, _, _) = parsed.Value;
            var userName = await actorNames.ActorNameAsync(slug, userId) ?? "المالِك";
            var res = await deals.AcceptAsync(slug, id, new Services.Deals.DealAcceptor(userId, userName));
            // والمُشتَري يَعلَمُ أَنّ طَلَبَه قُبِل — عَلى نَسَقِ `offer_accepted` (P1-5).
            if (res.Ok) await notices.NotifyAcceptedAsync(slug, res.Deal!, userName, l);
            return Results.Redirect(Link(req, slug, $"deals/{id}" + (res.Ok ? "" : $"?err={res.Violation!.Code}")));
        }).DisableAntiforgery()
          .RequireStoreWritable();

        // أَيّ طَرَف يُحَرِّك المَرحَلَة التالِيَة بِحَسَب دَورِه.
        app.MapPost("/{slug}/deals/{id:guid}/advance",
            async (string slug, Guid id, HttpRequest req, IDocumentStore store, Services.Queries.AccountQueries actorNames,
                   Services.Deals.DealsService deals) =>
        {
            var parsed = AuthHandlers.ParseToken(AuthSession.ResolveToken(req, slug));
            if (parsed is null) return Results.Redirect(Link(req, slug, "login"));
            var (userId, _, _) = parsed.Value;
            var userName = await actorNames.ActorNameAsync(slug, userId) ?? "مُستَخدِم";
            var note = req.Form["note"].ToString().Trim();
            // والمَرحَلَةُ الَّتي رُسِمَت عَلَيها الاستِمارَةُ تُمَرَّرُ `from:` (‏2026-10-24، تَدقيقُ الإطلاق brief-P0-6؛ ‏ADR-036 §١٣): كانَت نَقرَتانِ مُتَتالِيَتانِ
            // تَمضِيانِ مَرحَلَتَين — صَفقَةُ نَقدٍ مِن «حَجز» إلى «شَحن» بِلا بوليصَة (تَوصيفُه `23c362a`). وما سِوى اسمِ مَرحَلَةٍ لا يُسأَلُ عَنه كَما كان.
            var res = await deals.AdvanceAsync(slug, id, userId, userName, note, from: Services.Deals.DealsService.ExpectedStage(req.Form["from"].ToString()));
            return Results.Redirect(Link(req, slug, $"deals/{id}" + (res.Code is { } code ? $"?err={code}" : "")));
        }).DisableAntiforgery().RequireFormBody()
          .RequireStoreWritable();

        // **والبائِعُ المَربوطُ يُلغي عِندَ `Offered` — رَفضُه لِلطَلَب — والمُشتَري يُخبَر** (‏ADR-033 §٦‑ج
        // مُلحَقاً، ‏2026-10-11): الرَبطُ عِندَ الوِلادَةِ جَعَلَ البائِعَ طَرَفاً يَملِكُ الإلغاءَ مِن أَوَّلِ لَحظَة
        // (`DealCancelAuthorization`)، فَأُبقِيَ وثُبِّتَ — وكانَ الإلغاءُ صامِتاً. القَرارُ «مَن يُشعَر»
        // والتَركيبُ في `DealNotices`؛ ومَن يُلغي طَلَبَه هُوَ لا يُشعَر.
        app.MapPost("/{slug}/deals/{id:guid}/cancel",
            async (string slug, Guid id, HttpRequest req, IDocumentStore store, Services.Queries.AccountQueries actorNames,
                   Services.Deals.DealsService deals, Services.Deals.DealNotices notices, L l) =>
        {
            var parsed = AuthHandlers.ParseToken(AuthSession.ResolveToken(req, slug));
            if (parsed is null) return Results.Redirect(Link(req, slug, "login"));
            var (userId, _, _) = parsed.Value;
            var userName = await actorNames.ActorNameAsync(slug, userId) ?? "مُستَخدِم";
            var reason = req.Form["reason"].ToString().Trim();
            // ‏§١١٫٦ أُغلِقَت: الجَلسَةُ الصالِحَةُ لَم تَعُد كافِيَةً —
            // الحارِسُ في تَوقيعِ الخِدمَة، وهذا المَسارُ يُصَرِّح
            // بِأَنَّه **لَيسَ** مُشرِفَ مَتجَر. مُستَخدِمُ المَتجَر
            // يُلغي صَفقَتَه هُوَ لا صَفقَةَ غَيرِه.
            // والطَلَبُ كُلُّه — كُلُّ صَفَقاتِ فاتورَةِ البَوّابَةِ المَفتوحَة — بِـ`scope=order` (‏2026-10-13، G5 M4؛ ‏ADR-032 §٨‑ز مُلحَقاً): إلغاءُ
            // صَفقَةٍ واحِدَةٍ مِنها يُرَدُّ بِـ`deal_invoice_shared`، والصَفحَةُ تَرسُمُ هذا البابَ بَدَلَه لِمَن يُلغي صَفَقاتِ الفاتورَةِ كُلَّها.
            var by = new Services.Deals.DealCanceller(userId, userName, IsStoreAdmin: false);
            var why = string.IsNullOrEmpty(reason) ? "إلغاء" : reason;
            var order = req.Form["scope"].ToString() == "order"
                ? await deals.CancelWholeInvoiceAsync(slug, id, by, why)
                : null;
            var res = order?.Result ?? await deals.CancelAsync(slug, id, by, why);
            foreach (var gone in order?.Cancelled ?? (res.Ok ? new[] { res.Deal! } : Array.Empty<Services.Deals.Deal>()))
                await notices.NotifyCancelledAsync(slug, gone, userId, userName, l);
            return Results.Redirect(Link(req, slug, $"deals/{id}" + (res.Ok ? "" : $"?err={res.Violation!.Code}")));
        }).DisableAntiforgery().RequireFormBody()
          .RequireStoreWritable();

        // ─── «طَلَب استِرجاع» (‏2026-10-29، قَرارُ المالِك د30 «١»؛ ‏ADR-047 §٥) ─────────
        // زِرٌّ لِلمُشتَري في بَيعِ السِلَعِ بَعدَ التَسليمِ ولِسَبعَةِ أَيّامٍ مِنه (المادَّة ١٣): يُخبِرُ البائِعَ ويُسَجَّلُ في سِجِلِّ الصَفقَة، ولا يُحَرِّكُ مالاً.
        // الحارِسُ جَلسَةُ العُضوِ قَبلَ أَيِّ حَقل، والقَرارُ كُلُّه في `DealReturnRequest` بِالوَقتِ المُمَرَّرِ والكِتابَةُ في الخِدمَة، والإشعارُ بَعدَ النَجاحِ وَحدَه.
        app.MapPost("/{slug}/deals/{id:guid}/return",
            async (string slug, Guid id, HttpRequest req, Services.Queries.AccountQueries actorNames,
                   Services.Deals.DealsService deals, Services.Deals.DealNotices notices, L l) =>
        {
            var parsed = AuthHandlers.ParseToken(AuthSession.ResolveToken(req, slug));
            if (parsed is null) return Results.Redirect(Link(req, slug, "login"));
            var (userId, _, _) = parsed.Value;
            var userName = await actorNames.ActorNameAsync(slug, userId) ?? "مُستَخدِم";
            var res = await deals.RequestReturnAsync(slug, id, new Services.Deals.DealReturnRequester(userId, userName),
                req.Form["reason"].ToString().Trim(), DateTime.UtcNow);
            if (res.Ok) await notices.NotifyReturnRequestedAsync(slug, res.Deal!, deals, l);   // ‏(‏2026-11-04، G1 · ٤) والبائِعُ الغائِبُ ⇐ إدارَةُ المَتجَرِ ومَرجِعُ «مَن أُخبِر»
            return Results.Redirect(Link(req, slug, $"deals/{id}" + (res.Ok ? "" : $"?err={res.Violation!.Code}")));
        }).DisableAntiforgery().RequireFormBody()
          .RequireStoreWritable();

        // تَقييم الطَّرَف الآخَر بَعد اكتِمال الصَّفقَة.
        //
        // **والحارِسُ في تَوقيعِ الخِدمَة** (القاعِدَة ٦؛ المُراجَعَةُ الثالِثَةُ عَلى `8769fa4`،
        // ‏2026-10-11؛ ‏ADR-033 §٦‑ح): كانَ هذا الجِسمُ يَختارُ الهَدَفَ — `CounterpartyId` لِلمُبادِرِ
        // و`InitiatorId` لِمَن سِواه — ويَكتُبُ ما دامَ مَوجوداً، بِلا سُؤالٍ عَن الاكتِمالِ ولا
        // العُضوِيَّةِ ولا النَفس؛ فَلَمّا رُبِطَ البائِعُ عِندَ الوِلادَةِ صارَ لِمُشتَري السَلَّةِ هَدَفٌ
        // مِن لَحظَةِ الطَلَب. القَرارُ كُلُّه في `DealReviewAuthorization.Validate` النَقِيَّة، وهذا
        // المَسارُ يُصَرِّحُ بِهُوِيَّةِ الكاتِبِ فَقَط. **والرَفضُ لا يُحمَلُ في `?err`**: الشاشَةُ تَرسُمُ
        // الاستِمارَةَ مِن البَوّابَةِ نَفسِها، فَلا يَبلُغُه إلّا طَلَبٌ لَم تَرسُمه — ويَعودُ إلى حَيثُ
        // كانَ يَعود (لا صَفقَة ← «صَفقاتي»، وإلّا صَفحَتُها).
        app.MapPost("/{slug}/deals/{id:guid}/review",
            async (string slug, Guid id, HttpRequest req, Services.Queries.AccountQueries actorNames,
                   Services.Deals.DealReviews reviews) =>
        {
            var parsed = AuthHandlers.ParseToken(AuthSession.ResolveToken(req, slug));
            if (parsed is null) return Results.Redirect(Link(req, slug, "login"));
            var (userId, _, _) = parsed.Value;
            var userName = await actorNames.ActorNameAsync(slug, userId) ?? "مُستَخدِم";
            if (!int.TryParse(req.Form["rating"].ToString(), out var rating)) rating = 5;
            var body = req.Form["body"].ToString().Trim();

            var res = await reviews.SubmitAsync(slug, id, new Services.Deals.DealReviewer(userId, userName), rating, body);
            return Results.Redirect(Link(req, slug, res.Deal is null ? "deals" : $"deals/{id}"));
        }).DisableAntiforgery().RequireFormBody()
          .RequireStoreWritable();

        // ─── Admin: تَعليق/تَفعيل مُستَأجِر (إجراء مَنصَّة) ───────────────
        app.MapPost("/admin/tenants/{slug}/suspend",
            async (string slug, HttpRequest req, IDocumentStore store,
                   Services.Incubator.StudioAuth auth, Services.Audit.AuditWriter audit) =>
        {
            // كانَ القَرار مَكتوباً هُنا حَرفاً بِحَرف — وَهُوَ النُّسخَة
            // الثانِيَة الَّتي انجَرَفَت عَنها بَقِيَّة نِقاط المَنصَّة.
            // صارَ في Services.PlatformAdminGuard، وَالمَجهول يُرَدّ الآن
            // بِـ 403 كَبَقِيَّة نِقاط الكِتابَة لا بِتَحويل إلى صَفحَة دُخول
            // تَضيع مَعَها حُقول الـ form أَصلاً.
            var decision = await Services.PlatformAdminGuard.EvaluateAsync(store, auth);
            if (!decision.Allowed) return Forbidden();
            var u = decision.User!;

            var reason = req.Form["reason"].ToString().Trim();
            var action = req.Form["action"].ToString().Trim();   // suspend | reactivate
            await using var s = store.LightweightSession();
            var t = await s.LoadAsync<ACommerce.Kit.Tenants.Tenant>(slug);
            if (t is null) return Results.Redirect("/admin");
            t.IsSuspended = action == "suspend";
            t.SuspensionReason = t.IsSuspended ? (string.IsNullOrEmpty(reason) ? "تَعليق إداريّ" : reason) : null;
            s.Store(t);
            await s.SaveChangesAsync();
            await audit.WriteAsync(Services.Audit.AuditWriter.PlatformScope,
                u.Id, u.FullName,
                t.IsSuspended ? "tenant.suspend" : "tenant.reactivate",
                "tenant", slug, note: reason,
                ip: req.HttpContext.Connection.RemoteIpAddress?.ToString());
            return Results.Redirect("/admin");
        }).RequireFormBody().DisableAntiforgery();

        // ─── Studio Deals (تَدَفُّق العَمَلِيّات: المالِك يَتَدَخَّل أَو يُنفِّذ) ─
        // كُلّ الإجراءات تَفحَص مِلكِيَّة المُستَأجِر قَبل العَمَل.
        // (‏2026-10-29، قَرارُ المالِك د32 «٢»؛ ‏ADR-047 §٦): كانَ هُنا `POST /studio/apps/{slug}/deals/seed` — «العَمَلِيَّة التَجريبِيَّة»: يَكتُبُ بِـ`StartAsync`
        // صَفقَةً حَقيقِيَّةً في المَتجَرِ (250، مُبادِرُها صاحِبُ الفِكرَةِ بِلا إعلان) تَقِفُ عِندَ «عَرض» لِأَنّ حارِسَ المُبادِرِ يَرُدُّ أَوَّلَ نَقرَةٍ إدارِيَّة.
        // حُذِفَ مَعَ مَدخَلَيه (القاعِدَتانِ ١ و١٢): لا مُشتَرٍ وَهمِيٌّ ولا استِثناءٌ مِن الحارِس. والصَفَقاتُ التَجريبِيَّةُ الَّتي وُلِدَت قَبلُ باقِيَة، ويُلغيها صاحِبُ
        // المَتجَرِ مِن الاستوديو بِبابِ `/cancel` أَدناه إن شاء.
        app.MapPost("/studio/apps/{slug}/deals/{id:guid}/advance",
            async (string slug, Guid id, HttpRequest req, IDocumentStore store,
                   Services.Incubator.StudioAuth auth, Services.Deals.DealsService deals,
                   Services.Audit.AuditWriter audit, Services.Deals.DealNotices notices, L l) =>
        {
            if (!await StudioOwnsAsync(store, auth, slug)) return Results.Redirect("/studio");
            var note = req.Form["note"].ToString().Trim();
            var deal = await deals.LoadAsync(slug, id);
            // ورَدُّ كُلِّ بابٍ يَحمِلُ رَمزَه إلى صَفحَتِه، والنَصُّ مِن القامُوسِ بِبادِئَةِ الاستوديو (‏2026-10-13، مُراجَعَةُ المَوجَة 3a — G4 (i)):
            // كانَت النِقاطُ الثَلاثُ تَعودُ بِلا كَلِمَة (تَوصيفُه `StudioDealRefusalTests`).
            if (deal is null) return Results.Redirect($"/studio/apps/{slug}/deals?err={Services.Deals.DealCancelAuthorization.DealNotFound}");
            // ولا يُكتَبُ شَيءٌ لِصَفقَةٍ لا يُحَرِّكُها هذا المَسار — بِالدالَّةِ نَفسِها الَّتي تَرسُمُ بِها الصَفحَةُ الزِرّ
            // (القاعِدَة ١٢؛ ‏ADR-033 §٦‑ط مُلحَقاً، ‏2026-10-12): كانَ الزِرُّ يُرسَمُ لِكُلِّ صَفقَةٍ لَها تالٍ، والنَقرَةُ تُرَدُّ
            // بِلا كَلِمَةٍ عِندَ خُطوَتَي المُشتَري وصَفقَةِ البَذرَة — وبَعدَ أَن يُكتَبَ التَعيينُ حَيثُ لا طَرَف.
            // (‏2026-10-13: والرَدُّ بِرَمزِه — `AdminPathRefusal` هي «لِماذا» الدالَّةِ نَفسِها، و`AdminPathCanMove` «لا رَمز».)
            if (Services.Deals.DealsService.AdminPathRefusal(deal, auth.UserId!.Value) is { } refused) return Results.Redirect($"/studio/apps/{slug}/deals/{id}?err={refused}");

            if (deal.CounterpartyId is null)
                await deals.AssignCounterpartyAsync(slug, id,
                    auth.UserId!.Value, "مالِك التَّطبيق");

            // يُحَرِّكُ بِهُوِيَّةِ جانِبِ المَتجَر — الطَرَفِ المُقابِلِ، أَو مالِكِ التَطبيقِ إن لَم يَكُن —
            // ولا يَستَعيرُ المُشتَري بَعدَ اليَوم (‏ADR-033 §٦‑ط، ‏2026-10-11): كانَ يَستَعيرُ المُبادِرَ عِندَ
            // `Offered` لِأَنّ الخِدمَةَ كانَت تَسأَلُ فاعِلَ المَرحَلَةِ الحالِيَّة؛ وتَسأَلُ اليَومَ فاعِلَ
            // المَدخولَة (`Booked` = الطَرَف) — فَيَمضي بِما يَمضي بِه جانِبُ المَتجَرِ ويَقِفُ عِندَ خُطوَةِ
            // المُشتَري (يَدفَع، يَستَلِم) كَما وَقَفَ عِندَها قَبلُ بِمَرحَلَةٍ أَبعَد.
            var actorId = deal.CounterpartyId ?? auth.UserId!.Value;
            // والمَرحَلَةُ الَّتي رُسِمَ عَلَيها «→ التالي» تُمَرَّرُ `from:` (‏2026-10-24، تَدقيقُ الإطلاق brief-P0-6؛ ‏ADR-036 §١٣) — نَسَقُ بابِ العُضو.
            var result = await deals.AdvanceAsync(slug, id, actorId, "مالِك التَّطبيق (إداريّ)", note, from: Services.Deals.DealsService.ExpectedStage(req.Form["from"].ToString()));
            if (result.Ok && result.Deal is not null)
                await audit.WriteAsync(slug, auth.UserId, "مالِك التَّطبيق",
                    "deal.advance", "deal", id.ToString(),
                    // ما بَلَغَته خُطوَةُ المالِكِ لا ما بَلَغَته الصَفقَةُ بَعدَها (‏2026-10-29، مُراجَعَةُ تَيّارِ S3 الأولى): مُنذُ د4 قد تَدخُلُ المَنصَّةُ «دَفع» في العَمَلِيَّةِ نَفسِها.
                    note: Services.Deals.DealsService.AdvanceAuditNote(result.Deal, actorId, note),
                    ip: req.HttpContext.Connection.RemoteIpAddress?.ToString());
            // والمُشتَري يَعلَمُ أَنّ إدارَةَ المَتجَرِ قَبِلَت طَلَبَه (‏2026-10-24، تَدقيقُ الإطلاق brief-P1a-1) — نَسَقُ `/accept` والـAPI؛ كانَ صامِتاً (`727bc9f`).
            if (Services.Deals.DealNotices.IsAcceptance(result)) await notices.NotifyAcceptedByStoreAsync(slug, result.Deal!, auth.UserId!.Value, l);
            return Results.Redirect($"/studio/apps/{slug}/deals/{id}" + (result.Code is { } code ? $"?err={code}" : ""));
        }).RequireFormBody().DisableAntiforgery();

        app.MapPost("/studio/apps/{slug}/deals/{id:guid}/cancel",
            async (string slug, Guid id, HttpRequest req, IDocumentStore store,
                   Services.Incubator.StudioAuth auth, Services.Deals.DealsService deals,
                   Services.Audit.AuditWriter audit, Services.Deals.DealNotices notices, L l) =>
        {
            if (!await StudioOwnsAsync(store, auth, slug)) return Results.Redirect("/studio");
            var reason = req.Form["reason"].ToString().Trim();
            if (string.IsNullOrEmpty(reason)) reason = "إلغاء إداريّ";
            // ‏`StudioOwnsAsync` أَعلاه أَثبَتَ مِلكِيَّةَ المَتجَر —
            // فَالسُلطَةُ تُقال هُنا صَراحَةً بَدَلَ أَن تُستَنتَج.
            // والطَلَبُ كُلُّه بِـ`scope=order` (‏2026-10-13، G5 M4): إلغاءُ صَفقَةٍ واحِدَةٍ مِن فاتورَةِ بَوّابَةٍ مَفتوحَةٍ مُشتَرَكَةٍ يُرَدُّ بِرَمزِه.
            var by = new Services.Deals.DealCanceller(auth.UserId!.Value, "مالِك التَّطبيق", IsStoreAdmin: true);
            var order = req.Form["scope"].ToString() == "order" ? await deals.CancelWholeInvoiceAsync(slug, id, by, reason) : null;
            var res = order?.Result ?? await deals.CancelAsync(slug, id, by, reason);
            foreach (var gone in order?.Cancelled ?? (res.Ok ? new[] { res.Deal! } : Array.Empty<Services.Deals.Deal>()))
            {
                await audit.WriteAsync(slug, auth.UserId, "مالِك التَّطبيق",
                    "deal.cancel", "deal", gone.Id.ToString(), note: reason,
                    ip: req.HttpContext.Connection.RemoteIpAddress?.ToString());
                // والمُشتَري يُخبَرُ كَما يُخبَرُ مِن بابِ العُضو — بِنَصِّ «إدارَةِ المَتجَر» (‏2026-10-13، مُراجَعَةُ المَوجَة 3a — G4 (iii)؛
                // ‏ADR-036 §١٢‑٣): كانَ هذا الإلغاءُ صامِتاً (تَوصيفُه `DealNoticeDoorsTests`). و«مَن يُخبَر» والتَركيبُ في الخِدمَة.
                await notices.NotifyCancelledByStoreAsync(slug, gone, auth.UserId!.Value, l);
            }
            return Results.Redirect($"/studio/apps/{slug}/deals/{id}" + (res.Ok ? "" : $"?err={res.Violation!.Code}"));
        }).RequireFormBody().DisableAntiforgery();

        app.MapPost("/studio/apps/{slug}/deals/{id:guid}/dispute",
            async (string slug, Guid id, HttpRequest req, IDocumentStore store,
                   Services.Incubator.StudioAuth auth, Services.Deals.DealsService deals,
                   Services.Audit.AuditWriter audit) =>
        {
            if (!await StudioOwnsAsync(store, auth, slug)) return Results.Redirect("/studio");
            var reason = req.Form["reason"].ToString().Trim();
            if (string.IsNullOrEmpty(reason)) reason = "نِزاع";
            // ولا تَدقيقَ لِنِزاعٍ لَم يُكتَب، ورَدُّه بِرَمزِه إلى الصَفحَة (‏2026-10-13، مُراجَعَةُ المَوجَة 3a — G4 (ii)؛ ‏ADR-036 §١٢‑٢): كانَ
            // السَطرُ يُكتَبُ بِلا شَرطٍ والنَتيجَةُ تُسقَط — تَعارُضُ نُسخَةٍ أَو صَفقَةٌ غَيرُ فَعّالَة تُسَجَّلُ «نِزاعاً» (تَوصيفُه `1b73c48`).
            var res = await deals.DisputeAsync(slug, id, auth.UserId!.Value, "مالِك التَّطبيق", reason);
            if (res.Ok) await audit.WriteAsync(slug, auth.UserId, "مالِك التَّطبيق",
                "deal.dispute", "deal", id.ToString(), note: reason,
                ip: req.HttpContext.Connection.RemoteIpAddress?.ToString());
            return Results.Redirect($"/studio/apps/{slug}/deals/{id}" + (res.Ok ? "" : $"?err={res.Code}"));
        }).RequireFormBody().DisableAntiforgery();

        // ─── حَسمُ النِزاع — بِجِوارِ بابِ فَتحِه (‏2026-10-29، قَرارُ المالِك د38؛ ‏ADR-047 §٢) ─────────
        // كانَت «نِزاع» طَريقاً بِلا مَخرَج (تَوصيفُه `DealDisputeDeadEndTests`). صاحِبُ المَتجَرِ يَحسِمُ بِأَحَدِ البَديلَين — «إلغاء» بِأَثَرِ الإلغاءِ الماليِّ القائِم
        // أَو «استئناف» مِن المَرحَلَةِ نَفسِها — والقَرارُ كُلُّه في `DealDisputeResolution` والكِتابَةُ في `DealsService.ResolveDisputeAsync`، والطَرَفانِ يُخبَرانِ
        // بِالنَتيجَة (`DealNotices.NotifyDisputeResolvedAsync`). والسُلطَةُ تُقالُ صَراحَةً بَعدَ `StudioOwnsAsync`، ولا تَدقيقَ ولا إشعارَ لِحَسمٍ لَم يُكتَب.
        app.MapPost("/studio/apps/{slug}/deals/{id:guid}/resolve",
            async (string slug, Guid id, HttpRequest req, IDocumentStore store,
                   Services.Incubator.StudioAuth auth, Services.Deals.DealsService deals,
                   Services.Audit.AuditWriter audit, Services.Deals.DealNotices notices, L l) =>
        {
            if (!await StudioOwnsAsync(store, auth, slug)) return Results.Redirect("/studio");
            var outcome = req.Form["outcome"].ToString().Trim();
            var note = req.Form["note"].ToString().Trim();
            var by = new Services.Deals.DealCanceller(auth.UserId!.Value, "مالِك التَّطبيق", IsStoreAdmin: true);
            var res = await deals.ResolveDisputeAsync(slug, id, by, outcome, string.IsNullOrEmpty(note) ? l["studio.deal.resolve_default_reason"] : note);
            if (res.Ok)
            {
                await audit.WriteAsync(slug, auth.UserId, "مالِك التَّطبيق", "deal.dispute_resolve", "deal", id.ToString(),
                    note: $"{res.Outcome}: {note}", ip: req.HttpContext.Connection.RemoteIpAddress?.ToString());
                await notices.NotifyDisputeResolvedAsync(slug, res.Deal!, auth.UserId!.Value, res.Outcome!, l);
            }
            return Results.Redirect($"/studio/apps/{slug}/deals/{id}" + (res.Ok ? "" : $"?err={res.Violation!.Code}"));
        }).RequireFormBody().DisableAntiforgery();

        // ─── Studio per-app config saves (داخِل studio، redirect مَحَلّيّ) ─
        // مُحَقِّق المِلكِيَّة: المُستَخدِم يَجِب أَن يَكون مالِك الـ tenant.
        async Task<bool> StudioOwnsAsync(IDocumentStore docStore, Services.Incubator.StudioAuth auth, string slug)
        {
            auth.Load();
            if (!auth.IsAuthenticated) return false;
            await using var qs = docStore.QuerySession();
            var t = await qs.LoadAsync<ACommerce.Kit.Tenants.Tenant>(slug);
            if (t is null || t.OwnerUserId != auth.UserId!.Value) return false;
            // ‏(‏2026-11-12، الموجَة ١٣ W13-6·٨ — ADR-051 §١٥؛ التَصميم §5.4) **والمِلكِيَّةُ المُثبَتَةُ تَملَأُ حامِلَ العَدّ**: ‏`/studio/*` لا يُحَلُّ فيه مَتجَر
            // (`studio` مَحجوز، `ReservedTenantSlugs`)، فَالحامِلُ فارِغٌ حَتّى هُنا — وهذِه الدالَّةُ تَحمِلُ القيمَ الثَلاثَ بَعدَ `await` قِراءَتِها: المَتجَرُ،
            // ورائِدُ أَعمالِه (صاحِبُ الجَلسَة = مالِكُه)، والدَورُ `_entrepreneur`. والحامِلُ مَرجِعٌ فَيَراه الحِفظُ بَعدَ عَودَتِها (R1)، والقَرارُ نَفسُه لَم يُمَسّ.
            ACommerce.Platform.Shared.Metering.MeterScope.Current?.Fill(t.Id,
                entrepreneur: ACommerce.Platform.Shared.Metering.MeterScope.OwnerOf(t.OwnerUserId),
                role: ACommerce.Platform.Shared.Metering.MeterSentinels.Entrepreneur);
            return true;
        }

        // ─── حارِس ادمن المَتجَر — لِكُلّ /admin/tenants/{slug}/* ─────────
        // القَرار سَكَنَ في Services.TenantAdminGuard لِيَقرَأَه طَرَفا
        // القِراءَة وَالكِتابَة مَعاً. كانَ دالَّةً مَحَلِّيَّة هُنا لا تَراها
        // صَفَحات Razor، فَحُرِسَت نِقاط الـ POST وَبَقِيَت الصَفَحات
        // تُصَيَّر كامِلَةً لِأَيّ طَلَب مَجهول. نِقاط الـ POST أَعلاه
        // تَقصِد التَّعريف الواحِد مُباشَرَةً — بِلا اسم وَسيط هُنا يُغري
        // بِنُسخَة ثانِيَة تَنجَرِف. وَأَيّ endpoint جَديد تَحتَ هذا المَسار
        // يَبدَأ بِـ Services.TenantAdminGuard.CanAdministerAsync.

        // مُخرَج 403 مُوَحَّد بَدَلاً مِن تَكرارِه في كُلّ endpoint.
        static IResult Forbidden() => Results.StatusCode(StatusCodes.Status403Forbidden);

        // ─── أَوَّلُ كاتِبٍ لِـ`Tenant.PaymentProviderConfigured` ─────────
        //
        // كانَ الحَقلُ بِصِفرِ كاتِبٍ وقارِئَين مُنذُ ‏ADR-003 — مُستَهلِكٌ
        // مَبنِيٌّ يَنتَظِرُ كاتِبَه. والكاتِبُ **لَيسَ زِرَّ إدارَةٍ
        // يَقلِبُه**، بَل سُؤالٌ يُجابُ مِن الرَبطِ نَفسِه: أَيُوجَدُ
        // رابِطُ دَفعٍ مَملوءٌ يَنقُرُه الزَبون؟ فَرَبطٌ فَعّالٌ بِلا
        // رابِطٍ **لا يَقلِبُه**، وسَحبُ الرَبطِ يُعيدُه `false` فَتَختَفي
        // الباقاتُ المَدفوعَةُ في نَفسِ اللَحظَة.
        static async Task SyncPaymentProviderFlagAsync(
            IDocumentStore store, Services.TenantProviderService providers, string slug)
        {
            var collects = (await providers.ForAsync(slug)).CollectsMoney;

            await using var s = store.LightweightSession();
            var t = await s.LoadAsync<ACommerce.Kit.Tenants.Tenant>(slug);
            if (t is null || t.PaymentProviderConfigured == collects) return;

            t.PaymentProviderConfigured = collects;
            s.Store(t);
            await s.SaveChangesAsync();
        }


        // سَطر audit واحِد لِكُلّ admin POST. الفاعِل قَد يَكون مالِك Studio
        // أَو مُستَخدِم داخِل المَتجَر بِـ tenant.manage — نَفس الشَّيء في الـ
        // log (إجراء إداريّ). الـ before/after للـ form يُجَمَّع كَ key=value
        // بَسيط — يَكفي لاحِقاً لِفَهم مَن غَيَّر ماذا.
        async Task LogTenantConfigChangeAsync(
            Services.Audit.AuditWriter audit, HttpRequest req, string slug,
            Services.Incubator.StudioAuth studioAuth, string action)
        {
            var (actorId, actorName) = await ResolveActorAsync(req, slug, studioAuth);
            var formSnapshot = string.Join("; ", req.Form
                .Where(kv => !kv.Key.StartsWith("password", StringComparison.OrdinalIgnoreCase))
                .Select(kv => $"{kv.Key}={Truncate(kv.Value.ToString(), 60)}"));
            await audit.WriteAsync(slug, actorId, actorName,
                action, "Tenant", slug,
                note: null, ip: req.HttpContext.Connection.RemoteIpAddress?.ToString(),
                userAgent: req.Headers["User-Agent"].ToString(),
                after: Truncate(formSnapshot, 2000));
        }

        async Task<(Guid? Id, string Name)> ResolveActorAsync(
            HttpRequest req, string slug, Services.Incubator.StudioAuth studioAuth)
        {
            studioAuth.Load();
            if (studioAuth.IsAuthenticated)
                // ‏(‏2026-10-24، تَدقيقُ الإطلاق lens-security-11) الاسمُ مِن وَثيقَتِه لا مِن الكوكي؛ و22 مُنادِياً لِهذا الدالَّةِ لا يُمَرِّرونَ خِدمَةً،
                // فَتُطلَبُ مِن خِدماتِ الطَلَبِ نَفسِه (نَسَقُ `TenantAuthChannelDoor.OfferedIn(http.RequestServices)`).
                return (studioAuth.UserId, await req.HttpContext.RequestServices
                    .GetRequiredService<Services.Queries.StudioQueries>().ActorNameAsync(studioAuth.UserId) ?? "studio");
            var parsed = AuthHandlers.ParseToken(AuthSession.ResolveToken(req, slug));
            if (parsed is not null) return (parsed.Value.UserId, "tenant_admin");
            return (null, "anonymous");
        }

        static string Truncate(string s, int max)
            => s.Length <= max ? s : s[..max] + "…";

        // نَفس خِدمَة /admin — والفَرقُ الباقي ثَلاثَة: أَيّ حارِسٍ
        // يُسأَل (مالِك التَطبيق لا مُشرِف المَتجَر)، وإلى أَين يَعود
        // المُتَصَفِّح، وأَنّ الرَفض هُنا ‏302 لا ‏403. والتَدقيق لَم
        // يَعُد فَرقاً: يُكتَب في المَسارَين.
        app.MapPost("/studio/apps/{slug}/branding/save", async (
            string slug, HttpRequest req, IDocumentStore store,
            Services.Incubator.StudioAuth auth,
            Services.Audit.AuditWriter audit) =>
        {
            if (!await StudioOwnsAsync(store, auth, slug)) return Results.Redirect("/studio");
            await LogTenantConfigChangeAsync(audit, req, slug, auth, BrandingSaveService.AuditAction);

            await using var s = store.LightweightSession();
            var result = await BrandingSaveService.SaveAsync(s, slug, TenantConfigSurface.ReadBranding(req));
            if (result.Ok) await s.SaveChangesAsync();

            return TenantConfigSurface.Outcome(result,
                $"/studio/apps/{slug}/branding", $"/studio/apps/{slug}/branding", "/studio");
        }).RequireFormBody().DisableAntiforgery();

        // ─── Studio: تَأليفُ باقَةٍ لِمُستَخدِمي المَتجَر ───────────────
        // **أَوَّلُ كاتِبٍ لِـ`TenantPlanDefinition` في المُستَودَع**:
        // كانَت الوَثيقَةُ مُعَرَّفَةً والخِدمَةُ تَرِثُ `Propose/Decide`
        // و`/{slug}/plans` تَعرِضُها والتَخارُجُ يُصَدِّرُها — **وصِفرُ
        // كاتِب**. فَالتاجِرُ لا يُؤَلِّفُ باقَةً ولا يُسَعِّرُها.
        //
        // والقِراءَةُ والمُصادَقَةُ والكِتابَةُ **كُلُّها خارِجَ الجِسم**:
        // `TenantPlanAuthoring.ReadDefinition` نَقِيَّةٌ مَقيسَةٌ
        // بِعِشرينَ حالَة، و`TenantPlanService.AuthorAsync` تَمُرُّ
        // بِالمُصادِقِ مَرَّتَينِ كَما هُوَ. راجِع ADR-024.
        app.MapPost("/studio/apps/{slug}/plans/save", async (
            string slug, HttpRequest req, IDocumentStore store,
            Services.Incubator.StudioAuth auth,
            Services.TenantPlanService plans,
            Services.Audit.AuditWriter audit) =>
        {
            if (!await StudioOwnsAsync(store, auth, slug)) return Results.Redirect("/studio");
            await LogTenantConfigChangeAsync(audit, req, slug, auth,
                Services.Subscriptions.TenantPlanAuthoring.AuditAction);

            var (definition, violations) = Services.Subscriptions.TenantPlanAuthoring.ReadDefinition(
                req.Form["slug"], req.Form["label_ar"], req.Form["desc_ar"],
                req.Form["price"], req.Form["quota"], req.Form["days"],
                req.Form["active"].ToString() != "0");

            var page = $"/studio/apps/{slug}/plans";
            if (violations.Count > 0)
                return Results.Redirect($"{page}?err={Uri.EscapeDataString(violations[0].Code)}");

            var (ok, msg) = await plans.AuthorAsync(slug, definition, $"studio · {auth.UserId}");
            return Results.Redirect(ok ? $"{page}?saved=1" : $"{page}?err={Uri.EscapeDataString(msg)}");
        }).RequireFormBody().DisableAntiforgery();

        // ─── Studio: اقتِراحُ حُزمَةِ مَظهَر ────────────────────────────
        // **الناقِصُ كانَ الاقتِراحَ لا القَرار**: دَورَةُ اعتِمادِ
        // المَظهَرِ كامِلَةٌ (‏`propose` → `decide`)، وثَلاثَةُ أَطرافِها
        // تَحتَ `/admin` — فَلا طَرَفَ يَقتَرِح. والمُستَأجِرُ يَضبُطُ
        // `BrandColor` مِن `branding` ولا يَبلُغُ ثيماً أَبَداً.
        //
        // **والاعتِمادُ يَبقى حَيثُ هُوَ**: يُبَثُّ في `<head>` لِكُلِّ
        // زائِر، فَقَرارُ مَنَصَّةٍ بِحارِسِها. وما يَكتُبُه هذا المَسارُ
        // وَثيقَةٌ **مُعَلَّقَة** لا يَقرَؤُها التَصييرُ إطلاقاً.
        app.MapPost("/studio/apps/{slug}/theme/propose", async (
            string slug, HttpRequest req, IDocumentStore store,
            Services.Incubator.StudioAuth auth,
            Services.TenantThemeService themes,
            Services.Audit.AuditWriter audit) =>
        {
            if (!await StudioOwnsAsync(store, auth, slug)) return Results.Redirect("/studio");
            await LogTenantConfigChangeAsync(audit, req, slug, auth, "tenant.theme_propose");

            var (ok, msg) = await themes.ProposePresetAsync(
                slug, req.Form["preset"].ToString().Trim(), $"studio · {auth.UserId}");

            return Results.Redirect($"/studio/apps/{slug}/theme?" +
                (ok ? "saved=1" : $"err={Uri.EscapeDataString(msg)}"));
        }).RequireFormBody().DisableAntiforgery();

        app.MapPost("/studio/apps/{slug}/categories/save", async (
            string slug, HttpRequest req, IDocumentStore store,
            Services.Incubator.StudioAuth auth,
            Services.Audit.AuditWriter audit) =>
        {
            if (!await StudioOwnsAsync(store, auth, slug)) return Results.Redirect("/studio");
            await LogTenantConfigChangeAsync(audit, req, slug, auth, CategoriesSaveService.AuditAction);

            await using var s = store.LightweightSession();
            var result = await CategoriesSaveService.SaveAsync(s, slug, TenantConfigSurface.ReadCategories(req));
            if (result.Ok) await s.SaveChangesAsync();

            return TenantConfigSurface.Outcome(result,
                $"/studio/apps/{slug}/categories", $"/studio/apps/{slug}/categories", "/studio");
        }).RequireFormBody().DisableAntiforgery();

        app.MapPost("/studio/apps/{slug}/roles/save", async (
            string slug, HttpRequest req, IDocumentStore store,
            Services.Incubator.StudioAuth auth,
            Services.Audit.AuditWriter audit) =>
        {
            if (!await StudioOwnsAsync(store, auth, slug)) return Results.Redirect("/studio");
            await LogTenantConfigChangeAsync(audit, req, slug, auth, RolesSaveService.AuditAction);

            await using var s = store.LightweightSession();
            var result = await RolesSaveService.SaveAsync(s, slug, TenantConfigSurface.ReadRoles(req), maxRoles: await Services.Incubator.StudioTrialPolicy.RoleLimitForTenantAsync(store, slug));
            if (result.Ok) await s.SaveChangesAsync();

            return TenantConfigSurface.Outcome(result,
                $"/studio/apps/{slug}/roles", $"/studio/apps/{slug}/roles", "/studio");
        }).RequireFormBody().DisableAntiforgery();

        app.MapPost("/studio/apps/{slug}/domain/save", async (
            string slug, HttpRequest req, IDocumentStore store,
            Services.Incubator.StudioAuth auth,
            Services.Audit.AuditWriter audit,
            ACommerce.Kit.Domains.Cloudflare.CloudflareDomainsGateway gateway,
            IConfiguration config) =>
        {
            if (!await StudioOwnsAsync(store, auth, slug)) return Results.Redirect("/studio");
            await LogTenantConfigChangeAsync(audit, req, slug, auth, CustomDomainSaveService.AuditAction);
            var baseDomain = config["MultiTenancy:BaseDomain"] ?? config["ACOMMERCE_BASE_DOMAIN"]
                ?? Environment.GetEnvironmentVariable("ACOMMERCE_BASE_DOMAIN");

            await using var s = store.LightweightSession();
            var result = await CustomDomainSaveService.SaveAsync(
                s, slug, TenantConfigSurface.ReadDomain(req), gateway, baseDomain);
            if (result.Ok || result.Code == TenantConfigCodes.DomainCloudflareError) await s.SaveChangesAsync();

            return TenantConfigSurface.Outcome(result,
                $"/studio/apps/{slug}/domain", $"/studio/apps/{slug}/domain", "/studio");
        }).RequireFormBody().DisableAntiforgery();

        app.MapPost("/studio/apps/{slug}/regions/save", async (
            string slug, HttpRequest req, IDocumentStore store,
            Services.Incubator.StudioAuth auth,
            Services.Audit.AuditWriter audit) =>
        {
            if (!await StudioOwnsAsync(store, auth, slug)) return Results.Redirect("/studio");
            await LogTenantConfigChangeAsync(audit, req, slug, auth, RegionsSaveService.AuditAction);

            await using var s = store.LightweightSession(slug);
            var result = await RegionsSaveService.SaveAsync(s, TenantConfigSurface.ReadRegions(req));
            if (result.Ok) await s.SaveChangesAsync();

            return TenantConfigSurface.Outcome(result,
                $"/studio/apps/{slug}/regions", $"/studio/apps/{slug}/regions", "/studio");
        }).RequireFormBody().DisableAntiforgery();

        // ─── Studio: save PWA apps (per-role name + icon) ───────────────
        // نَفس مَنطِق /admin/tenants/{slug}/pwa/save لَكِن داخِل واجِهَة الـ
        // Studio بِحارِس المِلكِيَّة، والتَّوجيهات إلى مَسارات /studio/apps/.
        app.MapPost("/studio/apps/{slug}/pwa/save", async (
            string slug, HttpRequest req, IDocumentStore store,
            Services.Incubator.StudioAuth auth,
            Services.Audit.AuditWriter audit) =>
        {
            if (!await StudioOwnsAsync(store, auth, slug)) return Results.Redirect("/studio");
            await LogTenantConfigChangeAsync(audit, req, slug, auth, PwaSaveService.AuditAction);

            await using var s = store.LightweightSession();
            var result = await PwaSaveService.SaveAsync(s, slug, TenantConfigSurface.ReadPwa(req));
            if (result.Ok) await s.SaveChangesAsync();

            return TenantConfigSurface.Outcome(result,
                $"/studio/apps/{slug}/pwa", $"/studio/apps/{slug}/pwa", "/studio");
        }).RequireFormBody().DisableAntiforgery();

        // ─── Studio: تَخصيصُ تَطبيقِ الجَوّالِ المُرَكَّبِ (Explore/الرَئيسِيَّة/الوَكيل) ─
        app.MapPost("/studio/apps/{slug}/app/save", async (
            string slug, HttpRequest req, IDocumentStore store,
            Services.Incubator.StudioAuth auth,
            Services.Audit.AuditWriter audit) =>
        {
            if (!await StudioOwnsAsync(store, auth, slug)) return Results.Redirect("/studio");
            await LogTenantConfigChangeAsync(audit, req, slug, auth, StoreAppConfigWriter.AuditAction);

            await using var s = store.LightweightSession();
            var result = await StoreAppConfigWriter.SaveAsync(
                s, slug, StoreAppConfigWriter.ReadForm(req.Form));
            if (result.Ok) await s.SaveChangesAsync();

            return TenantConfigSurface.Outcome(result,
                $"/studio/apps/{slug}/app", $"/studio/apps/{slug}/app", "/studio");
        }).RequireFormBody().DisableAntiforgery();

        // ─── Studio: save attribute definitions for a scope ─────────────
        // نَفس مَنطِق /admin/tenants/{slug}/attributes/save لَكِن داخِل واجِهَة
        // الـ Studio بِحارِس المِلكِيَّة، والتَّوجيهات إلى مَسارات /studio/apps/.
        app.MapPost("/studio/apps/{slug}/attributes/save", async (
            string slug, HttpRequest req, IDocumentStore store,
            Services.Incubator.StudioAuth auth,
            Services.Audit.AuditWriter audit) =>
        {
            if (!await StudioOwnsAsync(store, auth, slug)) return Results.Redirect("/studio");
            await LogTenantConfigChangeAsync(audit, req, slug, auth, AttributesSaveService.AuditAction);

            var request = TenantConfigSurface.ReadAttributes(req);
            await using var s = store.LightweightSession(slug);
            var result = await AttributesSaveService.SaveAsync(s, request);
            if (result.Ok) await s.SaveChangesAsync();

            var page = $"/studio/apps/{slug}/attributes" +
                       (request.Scope is { } id ? $"?scope={id}" : "");
            return TenantConfigSurface.Outcome(result, page, page, "/studio");
        }).RequireFormBody().DisableAntiforgery();

        // ─── إنشاءُ مَتجَرٍ بِاليَد (‏2026-11-07، الموجَة ١٣ W13-1·٣ — ADR-049 §٤) ─────────────────────────────────
        // البابُ الوَحيدُ الَّذي كانَ يَملِكُ مِنه رائِدُ الأَعمالِ مَتجَراً هُوَ `/build` أَدناه، ويَشتَرِطُ تَحليلاً `Completed` لا يَكتُبُه إلّا نِداءُ
        // نَموذَجٍ ناجِح — فَبِلا مِفتاحٍ لا مَتجَر. هُنا الحَرَسُ المُشتَرَكُ بِتَرتيبِه (‏`StudioStoreBirthCharacterizationTests`) وبَينَ الهُوِيَّةِ
        // والحِصَّةِ المُوافَقَةُ الرابِعَة (كانَت تُسأَلُ في الاستِئنافِ وَحدَه)؛ ثُمَّ المَصنَعُ نَفسُه بِنَمَطٍ وقِطاعٍ فارِغَين وبِلا مَصدَر — المَتجَرُ
        // الَّذي كانَ `/build` يَكتُبُه لِجَلسَةٍ بِالوَصفِ وَحدَه بايتاً. ولا `IDocumentStore` في التَوقيع: المُوافَقَةُ مِن `StudioQueries`.
        // والمَسارُ حَرفِيٌّ لا ثابِتاً: ماسِحاتُ النِقاطِ (الحَرَس، والنَزيف، والمَخزَن) تَقرَأُ الحَرفِيَّ — والثابِتُ `StudioStoreCreate.Endpoint` يُطابِقُه في اختِبار.
        app.MapPost("/studio/apps/create", async (
            HttpRequest req, HttpContext http,
            Services.Incubator.StudioAuth auth,
            Services.Queries.StudioQueries studio,
            Services.Incubator.StudioTierService tier,
            Services.Incubator.TenantFromAnalysisFactory factory) =>
        {
            auth.Load();
            if (!auth.IsAuthenticated) return Results.Redirect("/studio/auth");
            var ownerId = auth.UserId!.Value;
            if (!await studio.HasConsentedAsync(ownerId, Services.Incubator.ConsentPolicy.CurrentVersion))
                return Results.Redirect(Services.Incubator.StudioStoreCreate.ConsentPage);
            var gate = await tier.CheckBuildAsync(ownerId);
            if (!gate.Allowed) return Results.Redirect(gate.PaymentPending ? $"{Services.Incubator.StudioStoreCreate.Page}?pending=1" : await Services.Incubator.StudioStoreCreate.QuotaRefusalAsync(factory, ownerId, req) is { } held ? held : $"{Services.Incubator.StudioStoreCreate.Page}?upgrade={gate.BreachCode}");

            var form = Services.Incubator.StudioStoreCreate.Read(req.Form);
            // ‏(‏2026-11-07، مُراجَعَةُ عَدَساتِ C1 الجَولَةُ الثانِيَة · W13-1·SEC2-C1-1 — يُلحَقُ ولا يُعادُ حَرفٌ فَوقَه) استِمارَةُ الصاحِبِ نَفسُها بَعدَ أَن وَلَدَت
            // مَتجَرَه تُجابُ بِمَتجَرِه: نَقرَتانِ يَصِلُ ثانيهِما بَعدَ الحِفظِ كانَ يُقالُ لَه «مُستَخدَم مِن قَبل» عَن مَتجَرِه، والمُتَصَفِّحُ يُبقي الجَوابَ الأَخير.
            // يُسأَلُ بَعدَ الرَفضِ وَحدَه — عِندَ سُؤالِ المُعَرِّفِ وعِندَ وِلادَةٍ لَم تَقَع — ولا يَكتُبُ ولا يَعُدّ (‏`factory.RepeatOfAsync`).
            if (await factory.ValidateSlugAsync(form.Slug) is { } slugRefused)
                return Results.Redirect(slugRefused == Services.Incubator.TenantFromAnalysisFactory.SlugTaken && await factory.RepeatOfAsync(ownerId, form) is { } own
                    ? own : Services.Incubator.StudioStoreCreate.Refused(slugRefused, form));
            if (string.IsNullOrEmpty(form.Name))
                return Results.Redirect(Services.Incubator.StudioStoreCreate.Refused(Services.Incubator.StudioStoreCreate.NameRequired, form));
            if (!Services.Incubator.StudioStoreCreate.ColorValid(form.Color))
                return Results.Redirect(Services.Incubator.StudioStoreCreate.Refused(Services.Incubator.StudioStoreCreate.ColorInvalid, form));
            // ‏(‏2026-11-07، W13-1·SEC-C1-3) حَدّا الاستِمارَةِ في الخادِم — كانا في المُتَصَفِّحِ وَحدَه؛ والمَنطِقُ في `StudioStoreCreate` لا في الجِسم.
            if (Services.Incubator.StudioStoreCreate.LengthRefusal(form) is { } tooLong)
                return Results.Redirect(Services.Incubator.StudioStoreCreate.Refused(tooLong, form));
            var channel = Services.Incubator.TenantAuthChannelDoor.Default(
                Services.Incubator.TenantAuthChannelDoor.OfferedIn(http.RequestServices));
            if (channel is null)
                return Results.Redirect(Services.Incubator.StudioStoreCreate.Refused(Services.Incubator.TenantAuthChannelDoor.NoChannel, form));

            // ‏(‏2026-11-07، مُراجَعَةُ C1 · W13-1·F2) المَصنَعُ يُدرِجُ لا يَدهَس: مَن كَتَبَ المُعَرِّفَ بَعدَ سُؤالِ `ValidateSlugAsync` أَعلاه فازَ، وهذا
            // الطَلَبُ يُجابُ كَمَن جاءَ بَعدَه (`slug_taken` بِما كُتِب) ولا يُعَدُّ لَه مَتجَرٌ لَم يُكتَب — العَدُّ بَعدَ الإدراجِ الناجِحِ وَحدَه.
            // ‏(‏2026-11-07، مُراجَعَةُ عَدَساتِ C1 · W13-1·SEC-C1-1 — يُلحَقُ ولا يُعادُ حَرفٌ فَوقَه) والإدراجُ والعَدُّ وسُؤالُ السَقفِ حِفظٌ واحِد: كانَ
            // `CheckBuildAsync` أَعلاه ثُمَّ إدراجٌ ثُمَّ عَدٌّ بِلا قُفل، فَالدَفعَةُ المُتَزامِنَةُ تَعبُرُ السَقفَ (‏60 مَتجَراً والعَدّادُ 14، و46 جَواباً 500 بَعدَ
            // الكِتابَة). والآن المَصنَعُ يُعيدُ الوَثيقَةَ ولا يَكتُبُها، و`RecordStoreBuiltAsync` يُعيدُ السُؤالَ ويُدرِجُ ويَعُدُّ مَعاً؛ والسُؤالُ أَعلاه
            // يَبقى رَدّاً قَبلَ قِراءَةِ حَقل.
            var tenant = await factory.CreateAsync(form.Slug, form.Name, form.Color, form.TagLine, city: "",
                pattern: "", sector: "", authChannel: channel, ownerId: ownerId, sourceAnalysisId: null, write: false); await tier.PrepareTrialTenantAsync(ownerId, tenant);
            var birth = await tier.RecordStoreBuiltAsync(ownerId, s => s.Insert(tenant)); if (birth.Outcome == Services.Incubator.StudioTierService.StoreBirthOutcome.Born) { await tier.EnsureTrialPlanAsync(ownerId, form.Slug); await Services.Migrations.RegionsCatalogProvisioner.EnsureNewStoreAsync(http.RequestServices.GetRequiredService<IDocumentStore>(), form.Slug); }
            if (birth.Outcome != Services.Incubator.StudioTierService.StoreBirthOutcome.Born && await factory.RepeatOfAsync(ownerId, form) is { } ownStore) return Results.Redirect(ownStore);
            if (birth.Outcome == Services.Incubator.StudioTierService.StoreBirthOutcome.QuotaReached && await Services.Incubator.StudioStoreCreate.ExistingSlugRefusalAsync(factory, form) is { } heldSlug) return Results.Redirect(heldSlug);
            return birth.Outcome switch
            {
                Services.Incubator.StudioTierService.StoreBirthOutcome.Born => Results.Redirect($"/studio/apps/{form.Slug}?built=1"),
                Services.Incubator.StudioTierService.StoreBirthOutcome.SlugTaken => Results.Redirect(Services.Incubator.StudioStoreCreate.Refused(Services.Incubator.TenantFromAnalysisFactory.SlugTaken, form)),
                Services.Incubator.StudioTierService.StoreBirthOutcome.PaymentPending => Results.Redirect($"{Services.Incubator.StudioStoreCreate.Page}?pending=1"),
                _ => Results.Redirect($"{Services.Incubator.StudioStoreCreate.Page}?upgrade={birth.Gate.BreachCode}"),
            };
        }).RequireFormBody().DisableAntiforgery();

        // ‏(‏2026-11-07، الموجَة ١٣ W13-1·٥ — ADR-049 §٢) خَرَجَ مِن هُنا `POST /studio/s/{id}/build` — بابُ الإنشاءِ اليَدَوِيُّ أَعلاه يَكتُبُ المَتجَرَ نَفسَه بايتاً (‏`StudioStoreBirthCharacterizationTests`) بِلا شَرطِ تَحليل.

        // ‏(‏2026-11-07، الموجَة ١٣ W13-1·٥ — ADR-049 §٢) خَرَجَ مِن هُنا `POST /studio/s/{id}/analyze` — لا تَحليلَ يُبدَأُ مِن الاستوديو.

        // ‏(‏2026-12-23) أُطفِئَ وَكيلُ التَحليلِ مِن كُلِّ أَقسامِ المَنَصَّة: أُزيلَت نِقاطُ `/admin/incubator/*` كُلُّها،
        // وَلا يَبلُغُ `FeasibilityAnalysisService` أَيُّ مَدخَلٍ حَيٍّ. وَكيلُ التَّصميمِ هُوَ بابُ إنشاءِ المَتجَرِ.

        // ─── مَفاتيحُ الـAPI — الإصدارُ والإبطالُ مِن الاستوديو ──────────
        //
        // <b>ولِماذا هُنا لا تَحتَ `/api/v1/keys`</b> كَما وَصَفَت
        // ‏§٩: مِفتاحٌ يُصدِرُ مِفتاحاً يَفتَرِض مِفتاحاً قائِماً،
        // والأَوَّلُ لا يُوجَد. فَالإصدارُ يَلزَمُه اعتِمادٌ مِن
        // صِنفٍ آخَر — جَلسَةُ الاستوديو ومِلكِيَّةُ المَتجَر — ونُقطَةٌ
        // بِحارِسٍ مُختَلِف تَحتَ `/api/v1` تَكسِر العَقدَ الَّذي
        // يَحرُسُه الفاحِصان (‏حارِسٌ واحِد، JSON، بِلا تَحويل).
        // والانحِرافُ مَكتوبٌ في `docs/API-SURFACE-DESIGN.md`.
        //
        // <b>ويُبلَغ بِالنَقر</b> (القاعِدَة ١٢):
        //   /studio ← لَوحَةُ التَطبيق ← «مَفاتيح الـAPI» ← إصدار.
        app.MapPost("/studio/apps/{slug}/keys/create", async (
            string slug, HttpRequest req, IDocumentStore store,
            Services.Incubator.StudioAuth auth,
            Services.Api.ApiKeyService keys,
            Services.Api.ApiKeyRevealStore reveal,
            Services.Audit.AuditWriter audit) =>
        {
            if (!await StudioOwnsAsync(store, auth, slug)) return Results.Redirect("/studio");

            var request = Services.Api.ApiKeySurface.Read(req);
            // ‏(‏2026-10-29، CO10) المُصادِقُ ثُمَّ حالُ الفاعِل (`ActorGone`، د56) — فاعِلٌ رَحَلَ يُرَدُّ قَبلَ أَن يولَدَ مِفتاحٌ مَيِّت.
            var violations = await keys.ValidateIssueAsync(slug, request);
            if (violations.Count > 0)
                return Results.Redirect($"/studio/apps/{slug}/keys?err={violations[0].Code}");

            var issued = await keys.IssueAsync(slug, request, auth.UserId!.Value);
            // السِرُّ يُعرَض مَرَّةً — في وِعاءٍ لا في المَسار: الطَلَبُ
            // يُكتَب في اللوغ كامِلاً، وسِرٌّ في المَسار سِرٌّ في مِلَفّ.
            reveal.Stash(slug, issued.Key.Id, issued.Presented);
            await audit.WriteAsync(slug, auth.UserId, "مالِك التَّطبيق",
                "apikey.issue", "apikey", issued.Key.Id, note: issued.Key.Name,
                ip: req.HttpContext.Connection.RemoteIpAddress?.ToString());
            return Results.Redirect($"/studio/apps/{slug}/keys?issued={issued.Key.Id}");
        }).RequireFormBody().DisableAntiforgery();

        app.MapPost("/studio/apps/{slug}/keys/{keyId}/revoke", async (
            string slug, string keyId, HttpRequest req, IDocumentStore store,
            Services.Incubator.StudioAuth auth,
            Services.Api.ApiKeyService keys,
            Services.Audit.AuditWriter audit) =>
        {
            if (!await StudioOwnsAsync(store, auth, slug)) return Results.Redirect("/studio");

            var ok = await keys.RevokeAsync(slug, keyId);
            await audit.WriteAsync(slug, auth.UserId, "مالِك التَّطبيق",
                "apikey.revoke", "apikey", keyId,
                ip: req.HttpContext.Connection.RemoteIpAddress?.ToString());
            return Results.Redirect(
                $"/studio/apps/{slug}/keys" + (ok ? "" : "?err=key_not_found"));
        }).DisableAntiforgery();


        // ─── تَكامُلاتُ المَتجَر — رَبطُ مُزَوِّدٍ وسَحبُه ────────────────
        //
        // <b>يُبلَغ بِالنَقر</b> (القاعِدَة ١٢):
        //   /studio ← بِطاقَةُ التَطبيق ← «التَكامُلات» ← اختَر مُزَوِّداً ← رَبط.
        //
        // <b>والحارِسُ يَسبِقُ قِراءَةَ أَوَّلِ حَقل</b> (القاعِدَة ٦):
        // التَخويلُ قَبلَ التَحَقُّق، وإلّا صارَ خَطَأُ التَحَقُّقِ قِناعاً
        // لِلثَغرَة. و`TenantAdminGuard` لا `StudioOwnsAsync` لِأَنّ
        // التَكامُلَ إعدادُ مَتجَرٍ يُدارُ أَيضاً مِن داخِلِه بِصَلاحِيَّةِ
        // `tenant.manage`.
        //
        // <b>و`platform_key` يُعلِنُ حارِسَه فَوقَ الحارِس</b>: مُزَوِّدٌ
        // يَصرِفُ مِن جَيبِنا لا يَربِطُه صاحِبُ مَتجَر، والسُؤالُ يَقَع
        // قَبلَ الرَدّ.
        //
        // والقَرارُ نَفسُه في `ProviderBindSurface` — نَظيرُ
        // `ApiKeySurface` حَرفاً: جِسمُ النُقطَةِ لا يُختَبَر.
        // (‏2026-10-29، قَرارُ المالِك د5 (٢) «ج» — ولا يُعادُ حَرفٌ فَوقَ ما سَبَق: وبَعدَ الكِتابَةِ يُسَجَّلُ إشعارُ الدَفعِ عِندَ البَوّابَة —
        // `GatewayPayments.ConnectNoticesAsync`، ولا يَفعَلُ شَيئاً لِتَعريفٍ بِلا وارِد؛ وفَشَلُه رَمزٌ في الرَبطِ لا يَرُدُّ الرَبط.)
        // (‏2026-10-29، مُراجَعَةُ تَيّارِ S3 الأولى — ولا يُعادُ حَرفٌ فَوقَه: ويُمَرِّرُ القُدرَةَ الَّتي كَتَب — رَبطُ قُدرَةٍ أُخرى كانَ يُعيدُ تَسجيلَ إشعارِ الدَفعِ ويَختِمُ سِرّاً فَوقَ العامِل.)
        app.MapPost("/studio/apps/{slug}/providers/bind", async (
            string slug, HttpRequest req, IDocumentStore store,
            Services.Incubator.StudioAuth auth,
            Services.TenantProviderService providers, ACommerce.Platform.Providers.ProviderVault vault,
            Services.Audit.AuditWriter audit, Services.Deals.GatewayPayments gateway) =>
        {
            if (!await Services.TenantAdminGuard.CanAdministerAsync(store, auth, req, slug))
                return Results.Redirect("/studio");

            var read = Services.Providers.ProviderBindSurface.FromForm(req, slug, vault);
            if (read.NeedsPlatformAdmin &&
                !(await Services.PlatformAdminGuard.EvaluateAsync(store, auth)).Allowed)
                return Forbidden();
            if (read.RefusalCode is not null)
                return Results.Redirect($"/studio/apps/{slug}/providers?err={read.RefusalCode}");

            var before = Services.Providers.ProviderBindSurface.AuditLine(
                await providers.CurrentAsync(slug, read.Capability));
            var bound = await providers.BindProviderAsync(
                slug, read.Capability, read.ProviderSlug, read.Values,
                auth.UserId?.ToString() ?? "");
            // ‏(‏2026-11-07، W13-4·C2b·3 — G14) العُنوانُ يُسَجَّلُ عِندَ البَوّابَةِ ويَبقى: بِأَصلِ المَنَصَّةِ مَتى هُيِّئَ النِطاق، لا بِمُضيفِ الطَلَب.
            await gateway.ConnectNoticesAsync(slug, read.Capability, Services.Ux.StoreUrl.PlatformOrigin(req));
            await SyncPaymentProviderFlagAsync(store, providers, slug);

            await audit.WriteAsync(slug, auth.UserId, "مالِك التَّطبيق",
                "provider.bind", "provider", read.Capability, note: read.ProviderSlug,
                ip: req.HttpContext.Connection.RemoteIpAddress?.ToString(),
                before: before,
                after: Services.Providers.ProviderBindSurface.AuditLine(bound));

            return Results.Redirect($"/studio/apps/{slug}/providers?bound={read.Capability}");
        }).RequireFormBody().DisableAntiforgery();

        // السَحبُ يُوقِفُ **الآن** — ولِذلك لا يَمُرّ بِدَورَةِ اعتِماد.
        app.MapPost("/studio/apps/{slug}/providers/{capability}/revoke", async (
            string slug, string capability, HttpRequest req, IDocumentStore store,
            Services.Incubator.StudioAuth auth,
            Services.TenantProviderService providers,
            Services.Audit.AuditWriter audit) =>
        {
            if (!await Services.TenantAdminGuard.CanAdministerAsync(store, auth, req, slug))
                return Results.Redirect("/studio");

            var before = Services.Providers.ProviderBindSurface.AuditLine(
                await providers.CurrentAsync(slug, capability));
            var revoked = await providers.RevokeAsync(slug, capability);
            if (revoked is null)
                return Results.Redirect($"/studio/apps/{slug}/providers?err=binding_not_found");

            await SyncPaymentProviderFlagAsync(store, providers, slug);

            await audit.WriteAsync(slug, auth.UserId, "مالِك التَّطبيق",
                "provider.revoke", "provider", capability, note: revoked.ProviderSlug,
                ip: req.HttpContext.Connection.RemoteIpAddress?.ToString(),
                before: before,
                after: Services.Providers.ProviderBindSurface.AuditLine(revoked));

            return Results.Redirect($"/studio/apps/{slug}/providers?revoked={capability}");
        }).DisableAntiforgery();

        // ─── الدَعمُ وَالشَكاوى وَطَلَباتُ المَيزات (‏2026-12-23) ──────────
        // التَدقيقُ يُكتَبُ في نِطاقِ المَنَصَّةِ، وَالجِسمُ لا يَقرَأُ القاعِدَةَ وَلا يَكتُبُها:
        // الحَرَسُ أَوَّلَ سَطرٍ ثُمَّ الخِدمَةُ، وَكُلُّ نُقطَةٍ تَستَلِمُ استِمارَةً فَتُعلِنُ
        // بَوّابَةَ النَوعِ أَوَّلَ سِلسِلَتِها. وَلا `IDocumentStore` في تَوقيعٍ (المُشرِفُ
        // يَستَعمِلُ النُسخَةَ المَحلولةَ `PlatformAdminGuard`، وَالمُستَخدِمُ جَلسَةَ الاستوديو).
        app.MapPost("/support/create", async (
            HttpRequest req, Services.Incubator.StudioAuth auth,
            Services.Feedback.PlatformFeedbackService feedback,
            Services.Audit.AuditWriter audit,
            Services.Queries.StudioQueries studioNames) =>
        {
            auth.Load();
            if (!auth.IsAuthenticated) return Results.Redirect("/studio/auth");
            var kind = req.Form["kind"].ToString().Trim().ToLowerInvariant();
            var result = await feedback.CreateSupportAsync(
                auth.UserId!.Value, kind,
                req.Form["subject"].ToString(), req.Form["body"].ToString(),
                req.HttpContext.RequestAborted);
            var page = result.Kind == Services.Feedback.PlatformFeedbackKinds.Complaint ? "/complaints" : "/support";
            if (!result.Ok)
                return Results.Redirect($"{page}?err={Uri.EscapeDataString(result.Error ?? "failed")}");
            await audit.WriteAsync(Services.Audit.AuditWriter.PlatformScope, auth.UserId,
                await studioNames.ActorNameAsync(auth.UserId, req.HttpContext.RequestAborted) ?? "studio",
                "feedback.support_create", "support_request",
                result.Id?.ToString() ?? "-", note: kind,
                ip: req.HttpContext.Connection.RemoteIpAddress?.ToString());
            return Results.Redirect($"{page}?msg=created");
        }).RequireFormBody().DisableAntiforgery();

        app.MapPost("/support/{id:guid}/reply", async (
            Guid id, HttpRequest req, Services.Incubator.StudioAuth auth,
            Services.Feedback.PlatformFeedbackService feedback,
            Services.Audit.AuditWriter audit,
            Services.Queries.StudioQueries studioNames) =>
        {
            auth.Load();
            if (!auth.IsAuthenticated) return Results.Redirect("/studio/auth");
            var result = await feedback.AddAuthorReplyAsync(
                id, auth.UserId!.Value, req.Form["body"].ToString(),
                req.HttpContext.RequestAborted);
            var page = result.Kind == Services.Feedback.PlatformFeedbackKinds.Complaint ? "/complaints" : "/support";
            if (!result.Ok)
                return Results.Redirect($"{page}?err={Uri.EscapeDataString(result.Error ?? "failed")}");
            await audit.WriteAsync(Services.Audit.AuditWriter.PlatformScope, auth.UserId,
                await studioNames.ActorNameAsync(auth.UserId, req.HttpContext.RequestAborted) ?? "studio",
                "feedback.support_reply", "support_request",
                id.ToString(), ip: req.HttpContext.Connection.RemoteIpAddress?.ToString());
            return Results.Redirect($"{page}?msg=replied");
        }).RequireFormBody().DisableAntiforgery();

        app.MapPost("/features/create", async (
            HttpRequest req, Services.Incubator.StudioAuth auth,
            Services.Feedback.PlatformFeedbackService feedback,
            Services.Audit.AuditWriter audit,
            Services.Queries.StudioQueries studioNames) =>
        {
            auth.Load();
            if (!auth.IsAuthenticated) return Results.Redirect("/studio/auth");
            var result = await feedback.CreateFeatureAsync(
                auth.UserId!.Value, req.Form["title"].ToString(), req.Form["body"].ToString(),
                req.HttpContext.RequestAborted);
            if (!result.Ok)
                return Results.Redirect($"/features?err={Uri.EscapeDataString(result.Error ?? "failed")}");
            await audit.WriteAsync(Services.Audit.AuditWriter.PlatformScope, auth.UserId,
                await studioNames.ActorNameAsync(auth.UserId, req.HttpContext.RequestAborted) ?? "studio",
                "feedback.feature_create", "feature_request",
                result.Id?.ToString() ?? "-", ip: req.HttpContext.Connection.RemoteIpAddress?.ToString());
            return Results.Redirect("/features?msg=created");
        }).RequireFormBody().DisableAntiforgery();

        app.MapPost("/features/{id:guid}/vote", async (
            Guid id, HttpRequest req, Services.Incubator.StudioAuth auth,
            Services.Feedback.PlatformFeedbackService feedback,
            Services.Audit.AuditWriter audit,
            Services.Queries.StudioQueries studioNames) =>
        {
            auth.Load();
            if (!auth.IsAuthenticated) return Results.Redirect("/studio/auth");
            var result = await feedback.ToggleVoteAsync(id, auth.UserId!.Value,
                req.HttpContext.RequestAborted);
            if (!result.Ok)
                return Results.Redirect($"/features?err={Uri.EscapeDataString(result.Error ?? "failed")}");
            await audit.WriteAsync(Services.Audit.AuditWriter.PlatformScope, auth.UserId,
                await studioNames.ActorNameAsync(auth.UserId, req.HttpContext.RequestAborted) ?? "studio",
                "feedback.feature_vote", "feature_request",
                id.ToString(), ip: req.HttpContext.Connection.RemoteIpAddress?.ToString());
            return Results.Redirect("/features?msg=voted");
        }).RequireFormBody().DisableAntiforgery();

        app.MapPost("/admin/support/{id:guid}/reply", async (
            Guid id, HttpRequest req,
            Services.PlatformAdminGuard PlatformAdminGuard,
            Services.Feedback.PlatformFeedbackService feedback,
            Services.Audit.AuditWriter audit) =>
        {
            var decision = await PlatformAdminGuard.EvaluateAsync();
            if (!decision.Allowed) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var status = req.Form["status"].ToString().Trim();
            var result = await feedback.StaffRespondAsync(
                id, decision.User?.Id ?? Guid.Empty,
                req.Form["body"].ToString(), status,
                req.HttpContext.RequestAborted);
            if (!result.Ok)
                return Results.Redirect($"/admin/support?err={Uri.EscapeDataString(result.Error ?? "failed")}");
            await audit.WriteAsync(Services.Audit.AuditWriter.PlatformScope, decision.User?.Id,
                decision.User?.FullName ?? "platform_admin", "feedback.staff_reply",
                "support_request", id.ToString(), note: result.Status,
                ip: req.HttpContext.Connection.RemoteIpAddress?.ToString());
            return Results.Redirect("/admin/support?msg=saved");
        }).RequireFormBody().DisableAntiforgery();

        app.MapPost("/admin/features/{id:guid}/update", async (
            Guid id, HttpRequest req,
            Services.PlatformAdminGuard PlatformAdminGuard,
            Services.Feedback.PlatformFeedbackService feedback,
            Services.Audit.AuditWriter audit) =>
        {
            var decision = await PlatformAdminGuard.EvaluateAsync();
            if (!decision.Allowed) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var result = await feedback.UpdateFeatureAsync(
                id, req.Form["status"].ToString(), req.Form["priority"].ToString(),
                req.Form["note"].ToString(), req.HttpContext.RequestAborted);
            if (!result.Ok)
                return Results.Redirect($"/admin/features?err={Uri.EscapeDataString(result.Error ?? "failed")}");
            await audit.WriteAsync(Services.Audit.AuditWriter.PlatformScope, decision.User?.Id,
                decision.User?.FullName ?? "platform_admin", "feedback.feature_update",
                "feature_request", id.ToString(), note: result.Status,
                ip: req.HttpContext.Connection.RemoteIpAddress?.ToString());
            return Results.Redirect("/admin/features?msg=saved");
        }).RequireFormBody().DisableAntiforgery();

        // ─── سَطحُ الـAPI ────────────────────────────────────────────────
        // مِلَفٌّ مُنفَصِل — نِطاقُ الفاحِصَين ٩ و‏١٠ نَصِّيّ بِلا لَبس.
        app.MapApiV1();

        // ─── فَوتَرَةُ PayPal ────────────────────────────────────────────
        // مِلَفٌّ مُنفَصِلٌ لِنَفس السَبَب: نِطاقُ المُراجَعَةِ وسَقفُ
        // النَزيفِ يُقاسانِ لَه وَحدَه. ونُقطَةُ الرِسالَةِ **بِلا
        // مُستَأجِر** — `api` مَحجوزَةٌ في وَسيطِ المُستَأجِر.
        app.MapPayPalBilling();

        // ─── فَوتَرَةُ Paddle ───────────────────────────────────────────
        // **مُزَوِّدٌ ثانٍ بِجِوارِ الأَوَّلِ لا بَدَلاً مِنه**: ‏PayPal
        // تَطلُب مِن الدافِعِ حِسابَ PayPal، وPaddle تاجِرُ تَسجيلٍ
        // تَقبَل البِطاقَةَ مُباشَرَةً. ومِلَفٌّ مُنفَصِلٌ لِنَفس
        // السَبَبِ حَرفاً، ونُقطَةُ الرِسالَةِ **بِلا مُستَأجِر**.
        app.MapPaddleBilling();

        // ─── الشَحنُ عَبرَ OTO (‏ADR-033 الخُطوَة 3) ─────────────────────────
        // مِلَفٌّ مُنفَصِلٌ لِلسَبَبِ نَفسِه: نِطاقُ المُراجَعَةِ وسَقفُ النَزيفِ لَه وَحدَه.
        app.MapOtoShipping();
        // وسَطحُ البائِع (‏ADR-033 الخُطوَة 7، ‏2026-10-12) — مِلَفٌّ ثالِثٌ لِلسَبَبِ نَفسِه.
        app.MapVendorShipping();

        // ─── التَحَقُّقُ مِن الدَفعِ عِندَ بَوّابَةِ المَتجَر (‏ADR-032 الخُطوَة 9، ‏2026-10-12) ─────────────────
        // مِلَفٌّ مُنفَصِلٌ لِلسَبَبِ نَفسِه: نِطاقُ المُراجَعَةِ وسَقفُ النَزيفِ لَه وَحدَه. وصَفحَةُ العَودَةِ مُكَوِّنُ Razor لا نُقطَة.
        app.MapTenantGateway();
        app.MapFeatureEndpoints();
        app.MapDealChainEndpoints();

        return app;
    }

    // اِستِخراج الدَور مِن Referer لِلطَلَبات POST الَّتي تَأتي مِن صَفحَة
    // داخِل /{slug}/r/{role}/... — نَستَخدِمه لِبِناء redirect role-aware.
    // ‏(‏2026-11-07، مُراجَعَةُ C2a الجَولَةُ الثانِيَة · C2a-P2-01 — يُلحَقُ ولا يُعادُ حَرفٌ فَوقَه) والقَرارُ في `StoreHostPage.RoleFromReferer` النَقِيَّة: كانَ مَسارُ
    // الـReferer يُقرَأُ كَما هُوَ، فَصَفحَةُ دَورٍ بِعُنوانِها النَظيفِ عَلى مُضيفِ المَتجَرِ (الـcanonical) تُرجِعُ تَحويلاتِ `Link` الـ179 بِلا دَور.
    private static string? RoleFromReferer(HttpRequest req)
        => Services.Ux.StoreHostPage.RoleFromReferer(
            req.Headers["Referer"].ToString(), req.Host.Value, Services.Ux.StoreHostPage.HostSlug(req.HttpContext),
            req.HttpContext.Items[ACommerce.Kit.Tenants.StoreHostItems.Role] as string);   // ‏W13-4·C2b·4: ومُضيفُ الدَورِ دَورُه

    // ‏`internal` لا `private` (‏2026-10-12، ‏ADR-033 الخُطوَة 3): نُقطَتا الشَحنِ في مِلَفِّهِما
    // (`Shipping/OtoShippingEndpoints.cs`) تَرتَدّانِ إلى صَفحَةِ الصَفقَةِ بِالدَورِ نَفسِه — نُسخَةٌ ثانِيَةٌ
    // مِن قِراءَةِ الدَورِ تَنجَرِف.
    // ‏(‏2026-11-07، ADR-050 §٩ المَرحَلَةُ الثانِيَة · W13-4·C2b·1 — يُلحَقُ ولا يُعادُ حَرفٌ فَوقَه) والعُنوانُ عَلى المُضيفِ الَّذي يَخدِمُ هذا الطَلَب (`StoreUrl.For`)
    // بِطَلَبِه هُوَ لا بِالوَصّالِ الساكِن: عَلى مُضيفِ المَتجَرِ نَظيف، وما سِواه بِشَكلِ المَسارِ بِحَرفِه (`StoreLinkCharacterizationTests`).
    internal static string Link(HttpRequest req, string slug, string path)
        => Services.Ux.StoreUrl.For(Services.Ux.StoreUrl.ViewOf(req.HttpContext), slug, RoleFromReferer(req), path);

    /// <summary><b>جَذرُ المَتجَرِ (أَو صَفحَةٌ بِلا دَورٍ فيه) عَلى المُضيفِ الَّذي يَخدِمُ هذا الطَلَب</b> (‏2026-11-07، W13-4·C2b·1): كانَت عَشرَةُ تَحويلاتٍ تَكتُبُ
    /// <c>$"/{slug}"</c> بِيَدِها — عَلى مُضيفِ المَتجَرِ تُظهِرُ <c>ashare.R/ashare</c>. والآنَ <c>/</c> هُناك، و<c>/{slug}</c> بِحَرفِه في وَضعِ المَسار.</summary>
    /// <remarks>‏(‏2026-11-11، W13-4·C2f·2 — SEC-C2z-R3-3، يُلحَق) بِحُروفٍ يَحمِلُها <c>Location</c> (<see cref="Services.LocalRedirect.Ascii"/>): مَسارُ الدَورِ
    /// يُؤَلِّفُه المَتجَرُ و<c>/مثال</c> كانَ 500. وASCII بِحَرفِه.</remarks>
    private static string Home(HttpRequest req, string slug, string path = "")
        => Services.LocalRedirect.Ascii(Services.Ux.StoreUrl.For(Services.Ux.StoreUrl.ViewOf(req.HttpContext), slug, null, path));

    /// <summary><b>بَيتُ الدَورِ بَعدَ اختِيارِه أَو إعدادِه</b> (‏2026-11-07، ADR-050 §٤ · W13-4·C2b·4 — مُنتَقي الدَور): عَلى مُضيفٍ لِهذا المَتجَرِ والدَورُ لَه
    /// مُضيف ← مُضيفُ ذلكَ الدَور (<c>StoreUrl.Link</c>)؛ وما سِوى ذلك <see cref="Home"/> بِحَرفِها — في وَضعِ المَسارِ <c>/{slug}{home}</c> بِلا دَورٍ كَما كان.
    /// <para>‏(‏2026-11-07، مُراجَعَةُ C2b الجَولَةُ الأُولى · SEC-C2b-2 — يُلحَقُ ولا يُعادُ حَرفٌ فَوقَه) <b>بَعدَ الاختِيارِ وَحدَه</b>: «حِفظُ بَياناتِ الدَورِ» يُحَوِّلُ بِـ
    /// <see cref="Home"/> عَلى المُضيفِ الَّذي يَحمِلُ الجَلسَة — كانَ هذا فَيُغادِرُ المُضيفَ الَّذي كَتَبَ الكَعكَة.</para></summary>
    private static string RoleHome(HttpRequest req, string slug, string role, string? homeRoute)
    {
        var view = Services.Ux.StoreUrl.ViewOf(req.HttpContext);
        // ‏(‏2026-11-07، مُراجَعَةُ C2b الجَولَةُ الأُولى · C2b-P-02 — يُلحَقُ ولا يُعادُ حَرفٌ فَوقَه) العابِرُ المُعلَنُ بِاسمِه (`StoreUrl.App`) — `Link` صارَ يَبقى عَلى المُضيف
        // لِدَورِ الصَفحَة؛ والجَوابُ بِحَرفِه (`RoleHostSessionLinkCharacterizationTests`).
        // ‏(‏2026-11-11، W13-4·C2f·2 — SEC-C2z-R3-3، يُلحَق) بِحُروفٍ يَحمِلُها `Location` — `Home` كَذلك.
        return Services.Ux.StoreUrl.OnHostOf(view, slug) && ACommerce.Kit.Roles.RoleHostNames.ByCatalogSlug.ContainsKey(role)
            ? Services.LocalRedirect.Ascii(Services.Ux.StoreUrl.App(view, slug, role, homeRoute ?? ""))
            : Home(req, slug, homeRoute ?? "");
    }

    /// <summary>رابِطُ الرَفض حينَ لا قَناةَ مُسَجَّلَةٌ لِطَريقَةِ دُخولِ
    /// الاستوديو. <b>الرَمزُ مِن الجَدوَلِ لا مِن حَرفِيَّةٍ مَنسوخَة</b>:
    /// الصَفحَةُ تَقرَأُ نَفسَ الرَمزِ لِتَختار رِسالَةَ القامُوس،
    /// فَانحِرافُ حَرفٍ بَينَ المَوضِعَينِ يُعطي صَفحَةً بِلا
    /// رِسالَة.</summary>
    private static string StudioDoorClosed(Services.Incubator.StudioAuthMethod method)
        => $"/studio/auth?err={Services.Incubator.StudioAuthDoor.UnavailableError(method)}";

    // ‏(‏2026-11-07، الموجَة ١٣ W13-1·٥ — ADR-049 §٢) خَرَجَ مِن هُنا `ResumeStudioPromptAsync` وكَعكَتُه `ac.studio.prompt` — لا فِكرَةَ تُستَأنَفُ بَعدَ الدُخول؛
    // والمُوافَقَةُ صارَت تُسأَلُ قَبلَ استِمارَةِ الإنشاءِ وفي بابِه.

    /// <summary>
    /// <para><b>هَل هذا الفَشَل تَضارُبُ نُسخَة تَيار؟</b> — أَي: خَسِرَ
    /// هذا الطَلَبُ سِباقاً عَلى آخِر وَحدَة حِصَّة، فَارتَدَّت
    /// مُعامَلَتُه كامِلَةً ولَم يُكتَب إعلانُه.</para>
    ///
    /// <para><b>ولِماذا يُفحَص بِالاسم لا بِنَوعٍ واحِد</b>: Marten
    /// يُعبِّر عَن التَضارُب بِأَكثَر مِن شَكل حَسَبَ مَوضِع كَشفِه —
    /// فَحصُ النُسخَة المُتَوَقَّعَة عِندَ الإلحاق
    /// (<c>EventStreamUnexpectedMaxEventIdException</c>)، أَو
    /// <c>ConcurrencyException</c>، أَو خَرقُ فَرادَة
    /// <c>(stream_id, version)</c> في Postgres (‏<c>23505</c>) حينَ
    /// يَتَسابَق طَلَبانِ داخِلَ نافِذَةٍ أَضيَق مِن الفَحص. وقَد يَصِل
    /// أَيُّها مُغَلَّفاً — فَالبَحث يَنزِل في سِلسِلَة
    /// <see cref="Exception.InnerException"/>.</para>
    ///
    /// <para><b>وما لا يَبتَلِعُه</b>: أَيّ فَشَل آخَر يُرفَع كَما هو.
    /// مُرَشِّحٌ يَبتَلِع ما لا يَفهَم هو بِعَينِه العَطَب الَّذي جَعَلَ
    /// الرَصيدَ صِفراً دائِماً في المُستودَع القَديم.</para>
    /// </summary>
    private static bool IsStreamVersionConflict(Exception? ex)
    {
        for (var e = ex; e is not null; e = e.InnerException)
        {
            var name = e.GetType().Name;
            if (name is "EventStreamUnexpectedMaxEventIdException"
                     or "ConcurrencyException"
                     or "StreamLockedException")
                return true;

            // خَرق فَرادَة (stream_id, version) — 23505 في Postgres.
            if (e is Npgsql.PostgresException { SqlState: "23505" })
                return true;
        }
        return false;
    }

    // ─── PWA — manifest builder ──────────────────────────────────────
    private static async Task<IResult> BuildManifestAsync(
        string slug, string? role, IDocumentStore store, Services.Ux.HostView view)
    {
        // مَوضِع الالتِقاط: الأَدوار مُجَسَّدَة واللَقطَة مَعَها. دَور
        // مُعَرَّف وَقتَ التَّشغيل (وَثيقَة Marten) لا يوجَد في
        // Tenant.Roles المُخَزَّنَة، فَقِراءَة خام كانَت تُعطي r = null
        // فَيَسقُط الاسم والأَيقونَة والمُختَصَرات كُلُّها عَلى الافتِراضيّ.
        var (tenant, roleSet) = await LoadTenantAndRolesAsync(store, slug);
        if (tenant is null) return Results.NotFound();

        ACommerce.Kit.Roles.Role? r = null;
        if (!string.IsNullOrEmpty(role))
            r = tenant.Roles.FirstOrDefault(x => x.Slug == role);

        // ‏(‏2026-11-07، W13-4·C2b·2) جَذرُ التَطبيقِ عَلى المُضيفِ الَّذي يَطلُبُ البَيان — كانَ `/{slug}[/r/{role}]` دائِماً.
        var prefix    = Services.Ux.PwaManifestDecision.AppBase(view, slug, role);
        // الـ icon endpoint مُسَجَّل تَحت /api/… لا تَحت scope الـ PWA،
        // فَنُشير إليه بِالمَسار المُطلَق الصَحيح. تَركه تَحت prefix يُسَبِّب
        // 404 وَيُفشِل installability check (لا أَيقونات صالِحَة).
        var iconUrl   = string.IsNullOrEmpty(role)
            ? $"/api/{slug}/icon.svg"
            : $"/api/{slug}/r/{role}/icon.svg";
        var pngBase   = string.IsNullOrEmpty(role)
            ? $"/api/{slug}/icon"
            : $"/api/{slug}/r/{role}/icon";
        var iconPng192 = $"{pngBase}-192.png";
        var iconPng512 = $"{pngBase}-512.png";
        var iconType = Services.TenantConfig.PwaSaveService
            .StoredRaster(r?.PwaIconDataUrl)?.ContentType ?? "image/png";
        var appName   = !string.IsNullOrEmpty(r?.PwaName) ? r!.PwaName!
                      : r is not null            ? $"{tenant.Name} — {r.Label}"
                                                 : tenant.Name;
        var shortName = r?.Label ?? tenant.Name;
        var shortcuts = BuildShortcuts(prefix, r, iconUrl, roleSet);

        return Results.Json(new
        {
            name = appName,
            short_name = shortName,
            description = tenant.TagLine,
            lang = "ar",
            dir = "rtl",
            id = $"{prefix}/",
            start_url = $"{prefix}/",
            scope = $"{prefix}/",
            display = "standalone",
            display_override = new[] { "window-controls-overlay", "standalone", "minimal-ui" },
            orientation = "any",
            background_color = "#f4f4f5",
            theme_color = tenant.BrandColor,
            launch_handler = new { client_mode = "navigate-existing" },
            // handle_links: "preferred" يُخبِر النِظام أَنّ هذه الـ PWA هي
            // المُعالِج المُفَضَّل لِلـ URLs داخِل scope. Chrome/Edge يَعرِضان
            // أَيقونَة "اِفتَح في التَّطبيق" في شَريط العُنوان عِندَ تَصَفُّح
            // عاديّ + يَفتَحان رَوابِط هذه النِطاق في الـ PWA إذا أَمكَن.
            handle_links = "preferred",
            icons = new object[]
            {
                // Chrome Android's installability gate wants raster 192 and 512
                // plus a maskable icon. SVG alone is not accepted for WebAPK.
                new { src = iconPng192, sizes = "192x192", type = iconType, purpose = "any" },
                new { src = iconPng512, sizes = "512x512", type = iconType, purpose = "any" },
                new { src = iconPng512 + "?mask=1", sizes = "512x512", type = iconType, purpose = "maskable" },
                new { src = iconUrl, sizes = "any", type = "image/svg+xml", purpose = "any" }
            },
            shortcuts,
            categories = new[] { "business", "lifestyle", "productivity" },
            prefer_related_applications = false
        }, contentType: "application/manifest+json");
    }

    private static object[] BuildShortcuts(string prefix,
        ACommerce.Kit.Roles.Role? r, string iconUrl,
        ACommerce.Kit.Roles.TenantRoleSet roleSet)
    {
        // shortcuts حَسَب الدَور — مُختَصَرَات تَظهَر في long-press عَلى
        // الأَيقونَة (Android + Edge). والبادِئَةُ جَذرُ التَطبيقِ نَفسُه (‏W13-4·C2b·2).
        var icons  = new[] { new { src = iconUrl, sizes = "any", type = "image/svg+xml" } };

        // المُختَصَرات مِرآة الـ nav لا مَعجَم ثالِث: كُلّ مُختَصَر أَساسيّ
        // هُنا يُقابِل تَبويباً في نَفس عائِلَة التَّنَقُّل (نَفس المَسار
        // ونَفس التَّسمِيَة)، والزائِد عَنه هو <c>extras</c> — السَطح الَّذي
        // يَبلُغُه هذا الدَور تَحديداً. فَالفَتحَتانِ تَكفِيانِ، ولا يَلزَم
        // فَتحَة سادِسَة لِلمُختَصَرات.
        // اللَقطَة لا المُحَلِّل السّاكِن: RoleCompositionResolver يَرى
        // كاتالوج المَنصَّة وَحدَه، فَدَور مُعَرَّف وَقتَ التَّشغيل كانَ
        // يَسقُط عَلى Fallback فَيَأخُذ المُختَصَرات الافتِراضيَّة.
        // ResolveComposition مِرآتُه بِنَفس الحالات الحَدِّيَّة، وبِبَحث
        // يَرى أَدوار هذا المُستَأجِر — ومُستَأجِر بِلا تَأليف يُجيب
        // بِنَفس جَواب اليَوم حَرفاً (TenantRoleSet.Platform).
        var composition = roleSet.ResolveComposition(r?.CatalogSlug);

        object[] DefaultShortcuts() => new object[]
        {
            new { name = "اِستِكشاف",      short_name = "تَصَفُّح",url = $"{prefix}/explore",      icons },
            new { name = "حِسابي",        short_name = "حِسابي",  url = $"{prefix}/me",           icons }
        };

        // قاموس مُغلَق: قيمَة فَتحَة nav ← المُختَصَرات الأَساسيَّة.
        var navTable = new Dictionary<string, Func<object[]>>(StringComparer.Ordinal)
        {
            [ACommerce.Kit.Roles.RoleComponents.RiderNav] = () => new object[]
            {
                new { name = "اِنشُر مِشواراً", short_name = "مِشوار", url = $"{prefix}/create-listing", icons },
                new { name = "طَلَباتي",      short_name = "طَلَباتي", url = $"{prefix}/me/listings",   icons }
            },
            [ACommerce.Kit.Roles.RoleComponents.DriverNav] = () => new object[]
            {
                new { name = "مَشاوير مُتاحَة", short_name = "مَشاوير", url = $"{prefix}/explore",      icons },
                new { name = "عُروضي",          short_name = "عُروضي",  url = $"{prefix}/me/offers",   icons }
            },
            [ACommerce.Kit.Roles.RoleComponents.VendorNav] = () => new object[]
            {
                new { name = "إعلان جَديد",    short_name = "إعلان",   url = $"{prefix}/create-listing", icons },
                new { name = "إعلاناتي",       short_name = "إعلاناتي",url = $"{prefix}/me/listings",   icons },
                new { name = "المُحادَثات",     short_name = "رَسائِل", url = $"{prefix}/chats",          icons }
            },
            [ACommerce.Kit.Roles.RoleComponents.AdminNav] = () => new object[]
            {
                new { name = "لَوحَة الإدارَة", short_name = "إدارَة",  url = $"{prefix}/manage", icons }
            },
            [ACommerce.Kit.Roles.RoleComponents.DefaultNav] = DefaultShortcuts,
        };

        // قاموس مُغلَق: قيمَة في <c>extras</c> ← مُختَصَر إضافيّ (أَو لا شَيء).
        // <c>roleHomeHero</c> مُسَجَّل بِلا مُختَصَر: مُكَوِّن يَتيم مُوَثَّق
        // لا سَطح لَه يُبلَغ، ولا يُسنَد إلى دَور أَصلاً.
        var extraTable = new Dictionary<string, Func<object?>>(StringComparer.Ordinal)
        {
            [ACommerce.Kit.Roles.RoleComponents.DriversList] = () =>
                new { name = "السائِقون",     short_name = "سائِقون",  url = $"{prefix}/drivers",       icons },
            [ACommerce.Kit.Roles.RoleComponents.DriverArea] = () =>
                new { name = "مَنطِقَتي",       short_name = "مَنطِقَتي",url = $"{prefix}/me/area",    icons },
            [ACommerce.Kit.Roles.RoleComponents.RoleHomeHero] = () => null,
        };

        var baseShortcuts = ACommerce.Kit.Roles.RoleComponentMap.Map(
            navTable, composition.Nav, DefaultShortcuts, "مُختَصَرات التَّنَقُّل")();

        var extraShortcuts = composition.Extras
            .Select(e => ACommerce.Kit.Roles.RoleComponentMap.Map(
                extraTable, e, () => (object?)null, "المُختَصَرات الإضافيَّة")())
            .Where(x => x is not null)
            .Select(x => x!);

        return baseShortcuts.Concat(extraShortcuts).ToArray();
    }

    // ─── PWA — icon builder (SVG ديناميكيّ) ───────────────────────────
    private static async Task<IResult> BuildIconAsync(
        string slug, string? role, IDocumentStore store, HttpResponse res)
    {
        // ‏(‏2026-11-07، مُراجَعَةُ C2a الجَولَةُ الأُولى · SEC-C2a-1 — يُلحَقُ ولا يُعادُ حَرفٌ فَوقَه) الأَيقونَةُ مِلَفٌّ لا مُستَنَد: تُفتَحُ وَحدَها بِلا سكربتٍ ولا
        // مَوارِدَ ولا تَخمينِ نَوع — فَلَو بَلَغَها مُحتَوىً لَم يَقصِدهُ القالِبُ لَم يَجرِ عَلى أَصلِ الجَذرِ الَّذي يَسكُنُه /studio و/admin.
        res.Headers.ContentSecurityPolicy = "default-src 'none'; sandbox";
        res.Headers.XContentTypeOptions = "nosniff";

        // نَفس مَوضِع الالتِقاط: الـ manifest يُشير إلى هذه النُقطَة في
        // icons، فَقِراءَة خام هُنا كانَت تُرَكِّب أَيقونَة المَتجَر
        // لِدَور مُعَرَّف وَقتَ التَّشغيل بَدَل أَيقونَتِه هو.
        var tenant = await LoadTenantWithRolesAsync(store, slug);
        if (tenant is null) return Results.NotFound();

        ACommerce.Kit.Roles.Role? r = null;
        if (!string.IsNullOrEmpty(role))
            r = tenant.Roles.FirstOrDefault(x => x.Slug == role);

        // أَيقونَة مُخَصَّصَة (data URL) → نَفُكّ الـ base64 وَنُقَدِّمها كَ صورَة.
        // ‏(‏2026-11-07، SEC-C2a-1) PNG أَو WebP بِبَصمَةِ بايتاتِهِما وَحدَهُما (`PwaSaveService.StoredRaster`) — كانَ يُعيدُ المُخزَّنَ بِنَوعِه المُخزَّنِ أَيّاً كانَ،
        // ومِنه image/svg+xml بِسكربت؛ وما سِوى ذلك (ومِنه SVG خُزِّنَت قَبلَ اليَوم) يَسقُطُ إلى المُوَلَّدَة.
        if (PwaSaveService.StoredRaster(r?.PwaIconDataUrl) is { } raster)
            return Results.File(raster.Bytes, raster.ContentType);

        // أَيقونَة مَولَّدَة: مُرَبَّع 512x512 بِلَون المَتجَر + الإيموجي/الحَرف.
        var color    = tenant.BrandColor;
        var emoji    = r?.Icon ?? tenant.Categories.FirstOrDefault()?.Icon ?? "";
        var initial  = (r?.Label ?? tenant.Name).FirstOrDefault().ToString();
        var label    = !string.IsNullOrEmpty(emoji) ? emoji : initial;
        var svg = $@"<svg xmlns=""http://www.w3.org/2000/svg"" viewBox=""0 0 512 512"">
  <rect width=""512"" height=""512"" rx=""96"" fill=""{color}""/>
  <text x=""256"" y=""335"" text-anchor=""middle""
        font-family=""Cairo, Segoe UI Emoji, system-ui, sans-serif""
        font-size=""280"" font-weight=""700"" fill=""#ffffff"">{System.Net.WebUtility.HtmlEncode(label)}</text>
</svg>";
        return Results.Content(svg, "image/svg+xml; charset=utf-8");
    }

    // ─── PWA — icon builder (PNG نُقَطِيّ لِلتَّثبيت) ──────────────────
    private static async Task<IResult> BuildIconPngAsync(
        string slug, string? role, int size, IDocumentStore store, HttpResponse res)
    {
        if (size != 192 && size != 512) return Results.NotFound();
        res.Headers.XContentTypeOptions = "nosniff";
        res.Headers.CacheControl = "public, max-age=86400";

        var tenant = await LoadTenantWithRolesAsync(store, slug);
        if (tenant is null) return Results.NotFound();

        ACommerce.Kit.Roles.Role? r = null;
        if (!string.IsNullOrEmpty(role))
            r = tenant.Roles.FirstOrDefault(x => x.Slug == role);

        if (Services.TenantConfig.PwaSaveService.StoredRaster(r?.PwaIconDataUrl) is { } raster)
            return Results.File(raster.Bytes, raster.ContentType);

        var png = ACommerce.Kit.Tenants.SocialCard.RenderPng(tenant.BrandColor, size, size);
        return Results.File(png, "image/png");
    }

    // إشعار live بِأَنّ عَدّاد الغَير-مَقروء تَغَيَّر لِمُستَخدِم مُعَيَّن.
    // الـ client (JS في App.razor) يَستَمِع لِـ "unread_changed" عَلى hub
    // /realtime ويُحَدِّث الـ badges. آمِنَة لِلاستِدعاء حَتَّى لَو الـ hub
    // غَير مُتاح — اِلتِقاط الاستِثناء بِصَمت.
    // `internal` لا `private` مُنذُ P1-5: `Services.Deals.DealNotices` تُنادي الجَرَسَ
    // نَفسَه — أُنبوبٌ واحِدٌ لا نُسخَةٌ ثانِيَة (القاعِدَة ٨).
    internal static async Task NudgeAsync(
        Microsoft.AspNetCore.SignalR.IHubContext<ACommerce.Kit.Realtime.Server.RealtimeHub> hub,
        string slug, Guid userId)
    {
        try
        {
            await hub.Clients
                .Group(ACommerce.Kit.Realtime.Server.RealtimeHub.GroupName(slug, userId))
                .SendAsync("unread_changed");
        }
        catch { /* لا نَكسِر تَدَفُّق الـ POST لَو SignalR فَشِل */ }
    }

    /// <summary>إنشاء إشعار لِكُلّ مُستَخدِم لَه دَور tenant_admin في هذا
    /// المَتجَر. يُستَدعَى عَلى أَحداث رَئيسيَّة (تَسجيل مُستَخدِم جَديد،
    /// إعلان جَديد، بَلاغ، …). لَو لا يُوجَد admin، يُتَجاهَل بِصَمت.</summary>
    private static async Task NotifyAdminsAsync(
        IDocumentStore store, string slug, string type,
        string title, string body, string relatedUrl,
        Microsoft.AspNetCore.SignalR.IHubContext<ACommerce.Kit.Realtime.Server.RealtimeHub>? hub = null,
        ACommerce.Templates.Customer.Marketplace.Services.WebPushService? push = null)
    {
        await using var s = store.LightweightSession(slug);
        var admins = await s.Query<User>()
            .Where(u => u.ActiveRole == "tenant_admin").ToListAsync();
        if (admins.Count == 0) return;

        var now = DateTime.UtcNow;
        // ‏(‏2026-11-12، W13-6·١٣ — ADR-051 §١٩) إشعارُ كُلِّ مُديرٍ بِمُعَرِّفِه — مِفتاحُ إرسالِه المَعدود.
        var notices = admins.ToDictionary(a => a.Id, _ => Guid.NewGuid());
        foreach (var admin in admins)
        {
            s.Store(new ACommerce.Kit.Notifications.Notification
            {
                Id = notices[admin.Id],
                UserId = admin.Id,
                Type = type,
                Title = title,
                Body = body,
                RelatedUrl = relatedUrl,
                At = now
            });
        }
        await s.SaveChangesAsync();

        if (hub is not null)
            foreach (var admin in admins) await NudgeAsync(hub, slug, admin.Id);
        if (push is not null)
            foreach (var admin in admins)
                await push.SendAsync(store, slug, admin.Id, notices[admin.Id], title, body,
                    url: relatedUrl, tag: $"admin-{type}-{Guid.NewGuid():N}");
    }

    /// <summary>
    /// اِشتِقاق نَمَط الـ Deal مِن أَدوار المُستَأجِر — لِتَحديد مَراحِل
    /// تَدَفُّق العَمَلِيّات. مَتجَر بِأَدوار rider/driver → trip، …إلخ.
    ///
    /// <para><c>public</c> لِأَنّ الواجِهَة تَشرَح التَدَفُّق قَبل بَدئِه
    /// (<c>FlowExplainer</c> في صَفحَة الإعلان)، وَيَجِب أَن تَشرَح
    /// <b>نَفس</b> النَّمَط الَّذي سَيُنشِئُه هذا الكود عِندَ بَدء
    /// الصَّفقَة. اِشتِقاق ثانٍ في الواجِهَة كانَ سَيَنفَصِل صامِتاً.</para>
    ///
    /// <para><b>والشُروط صارَت بَيانات</b>: كانَت هُنا أَسماء أَدوار
    /// بِأَعيانِها (<c>rider</c>/<c>driver</c>/<c>host</c>) في شُروط
    /// مُتَناثِرَة؛ وصارَ الانجِذاب حَقلاً في مِلَفّ كُلّ دَور
    /// (<c>dealPatternAffinity</c>) تَجمَعُه
    /// <see cref="ACommerce.Kit.Roles.RoleDealPatternAffinity.Resolve"/>
    /// بِتَرتيب غَلَبَة مُعلَن. الاشتِقاق قائِم عَلى <b>أَدوار مُفرَدَة</b>
    /// لا تَركيبات مَجموعات — ولِذلك حَقل في المِلَفّ لا جَدوَل قَواعِد.
    /// السُلوك مُطابِق، مَحروساً بِتَوصيف عَلى إحدى وعِشرينَ تَركيبَة.</para>
    /// </summary>
    public static string PatternFromTenant(ACommerce.Kit.Tenants.Tenant? t)
        => t is null
            ? ACommerce.Kit.Roles.RoleDealPatternAffinity.Fallback
            : ACommerce.Kit.Roles.RoleDealPatternAffinity.Resolve(
                  t.Roles.Select(r => r.CatalogSlug));

    // اِستِخراج owner_id مِن listing.Attributes كَ Guid.
    private static Guid? ParseListingOwnerId(Listing listing)
    {
        if (!listing.Attributes.TryGetValue("owner_id", out var s)) return null;
        return Guid.TryParse(s, out var g) ? g : null;
    }

    // فَحص صَلاحِيَّة لِلمُستَخدِم الحاليّ — يَجلِب tenant + user وَيُفَوِّض
    // إلى <see cref="ACommerce.Kit.Roles.RolePermissions.Has"/>.
    private static async Task<bool> HasPermissionAsync(
        HttpContext http, string slug, Guid userId, string permission, IDocumentStore store)
    {
        var tenant = await LoadTenantWithRolesAsync(store, slug);
        if (tenant is null) return false;
        // ‏(‏2026-10-28، ‏ADR-040، د62) كانَ `return true;   // legacy mode`. صارَ يَسأَلُ الدالَّةَ نَفسَها: الإدارِيَّةُ لا تُعطى لِمَتجَرٍ بِلا أَدوار.
        // ‏(‏2026-11-12، W13-6·B-R1·1 — M6B-CNT-1، يُلحَقُ ولا يُعادُ حَرفٌ فَوقَ ما سَبَق) كانَ `if (tenant.Roles.Count == 0) return …Has(tenant.Roles, null, permission);`
        // — والقَرارُ بِحَرفِه، ومَعَ القَبولِ يَكتُبُ `_none` الَّذي قَرَّرَه في حامِلِ العَدّ (شَكلُ `PermissionFilter` بِعَينِه).
        if (tenant.Roles.Count == 0)
        {
            var open = ACommerce.Kit.Roles.RolePermissions.Has(tenant.Roles, null, permission);
            if (open) ACommerce.Platform.Shared.Metering.MeterScope.Current?.FillAcceptedRole(slug, ACommerce.Platform.Shared.Metering.MeterSentinels.None);
            return open;
        }

        await using var t = store.QuerySession(slug);
        var user = await t.LoadAsync<ACommerce.Kit.Auth.User>(userId);
        if (user is null) return false;
        // الدَور الفَعّال (as الصَّريح لِمَن يَملِكُه ثُمَّ URL ثُمَّ المُخَزَّن)
        // بَدَل ActiveRole وَحدَه — يَعمَل المُستَخدِم بِدَورَينِ مُتَزامِنَينِ
        // عَلى نُقطَة كِتابَة بِلا دَور. راجِع Gates.EffectiveRole.
        var effectiveRole = await Gates.EffectiveRole.ResolveAsync(
            http, slug, userId, user.ActiveRole);
        var allowed = ACommerce.Kit.Roles.RolePermissions.Has(
            tenant.Roles, effectiveRole, permission);
        // ‏(‏2026-11-12، الموجَة ١٣ W13-6·١٠ — ADR-051 §١٧، يُلحَقُ ولا يُعادُ حَرفٌ فَوقَ ما سَبَق) والدَورُ الفَعّالُ الَّذي قَبِلَ بِه يَدخُلُ حامِلَ العَدّ — شَكلُ
        // `PermissionFilter` بِعَينِه: لِمَتجَرِه وَحدَه، وأَوَّلُ كاتِبٍ يَفوز. فَعَرضٌ يَمُرُّ مِن هُنا يُعَدُّ `offer.submit` بِدَورِ مُقَدِّمِه لا `_unresolved`.
        // ‏(‏2026-11-12، W13-6·B-R1·1 — M6B-CNT-1) كانَ `….Fill(slug, role: effectiveRole)` — فَـ`_none` الوَسيطِ (المُخَزَّنَةُ فارِغَة) يَفوزُ عَلى دَورٍ مُؤَلَّفٍ
        // مُعتَمَدٍ قَبِلَ بِه الحارِس. فَالدَورُ المَقبولُ يَحِلُّ مَحَلَّ المُؤَقَّت (`FillAcceptedRole`).
        if (allowed) ACommerce.Platform.Shared.Metering.MeterScope.Current?.FillAcceptedRole(slug, effectiveRole);
        return allowed;
    }

    /// <summary>
    /// <para><b>مَوضِع الالتِقاط في مَسارات القِراءَة السّاكِنَة</b> —
    /// يُحَمِّل المُستَأجِر ويُجَسِّد فَوق <c>Roles</c> أَدوارَه المُؤَلَّفَة
    /// المُعتَمَدَة. كُلّ مَن كانَ يَكتُب سَطرَي
    /// <c>QuerySession() + LoadAsync&lt;Tenant&gt;</c> ثُمَّ يَقرَأ
    /// <c>tenant.Roles</c> يَستَدعي هذه بَدَلَهُما.</para>
    ///
    /// <para><b>ولا تُستَخدَم في مَسار يَحفَظ المُستَأجِر</b> — التَجسيد
    /// يَعيش في الذاكِرَة، وحِفظُ وَثيقَة مُجَسَّدَة كانَ سَيَنسَخ
    /// التَعريفات داخِل <c>Tenant</c> فَيَصير لِلحَقيقَة مَصدَران. لِذلك
    /// <c>/admin/tenants/{slug}/roles/save</c> يَبقى عَلى تَحميلِه
    /// المُباشِر بِـ <c>LightweightSession</c>.</para>
    ///
    /// <para><b>و<c>internal</c> لا <c>private</c> (‏2026-10-28، قَرارُ المالِك د42 «أ»)</b>: <see cref="Gates.PermissionFilter"/> — حارِسُ
    /// <c>.RequirePermission(…)</c> — يَقرَؤُها بِعَينِها، فَحارِسا النَشرِ والعَرضِ قِراءَةٌ واحِدَة لا نُسخَتان.</para>
    /// </summary>
    internal static async Task<ACommerce.Kit.Tenants.Tenant?> LoadTenantWithRolesAsync(
        IDocumentStore store, string slug)
        => (await LoadTenantAndRolesAsync(store, slug)).Tenant;

    /// <summary>
    /// <para><b>نَفس القِراءَة، ومَعَها اللَقطَة</b> — لِمَن لا يَكفيه
    /// <c>Tenant.Roles</c> مُجَسَّداً بَل يَحتاج أَن <b>يُرَكِّب</b> فَوق
    /// تَعريف دَور (‏<see cref="ACommerce.Kit.Roles.TenantRoleSet.ResolveComposition"/>).
    /// التَجسيد يُعطي الدَور نَفسَه، واللَقطَة وَحدَها تُعطي فَتَحاتِه.</para>
    ///
    /// <para>و<see cref="LoadTenantWithRolesAsync"/> يُفَوِّض إلَيها —
    /// فَمَسار القِراءَة واحِد لا يَنحَرِف أَحَدُ فَرعَيه عَن الآخَر.</para>
    /// </summary>
    private static async Task<(ACommerce.Kit.Tenants.Tenant? Tenant,
                               ACommerce.Kit.Roles.TenantRoleSet Roles)>
        LoadTenantAndRolesAsync(IDocumentStore store, string slug)
    {
        await using var g = store.QuerySession();
        var tenant = await g.LoadAsync<ACommerce.Kit.Tenants.Tenant>(slug);
        if (tenant is null)
            return (null, ACommerce.Kit.Roles.TenantRoleSet.Platform);

        var set = await Services.TenantRoleService.ReadUncachedAsync(store, slug);
        var merged = set.Materialize(tenant.Roles);
        if (!ReferenceEquals(merged, tenant.Roles)) tenant.Roles = merged.ToList();
        return (tenant, set);
    }

    /// <summary>
    /// <para><b>أَتُرَدُّ هذِه النُقلَة؟</b> نِصفُ الـI/O مِن
    /// <see cref="Gates.SelfGrantPolicy"/>: يُحَمِّلُ الدَورَ ويَسأَلُ
    /// السِياسَةَ النَقِيَّة. <b>والسلاجُ الخامُّ يُفحَصُ قَبلَ
    /// التَحميل</b> — لَو تَعَذَّرَ تَحميلُ المُستَأجِرِ لَعادَ الدَورُ
    /// فارِغاً، فَفَحصُ المُحَمَّلِ وَحدَه كانَ يَجعَلُ تَعَذُّرَ
    /// القِراءَةِ ثَغرَة.</para>
    ///
    /// <para>وهُوَ هُنا لا في جِسمِ النُقطَة لِأَنّ الجِسمَ مَوضِعُ
    /// حارِسٍ ورَدٍّ لا مَوضِعُ مَنطِق (‏<c>EndpointBodyBleedTests</c>) —
    /// وسَطرانِ في النُقطَةِ يُغنِيانِ عَن عَشَرَة.</para>
    /// </summary>
    private static async Task<bool> RefusesSelfGrantAsync(
        IDocumentStore store, string slug, string requestedRole)
    {
        if (string.IsNullOrEmpty(requestedRole)) return false;
        if (Gates.SelfGrantPolicy.IsAdminSlug(requestedRole)) return true;
        var tenant = await LoadTenantWithRolesAsync(store, slug);
        var picked = tenant?.Roles.FirstOrDefault(r => r.Slug == requestedRole);
        return Gates.SelfGrantPolicy.IsAdminRole(picked);
    }

    /// <summary>تَسكينُ الدَورِ المُدَّعى بَعدَ التَحَقُّقِ إن وُجِد — شَرطُ الأَبوابِ الثَلاثَةِ (<c>if (!string.IsNullOrEmpty(asRole))</c>) بِحَرفِه، خارِجَ أَجسامِها
    /// (‏2026-11-11، مُراجَعَةُ إغلاقِ W13-4 الجَولَةُ الأُولى · SEC-C2z-R1-3: سَطرُ الرَفضِ عَلى مُضيفِ الإدارَةِ دَخَلَ كُلَّ باب، والشَرطُ خَرَجَ فَلا يَنمو عَدّادُ النَزيف).</summary>
    private static Task AssignClaimedRoleAsync(string slug, Guid userId, string asRole, IDocumentStore store)
        => string.IsNullOrEmpty(asRole) ? Task.CompletedTask : AssignRoleAsync(slug, userId, asRole, store);

    // تَسكين دَور لِمُستَخدِم بَعد تَوثيقِه — يُستَدعَى مِن /verify عِندَ
    // وُجود ?as=role مِن صَفحَة الدُخول. tenant_admin مَمنوع: يَجِب أَن
    // يُمنَح يَدَويّاً مِن /admin/tenants/{slug}/users.
    private static async Task AssignRoleAsync(
        string slug, Guid userId, string roleSlug, IDocumentStore store)
    {
        // نَفسُ سِياسَةِ الأُختَين — كانَت مَكتوبَةً هُنا بِصيغَةٍ ثالِثَة
        // (‏`roleSlug ==` بَدَل `CatalogSlug ==`). صارَت نِداءً واحِداً
        // (‏ADR-028)، والفَحصُ يَشمَلُ الآنَ الاسمَينِ مَعاً.
        if (Gates.SelfGrantPolicy.IsAdminSlug(roleSlug)) return;
        var tenant = await LoadTenantWithRolesAsync(store, slug);
        if (tenant is null) return;
        var picked = tenant.Roles.FirstOrDefault(r => r.Slug == roleSlug);
        if (picked is null || Gates.SelfGrantPolicy.IsAdminRole(picked)) return;

        // ‏(‏2026-10-29، G-1) كاتِبُ دُخول: الدَورُ وَحدَه عَلى قِراءَةٍ جَديدَة، ويُعادُ مَرَّةً إن سَبَقَه كاتِب.
        await AccountWrites.UpdateAsync<ACommerce.Kit.Auth.User>(store, slug, userId, u =>
        {
            u.ActiveRole = roleSlug;
            u.UpdatedAt = DateTime.UtcNow;
            return true;
        });
    }

    /// <summary>
    /// <para><b>دَعوى <c>tenant_admin</c> عِندَ الدُخولِ لِمَن لا يَحمِلُه تُسقَط</b> (‏2026-11-11، مُراجَعَةُ إغلاقِ W13-4 · SEC-C2b-R2-5 وSEC-C2b-R3-2): استِمارَةُ دُخولِ
    /// <c>{slug}-admin.R</c> تُرسِلُ <c>as=tenant_admin</c>، فَكانَ العُضوُ يَأخُذُ كَعكَةَ دَورِ الإدارَةِ ويُحَوَّلُ إلى <c>/manage</c> فَيُرَدّ — رِحلَةٌ تَنتَهي بِرَفض
    /// (القاعِدَة ١٢). الدَورُ لا يُمنَحُ ذاتِيّاً (ADR-028) والحارِسُ يُحرِسُه (G7)؛ وهُنا لا تُكتَبُ كَعكَتُه ولا يُطلَبُ مَنحُه، ويُحَوَّلُ العُضوُ إلى دَورِه المُخَزَّن.
    /// وما سِوى دَعوى الإدارَةِ — ومَن يَحمِلُها — بِحَرفِه.</para>
    /// </summary>
    private static async Task<string> HeldAdminClaimOrNoneAsync(IDocumentStore store, string slug, Guid userId, string asRole)
    {
        if (!Gates.SelfGrantPolicy.IsAdminSlug(asRole)) return asRole;
        await using var qs = store.QuerySession(slug);
        var user = await qs.LoadAsync<ACommerce.Kit.Auth.User>(userId);
        return user is not null && string.Equals(user.ActiveRole, asRole, StringComparison.Ordinal) ? asRole : "";
    }

    // قَرار التَّوجيه بَعد دُخول ناجِح:
    //  1) مَتجَر بِلا أَدوار → الصَفحَة الرَّئيسِيَّة (سُلوك قَديم لِـ ashare/ejar).
    //  2) إن وُجِدَ <paramref name="asRole"/> (مِن ?as= أَو /r/role/login)
    //     → URL مَفروع تَحت /r/{role}/ لِيَفصِل الـ session.
    //  3) خِلاف ذلك: نَتَّبِع ActiveRole مِن user doc (legacy/no-prefix).
    //
    // ‏(‏2026-11-07، ADR-050 §٩ المَرحَلَةُ الثانِيَة · W13-4·C2b·1 — يُلحَقُ ولا يُعادُ حَرفٌ فَوقَه) والوِجهاتُ كُلُّها بِـ`StoreUrl.For` عَلى المُضيفِ الَّذي
    // كَتَبَ الكَعكَة: عَلى مُضيفِ المَتجَرِ نَظيفَة (`/`، `/r/{role}/…`)، وفي وَضعِ المَسارِ `/{slug}/…` بِحَرفِها. ولا تُغادِرُ المُضيفَ أَبَداً — الكَعكَةُ
    // مَقصورَةٌ عَلَيه (ADR-050 §٥)، فَتَحويلٌ إلى مُضيفٍ آخَرَ بَعدَ الدُخولِ يُسقِطُ الجَلسَةَ لِتَوِّها.
    private static async Task<string> PostLoginRouteAsync(
        HttpRequest req, string slug, Guid userId, string? asRole, IDocumentStore store)
    {
        var view = Services.Ux.StoreUrl.ViewOf(req.HttpContext);
        // ‏(‏2026-11-11، W13-4·C2f·2 — SEC-C2z-R3-3، يُلحَق) كُلُّ وِجهَةٍ بِحُروفٍ يَحمِلُها `Location` (`LocalRedirect.Ascii`): `HomeRoute` يُؤَلِّفُه المَتجَر.
        string At(string? role, string path = "") => Services.LocalRedirect.Ascii(Services.Ux.StoreUrl.For(view, slug, role, path));

        var tenant = await LoadTenantWithRolesAsync(store, slug);
        if (tenant is null || tenant.Roles.Count == 0)
            return At(null);

        ACommerce.Kit.Auth.User? user;
        await using (var t = store.QuerySession(slug)) user = await t.LoadAsync<ACommerce.Kit.Auth.User>(userId);
        if (user is null) return At(null);

        // إن لَم يُعطَ asRole + لا ActiveRole + دَور واحِد → اِضبِطه تِلقائيّاً.
        //
        // **والبابُ الثالِث** (‏ADR-028): هذا السَطرُ كانَ يُسَكِّنُ الدَورَ
        // الوَحيدَ **أَيّاً كان**. فَمَتجَرٌ حُصِرَت أَدوارُه في
        // `tenant_admin` مِن شاشَةِ الأَدوارِ كانَ يَمنَحُ الإدارَةَ
        // **لِكُلِّ مَن سَجَّلَ فيه**، بِلا استِمارَةٍ ولا نِيَّة. ولا
        // يُنادى المُهاجِمُ هُنا — والنَتيجَةُ واحِدَة، وهذا بِعَينِه
        // سَبَبُ أَن يَكونَ الحارِسُ سِياسَةً لا شَرطاً في جِسمٍ واحِد.
        // والبَديلُ صَريح: يُحَوَّلُ إلى `/{slug}/me/role` فَيَرى أَنَّ
        // المَتجَرَ بِلا دَورٍ قابِلٍ لِلاختِيار.
        if (string.IsNullOrEmpty(asRole) &&
            tenant.Roles.Count == 1 && string.IsNullOrEmpty(user.ActiveRole) &&
            !Gates.SelfGrantPolicy.IsAdminRole(tenant.Roles[0]))
        {
            // ‏(‏2026-10-29، G-1) كاتِبُ دُخول: يُسَكَّنُ الدَورُ عَلى قِراءَةٍ جَديدَةٍ إن بَقِيَ فارِغاً، ويُعادُ مَرَّةً إن سَبَقَه كاتِب.
            var only = tenant.Roles[0].Slug;
            user = await AccountWrites.UpdateAsync<ACommerce.Kit.Auth.User>(store, slug, userId, u =>
            {
                if (!string.IsNullOrEmpty(u.ActiveRole)) return false;
                u.ActiveRole = only;
                return true;
            }) ?? user;
        }

        // الدَور الفِعليّ الَّذي سَنَستَخدِمُه لِلـ URL: asRole إن وُجِدَ، أَو
        // ActiveRole كَ احتِياط.
        var effectiveRoleSlug = !string.IsNullOrEmpty(asRole) ? asRole : user.ActiveRole;
        if (string.IsNullOrEmpty(effectiveRoleSlug))
            return At(null, "me/role");

        var role = tenant.Roles.FirstOrDefault(r => r.Slug == effectiveRoleSlug);
        if (role is null) return At(null, "me/role");

        // الـ onboarding مَطلوب لَو دَور لَه حُقول مَطلوبَة لَم تُملَأ بَعد.
        var roleValues = user.RoleAttributesJson.TryGetValue(role.Slug, out var rv)
            ? rv : new Dictionary<string, string>();
        var needsOnboarding = role.Fields
            .Where(f => f.IsRequired)
            .Any(f => !roleValues.ContainsKey(f.Code) || string.IsNullOrEmpty(roleValues[f.Code]));

        // عِندَ asRole نَبني URL مَفروع تَحت /r/{role}/ — يَضمَن أَنَّ
        // المُتَصَفِّح في هذا التَّبويب يَستَخدِم الـ cookie role-scoped.
        if (!string.IsNullOrEmpty(asRole))
        {
            if (needsOnboarding) return At(asRole, "me/role/onboarding");
            return string.IsNullOrEmpty(role.HomeRoute)
                ? At(asRole)
                : At(asRole, role.HomeRoute);
        }

        if (needsOnboarding) return At(null, "me/role/onboarding");
        return string.IsNullOrEmpty(role.HomeRoute)
            ? At(null) : At(null, role.HomeRoute);
    }

    // قِراءَة قِيمَة Guid مِن Dictionary مَع التَّعامُل مَع JsonElement
    // (Marten يَفُكّ التَسلسُل إلى JsonElement لِلقِيَم العامَّة).
    private static Guid GuidFromData(ImportedRecord r, string key)
    {
        if (!r.Data.TryGetValue(key, out var v) || v is null) return Guid.Empty;
        string? str = v is System.Text.Json.JsonElement el
            ? (el.ValueKind == System.Text.Json.JsonValueKind.String ? el.GetString() : el.ToString())
            : v.ToString();
        return Guid.TryParse(str, out var g) ? g : Guid.Empty;
    }
}
