using System.Reflection;
using System.Runtime.ExceptionServices;
using ACommerce.Kit.Delivery;
using ACommerce.Platform.Providers;
using ACommerce.Templates.Customer.Marketplace.Services;
using ACommerce.Templates.Customer.Marketplace.Services.Shipping;
using Marten;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;
using Xunit.Abstractions;
using ACommerce.Modules.Capabilities;

namespace ACommerce.Platform.Tests;

// ═══ «Register» نَجَحَ عِندَ OTO وتَعَثَّرَ حِفظُ رَمزِ الحِسابِ الأَوَّل — يَضيعُ الرَمزُ الَّذي لا يُعطى إلّا مَرَّة ═══
//
// مُراجَعَةُ المَوجَة 3b (‏2026-10-13، G5 M3 = (xii) — قَبلَ أَن يُضبَطَ `Shipping__Oto__MarketplaceToken`): `RegisterAsync` تَأخُذُ مِن OTO رَمزَ
// تَحديثٍ دائِماً **مَرَّةً واحِدَة**، وتَضَعُ رابِطَ التَفعيلِ في وِعاءِ العَرض، ثُمَّ `ConnectAsync` يَختِمُ الرَمزَ بِـ`BindVendorAsync` — حِفظٌ واحِدٌ
// بِلا إعادَة. فَإن تَعَثَّرَ ذاكَ الحِفظ (عُطلُ قاعِدَة) صَعِدَ الاستِثناء: الرَمزُ ضاع، والرابِطُ قائِمٌ يُفَعِّلُ الحِسابَ عِندَ OTO — حِسابٌ لا نَملِكُ
// رَمزَه، ولا تَسجيلَ ثانِياً (المُحاوَلَةُ الثانِيَةُ تَفتَحُ حِساباً آخَر أَو تَرُدُّها OTO بِالبَريدِ نَفسِه).
//
// **ما يُقلَبُ بِاسمِه في كوميتِ الإصلاح**: صَفّا «اليَوم» أَدناه (CI وحَيّ).

public class VendorRegisterSealRetryTests(ITestOutputHelper output)
{
    private const string Slug = DealShipTests.Slug;
    private const string Inbound = "https://wasayel.example/theme-demo/shipping/oto/order-status";

    /// <summary>يُفشِلُ حِفظَ الجَلسَةِ رَقمَ <paramref name="failAt"/> وما بَعدَه حَتّى <paramref name="failures"/> مَرّات — بِعُطلٍ كَعُطلِ القاعِدَة.
    /// ويُرجِعُ عَدّادَ ما حاوَلَه.</summary>
    internal static Func<int> FailSaves(DocWorld world, int failAt, int failures)
    {
        var saves = 0;
        world.BeforeMember = name =>
        {
            if (name != "SaveChangesAsync") return;
            saves++;
            if (saves >= failAt && saves < failAt + failures)
                throw new InvalidOperationException($"عُطلُ قاعِدَةٍ مَصنوع — الحِفظُ {saves}");
        };
        return () => saves;
    }

    /// <summary><b>قُلِبَ</b> (‏2026-10-13، G5 M3) — كانَ <c>Today_a_failed_first_seal_after_a_successful_register_escapes_and_the_one_time_token_is_lost</c>
    /// (‏<c>6aed259</c>): حِفظُ الخَتمِ الأَوَّلُ المُتَعَثِّرُ يُعادُ — فَيُجابُ التَسجيلُ «ok» والرَمزُ مَختومٌ والوارِدُ مُسَجَّل.</summary>
    [Fact]
    public async Task A_failed_first_seal_after_a_successful_register_is_retried_and_the_token_is_sealed()
    {
        var owner = Guid.NewGuid();
        var w = await DealShipTests.ConfirmedCashDeal(vendorEntry: false);
        var surface = VendorRegisterBucketTests.Surface(w);
        var saves = FailSaves(w.Docs, failAt: 2, failures: 1);

        var result = await surface.RegisterAsync(Slug, VendorShippingTests.Registrant(owner), VendorShippingTests.Form(), Inbound);

        output.WriteLine($"التَسجيل: {result.Code ?? "ok"} · حِفظات: {saves()} · Register: {w.Oto.CallsTo(OtoClient.RegisterPath)} · " +
                         $"webhook: {w.Oto.CallsTo(OtoClient.WebhookPath)}");
        Assert.True(result.Ok, result.Code);
        Assert.Equal(4, saves());   // الأَثَر · الخَتمُ المُتَعَثِّر · إعادَتُه · سِرُّ الوارِد
        Assert.Equal(1, w.Oto.CallsTo(OtoClient.RegisterPath));
        Assert.Equal(1, w.Oto.CallsTo(OtoClient.WebhookPath));
        Assert.Equal("_refreshToken_", result.After!.Values[VendorShippingSurface.RefreshField!]
            .Unseal(w.Vault, VendorShippingSurface.AadFor(Slug, VendorShippingSurface.RefreshField!, owner)));
    }

