using ACommerce.Kit.Auth;
using ACommerce.Kit.Auth.Providers.Brevo;
using ACommerce.Kit.Auth.Providers.MockEmail;
using ACommerce.Kit.Auth.Providers.MockNafath;
using ACommerce.Kit.Auth.Providers.MockSms;
using ACommerce.Kit.Auth.Providers.Nafath;
using ACommerce.Kit.Auth.Providers.Smtp;
using ACommerce.Kit.Auth.Providers.Twilio;
using ACommerce.Kit.Auth.Server;
using ACommerce.Kit.Culture;
using ACommerce.Kit.Delivery;
using ACommerce.Kit.Domains.Cloudflare;
using ACommerce.Kit.Files;
using ACommerce.Kit.Files.Providers.S3;
using ACommerce.Kit.Payments;
using ACommerce.Kit.Payments.Providers.Paddle;
using ACommerce.Kit.Payments.Providers.PayPal;
using ACommerce.Kit.Realtime.Server;
using ACommerce.Kit.Versions;
using ACommerce.Platform.Hosting;
using ACommerce.Templates.Customer.Marketplace;
using ACommerce.Templates.Customer.Marketplace.Services;
using ACommerce.Templates.Customer.Marketplace.Services.Mobile;
using ACommerce.Templates.Customer.Marketplace.Components;
using ACommerce.V1.App.Seed;
using System.Reflection;

// ═══ لَحظَةُ الإقلاعِ تُلتَقَطُ هُنا، لا عِندَ تَسجيلِ النُقطَة ═══════
// ‏`MapBuildIdentity` يُنادى قَبلَ `app.Run()` — أَي **بَعدَ** كُتلَةِ
// البَذرِ الَّتي تَفتَحُ جَلسَةَ Marten وتُشَغِّلُ أَربَعَ بَذّارات. وعلى
// فَرعِ Neon بارِدٍ يَستَأنِف، الفارِقُ عَشَراتُ الثَواني بِسُهولَة.
// فَتَقييمُ `DateTimeOffset.UtcNow` هُناكَ كانَ سَيُسَمّي «لَحظَةَ
// انتِهاءِ البَذر» إقلاعاً — ومَن يُشَخِّصُ «مُنذُ مَتى تَخدِمُ هذِه
// الحاوِيَة» يَأخُذُ رَقماً يُسقِطُ زَمَنَ الإقلاعِ صامِتاً.
var processStartedAt = DateTimeOffset.UtcNow;

var builder = WebApplication.CreateBuilder(args);

// خَلف proxy (Hugging Face Spaces, Cloudflare, …) نَحتاج قِراءَة
// X-Forwarded-Proto لِيَكشِف Request.IsHttps الصَّحيح — وإلّا AuthSession
// يَحسِب الاتِّصال HTTP فَيَكسِر Secure cookies في الإنتاج.
// **والمُضيف لا يُقرَأ مِن الرَأس إلّا إن سُمِّي** في التَهيئَة
// (‏ForwardedHeaders:AllowedHosts) — وإلّا اختارَ أَيّ زائِرٍ النِطاقَ
// الَّذي تُعلِنُه الصَفحَة عَن نَفسِها. القَرار كُلُّه في
// `ForwardedHeadersPolicy` — لِيُقاس بِاختِبار — والتَعليل في
// `docs/ADR-023-A-FORWARDED-HOST-IS-TRUSTED-ONLY-IF-IT-IS-NAMED.md`.
var forwardedHeaders = ForwardedHeadersPolicy.FromConfiguration(builder.Configuration);
builder.Services.Configure<Microsoft.AspNetCore.Builder.ForwardedHeadersOptions>(
    forwardedHeaders.ApplyTo);

builder.AddPlatformHost(host => host
    .AddKitAssembly(typeof(ACommerce.Kit.Tenants.Server.TenantHandlers).Assembly)
    .AddKitAssembly(typeof(ACommerce.Kit.Listings.Server.ListingHandlers).Assembly)
    .AddKitAssembly(typeof(AuthHandlers).Assembly)
    .AddKitAssembly(typeof(ACommerce.Kit.Notifications.Server.NotificationHandlers).Assembly)
    .AddKitAssembly(typeof(ACommerce.Kit.Chat.Server.ChatHandlers).Assembly)
    .AddKitAssembly(typeof(ACommerce.Kit.Favorites.Server.FavoriteHandlers).Assembly)
    .AddKitAssembly(typeof(ACommerce.Kit.Subscriptions.Server.SubscriptionHandlers).Assembly)
    .AddKitAssembly(typeof(ACommerce.Kit.Support.Server.TicketHandlers).Assembly)
    .AddKitAssembly(typeof(ACommerce.Kit.Profiles.Server.ProfileHandlers).Assembly)
    .AddKitAssembly(typeof(ACommerce.Kit.Cart.Server.CartHandlers).Assembly)
    .AddKitAssembly(typeof(ACommerce.Kit.Reports.Server.ReportHandlers).Assembly)
    .AddKitAssembly(typeof(RealtimeBroadcastHandler).Assembly));

// نَمَط ثَقافيّ + بَوّابَة إصدار (W3 — kits ناقِصَة مَنقولَة بِنَمَط v1).
builder.Services.AddCultureContext();
builder.Services.AddVersionGate(opts =>
{
    opts.MinimumSupported = "1.0.0";
    opts.LatestSuggested = "1.0.0";
});

// ─── قَنَواتُ الدُخول — بِالتَهيئَة، وفَشَلٌ مُغلَقٌ في الإنتاج ────────
// كانَ المُحاكيان (‏SMS ونَفاذ) يُسَجَّلان **بِلا شَرطِ بيئَة**، فَرَمزُ
// الدُخول في الإنتاج ثابِتٌ `123456` لِأَيّ رَقم، ومُحاكي نَفاذ يُوافِق
// تِلقائِيّاً عَلى أَيّ هُوِيَّة. القَرارُ الآنَ دالَّةٌ مَقيسَةٌ بِجَدوَل
// (‏`AuthChannelSelection.Decide`)، والسُطورُ أَدناه أَثَرُها لا مَنطِقُها.
// والغِيابُ خارِجَ التَطوير = لا قَناة = رَفضُ طَلَبِ الرَمز بِرِسالَةٍ
// مِن القامُوس. أَسماءُ المُتَغَيِّرات في `docs/DEPLOY.md` § قَنَواتُ الدُخول.
var isDev = builder.Environment.IsDevelopment();

switch (AuthChannelSelection.Decide(AuthChannelKind.Sms,
            builder.Configuration[AuthChannelSelection.SmsProviderKey], isDev))
{
    case AuthChannelProvider.Twilio:
        builder.Services.AddTwilioSmsChannel(opts =>
            builder.Configuration.GetSection("Auth:Twilio").Bind(opts));
        break;
    case AuthChannelProvider.Mock:
        builder.Services.AddMockSmsChannel();
        break;
}

