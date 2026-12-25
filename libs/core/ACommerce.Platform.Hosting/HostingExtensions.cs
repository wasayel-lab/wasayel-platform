using System.Reflection;
using ACommerce.Platform.MultiTenancy;
using JasperFx.Events.Projections;
using Marten;
using Marten.Events.Projections;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Serilog;
using Wolverine;
using Wolverine.Http;
using Wolverine.Marten;

namespace ACommerce.Platform.Hosting;

/// <summary>
/// نُقطَة دُخول واحِدَة لِكُلّ تَطبيقات المنصّة. تَجمَع
/// Marten + Wolverine + Serilog + MultiTenancy + Wolverine.Http
/// في extension واحِد. التَطبيق يَستَدعيها مَرَّة في Program.cs
/// ثُمّ يُضيف ApplicationParts/Assemblies الكيتات الخاصّة به فقط.
/// </summary>
public sealed class PlatformHostBuilder
{
    private readonly WebApplicationBuilder _builder;
    private readonly List<Assembly> _kitAssemblies = new();

    public PlatformHostBuilder(WebApplicationBuilder builder) => _builder = builder;

    public PlatformHostBuilder AddKitAssembly(Assembly assembly)
    {
        if (!_kitAssemblies.Contains(assembly)) _kitAssemblies.Add(assembly);
        return this;
    }

    public PlatformHostBuilder AddKitAssemblyOf<T>()
        => AddKitAssembly(typeof(T).Assembly);

    internal IReadOnlyList<Assembly> KitAssemblies => _kitAssemblies;
    internal WebApplicationBuilder Builder => _builder;
}

public static class HostingExtensions
{
    /// <summary>
    /// <para><b>مُستَوَياتُ السِجِلّ</b> — <c>Information</c> كَما كانَ، و<b><c>Microsoft.AspNetCore.Hosting</c> عِندَ <c>Warning</c></b>
    /// (‏2026-10-24، تَدقيقُ الإطلاق lens-security-4، حاجِبَة). كانَ السِجِلُّ يَكتُبُ لِكُلِّ طَلَبٍ سَطرَيِ الإطارِ
    /// <c>Request starting HTTP/1.1 POST …?{الاستِعلام}</c> و<c>Request finished …</c> بِسِلسِلَةِ الاستِعلامِ كامِلَة — فَوَقَعَ فيه رَمزُ
    /// الجَلسَةِ مِن <c>/realtime?token=</c> (رَمزٌ لِثَلاثينَ يَوماً بِلا إبطال، د28)، وتَقَعُ فيه أَرقامُ الجَوّالِ والهُوِيَّةِ مِن تَحويلاتِ الدُخول.
    /// وسَطرُ <c>UseSerilogRequestLogging</c> (‏<c>HTTP {Method} {Path} responded {Status}</c>) يَبقى عِندَ <c>Information</c> بِالمَسارِ وَحدَه —
    /// فَلا يَضيعُ أَثَرُ طَلَب، وتَسقُطُ سِلسِلَتُه.</para>
    ///
    /// <para><b>يُنقَض</b> بِحَذفِ سَطرِ <c>Override</c>. مَحروسٌ في <c>RealtimeSessionTokenTests</c> بِسِجِلٍّ مَبنِيٍّ مِن هذِه الدالَّةِ نَفسِها.</para>
    /// </summary>
    public static LoggerConfiguration PlatformLogLevels(LoggerConfiguration lc) => lc
        .MinimumLevel.Information()
        .MinimumLevel.Override("Microsoft.AspNetCore.Hosting", Serilog.Events.LogEventLevel.Warning);