    /// <summary><b>والحَدُّ مَحدود</b>: حِفظانِ مُتَعَثِّرانِ يُعادانِ فَالثالِثُ يَحفَظ؛ وثَلاثَةٌ (<see cref="VendorShippingService.SealAttempts"/>) يَصعَدُ
    /// بَعدَها الاستِثناءُ ولا يُسَجَّلُ وارِد — الباقي المُعلَنُ في ADR-033 §٧‑ص‑٣.
    /// <para><b>وقُلِبَ بِاسمِه</b> (‏2026-10-29، قَرارُ المالِك د12 (١) «أ»؛ كانَ <c>The_seal_is_retried_up_to_the_bound_and_no_further</c>، وتَوصيفُ الرابِطِ <c>d970122</c>):
    /// بَعدَ الثَلاثَةِ لا استِثناء — <c>vendor_register_token_lost</c>، وحِفظٌ رابِعٌ لِمَدخَلِ الضَياعِ (فَعّالٌ بِلا رَمز)، ولا وارِد.</para></summary>
    [Theory]
    [InlineData(2, true)]
    [InlineData(3, false)]
    public async Task The_seal_is_retried_up_to_the_bound_and_then_answers_token_lost(int failures, bool sealedInTime)
    {
        Assert.Equal(3, VendorShippingService.SealAttempts);
        var owner = Guid.NewGuid();
        var w = await DealShipTests.ConfirmedCashDeal(vendorEntry: false);
        var surface = VendorRegisterBucketTests.Surface(w);
        var saves = FailSaves(w.Docs, failAt: 2, failures: failures);

        VendorShippingResult? result = null;
        var error = await Record.ExceptionAsync(async () =>
            result = await surface.RegisterAsync(Slug, VendorShippingTests.Registrant(owner), VendorShippingTests.Form(), Inbound));

        output.WriteLine($"تَعَثُّر: {failures} · الاستِثناء: {error?.GetType().Name ?? "لا"} · الرَمز: {result?.Code ?? "ok"} · حِفظات: {saves()} · webhook: {w.Oto.CallsTo(OtoClient.WebhookPath)}");
        Assert.Null(error);
        if (sealedInTime)
        {
            Assert.True(result!.Ok, result.Code);
            Assert.Equal(1 + failures + 1 + 1, saves());
            Assert.Equal(1, w.Oto.CallsTo(OtoClient.WebhookPath));
        }
        else
        {
            Assert.Equal(VendorShippingService.RegisterTokenLost, result!.Code);
            Assert.Equal(1 + VendorShippingService.SealAttempts + 1, saves());   // الأَثَر · الثَلاثَةُ المُتَعَثِّرَة · مَدخَلُ الضَياع
            Assert.Equal(0, w.Oto.CallsTo(OtoClient.WebhookPath));
        }
    }