switch (AuthChannelSelection.Decide(AuthChannelKind.Nafath,
            builder.Configuration[AuthChannelSelection.NafathProviderKey], isDev))
{
    case AuthChannelProvider.Nafath:
        builder.Services.AddNafathChannel(opts =>
            builder.Configuration.GetSection("Auth:Nafath").Bind(opts));
        break;
    case AuthChannelProvider.Mock:
        builder.Services.AddMockNafathChannel(opts =>
        { opts.DisplayCode = "00"; opts.AutoApproveSeconds = 5; });
        break;
}

// قَناة البَريد — نَفسُ مِفتاح `Auth:Email:Provider` القائِم مُنذُ مَوجَةِ
// البَريد، صارَ يَمُرّ بِالجَدوَل نَفسِه. كُلّ الإعدادات مِن التَهيئَة،
// لا سِرَّ في الكود.
//
// **ونَقلان لا مُزَوِّدان**: ‏`smtp` يَعمَل مَع أَيّ SMTP قِياسيّ (‏Azure
// Communication Services، ‏SES، ‏Google Workspace)، و`brevo` يُرسِل عَبر
// HTTPS على المَنفَذ ‏443. والفَرقُ مَقيسٌ لا نَظَريّ: الـSpace يَحجُب
// مَنافِذَ SMTP الصادِرَة، فَقَناةُ SMTP مَضبوطَةً ضَبطاً صَحيحاً **لا
// تُرسِل** — ‏`docs/DEPLOY.md` §٢·ب.
switch (AuthChannelSelection.Decide(AuthChannelKind.Email,
            builder.Configuration[AuthChannelSelection.EmailProviderKey], isDev))
{
    case AuthChannelProvider.Smtp:
        builder.Services.AddSmtpEmailChannel(opts =>
            builder.Configuration.GetSection("Auth:Email").Bind(opts));
        break;
    case AuthChannelProvider.Brevo:
        builder.Services.AddBrevoEmailChannel(opts =>
            builder.Configuration.GetSection("Auth:Email").Bind(opts));
        break;
    case AuthChannelProvider.Mock:
        builder.Services.AddMockEmailChannel();
        break;
}

// ─── مُحاكي الخَرائِطِ — حُذِفَ (‏2026-10-29، قَرارُ المالِك د35) ─────────────
// كانَ هُنا `AddMockMaps()` آخِرَ سَطرِ تَسجيلٍ عارٍ لِمُحاكٍ: لا يَحقِنُ `IMapsProvider`
// مِلَفُّ `.cs` ولا `.razor` واحِد، ومُستَهلِكُه الوَحيدُ (مُحاكي التَوصيل) حُذِفَ في
// `ec807a6`. فَحُذِفَ السَطرُ والمُحاكي والواجِهَةُ وتَعريفُه في الكاتالوج (القاعِدَة ١،
// ‏ADR-018)، ويُبنى مِن جَديدٍ يَومَ تُطلَبُ ميزَةٌ تَحتاجُه (خَريطَةُ عُنوانِ التَسليمِ مَثَلاً).
// وبَقِيَ `Location` في عُدَّةِ الخَرائِطِ لِأَنّ عُدَّةَ التَوصيلِ تَقرَؤُه. ‏`docs/PROVIDER-STUB-DEBT.md` §٣.

// ─── الشَحن — عَميلُ OTO في مَوضِعِ المُحاكي (‏ADR-033 الخُطوَة 3) ──────────
// كانَ هُنا `AddMockDelivery()` سَطراً عارِياً بِصِفرِ مُستَهلِك، ومُحاكيه يَعرِضُ
// هاتِفَ مَندوبٍ عَشوائِيّاً — «رَقمُ إنسانٍ قَد يَرِنّ». حُذِفَ في كوميتِ أَوَّلِ
// مُستَهلِكٍ كَما شَرَطَ `PROVIDER-STUB-DEBT.md`، وحَلَّ مَحَلَّه عَميلٌ واحِدٌ بِلا
// واجِهَة. **ولا يُنادى OTO** إلّا بِـ`Shipping__Oto__Environment=staging` ورَمزِ
// تَحديثِ بائِع؛ وقيمَةُ بيئَةٍ خارِجَ المَعجَمِ تُفشِلُ الإقلاعَ هُنا كَما تُفشِلُه
// عِندَ Paddle. والمُتَغَيِّرانِ وعُنوانُ الوارِدِ وما يَقَعُ بِغِيابِهِما في `docs/DEPLOY.md` §٢·ط
// (‏2026-10-12؛ `OtoDeployDocTests` يَحمَرُّ إن افتَرَقَت الوَثيقَةُ عَن الكود).
builder.Services.AddOtoShipping(builder.Configuration);

// ─── مُزَوِّدُ الدَفع — بِالبيئَة، وفَشَلٌ مُغلَقٌ في الإنتاج ─────────
// كانَ `AddMockPayments()` سَطراً عارِياً هُنا، والمُحاكي يَقول «نَجَحَ
// الدَفع» لِكُلّ نِداء — فَكانَت `‏/studio/billing/select` تَقرَأُ
// نَجاحاً وتَكتُب `Tier = "scale"` بِلا قَبض. القَرارُ الآنَ دالَّةٌ
// نَقِيَّةٌ (`PaymentProviderSelection.Decide`)، وهذا السَطرُ أَثَرُها
// لا مَنطِقُها — نَفسُ ما فُعِلَ بِقَنَواتِ الدُخولِ أَعلاه.
//
// **ووَضعُ التَجرِبَةِ يُضافُ فَوقَ هذا لا حَولَه** (‏ADR-025): قيمَةٌ
// مَكتوبَةٌ صَراحَةً (`Payments__Provider=simulation`) تَختارُ مُزَوِّداً
// **يُعلِنُ أَنَّه تَجرِبَة** — والغِيابُ لا يُنتِجُها أَبَداً، وحارِسٌ
// مَعكوسٌ أَسفَلَ المِلَفِّ يَرمي لَو وَقَعَت بِلا كِتابَة.
builder.Services.AddPaymentProvider(
    isDev, builder.Configuration[PaymentProviderSelection.ProviderKey]);

// ‏PayPal — **تَدَفُّقٌ آخَر لا بَديلٌ عَمّا فَوقَه**: هذا لِاشتِراكِ
// المُستَأجِرِ في وَسايِل (‏ADR-004)، وذاكَ لِعَرَبونِ الصَفقاتِ داخِلَ
// مَتجَر. ولِذلك لا يُسَجَّل عَلى `IPaymentProvider`.
//
// والتَسجيلُ **مَشروطٌ بِالتَهيئَة** كَقَنَواتِ الدُخول: بِلا
// `Payments__PayPal__ClientId/ClientSecret/Environment` لا يُسَجَّل
// مُزَوِّد، ويَقول `PayPalGateway.IsConfigured` «لا» — فَتُخفي
// الشاشاتُ بِطاقَتَه وتَرُدُّ النُقطَةُ رَفضاً صَريحاً. **فَشَلٌ
// مُغلَق، لا زِرٌّ يَقول «قَريباً»**.
builder.Services.AddPayPalSubscriptions(builder.Configuration);