    /// <summary>
    /// يُهَيِّئ التَطبيق بـ Marten + Wolverine + Serilog + MultiTenancy.
    /// </summary>
    public static PlatformHostBuilder AddPlatformHost(
        this WebApplicationBuilder builder,
        Action<PlatformHostBuilder>? configure = null)
    {
        var pb = new PlatformHostBuilder(builder);
        configure?.Invoke(pb);

        // Serilog إلى console
        builder.Host.UseSerilog((ctx, lc) => PlatformLogLevels(lc)
            .WriteTo.Console());

        var connStr = builder.Configuration.GetConnectionString("Postgres")
            ?? throw new InvalidOperationException("Postgres connection string missing");

        // Marten: events + documents بـ conjoined tenancy
        builder.Services.AddMarten(opts =>
            {
                opts.Connection(connStr);
                opts.DatabaseSchemaName = "platform";

                // كلّ events + documents مَحصورَة بـ tenant_id إلّا
                // ما نُسَجِّله صراحَة كَ global.
                opts.Policies.AllDocumentsAreMultiTenanted();
                opts.Events.TenancyStyle = global::JasperFx.MultiTenancy.TenancyStyle.Conjoined;

                // Tenant document = global (سِجِلّ المُستَأجِرين أَنفُسهم)
                opts.Schema.For<ACommerce.Kit.Tenants.Tenant>()
                    .SingleTenanted()
                    .Identity(x => x.Id);
                opts.Schema.For<ACommerce.Kit.Tenants.CustomDomainBinding>()
                    .SingleTenanted()
                    .Identity(x => x.Id);

                // Snapshot لِـ Listing aggregate (inline = نَفس الـ tx)
                opts.Projections.Snapshot<ACommerce.Kit.Listings.Listing>(SnapshotLifecycle.Inline);

                // Documents الإضافيّة — Marten يَكتَشِفها لكنّ ذِكرها صَريحاً
                // يَجعَل الـ schema gen أَوضَح ويَتَأكَّد من الـ identity.
                // ‏(‏2026-10-29، تَدقيقُ الموجَة ١١ G-1؛ تَوصيفُه `9f887fa`) **وَثيقَةُ الحِسابِ بِتَزامُنٍ تَفاؤُلِيّ** — كانَ الأَخيرُ يَربَح: حِفظٌ
                // قَرَأَ قَبلَ «اخرج من كل الأجهزة» يُعيدُ الإصدارَ القَديم، ونُسخَةٌ قُرِئَت قَبلَ الحَذفِ تُعيدُ الحِسابَ المَمحُوّ. والآن يَرمي
                // `ConcurrencyException`، وكُتّابُه يُعيدونَ تَغييرَهم مَرَّةً مِن قِراءَةٍ جَديدَة (`AccountWrites.UpdateAsync`). ونَظيرُه
                // `StudioUser` في `ConfigureMarten` القالِب (الاعتِمادُ مِن القالِبِ إلى النَواةِ لا العَكس).
                opts.Schema.For<ACommerce.Kit.Auth.User>().Identity(x => x.Id).UseOptimisticConcurrency(true);
                opts.Schema.For<ACommerce.Kit.Notifications.Notification>().Identity(x => x.Id);
                opts.Schema.For<ACommerce.Kit.Chat.Conversation>().Identity(x => x.Id);
                opts.Schema.For<ACommerce.Kit.Chat.Message>().Identity(x => x.Id);
                opts.Schema.For<ACommerce.Kit.Favorites.Favorite>().Identity(x => x.Id);
                opts.Schema.For<ACommerce.Kit.Subscriptions.Plan>().Identity(x => x.Id);
                opts.Projections.Snapshot<ACommerce.Kit.Subscriptions.Subscription>(SnapshotLifecycle.Inline);

                // ‏(‏رُفِعَ مِن هُنا يَومَ ‏2026-08-23 تَسجيلُ
                //   `SubscriptionRequest` — طَلَبُ اشتِراكِ **مُستَخدِمٍ في
                //   مَتجَر** بِحَوالَةٍ إلى حِساب التاجِر. حُذِفَت الوَثيقَةُ
                //   والدَورَةُ كامِلَةً: التاجِرُ لا يَستَلِم حَوالات.
                //   راجِع `docs/ADR-003`.)
                //
                // وحَلَّ مَحَلَّها **مُستَوىً أَعلى**: باقَةُ المُستَأجِر
                // نَفسِه في وَسايِل، وإعداداتُ المَنَصَّة. وكِلتاهُما
                // <b>غَيرُ مَحصورَةٍ بِإيجار</b> كَوَثيقَة `Tenant`
                // ولِنَفس السَبَب: تُقرَآنِ **قَبلَ** أَن يُعرَف
                // مُستَأجِرُ الطَلَب، ومُعَرِّفُ الأولى سلاجُه.
                opts.Schema.For<ACommerce.Kit.Subscriptions.TenantPlan>()
                    .SingleTenanted()
                    .Identity(x => x.Id);
                opts.Schema.For<ACommerce.Kit.Subscriptions.PlatformSettings>()
                    .SingleTenanted()
                    .Identity(x => x.Id)
                    .UseOptimisticConcurrency(true);

                // رِباطُ باقَةِ المَنَصَّةِ بِخُطَّةِ PayPal — مُعَرِّفُه
                // **سلاجُ الباقَة** لا سلاجُ مَتجَر: الخُطَّةُ خَصيصَةُ
                // الباقَةِ لا خَصيصَةُ مُستَأجِر (‏ADR-004 §٣-ج).
                // و`SingleTenanted` كَجارَتَيه ولِنَفس السَبَب: تُقرَأ
                // في `/admin` قَبلَ أَن يُعرَفَ مُستَأجِرُ الطَلَب.
                opts.Schema.For<ACommerce.Kit.Subscriptions.PlatformPlanPayPal>()
                    .SingleTenanted()
                    .Identity(x => x.Id);

                // سِجِلُّ رِسائِل PayPal المُطَبَّقَة — مُعَرِّفُه
                // `event_id`، والتَفَرُّدُ مِن مِفتاحِ الوَثيقَةِ نَفسِه
                // فَإدراجٌ ثانٍ يَرتَدُّ مِن Postgres. و`SingleTenanted`
                // كَجارَتَيه أَعلاه ولِنَفس السَبَب حَرفاً: يُكتَب في
                // نُقطَةٍ **بِلا مُستَأجِرٍ مَحلول** (‏`api` مَحجوزَةٌ في
                // وَسيطِ المُستَأجِر)، وجَلسَةٌ بِسلاجٍ عَلَيه تَكتُب في
                // إيجارٍ لا يُقرَأُ مِنه أَبَداً — فَيَنجَح مَنعُ
                // التَكرارِ مَرَّةً ويَفشَل بَعدَها بِصَمت.
                opts.Schema.For<ACommerce.Kit.Subscriptions.PayPalWebhookRecord>()
                    .SingleTenanted()
                    .Identity(x => x.Id);

                // وَثيقَةُ الدَفعِ المُعَلَّق — مُعَرِّفُها **مَرجِعُنا**
                // (‏`custom_id`) لا مُعَرِّفُ الطَلَبِ عِندَ PayPal:
                // الأَخيرُ لا يُعرَف إلّا بَعدَ النِداء، والمَرجِعُ
                // يُرسَل فيه. و`SingleTenanted` كَجاراتِه ولِنَفسِ
                // السَبَبِ حَرفاً: تُقرَأ وتُكتَب في نُقطَةٍ بِلا
                // مُستَأجِرٍ مَحلول (‏ADR-006).
                opts.Schema.For<ACommerce.Kit.Subscriptions.PayPalOrderRecord>()
                    .SingleTenanted()
                    .Identity(x => x.Id);

                opts.Schema.For<ACommerce.Kit.Subscriptions.RuntimeWallet>()
                    .SingleTenanted()
                    .Identity(x => x.Id);
                opts.Schema.For<ACommerce.Kit.Subscriptions.RuntimeLedgerEntry>()
                    .SingleTenanted()
                    .Identity(x => x.Id);

                // وَثيقَةُ مُعامَلَةِ Paddle المُعَلَّقَة — نَفسُ العِلَّةِ
                // ونَفسُ الشَكل: المُدَّةُ قَرارُ مُشرِفٍ لا تَقولُه
                // رِسالَةُ المُزَوِّد، ومُعَرِّفُها **مَرجِعُنا**.
                // و`SingleTenanted` كَجاراتِها حَرفاً: تُقرَأُ وتُكتَبُ
                // في نُقطَةٍ بِلا مُستَأجِرٍ مَحلول.
                //
                // **ووَثيقَةٌ ثانِيَةٌ لا حَقلُ «مُزَوِّد» على الأولى**:
                // مِفتاحُ Marten اسمُ الصِنف، فَالضَمُّ إعادَةُ تَسمِيَةِ
                // صِنفٍ حَيٍّ في الإنتاج — جَدوَلٌ جَديدٌ وصُفوفٌ
                // يَتيمَة. والتَعليلُ كامِلاً في رَأسِ
                // `PaddleTransactionRecord.cs`.
                opts.Schema.For<ACommerce.Kit.Subscriptions.PaddleTransactionRecord>()
                    .SingleTenanted()
                    .Identity(x => x.Id);
                opts.Projections.Snapshot<ACommerce.Kit.Support.Ticket>(SnapshotLifecycle.Inline);
                opts.Projections.Snapshot<ACommerce.Kit.Offers.Offer>(SnapshotLifecycle.Inline);
                opts.Schema.For<ACommerce.Kit.Offers.ListingMatch>().Identity(x => x.Id);
                opts.Schema.For<ACommerce.Kit.SavedSearches.SavedSearch>().Identity(x => x.Id);

                // تَعريفات أَدوار المُستَأجِر — مُتَعَدِّدَة الإيجار
                // بِالسِياسَة العامَّة أَعلاه (conjoined)، وهذا شَرط لا
                // تَحسين: تَعريف دَور مَتجَر لا يُقرَأ مِن سِياق مَتجَر
                // آخَر، والعَزل يَقَع في <c>tenant_id</c> لا في شَرط
                // مَكتوب بِاليَد. الـ Id سلاج الدَور، فَنَفس السلاج في
                // مَتجَرَين وَثيقَتان مُستَقِلَّتان.
                opts.Schema.For<ACommerce.Kit.Roles.TenantRoleDefinition>()
                    .Identity(x => x.Id);

                // ثيم المُستَأجِر — نَفس العَقد حَرفاً: مُتَعَدِّد الإيجار
                // بِالسِياسَة العامَّة (conjoined)، والـ Id سلاج الثيم.
                // والعَزل هُنا أَشَدّ إلزاماً: تَسَرُّب تَعريف دَور يُظهِر
                // خِياراً لا يَملِكُه مَتجَر؛ وتَسَرُّب ثيم يَصبُغ صَفحَة
                // مَتجَر بِلَون مَتجَر آخَر — خَطَأً يَراه كُلّ زائِر.
                opts.Schema.For<ACommerce.Kit.Theme.TenantThemeDefinition>()
                    .Identity(x => x.Id);

                // ImportedRecord: مُستَنَد عامّ يَكتُبه الـ Importer لِكُلّ
                // صَفّ مِن جَدول مَصدَر لا يَملِك typed map. الـ Id سَلسَلَة
                // "{Table}/{SourceId}" — Marten يَحتاج Identity صَريحَة.
                opts.Schema.For<ACommerce.Platform.Shared.ImportedRecord>()
                    .Identity(x => x.Id);

                // Auto-create schema في dev
                if (builder.Environment.IsDevelopment())
                {
                    opts.AutoCreateSchemaObjects = JasperFx.AutoCreate.All;
                }
            })
            .UseLightweightSessions()
            .IntegrateWithWolverine();

        // SignalR للبَثّ الفَوريّ
        builder.Services.AddSignalR();

        // Wolverine: يَكتَشِف handlers + يُولِّد HTTP endpoints
        builder.Host.UseWolverine(opts =>
        {
            // Wolverine 6 نَزَع مُصَرِّف Roslyn مِن الـ core، فَـ TypeLoadMode
            // الافتِراضيّ (Dynamic) يَرمي عِند StartAsync بِلا IAssemblyGenerator.
            // حُزمَة WolverineFx.RuntimeCompilation تُسَجِّله تِلقائيّاً، والنِداء
            // الصَريح هُنا idempotent ويَجعَل الاعتِماد ظاهِراً في الكود لا مُضمَراً.
            opts.UseRuntimeCompilation();

            foreach (var asm in pb.KitAssemblies)
                opts.Discovery.IncludeAssembly(asm);
            opts.Policies.AutoApplyTransactions();
        });

        builder.Services.AddPlatformMultiTenancy();
        builder.Services.AddWolverineHttp();

        // Razor + Blazor Server
        builder.Services.AddRazorComponents()
            .AddInteractiveServerComponents();

        return pb;
    }