    /// <summary><b>واللَصقُ يَسلُكُ المَسارَ نَفسَه</b>: حِفظٌ مُتَعَثِّرٌ مَرَّةً يُعادُ ويُحفَظُ الرَمزُ المَلصوق.</summary>
    [Fact]
    public async Task A_pasted_token_whose_first_seal_fails_once_is_retried_too()
    {
        var w = await DealShipTests.ConfirmedCashDeal(vendorEntry: false);
        var options = Options.Create(new OtoOptions { Environment = OtoEnvironment.Staging, RefreshToken = DealShipTests.ConfigToken });
        var surface = new VendorShippingService(w.Providers, w.Vault,
            new OtoClient(new HttpClient(w.Oto), options, new OtoTokenCache(), NullLogger<OtoClient>.Instance), options,
            new ACommerce.Templates.Customer.Marketplace.Services.Audit.AuditWriter(w.Docs.Store),
            new ACommerce.Templates.Customer.Marketplace.Services.Api.ApiKeyRevealStore(
                new Microsoft.Extensions.Caching.Memory.MemoryCache(new Microsoft.Extensions.Caching.Memory.MemoryCacheOptions())));
        var vendor = ListingVendorGate.Admit(Guid.NewGuid(), "بائِع", 1).Vendor!;
        var saves = FailSaves(w.Docs, failAt: 1, failures: 1);

        var result = await surface.SaveTokenAsync(Slug, vendor, "RT-pasted-5e5e", Inbound);

        output.WriteLine($"اللَصق: {result.Code ?? "ok"} · حِفظات: {saves()}");
        Assert.True(result.Ok, result.Code);
        Assert.Equal(3, saves());   // الخَتمُ المُتَعَثِّر · إعادَتُه · سِرُّ الوارِد
    }
}

/// <summary>مَخزَنٌ يُمَرِّرُ كُلَّ شَيءٍ إلى Postgres ويُفشِلُ أَوَّلَ <c>Failures</c> حِفظاتٍ لِجَلَساتِه — يُعطى لِخِدمَةِ المُزَوِّدينَ وَحدَها
/// فَيَتَعَثَّرُ خَتمُ الرَمزِ ولا يَتَعَثَّرُ سَطرُ الأَثَر.</summary>
internal class FailingSaveStore : DispatchProxy
{
    private object _target = null!;
    private Counter _counter = null!;

    internal sealed class Counter { public int Failures; public int Attempts; }

    public static IDocumentStore Wrap(IDocumentStore store, Counter counter) => Proxy<IDocumentStore>(store, counter);

    private static T Proxy<T>(object target, Counter counter) where T : class
    {
        var proxy = Create<T, FailingSaveStore>();
        var self = (FailingSaveStore)(object)proxy;
        self._target = target;
        self._counter = counter;
        return proxy;
    }

    protected override object? Invoke(MethodInfo? method, object?[]? args)
    {
        var name = method!.Name;
        if (name == "SaveChangesAsync")
        {
            Interlocked.Increment(ref _counter.Attempts);
            if (Interlocked.Decrement(ref _counter.Failures) >= 0)
                return Task.FromException(new InvalidOperationException("عُطلُ قاعِدَةٍ مَصنوع"));
        }

        object? result;
        try { result = method.Invoke(_target, args); }
        catch (TargetInvocationException e) { ExceptionDispatchInfo.Capture(e.InnerException!).Throw(); throw; }

        return name == "LightweightSession" && result is IDocumentSession session
            ? Proxy<IDocumentSession>(session, _counter)
            : result;
    }
}

// ═══ البُرهانُ الحَيّ — Postgres (‏WASAYEL_LIVE_PROOF=1 وConnectionStrings__Postgres) ═══════════════════════

[Collection(LiveProofCollection.Name)]
public class LiveVendorRegisterSealRetryProofTests(ITestOutputHelper output)
{
    private static bool Enabled
        => LiveDealConcurrencyProofTests.Enabled && !string.IsNullOrEmpty(LiveDealConcurrencyProofTests.ConnectionString);