// ‏Paddle — **مُزَوِّدٌ ثانٍ بِجِوارِ PayPal لا بَدَلاً مِنه**، ولِنَفسِ
// التَدَفُّقِ بِعَينِه (رائِدُ أَعمالٍ يَدفَع لِوَسايِل ثَمَنَ باقَتِه).
// العِلَّةُ المَقيسَة: ‏PayPal تَطلُب مِن الدافِعِ حِسابَ PayPal ولا
// تَعرِض نَموذَجَ بِطاقَة، وزَبائِنُ المالِكِ يَدفَعونَ بِبِطاقَةٍ بِلا
// مَحفَظَة — وPaddle تاجِرُ تَسجيلٍ تَقبِضُ بِاسمِها.
//
// **والتَسجيلُ مَشروطٌ بِالتَهيئَةِ كَجارِه**: بِلا
// `Payments__Paddle__ApiKey/Environment` لا يُسَجَّل مُزَوِّد، ويَقول
// `PaddleGateway.CanSell` «لا» — فَتُخفي الشاشَةُ بِطاقَتَه وتَرُدُّ
// النُقطَةُ رَفضاً صَريحاً. **وقيمَةُ بيئَةٍ خارِجَ `sandbox|live`
// تُفشِلُ الإقلاعَ هُنا** ولا تُتَجاهَل: خَطَأُ إملاءٍ في مُتَغَيِّرٍ
// يُخفي البِطاقَةَ صامِتاً، فَيَبحَثُ المالِكُ عَن زِرٍّ لا يَظهَر.
builder.Services.AddPaddleBilling(builder.Configuration);
builder.Services.AddCloudflareDomains(builder.Configuration);

// ─── تَخزينُ المِلَفّات — بِالتَهيئَة، وفَشَلٌ مُغلَقٌ في الإنتاج ────
// كانَ `AddLocalFileStorage(…)` سَطراً عارِياً هُنا، يَكتُب في
// `wwwroot/uploads` **داخِلَ الحاوِيَة** — وقُرصُ الـSpace زائِل.
// فَصُوَرُ الإعلاناتِ والصُوَرُ الشَخصِيَّةُ تَذهَب عِندَ أَوَّلِ إعادَةِ
// نَشرٍ **ويَبقى رابِطُها في القاعِدَة**، فَتُرسَم صورَةٌ مَكسورَةٌ لا
// فَراغٌ يُفهَم. القَرارُ الآنَ دالَّةٌ نَقِيَّةٌ
// (`FileStorageSelection.Decide`)، وهذِه السُطورُ أَثَرُها لا مَنطِقُها —
// نَفسُ ما فُعِلَ بِقَنَواتِ الدُخولِ ومُزَوِّدِ الدَفعِ أَعلاه، ولا
// أُنبوبَ رابِع. التَفصيلُ في `docs/ADR-017`.
var s3Files = new S3StorageSettings(
    builder.Configuration[FileStorageSelection.EndpointKey],
    builder.Configuration[FileStorageSelection.BucketKey],
    builder.Configuration[FileStorageSelection.AccessKeyIdKey],
    builder.Configuration[FileStorageSelection.SecretAccessKeyKey],
    builder.Configuration[FileStorageSelection.PublicBaseUrlKey]);

// تَهيئَةٌ ناقِصَةٌ تُفشِل الإقلاعَ **هُنا** ولا تُتَجاهَل: مَن ضَبَطَ
// أَربَعَةً مِن خَمسَةٍ قَصَدَ التَشغيل، وإسقاطُه صامِتاً إلى «لا
// مَخزَن» يُخفي خَطَأَ إملاءٍ خَلفَ سُلوكٍ يَبدو مَقصوداً — نَفسُ ما
// قَرَّرَته `AddPaddleBilling` لِقيمَةِ بيئَةٍ خارِجَ `sandbox|live`.
FileStorageSelection.AssertConfigurationIsCompleteOrAbsent(s3Files);

switch (FileStorageSelection.Decide(isDev, s3Files))
{
    case FileStorageChoice.S3:
        builder.Services.AddS3FileStorage(opts =>
        {
            opts.Endpoint        = s3Files.Endpoint!;
            opts.Bucket          = s3Files.Bucket!;
            opts.AccessKeyId     = s3Files.AccessKeyId!;
            opts.SecretAccessKey = s3Files.SecretAccessKey!;
            opts.PublicBaseUrl   = s3Files.PublicBaseUrl!;
        });
        break;
    case FileStorageChoice.Local:
        builder.Services.AddLocalFileStorage(opts =>
        {
            opts.RootPath = Path.Combine(builder.Environment.WebRootPath ?? "wwwroot", "uploads");
            opts.PublicPathPrefix = "/uploads";
        });
        break;
    default:
        builder.Services.AddUnavailableFileStorage();
        break;
}

// القالَب — يُسَجِّل AuthSession + HttpContextAccessor
builder.Services.AddCustomerMarketplaceTemplate();
builder.Services.AddMobileStudio(builder.Configuration);
builder.Services.AddHostedService<ACommerce.Templates.Customer.Marketplace.Services.PlanNotices.PlanReminderWorker>();
builder.Services.AddHostedService<ACommerce.Templates.Customer.Marketplace.Services.RuntimeBilling.RuntimeBillingWorker>();

// ‏(‏2026-11-13، الموجَة ١٣ W13-6·١٩ — ADR-051 §٢٣؛ التَصميم §8) **لَقطَةُ الحُضورِ اليَومِيَّةُ رِسالَةٌ في مُجَدوِلِ Wolverine المَتين** — المُستَهلِكُ الثاني بَعدَ
// مُهلَةِ الفاتورَة (‏ADR-046): مُعالِجُها يُكتَشَفُ بِنَوعِه وطابورُها بِصُندوقٍ مُستَديم، بِسَطرَي `PresenceSnapshot.Configure` اللَّذَينِ يُناديهِما البُرهانُ الحَيُّ نَفسُهُما.
// هُنا لا في القالِب: التَطبيقُ وَحدَه يُجَدوِلُها (`ApplicationStarted` أَدناه)، وتَركيبُ القالِبِ يَحمِلُ رِسالَةَ المُهلَةِ وَحدَها (`GatewayInvoiceExpiryTests`).
Wolverine.HostBuilderExtensions.ConfigureWolverine(builder.Services,
    ACommerce.Templates.Customer.Marketplace.Services.Metering.PresenceSnapshot.Configure);