    /// <summary>
    /// تَمرير الـ pipeline + خَريطَة Wolverine.Http endpoints + middleware
    /// تَعَدُّد المُستَأجِرين قَبل تَوجيه الصَفحات.
    /// </summary>
    public static WebApplication UsePlatformHost(this WebApplication app)
    {
        app.UseSerilogRequestLogging();

        // ═══ النِطاقُ الفَرعِيُّ يَصيرُ مَقطَعَ مَسارٍ — هُنا وَحدَه ═══
        //
        // **قَبلَ `UseStaticFiles` و`UseRouting` عَمداً**: الحَقنُ
        // بَعدَ التَوجيهِ يَصِلُ مُتَأَخِّراً بِنُقطَةٍ واحِدَةٍ
        // فَيُصَيِّرُ ‏404، وبَعدَ المَلَفّاتِ الساكِنَةِ يَقرَأُ
        // مَسارَ الأُصولِ مُحَوَّلاً. وبِلا نِطاقٍ أَساسٍ مُهَيَّأٍ
        // — وهُوَ الافتِراضيُّ اليَوم — **هذا السَطرُ عَبورٌ خالِص**.
        // التَفصيلُ في ADR-022.
        // ‏(‏2026-11-07، ADR-050 §٦ · W13-4·C2c·1 — يُلحَقُ ولا يُعادُ حَرفٌ فَوقَه) صارَ سَطراً واحِداً بِاسمٍ (`UsePlatformRequestFront`) يَسأَلُه
        // المُضيفُ المُصَغَّرُ في الاختِبارِ كَما يَسأَلُه هذا المُضيف — فَما يُرَكَّبُ في أَوَّلِ الأُنبوبِ يُقاسُ بِتَركيبِه لا بِنُسخَةٍ مِنه.
        app.UsePlatformRequestFront();

        // UseStaticFiles بدلاً من MapStaticAssets لأنّ الأَخير يُعلِن
        // Content-Encoding: gzip ثُمّ يُرسِل صِفر بايتات حينَ لا يَكون
        // هُناك نُسخَة gzipped مُسبَقَة، ما يَكسِر تَحميل CSS في المُتَصَفِّح.
        app.UseStaticFiles();

        app.UseRouting();
        app.UseAntiforgery();
        app.UsePlatformMultiTenancy();

        // Wolverine.Http يُسَجِّل كلّ [WolverinePost]/[WolverineGet]/etc.
        app.MapWolverineEndpoints(opts =>
        {
            // ═══ حَصر المُستَأجِر خاصِّيَّةً بِنيَوِيَّة ═══════════════
            //
            // مَساراتُنا كُلُّها بِشَكل `/{slug}/…`، والحُزمَة تَشحَن
            // كَشف المُستَأجِر مِن وَسيط المَسار. فَالسَطر التالي
            // يَنقُل العَزل مِن **اتِّفاق مَكتوب بِاليَد في كُلّ جِسم**
            // إلى **خاصِّيَّة يُوَلِّدُها التَركيب**.
            //
            // <b>والرَبط مَقيس لا مَظنون</b>: وَثيقَة القَرار وَسَمَته
            // «[غَير مُثبَت]»، وأَثبَتَه `LiveOutboxTenantProofTests`
            // بِمُضيفٍ حَيّ وطَرَفَين:
            //     detect=on  → session.TenantId = وَسيط المَسار
            //     detect=off → session.TenantId = *DEFAULT*
            // والجَلسَة في الحالَتَين تَحمِل
            // `Wolverine.Marten.FlushOutgoingMessagesOnCommit` — أَي
            // أَنَّها مُنخَرِطَة في الصُندوق الصادِر.
            opts.TenantId.IsRouteArgumentNamed("slug");

            // ═══ والفَرض، لا الكَشف وَحدَه ═══════════════════════════
            //
            // الكَشف بِلا فَرض يُصلِح الحاضِر ولا يَمنَع الغَد: نُقطَة
            // جَديدَة تُكتَب بِلا `slug` تَمُرّ صامِتَةً فَتَكتُب في
            // `*DEFAULT*` — وهو بِعَينِه العَطَب الَّذي قاسَته وَثيقَة
            // القَرار في سِتّ مُعالِجات. ومَع `AssertExists()` تَرتَدّ
            // بِـ400 (‏`ProblemDetails`) بَدَل أَن تَكتُب في اللامَكان.
            //
            // <b>والاستِثناء مُعلَن ومَقيس لا صامِت</b>: نُقطَتا الزَحف
            // عَلى الجَذر (‏`/robots.txt`, `/sitemap.xml`) لا تَحمِلانِ
            // `slug` بِطَبيعَتِهِما، فَتَحمِلانِ `[NotTenanted]`
            // صَراحَةً — و`WolverineTenancyContractTests` يُثَبِّتُهُما
            // بِاسمِهِما ويَحمَرّ عَلى ثالِثَةٍ تُضاف بِلا قَرار.
            //
            // ولا يَمَسّ هذا مَسارات Minimal API ولا صَفَحات Blazor:
            // `WolverineHttpOptions` تَحكُم سَلاسِل Wolverine وَحدَها —
            // وهذا **مَقيس** بِتَوصيف ‏27 مَساراً قَبل/بَعد
            // (‏`scripts/characterize-routes.sh`)، لا مُستَنتَجاً.
            opts.TenantId.AssertExists();
        });

        return app;
    }