    internal static async Task<(Exception? Error, bool EntrySealed, int SaveAttempts, bool LinkStashed, int Webhooks)> RegisterWithFailingSealsAsync(
        IDocumentStore store, string slug, Guid owner, int failures)
    {
        var counter = new FailingSaveStore.Counter { Failures = failures };
        var providers = new TenantProviderService(FailingSaveStore.Wrap(store, counter));
        var vault = DealShipTests.NewVault();
        var oto = new OtoRouteHandler();
        var options = Options.Create(new OtoOptions { Environment = OtoEnvironment.Staging, MarketplaceToken = "MKT-live" });
        var surface = new VendorShippingService(providers, vault,
            new OtoClient(new HttpClient(oto), options, new OtoTokenCache(), NullLogger<OtoClient>.Instance), options,
            new ACommerce.Templates.Customer.Marketplace.Services.Audit.AuditWriter(store),
            new ACommerce.Templates.Customer.Marketplace.Services.Api.ApiKeyRevealStore(
                new Microsoft.Extensions.Caching.Memory.MemoryCache(new Microsoft.Extensions.Caching.Memory.MemoryCacheOptions())));

        var error = await Record.ExceptionAsync(() =>
            surface.RegisterAsync(slug, VendorShippingTests.Registrant(owner), VendorShippingTests.Form(), "https://wasayel.example/x"));
        var entry = (await new TenantProviderService(store).ReadVendorEntryAsync(slug, ProviderCapabilities.Delivery, owner)).Entry;
        var sealedToken = entry is not null && entry.Values.TryGetValue(VendorShippingSurface.RefreshField!, out var v)
            && v.Unseal(vault, VendorShippingSurface.AadFor(slug, VendorShippingSurface.RefreshField!, owner)) == "_refreshToken_";
        return (error, sealedToken, counter.Attempts, surface.TakeActivationLink(slug, owner) is not null, oto.CallsTo(OtoClient.WebhookPath));
    }

    internal static async Task CleanAsync(IDocumentStore store, string slug)
    {
        await using var s = store.LightweightSession(slug);
        foreach (var b in await s.Query<CapabilityBindingDocument>().ToListAsync()) s.Delete(b);
        foreach (var a in await s.Query<ACommerce.Templates.Customer.Marketplace.Services.Audit.AuditEntry>().ToListAsync()) s.Delete(a);
        await s.SaveChangesAsync();
    }

    /// <summary><b>قُلِبَ</b> (‏2026-10-13، G5 M3) — كانَ <c>Today_one_failed_seal_after_a_successful_register_leaves_no_entry_and_a_live_activation_link_on_Postgres</c>:
    /// حِفظٌ مُتَعَثِّرٌ مَرَّةً يُعادُ — الرَمزُ مَختومٌ في Postgres والوارِدُ مُسَجَّلٌ ورابِطُ التَفعيلِ قائِم.</summary>
    [Fact]
    public async Task One_failed_seal_after_a_successful_register_is_retried_and_the_token_is_sealed_on_Postgres()
    {
        if (!Enabled) return;

        await using var store = LiveDealConcurrencyProofTests.BuildStore();
        var slug = "vs-zz-r-" + Guid.NewGuid().ToString("N")[..8];
        try
        {
            var (error, sealedToken, attempts, link, webhooks) = await RegisterWithFailingSealsAsync(store, slug, Guid.NewGuid(), failures: 1);
            output.WriteLine($"الاستِثناء: {error?.GetType().Name ?? "لا"} · المَدخَل: {(sealedToken ? "مَختوم" : "لا")} · حِفظاتُ الخِدمَة: {attempts} · " +
                             $"رابِطُ التَفعيل: {(link ? "قائِم" : "لا")} · webhook: {webhooks}");
            Assert.Null(error);
            Assert.True(sealedToken);
            Assert.Equal(3, attempts);   // المُتَعَثِّر · إعادَتُه · سِرُّ الوارِد
            Assert.True(link);
            Assert.Equal(1, webhooks);
        }
        finally { await CleanAsync(store, slug); }
    }