// ‏(‏2026-12-24، ADR-052 المَرحَلَة 8) مُسقِطاتُ أَحداثِ النِطاق: مُعالِجٌ واحِدٌ
// يَكتَشِفُه Wolverine بِنَوعِه وَطابورٌ مُستَديمٌ لِرَسائِلِ التَركيبِ الأَربَع.
Wolverine.HostBuilderExtensions.ConfigureWolverine(builder.Services,
    ACommerce.Templates.Customer.Marketplace.Services.Projections.DomainEventProjections.Configure);

var app = builder.Build();

// ─── حارِسُ الإقلاع: لا مُحاكِيَ خارِجَ التَطوير ─────────────────────
// **الحِراسَةُ في التَركيب لا في الجِسم**: القَرارُ أَعلاه لا يُسَجِّل
// مُحاكِياً خارِجَ التَطوير — وهذا يُثبِتُ أَنَّه لَم يَحدُث. سَطرُ
// `AddMockSmsChannel()` مُباشِرٌ يَعود يَوماً سَهواً (وهو ما وَقَعَ فِعلاً)
// فَيَرمي هُنا قَبلَ أَوَّلِ طَلَب، بَدَلَ أَن يَصمُتَ ويَقبَل `123456`.
AuthChannelSelection.AssertNoStubsOutsideDevelopment(
    app.Environment.IsDevelopment(),
    new[]
    {
        Describe(AuthChannelKind.Sms,    app.Services.GetService<IOtpChannel>()),
        Describe(AuthChannelKind.Email,  app.Services.GetService<IEmailOtpChannel>()),
        Describe(AuthChannelKind.Nafath, app.Services.GetService<INafathChannel>())
    }.OfType<RegisteredAuthChannel>());

// ─── وحارِسٌ عَلى سِرِّ تَوقيعِ الجَلسَة: لا حَرفِيَّةَ عَلَنِيَّةً خارِجَ التَطوير ─
// **نَفسُ الشَكلِ حَرفاً ولا أُنبوبَ رابِع** (القاعِدَة ٨): دالَّةٌ نَقِيَّةٌ
// تُقاسُ بِجَدوَل (‏`AuthTokenSecretPolicy.Validate`)، ورَميٌ هُنا قَبلَ أَوَّلِ
// طَلَب. والعِلَّةُ أُختُ ما فَوقَها: `AuthHandlers.TokenSecret` يَرتَدُّ عِندَ
// غِيابِ `ACOMMERCE_AUTH_SECRET` إلى حَرفِيَّةٍ مَكتوبَةٍ في الكود، فَيَصيرُ كُلُّ
// كوكي — وجَلسَةُ مُشرِفِ المَنَصَّةِ ذاتُها، فَهي بِالدالَّةِ نَفسِها — قابِلاً
// لِلتَزوير بِمَعرِفَةِ `userId` و`slug` (‏2026-10-11، P0-2). **والمَفحوصُ القيمَةُ
// الفِعلِيَّةُ الَّتي تُوَقِّع** لا المُتَغَيِّرُ وَحدَه؛ وفي Development صامِتٌ
// فَلا يَتَغَيَّرُ `dotnet run` بِلا مُتَغَيِّر.
AuthTokenSecretPolicy.AssertSafeOutsideDevelopment(
    app.Environment.IsDevelopment(), AuthHandlers.TokenSecret);

// ─── وحارِسٌ ثانٍ بِنَفسِ الآلِيَّة: لا مُزَوِّدَ دَفعٍ مُحاكٍ ────────
// **ولا أُنبوبَ رابِع** (القاعِدَة ٨): نَفسُ الشَكلِ حَرفاً — عَلامَةٌ
// على المُحاكي، ودالَّةٌ نَقِيَّةٌ تَقرَؤُها، ورَميٌ قَبلَ أَوَّلِ
// طَلَب. والسَبَبُ واحِد: «رَمزٌ ثابِتٌ ‏123456» و«نَجَحَ الدَفع
// دائِماً» عَطَبٌ واحِدٌ بِوَجهَين — تَركيبُ الخِدماتِ وَحدَه هُوَ
// الفَرقُ بَينَ مَنصَّةٍ تَقبِض وأُخرى تُوَزِّع باقاتِها مَجّاناً.
// **و`GetServices` لا `GetService`** (‏2026-08-30): المُفرَدُ يُرجِعُ
// **آخِرَ** تَسجيلٍ وَحدَه، فَسَطرُ `AddMockPayments()` شارِدٌ يَسبِقُ
// سَطرَ الانتِقاءِ كانَ **يَبقى خَفِيّاً عَنِ الحارِس**. وهُوَ خامِلٌ
// اليَوم — لا مُستَهلِكَ يَحقِنُ `IEnumerable<IPaymentProvider>`،
// فَالثَلاثَةُ يَأخُذونَ المُفرَدَ ويَفوزُ آخِرُ تَسجيل — لكِنَّ
// الحارِسَ الَّذي يَرى واحِداً مِن ثَلاثَةٍ لَيسَ حارِساً، وهذا
// بِعَينِه شَكلُ العَطَبِ الَّذي كُتِبَ الحارِسُ لِأَجلِه: سَطرُ
// تَسجيلٍ يَعودُ سَهواً.
var resolvedPayments = app.Services.GetServices<IPaymentProvider>()
    .Select(PaymentProviderSelection.Describe)
    .OfType<RegisteredPaymentProvider>()
    .ToArray();

PaymentProviderSelection.AssertNoStubsOutsideDevelopment(
    app.Environment.IsDevelopment(), resolvedPayments);

// ─── وحارِسٌ **مَعكوس**: وَضعُ التَجرِبَةِ يُطلَبُ ولا يَقَعُ بِالغِياب ─
// الحارِسُ فَوقَه يَمنَعُ مُحاكِياً تَسَرَّب، وهذا يَمنَعُ **تَجرِبَةً
// وَقَعَت صامِتَة**: يَرمي إن حُلَّ مُزَوِّدٌ يَحمِلُ عَلامَةَ
// التَجرِبَةِ بَينَما لا أَحَدَ كَتَبَ `Payments__Provider=simulation`.
//
// **وهذا هُوَ مَعنى «فَوقَ الحُرّاسِ لا حَولَها»**: وَضعُ التَجرِبَةِ
// اختِيارٌ مُعلَنٌ لا بَديلٌ صامِتٌ عِندَ غِيابِ التَهيئَة — وADR-025
// يَكتُبُ الحُجَّةَ كامِلَة.
PaymentProviderSelection.AssertSimulationIsExplicit(
    builder.Configuration[PaymentProviderSelection.ProviderKey], resolvedPayments);