    /// <summary>
    /// <para><b>أَوَّلُ الأُنبوبِ بَعدَ سِجِلِّ الطَلَب — ما يَقرَأُ رَأسَ الطَلَبِ وَحدَه ولا حالَةً مَخزونَة</b> (القاعِدَة ٧): الحاقِنُ
    /// (<c>UseSubdomainTenantPath</c>، ‏ADR-022 و‏ADR-050). <b>قَبلَ <c>UseStaticFiles</c> و<c>UseRouting</c></b> كَما يُرَكِّبُه
    /// <see cref="UsePlatformHost"/>.</para>
    /// <para><b>ولِماذا دالَّةٌ بِاسمِها</b> (‏2026-11-07، ADR-050 §٦ · W13-4·C2c·1): فَحصُ <c>Origin</c> لِطَلَباتِ الكِتابَةِ يُرَكَّبُ هُنا
    /// بِجِوارِ الحاقِن، وتَوصيفُه يَقيسُ الأُنبوبَ بِهذا الاسمِ عَلى مُضيفٍ مُصَغَّرٍ حَيٍّ — فَيَبقى مِلَفُّ التَوصيفِ بِبَصمَتِه قَبلَ الفَحصِ
    /// وبَعدَه، ولا يُقاسُ تَركيبٌ مَنسوخٌ يَنجَرِفُ عَن هذا.</para>
    /// </summary>
    public static IApplicationBuilder UsePlatformRequestFront(this IApplicationBuilder app)
    {
        // ‏(‏2026-11-11، مُراجَعَةُ إغلاقِ W13-4 · SEC-C2b-R3-3 — يُلحَقُ ولا يُعادُ حَرفٌ فَوقَه) رَأسُ `Host` لا يُقرَأُ ← 400 قَبلَ الحاقِنِ الَّذي يَقرَؤُه أَوَّلاً
        // (كانَ 500 — `HostHeaderGuard`).
        app.UseHostHeaderGuard();
        app.UseSubdomainTenantPath();
        // ‏(‏2026-11-07، ADR-050 §٦ · W13-4·C2c·1 — يُلحَقُ ولا يُعادُ حَرفٌ فَوقَه) طَلَبُ الكِتابَةِ مِن أَصلٍ آخَرَ يُرَدُّ 403 — بَعدَ الحاقِنِ فَيَرى
        // المَسارَ بِشَكلِ القالِبِ عَلى كُلِّ مُضيف (نِقاطُ المُزَوِّدينَ تُستَثنى بِه). التَعليلُ في `CrossOriginWriteGate`.
        app.UseCrossOriginWriteGate();
        return app;
    }
}