    /// <summary><b>والباقي حَيّاً</b>: ثَلاثُ حِفظاتٍ مُتَعَثِّرَة — يَصعَدُ الاستِثناءُ بَعدَ الحَدّ، ولا مَدخَل، والرابِطُ قائِم (ADR-033 §٧‑ص‑٣).
    /// <para><b>وقُلِبَ بِاسمِه</b> (‏2026-10-29، قَرارُ المالِك د12 (١) «أ»؛ كانَ <c>Three_failed_seals_escape_after_the_bound_and_leave_no_entry_on_Postgres</c>): لا استِثناء،
    /// <b>والرابِطُ مَحجوب</b>، ومَدخَلٌ فَعّالٌ بِلا رَمزٍ في Postgres (الحِفظُ الرابِع) — لا رَمزَ مَختوم.</para></summary>
    [Fact]
    public async Task Three_failed_seals_withhold_the_link_and_leave_a_tokenless_entry_on_Postgres()
    {
        if (!Enabled) return;

        await using var store = LiveDealConcurrencyProofTests.BuildStore();
        var slug = "vs-zz-r3-" + Guid.NewGuid().ToString("N")[..8];
        try
        {
            var owner = Guid.NewGuid();
            var (error, sealedToken, attempts, link, webhooks) = await RegisterWithFailingSealsAsync(store, slug, owner, failures: 3);
            output.WriteLine($"الاستِثناء: {error?.GetType().Name ?? "لا"} · المَدخَل: {(sealedToken ? "مَختوم" : "لا")} · حِفظاتُ الخِدمَة: {attempts} · " +
                             $"رابِطُ التَفعيل: {(link ? "قائِم" : "لا")} · webhook: {webhooks}");
            Assert.Null(error);
            Assert.False(sealedToken);
            Assert.Equal(VendorShippingService.SealAttempts + 1, attempts);   // الثَلاثَةُ المُتَعَثِّرَة · مَدخَلُ الضَياع
            Assert.False(link);
            Assert.Equal(0, webhooks);
            var entry = (await new TenantProviderService(store).ReadVendorEntryAsync(slug, ProviderCapabilities.Delivery, owner)).Entry;
            Assert.True(entry is { IsActive: true } && entry.Values.Count == 0, "مَدخَلُ الضَياعِ لَم يُكتَب فَعّالاً بِلا رَمز.");
        }
        finally { await CleanAsync(store, slug); }
    }