// ─── وحارِسٌ ثالِثٌ بِنَفسِ الآلِيَّة: لا قُرصَ زائِلَ لِلصُوَر ───────
// **ولا أُنبوبَ رابِع** (القاعِدَة ٨): نَفسُ الشَكلِ حَرفاً لِلمَرَّةِ
// الثالِثَة. والعِلَّةُ واحِدَةٌ في الثَلاثِ — **تَركيبُ الخِدماتِ
// وَحدَه** كانَ الفَرقَ بَينَ رَمزِ دُخولٍ ثابِتٍ وآخَرَ سِرّيّ، وبَينَ
// باقَةٍ تُباع وأُخرى تُوهَب، وبَينَ صورَةٍ تَبقى وأُخرى تَذهَب
// ويَبقى رابِطُها يَرسُم كَسراً.
FileStorageSelection.AssertNoStubsOutsideDevelopment(
    app.Environment.IsDevelopment(),
    new[] { FileStorageSelection.Describe(app.Services.GetService<IFileStorage>()) }
        .OfType<RegisteredFileStorage>());

// ─── وحارِسٌ رابِعٌ بِنَفسِ الشَكل: بيئَةُ OTO التَجريبِيَّةُ لا تُقلِعُ خارِجَ التَطوير ─
// (قَرارُ المالِك د44 «ج»، ‏2026-10-29): كانَت الحِمايَةُ دَليلَ النَشرِ وسَطرَ ⚠ في بَوّابَةِ الإقلاع، و`staging` في الـSpace يَفتَحُ
// قِسمَ الشَحنِ لِكُلِّ بائِعٍ في كُلِّ مَتجَرٍ عَلى بيئَةِ الاختِبار. فَيَرمي هُنا قَبلَ البَذرِ وأَوَّلِ طَلَب، عَلى `OtoOptions.Environment`
// الَّذي يَقرَؤُه العَميل؛ وبَوّابَةُ الإقلاعِ تَقرَأُ رَمزَه 3 بِاسمِه (‏`boot_verdict`). والتَجرِبَةُ في وَضعِ التَطوير (‏DEPLOY.md §٢·ط).
OtoBootPolicy.AssertSafeOutsideDevelopment(
    app.Environment.IsDevelopment(),
    app.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<OtoOptions>>().Value.Environment);

static RegisteredAuthChannel? Describe(AuthChannelKind kind, object? channel) => channel switch
{
    null => null,
    IOtpChannel c      => new(kind, c.ChannelName, c is IDevelopmentStubChannel || c.DevHintCode is not null),
    IEmailOtpChannel c => new(kind, c.ChannelName, c is IDevelopmentStubChannel || c.DevHintCode is not null),
    INafathChannel c   => new(kind, c.ChannelName, c is IDevelopmentStubChannel),
    _ => null
};

// AuthSession يَحتاج IHttpContextAccessor لِيَكشِف HTTPS فَيَضَع Secure cookie
// تِلقائيّاً (آمِن في الإنتاج، يَعمَل على HTTP المَحَلّيّ).
ACommerce.Templates.Customer.Marketplace.AuthSession.HttpAccessor =
    app.Services.GetRequiredService<IHttpContextAccessor>();

await using (var scope = app.Services.CreateAsyncScope())
{
    // ‏(‏2026-11-12، الموجَة ١٣ W13-6·٣ — ADR-051 §١١) **دَفتَرُ العَدِّ قَبلَ البَذرِ وقَبلَ أَن يَستَمِعَ الخادِم**: جَداوِلُ `meter.*`، والجيل، ونافِذَةُ كُلِّ
    // وَحدَة — فَكُلُّ كِتابَةٍ مَعدودَةٍ بَعدَه تَجِدُها، ومُعجَمٌ فاسِدٌ يُفشِلُ الإقلاعَ هُنا بِرُموزِه. والسَطرُ `[meter] boot …` يُقرَأُ في سِجِلِّ الإقلاع.
    var meterBoot = await ACommerce.Templates.Customer.Marketplace.Services.Metering.MeterBoot.EnsureAsync(
        scope.ServiceProvider.GetRequiredService<Marten.IDocumentStore>());
    app.Logger.LogInformation("{MeterBoot}", meterBoot.Line);
    // **والبَذرُ كُلُّه تَحتَ حامِلِ البَذر** (RULES-06): ما تَكتُبُه البَذّاراتُ مِن وَحدَةٍ مَعدودَةٍ دَورُه ورائِدُ أَعمالِه `_seed` لِكُلِّ مَتجَر — لا `_unresolved`.
    // ويُعادُ ما قَبلَه عِندَ نِهايَةِ الكُتلَة، فَلا يَرِثُه ما يَبدَأُ بَعدَها (خِدماتُ الخَلفِيَّةِ وطَلَباتُ الخادِم).
    using var meterSeedScope = ACommerce.Platform.Shared.Metering.MeterScope.Seed();
    await PlatformSeed.RunAsync(scope.ServiceProvider);
    var docStore = scope.ServiceProvider.GetRequiredService<Marten.IDocumentStore>();
    var bindingsCutover = await ACommerce.Templates.Customer.Marketplace.Services.Migrations
        .LegacyBindingCutover.RunAsync(docStore);
    if (bindingsCutover.Changed)
        app.Logger.LogInformation(
            "[bindings-cutover] providers={Providers} features={Features} stores={Stores} dropped={Dropped}",
            bindingsCutover.ProvidersMigrated, bindingsCutover.FeaturesMigrated,
            bindingsCutover.StoresTouched, bindingsCutover.DroppedTables);
    var demoReset = await ACommerce.Templates.Customer.Marketplace.Services.Migrations
        .DemoStoreReset.RunAsync(docStore);
    if (demoReset.Changed)
        app.Logger.LogInformation(
            "[demo-reset] stores={Stores} removed={Removed}",
            demoReset.StoresChanged, demoReset.EntriesRemoved);
    // مَنح صَلاحِيَّة مُشرِف المَنصَّة صَراحَةً — ENV PLATFORM_ADMIN_PHONE
    // و/أَو PLATFORM_ADMIN_EMAIL، وخارِج التَطوير يَلزَم
    // PLATFORM_ADMIN_BOOTSTRAP=1 مَعَهُما. البَريدُ أُضيفَ لِأَنّ الهاتِفَ
    // يُغلَق في الإنتاج بِلا Auth__Sms__Provider (‏cd43b366)، والمالِكُ
    // يَضبُط SMTP وَحدَه — فَمُعَرِّفٌ هاتِفيٌّ حَصريٌّ يَحبِسُه خارِجَ
    // إدارَتِه. الجَدوَلُ والتَطبيعُ في PlatformAdminGrant (مُختَبَران).
    var granted = await PlatformAdminSeeder.RunAsync(docStore, app.Environment);
    if (granted.Phone is not null)
        app.Logger.LogWarning(
            "[platform-admin] مُنِحَ الهاتِفُ {Phone} صَلاحِيَّةَ مُشرِف المَنصَّة", granted.Phone);
    if (granted.Email is not null)
        app.Logger.LogWarning(
            "[platform-admin] مُنِحَ البَريدُ {Email} صَلاحِيَّةَ مُشرِف المَنصَّة", granted.Email);
    // صيغَةٌ مُشَوَّهَةٌ تُغلِق ولا تَرتَدّ — تُقال بِاسم المُتَغَيِّر، وإلّا
    // بَدا الصَمتُ نَجاحاً.
    if (granted.EmailRejected)
        app.Logger.LogWarning(
            "[platform-admin] {Var} صيغَتُه غَير صالِحَة — لا مَنحَ بِالبَريد",
            PlatformAdminSeeder.EmailVar);

    // اِربِط المَتاجِر القَديمَة بِأَوَّل مُستَخدِم studio (إن وُجِد).
    // ‏(‏2026-10-25، W8-3 — lens-security-14) بِأَقدَمِ مُشرِفِ مَنَصَّةٍ — لا أَيِّ مُستَخدِم — وهُنا وَحدَه لا عِندَ كُلِّ دُخول.
    await ACommerce.Templates.Customer.Marketplace.Services.Incubator
        .StudioOwnershipSeeder.RunAsync(docStore);
    await ACommerce.Templates.Customer.Marketplace.Services.Incubator
        .StudioTrialPolicy.PersistLegacyWindowsAsync(docStore);
    await ACommerce.Templates.Customer.Marketplace.Services.Migrations
        .TenantAdminRoleBackfill.BackfillAsync(docStore);

    if (!isDev)
    {
        try
        {
            var regionsBackfilled = await ACommerce.Templates.Customer.Marketplace.Services.Migrations
                .RegionsCatalogProvisioner.BackfillAsync(docStore);
            if (regionsBackfilled > 0)
                app.Logger.LogInformation("[regions-catalog] stores={Stores}", regionsBackfilled);
        }
        catch (Exception ex)
        {
            app.Logger.LogWarning(ex, "[regions-catalog] backfill failed");
        }
    }

    // بَيانات اختِبار لِفَحص Layer 6 — لا تَعمَل في الإنتاج. تُفَعَّل
    // بِـ ENV TEST_DATA_SEED=1، وإلّا تُتَجاوَز.
    if (Environment.GetEnvironmentVariable("TEST_DATA_SEED") == "1")
        await TestDataSeeder.RunAsync(scope.ServiceProvider);

    // سَلَّةُ **عَيِّنَةِ بِنيَة** — تَفتَح جِسمَ مُعالِج الشِراء الثُلاثيّ
    // الَّذي لا يُصَيَّر بِلا سَلَّة، وكانَ في القاعِدَة صِفرُ سَلَّة.
    // نَفسُ الاصطِلاح: ‏ENV CART_SAMPLE_SEED=1، وإلّا صِفرُ قِراءَةٍ
    // وصِفرُ كِتابَة. التَفصيلُ في `CartSampleSeeder`.
    if (Environment.GetEnvironmentVariable("CART_SAMPLE_SEED") == "1")
        await CartSampleSeeder.RunAsync(scope.ServiceProvider);

    // ‏**بَذّارا التَطويرِ بَعدَ مَنحِ المُشرِف** (‏2026-10-24، تَيّارُ S15 البَند E؛ RELEASE-READINESS §١ البَند ٨): كِلاهُما يَحتاجُ مُستَخدِمَ
    // استوديو — المُشرِفَ نَفسَه — وكانا قَبلَ مَنحِه، فَعَلى قاعِدَةٍ بارِدَةٍ يَطبَعانِ «لا مُستَخدِمَ استوديو» ويُتِمُّ الإقلاعُ الثاني ما فاتَ.
    // نُقِلا وَحدَهُما بِحُرّاسِهِما وتَعليقَيهِما حَرفاً؛ وبِلا مُتَغَيِّرَيهِما (الإنتاج) لا يَعمَلانِ في أَيِّ مَوضِع، فَبَذرُ الإنتاجِ بِتَرتيبِه —
    // مَقيسٌ بِمُقارَنَةِ سِجِلِّ إقلاعَينِ بارِدَينِ عَلى قاعِدَتَينِ جَديدَتَين (`BootSeederOrderTests`).

    // جَلسَةُ حاضِنَة **عَيِّنَةَ بِنيَة** — تَفتَح شاشات الدِراسَة الثَلاث
    // بِلا مُزَوِّد LLM ولا مِفتاح API. نَفسُ اصطِلاح البَذرَة أَعلاه:
    // ‏ENV INCUBATOR_SAMPLE_SEED=1، وإلّا لا تَعمَل. التَفصيلُ وسَبَبُ
    // كَونِ القيَم مُعَلَّمَةً في `IncubatorSampleSeeder`.
    if (Environment.GetEnvironmentVariable("INCUBATOR_SAMPLE_SEED") == "1")
        await IncubatorSampleSeeder.RunAsync(scope.ServiceProvider);

    // مُستَأجِرا **لَقطَة المَظهَر** — `theme-demo` و`owner-test`. ‏32
    // صَفحَةً في `i18n-baseline` تَفتَرِضُهُما، ولا وُجودَ لَهُما في
    // الإنتاج، فَكانَت البَوّابَةُ تَحمَرّ بِالبَيانات لا بِالكود.
    // ‏ENV APPEARANCE_BASELINE_SEED=1، و**تَرفُض خارِجَ التَطوير**
    // صَراحَةً لا صامِتَةً. التَفصيلُ في `AppearanceBaselineSeeder`.
    if (Environment.GetEnvironmentVariable(AppearanceBaselineSeeder.EnvVar) == "1")
        await AppearanceBaselineSeeder.RunAsync(scope.ServiceProvider, app.Environment);
}

// يَجِب أَن يُطَبَّق ForwardedHeaders قَبل أَيّ middleware يَقرَأ
// Request.IsHttps / Scheme (الـ HTTPS redirect والكوكي والـ Auth).
// ‏(‏2026-11-11، مُراجَعَةُ إغلاقِ W13-4 الجَولَةُ الأُولى · SEC-C2z-R1-2) بِاسمِ تَركيبِه (`HostHeaderGuard.UsePlatformForwardedHeaders`) — يَقيسُه تَوصيفُه بِالاسم.
app.UsePlatformForwardedHeaders(forwardedHeaders);