    /// <summary><b>و«أَعِدِ المُحاوَلَة» حَيّاً</b> (‏2026-10-29، مُراجَعَةُ تَيّارِ S4 الأولى — إتمامُ قَرارِ المالِك د12 (١) «أ»): ثَلاثُ حِفظاتٍ مُتَعَثِّرَةٍ تَترُكُ مَدخَلَ الضَياع
    /// (العَرضُ <c>TokenLost</c>)، ثُمَّ الإعادَةُ عَلى الخِدمَةِ نَفسِها وقَد عادَت القاعِدَة: نِداءُ «Register» ثانٍ، والرَمزُ الجَديدُ مَختومٌ في Postgres فَوقَ مَدخَلِ
    /// الضَياع، ورابِطُ تَفعيلِه في وِعاءِ العَرض.</summary>
    [Fact]
    public async Task A_retry_on_the_lost_token_entry_registers_again_and_seals_the_new_token_on_Postgres()
    {
        if (!Enabled) return;

        await using var store = LiveDealConcurrencyProofTests.BuildStore();
        var slug = "vs-zz-rr-" + Guid.NewGuid().ToString("N")[..8];
        try
        {
            var owner = Guid.NewGuid();
            var counter = new FailingSaveStore.Counter { Failures = VendorShippingService.SealAttempts };
            var vault = DealShipTests.NewVault();
            var oto = new OtoRouteHandler();
            var options = Options.Create(new OtoOptions { Environment = OtoEnvironment.Staging, MarketplaceToken = "MKT-live" });
            var surface = new VendorShippingService(new TenantProviderService(FailingSaveStore.Wrap(store, counter)), vault,
                new OtoClient(new HttpClient(oto), options, new OtoTokenCache(), NullLogger<OtoClient>.Instance), options,
                new ACommerce.Templates.Customer.Marketplace.Services.Audit.AuditWriter(store),
                new ACommerce.Templates.Customer.Marketplace.Services.Api.ApiKeyRevealStore(
                    new Microsoft.Extensions.Caching.Memory.MemoryCache(new Microsoft.Extensions.Caching.Memory.MemoryCacheOptions())));

            var lost = await surface.RegisterAsync(slug, VendorShippingTests.Registrant(owner), VendorShippingTests.Form(), "https://wasayel.example/x");
            var view = await surface.ViewAsync(slug, owner);
            var retry = await surface.RegisterAsync(slug, VendorShippingTests.Registrant(owner), VendorShippingTests.Form(), "https://wasayel.example/x");
            var entry = (await new TenantProviderService(store).ReadVendorEntryAsync(slug, ProviderCapabilities.Delivery, owner)).Entry;
            var token = entry is not null && entry.Values.TryGetValue(VendorShippingSurface.RefreshField!, out var v)
                ? v.Unseal(vault, VendorShippingSurface.AadFor(slug, VendorShippingSurface.RefreshField!, owner))
                : null;
            var link = surface.TakeActivationLink(slug, owner);
            output.WriteLine($"الأولى: {lost.Code} · العَرض: ضاع={view?.TokenLost} · الإعادَة: {retry.Code ?? "ok"} · Register: {oto.CallsTo(OtoClient.RegisterPath)} · " +
                             $"الرَمز: {(token is null ? "لا" : "مَختوم")} · رابِطُ التَفعيل: {(link is null ? "لا" : "قائِم")}");

            Assert.Equal(VendorShippingService.RegisterTokenLost, lost.Code);
            Assert.True(view is { TokenUnreadable: true, TokenLost: true });
            Assert.True(retry.Ok, retry.Code);
            Assert.Equal(2, oto.CallsTo(OtoClient.RegisterPath));
            Assert.Equal("_refreshToken_", token);
            Assert.NotNull(link);
        }
        finally { await CleanAsync(store, slug); }
    }

    /// <summary>وإن رَفَضَت القاعِدَةُ مَدخَلَ الضَياعِ أَيضاً (‏2026-10-29، د12 (١) «أ»): لا استِثناء، ولا رابِط، <b>ولا مَدخَلَ في Postgres</b> — فَلا بابَ
    /// لَصقٍ يُرسَمُ بِلا ما يُفتَحُ بِه، والتَسجيلُ التالي يَفتَحُ حِساباً عِندَ OTO كَما كانَ قَبلَ القَرار (باقٍ مُعلَنٌ في ADR-033 §٧‑ش البَند ٦).</summary>
    [Fact]
    public async Task Four_failed_saves_withhold_the_link_and_leave_no_entry_on_Postgres()
    {
        if (!Enabled) return;

        await using var store = LiveDealConcurrencyProofTests.BuildStore();
        var slug = "vs-zz-r4-" + Guid.NewGuid().ToString("N")[..8];
        try
        {
            var owner = Guid.NewGuid();
            var (error, sealedToken, attempts, link, webhooks) = await RegisterWithFailingSealsAsync(store, slug, owner, failures: VendorShippingService.SealAttempts + 1);
            var entry = (await new TenantProviderService(store).ReadVendorEntryAsync(slug, ProviderCapabilities.Delivery, owner)).Entry;
            output.WriteLine($"الاستِثناء: {error?.GetType().Name ?? "لا"} · المَدخَل: {(entry is null ? "لا" : "قائِم")} · حِفظاتُ الخِدمَة: {attempts} · " +
                             $"رابِطُ التَفعيل: {(link ? "قائِم" : "لا")} · webhook: {webhooks}");
            Assert.Null(error);
            Assert.False(sealedToken);
            Assert.Null(entry);
            Assert.Equal(VendorShippingService.SealAttempts + 1, attempts);
            Assert.False(link);
            Assert.Equal(0, webhooks);
        }
        finally { await CleanAsync(store, slug); }
    }
}