// **وحالَةُ المُضيف تُقال بِاسمِها عِندَ الإقلاع**: قائِمَةٌ مَكتوبَةٌ
// خَطَأً (‏`*` أَو مِفتاحٌ مُخطِئ) تَسقُط صامِتَةً، فَيَظُنّ المُهَيِّئ
// الرَأسَ مَقروءاً وهُوَ مُغلَق — وصَمتٌ كَهذا يُشَخَّص بَعدَ ساعات.
app.Logger.LogInformation("[forwarded-headers] X-Forwarded-Host: {Hosts}",
    forwardedHeaders.TrustsForwardedHost
        ? string.Join(", ", forwardedHeaders.AllowedHosts)
        : "غَير مَقروء — لا قائِمَة مُهَيَّأَة (ForwardedHeaders:AllowedHosts)");

// ═══ صَفحَةُ خَطَإٍ واحِدَة — بَعدَ الرُؤوسِ المُمَرَّرَةِ وقَبلَ الأُنبوبِ كُلِّه (‏2026-10-12، P3-4) ══
// كانَ مَسارٌ بِلا صَفحَةٍ يُرَدُّ ‏404 بِـ‏0 بايت، وانقِطاعُ القاعِدَةِ ‏500 بِـ‏0 بايت (مَقيسٌ بِوَضعِ Production) — صَفحَةٌ
// بَيضاءُ لا تَقولُ لِلزائِرِ شَيئاً ولا لِلمُشَخِّصِ أَيَّ بِناءٍ رَدَّها. والصَفحَةُ تُكتَبُ مِن القامُوسِ بِلا Razor لِأَنّ
// `App.razor` يَقرَأُ القاعِدَة، وخارِجَ Development وَحدَه، ولِطَلَبٍ يَقرَأُ HTML وَحدَه — والتَعليلُ في `ErrorPages.cs`.
// والسِلسِلَةُ تُقرَأُ مَرَّةً وتُمَرَّرُ إلى هُنا وإلى `/health`، فَالبِناءُ في الصَفحَةِ هُوَ البِناءُ في النُقطَة.
var buildVersion = typeof(Program).Assembly
    .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
app.UsePlatformErrorPages(buildVersion);

// ═══ الوَكيلُ يُعلِنُ وِجهَتَه عِندَ الإقلاع ═══════════════════════════
// **العِلَّةُ المَقيسَة (‏2026-08-31)**: رِحلَةُ عَميلٍ حَيَّةٍ تَوَقَّفَت عِندَ
// «حَلِّل فِكرَتي» بِـ`OpenAI 401`. والرِسالَةُ تَقولُ ما رَدَّهُ الخادِم،
// ولا تَقولُ **أَيَّ خادِمٍ نودِيَ أَصلاً** — و`OpenAIBackend` يَسقُط إلى
// `https://api.openai.com/` كُلَّما غابَ `BaseUrl`. فَمِفتاحُ مُزَوِّدٍ آخَرَ
// يُرسَلُ إلى OpenAI فَتُرَدُّ **مُصادَقَةٌ فاشِلَة**، وتُقرَأُ «حِصَّةً
// نافِدَة»، ويُشَخَّصُ العَطَبُ في الجِهَةِ الخَطَأ ساعاتٍ.
// السَطرُ يَقولُ: المُزَوِّدَ المَحلول، والعُنوانَ الفِعليَّ **مَقروءاً مِن
// `HttpClient.BaseAddress` نَفسِه**، والنَموذَج، **وأَمِفتاحٌ مَضبوطٌ أَم لا
// — بِلا طَبعِ قيمَةٍ ولا جُزءٍ مِنها**. الدَليلُ في `docs/AGENT-KEYS.md`.
try
{
    var agentBackends = app.Services
        .GetRequiredService<ACommerce.Templates.Customer.Marketplace.Services.IAgentBackendProvider>();

    foreach (var agentName in new[]
    {
        ACommerce.Templates.Customer.Marketplace.Services.AgentNames.Studio
    })
    {
        var profile = agentBackends.ProfileFor(agentName);
        var backend = agentBackends.For(agentName);
        app.Logger.LogInformation(
            "[agent] {Agent}: المُزَوِّد={Provider} · التَسميَة={Label} · العُنوان={Endpoint} · "
            + "النَموذَج={Model} · المِفتاح={KeyState}",
            agentName,
            profile.Provider,
            backend.ProviderName,
            backend.Endpoint,
            agentBackends.ModelFor(agentName),
            string.IsNullOrWhiteSpace(profile.ApiKey) ? "غَير مَضبوط" : "مَضبوط");

        var routes = agentBackends.RoutesFor(agentName);
        for (var i = 1; i < routes.Count; i++)
        {
            var route = routes[i];
            app.Logger.LogInformation(
                "[agent] {Agent}: fallback[{Index}] المُزَوِّد={Provider} · التَسميَة={Label} · "
                + "العُنوان={Endpoint} · النَموذَج={Model} · المِفتاح={KeyState}",
                agentName, i,
                route.Profile.Provider,
                route.Backend.ProviderName,
                route.Backend.Endpoint,
                route.Model,
                string.IsNullOrWhiteSpace(route.Profile.ApiKey) ? "غَير مَضبوط" : "مَضبوط");
        }

        var reviewRoutes = agentBackends.RoutesFor(agentName, reviewLane: true);
        if (routes.Count > 0 && reviewRoutes.Count > 0
            && reviewRoutes[0].Profile != routes[0].Profile)
        {
            var route = reviewRoutes[0];
            app.Logger.LogInformation(
                "[agent] {Agent}: المُراجِع المُزَوِّد={Provider} · التَسميَة={Label} · "
                + "العُنوان={Endpoint} · النَموذَج={Model} · المِفتاح={KeyState} · وِجهاتٌ={Routes}",
                agentName,
                route.Profile.Provider,
                route.Backend.ProviderName,
                route.Backend.Endpoint,
                route.Model,
                string.IsNullOrWhiteSpace(route.Profile.ApiKey) ? "غَير مَضبوط" : "مَضبوط",
                reviewRoutes.Count);
        }
    }

    // ‏(‏2026-11-07، الموجَة ١٣ W13-1·٥ — ADR-049) خَرَجَ مِن هُنا سَطرُ `[studio] analysis_door=` — التَحليلُ لَيسَ في رِحلَةِ رائِدِ الأَعمال،
    // والمَتجَرُ يُنشَأُ بِلا مِفتاح؛ وسَطرُ `[agent] Analysis:` أَعلاه يَقولُ حالَ مِفتاحِ حاضِنَةِ المُشرِف.
    // ‏(‏2026-11-07، W13-1·٦ — ADR-049 §٦) وحالُ وَكيلِ التَصميمِ بِرَمزِه: `hidden` (المِفتاحُ `Studio:Agent:Enabled` مُطفَأ — الافتِراض)، أَو
    // `open`، أَو `agent_unavailable` (مُضاءٌ بِلا خَلفِيَّة). القَرارُ نَفسُه الَّذي تَسأَلُه الصَفَحات، وتَقرَؤُه بَوّابَةُ الإقلاعِ إعلاماً (الكُتلَة `agent_door`).
    app.Logger.LogInformation(
        ACommerce.Templates.Customer.Marketplace.Services.Incubator.StudioAgentSwitch.BootLogPrefix + "{Door}",
        ACommerce.Templates.Customer.Marketplace.Services.Incubator.StudioAgentSwitch.BootLogValue(
            app.Services.GetRequiredService<ACommerce.Templates.Customer.Marketplace.Services.Incubator.StudioAgentSwitch>().Enabled,
            agentBackends.For(ACommerce.Templates.Customer.Marketplace.Services.AgentNames.Studio).IsConfigured));
}
catch (Exception ex)
{
    // عُنوانٌ مُشَوَّهٌ يَرمي في مُنشِئ `HttpClient`. الوَكيلُ مُعَطَّلٌ حينَئِذٍ
    // على أَيّ حال، وبَقِيَّةُ المِنَصَّةِ لا تَسقُط مَعَه — لكِنّ السَبَبَ
    // يُقال. ونَصُّ الاستِثناءِ هُنا عَن العُنوانِ لا عَن المِفتاح.
    app.Logger.LogWarning(
        "[agent] تَعَذَّرَ حَلُّ مِلَفّاتِ الوُكَلاء عِندَ الإقلاع: {Reason}", ex.Message);
}

// ‏**وبيئَةُ OTO بِقَرارِ الكودِ نَفسِه** (‏2026-10-25، مُراجَعَةُ تَيّارِ W8-6 الجَولَة ٢): `OtoEnvironment.IsOpen` عَلى `OtoOptions.Environment` كَما
// يَقرَؤُه العَميلُ والسَطحُ — لا تَطبيعٌ ثانٍ في bash. ورَمزُ السَطرِ تَقرَؤُه بَوّابَةُ الإقلاعِ (الكُتلَة `oto_environment`) فَتُنَبِّهُ عَلى staging.
app.Logger.LogInformation(
    OtoEnvironment.BootLogPrefix + "{Oto}",
    OtoEnvironment.BootLogValue(
        app.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<OtoOptions>>().Value.Environment));

app.UsePlatformHost();

// تَفعيل خِدمَة المَلَفّات المَحَلِّيَّة (Local provider فَقَط — تُتَجاهَل
// لَو السيرفِر يَستَخدِم مَخزَنَ كائِناتٍ خارِجيّاً).
if (app.Services.GetService<IFileStorage>() is LocalFileStorage)
    app.UseLocalFileStorage();
else
    // ─── السُقوطُ الآمِنُ لِرَوابِطِ `/uploads/` القَديمَة ─────────────
    // **الحاجِزُ الأَوَّلُ هُوَ الكِتابَة** (‏ADR-017): خارِجَ التَطويرِ
    // بِلا مَخزَنٍ دائِمٍ تَرمي `UnavailableFileStorage`، فَلا رابِطَ
    // `/uploads/` جَديدٌ يُكتَب أَصلاً. وهذا الحاجِزُ الثاني لِما كُتِبَ
    // **قَبلَ** ذلك أَو مِن جِهازِ تَطوير — والتَعليلُ كامِلاً في
    // `MissingFilePlaceholder.cs`.
    app.UseMissingFilePlaceholder();

// W3 middleware — Culture + Version gate.
app.UseCultureContext();
app.UseVersionGate();

// ‏**بَوّابَةُ إصدارِ الجَلسَة** (‏2026-10-28، قَرارُ المالِك د28): قَبلَ نِقاطِ القالِبِ وصَفَحاتِه، فَرَمزٌ أَسقَطَه «اخرج من كل الأجهزة» أَو حَذفُ
// الحِسابِ يُنزَعُ مِن الطَلَبِ قَبلَ أَن يَقرَأَه أَحَد. التَعليلُ في `SessionVersionGate.cs`.
app.UseSessionVersionGate();

// القالَب — يُسَجِّل form endpoints (auth/login/logout/chat send/favorite/...)
app.MapCustomerMarketplaceTemplate();
app.MapMobileStudio();

// ‏(‏2026-11-11، مُراجَعَةُ إغلاقِ W13-4 الجَولَةُ الأُولى · SEC-C2z-R1-1) المَركَزانِ الحَيّانِ بِاسمِ تَركيبِهِما في `LiveConnections` — يَقيسُه تَوصيفُه بِالاسم.
app.MapPlatformHub<RealtimeHub>("/realtime");

// ═══ الثُنائِيُّ يَحمِلُ إيداعَه (‏ADR-019) ══════════════════════════
// نُقطَةُ `/health` تُجيبُ «أَيُّ إيداعٍ يَخدِمُ الآن؟» مِن العَمَلِيَّةِ
// نَفسِها. والبَصمَةُ **مَبثوثَةٌ في الثُنائِيِّ وَقتَ البِناء**
// (`-p:SourceRevisionId=` في الـ`Dockerfile`)، فَلا تَستَطيعُ حاوِيَةٌ
// قَديمَةٌ أَن تَدَّعِيَ إيداعاً جَديداً. والتَعليلُ كامِلاً في
// `BuildIdentity.cs` وفي `docs/ADR-019-…`.
app.MapBuildIdentity(buildVersion, processStartedAt);

// ═══ وجاهِزِيَّةٌ تَسأَلُ القاعِدَة — مَسارٌ آخَرُ لا جَوابٌ آخَرُ لِـ`/health` (‏2026-10-12، P3-4) ══
// ‏`/health` يَبقى ‏200 دائِماً (‏ADR-019 §٥) ووَظيفَةُ النَشرِ تَستَطلِعُه كَما هُوَ. و`/health/ready` يَرُدُّ ‏503 مَعَ
// `Retry-After` حينَ لا تُجيبُ القاعِدَة — والتَعليلُ وسَبَبُ المَسارِ في `Readiness.cs`.
app.MapReadiness();

app.MapRazorComponents<App>()
    .AddPlatformInteractiveServer();

// ‏(‏2026-11-13، الموجَة ١٣ W13-6·١٩ — ADR-051 §٢٣؛ التَصميم §8) **وعِندَ الإقلاع**: اليَومُ إن لَم تَكتَمِل مُطالَبَتُه، والغَدُ عِندَ بِدايَتِه بِتَوقيتِ الرِياض —
// والمُكَرَّرُ يَنطَوي عَلى المُطالَبَة. بَعدَ أَن تَبدَأَ خِدماتُ المُضيف (Wolverine) لا قَبلَه، وتَعَذُّرُه سَطرُ `[meter] presence-boot-failed` لا عُطلُ إقلاع.
app.Lifetime.ApplicationStarted.Register(() =>
    _ = ACommerce.Templates.Customer.Marketplace.Services.Metering.PresenceSnapshot.ScheduleAtBootAsync(app.Services));

app.Run();
