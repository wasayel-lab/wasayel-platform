using System.Text.RegularExpressions;
using ACommerce.Templates.Customer.Marketplace.Services.Incubator;
using Xunit;
using Xunit.Abstractions;

namespace ACommerce.Platform.Tests;

// ═══ «التكاملات الجاهزة» في مَرجِعِ القُدُراتِ تَعِدُ المُحَلِّلَ بِثَلاثَةٍ لا يَحمِلُها الكود — تَوصيفُ «اليَوم» ═══
//
// قَرارُ المالِك د21 (+د48) (‏2026-10-29): «تُحذف من «التكاملات الجاهزة» كل ما لا يحمله الكود: الفوترة الإلكترونيّة ZATCA، وسطر «منصّة إيجار /
// REGA»، و«وضمانه» في سطر تحصيل الدفع؛ وسطر الرسائل عبر Unifonic/Taqnyat يُستبدل بالمدمج فعلًا: Twilio لرسائل رمز الدخول وحدها. ويُضاف إلى
// «المحدوديات» سطر صادق». **قَبلَ التَبديل** (القاعِدَة ٣) يُثَبَّتُ ما يَبلُغُ مُوَجِّهَ التَحليلِ اليَوم مِن المَورِدِ المُضَمَّنِ بِعَينِه
// (`SaudiDataProvider.CapabilitiesMarkdown`) — والطَرَفُ المُقابِل: صِفرُ ذِكرٍ لِـTaqnyat وZATCA وREGA في كودِ `libs`/`apps`
// (التَعليقاتُ مَنزوعَة، ومُجَلَّدُ `Data/` الَّذي يَحمِلُ المَرجِعَ مُستَثنى)، والمَدمَجُ لِلرَسائِلِ `TwilioSmsChannel`. صَفُّ «Today_» يُقلَبُ
// بِاسمِه في كوميتِ التَبديل، وصَفّا الكودِ يَبقَيانِ بِلا تَعديلِ حَرف.
// ‏2026-12-25: Unifonic صارَ مَدمَجاً فِعلاً (FeatureCatalog + FeatureDispatchService + ProviderNames) — الحارِسُ أُبعِدَ عَنهُ وَحدَه
// وَبَقِيَ عَلى Taqnyat/ZATCA/REGA، وَأُضيفَ اختبارٌ يُثبِتُ التَوصيلَ الحَقيقيَّ لِـUnifonic.
public class CapabilitiesIntegrationsCharacterizationTests(ITestOutputHelper output)
{
    internal const string UnifonicLineOld = "- **Unifonic / Taqnyat**: رسائل OTP والإشعارات.";
    internal const string ZatcaLineOld = "- **ZATCA**: الفوترة الإلكترونية (فاتورة) — متاح كتكامل.";
    internal const string RegaLineOld = "- **منصة إيجار / REGA**: للقطاع العقاري.";
    internal const string ClassifiedsContraLineOld = "- **متى لا يُستخدم**: تحتاج تحصيل الدفع وضمانه داخل المنصة (استخدم marketplace).";

    internal static string[] CapabilityLines() => new SaudiDataProvider().CapabilitiesMarkdown.Replace("\r\n", "\n").Split('\n');

    private static readonly Regex Promised = new(@"\b(Taqnyat|ZATCA|REGA)\b", RegexOptions.Compiled);

    /// <summary>كُلُّ ذِكرٍ لِلأَسماءِ غَيرِ المُنَفَّذَةِ في كودِ <c>libs</c> و<c>apps</c> — بِلا تَعليقاتٍ، وبِلا <c>Data/</c> ولا <c>bin</c>/<c>obj</c>.</summary>
    internal static IReadOnlyList<string> PromisedNamesInCode(out int scanned)
    {
        var hits = new List<string>();
        scanned = 0;
        foreach (var root in new[] { "libs", "apps" })
            foreach (var f in Directory.EnumerateFiles(Path.Combine(ThemeZeroEquivalenceTests.RepoRoot, root), "*.*", SearchOption.AllDirectories))
            {
                var sep = Path.DirectorySeparatorChar;
                if (f.Contains($"{sep}bin{sep}") || f.Contains($"{sep}obj{sep}") || f.Contains($"{sep}Data{sep}")) continue;
                if (!(f.EndsWith(".cs") || f.EndsWith(".razor") || f.EndsWith(".json"))) continue;
                scanned++;
                var text = File.ReadAllText(f);
                if (!f.EndsWith(".json")) text = WriteEndpointGuardTests.StripComments(WriteEndpointGuardTests.StripMarkupComments(text));
                foreach (Match m in Promised.Matches(text))
                    hits.Add($"{Path.GetRelativePath(ThemeZeroEquivalenceTests.RepoRoot, f)}: {m.Value}");
            }
        return hits;
    }

    [Fact]
    public void No_code_outside_the_reference_carries_taqnyat_zatca_or_rega()
    {
        var hits = PromisedNamesInCode(out var scanned);
        output.WriteLine($"مِلَفّاتٌ مَفحوصَة: {scanned} · ذِكرٌ في الكود: {hits.Count}");
        Assert.True(scanned > 500, $"أَداةٌ عَمياء: {scanned} مِلَفّاً.");
        Assert.Empty(hits);
    }

    [Fact]
    public void Unifonic_is_an_integrated_sms_feature_provider_with_real_dispatch()
    {
        var provider = ACommerce.Modules.Capabilities.FeatureCatalog.FindProvider(
            ACommerce.Modules.Capabilities.FeatureKeys.Sms,
            ACommerce.Modules.Capabilities.FeatureProviderSlugs.SmsUnifonic);
        Assert.NotNull(provider);
        Assert.Equal("unifonic", ACommerce.Platform.Shared.Metering.ProviderNames.Unifonic);
        var dispatch = UpgradePromptPriceTests.Code(
            "libs", "templates", "ACommerce.Templates.Customer.Marketplace",
            "Services", "Features", "FeatureDispatchService.cs");
        Assert.Contains("case FeatureProviderSlugs.SmsUnifonic:", dispatch, StringComparison.Ordinal);
        Assert.Contains("SendUnifonicAsync", dispatch, StringComparison.Ordinal);
        Assert.Contains("https://el.cloud.unifonic.com/rest/SMS/messages", dispatch, StringComparison.Ordinal);
    }

    [Fact]
    public void The_integrated_sms_channel_is_twilio_for_the_sign_in_code()
    {
        var twilio = UpgradePromptPriceTests.Code("libs", "kits", "Auth", "ACommerce.Kit.Auth.Providers.Twilio", "TwilioSmsChannel.cs");
        Assert.Contains("class TwilioSmsChannel : IOtpChannel", twilio, StringComparison.Ordinal);
        Assert.Contains("public string ChannelName => \"Twilio\";", twilio, StringComparison.Ordinal);
    }

    /// <summary><b>قُلِبَ «Today_» بِاسمِه (‏2026-10-29، كوميتُ التَبديل)</b> — كانَ
    /// <c>Today_the_integrations_list_promises_zatca_rega_and_unifonic_and_the_classifieds_line_a_payment_guarantee</c> (‏<c>554debf</c>): الأَسطُرُ
    /// الأَربَعَةُ حاضِرَة، ولا Twilio ولا سَطرَ مَحدودِيَّة. والآن الأَربَعَةُ غائِبَة، والمَدمَجُ يُسَمّى بِحَرفِه، والمَحدودِيَّةُ تُقال.</summary>
    [Fact]
    public void The_integrations_list_names_only_what_the_code_carries_and_the_limits_say_the_rest()
    {
        var lines = CapabilityLines();
        output.WriteLine($"أَسطُرُ المَرجِع: {lines.Length}");
        Assert.DoesNotContain(UnifonicLineOld, lines);
        Assert.DoesNotContain(ZatcaLineOld, lines);
        Assert.DoesNotContain(RegaLineOld, lines);
        Assert.DoesNotContain(ClassifiedsContraLineOld, lines);
        Assert.DoesNotContain(lines, l => Regex.IsMatch(l, @"\b(Unifonic|Taqnyat|ZATCA|REGA)\b") || l.Contains("وضمانه", StringComparison.Ordinal));
        Assert.Contains("- **Twilio**: رسائل رمز الدخول (OTP) وحدها.", lines);
        Assert.Contains("- **متى لا يُستخدم**: تحتاج تحصيل الدفع داخل المنصة (استخدم marketplace).", lines);
        var limits = Array.IndexOf(lines, "## المحدوديات (صراحة مع العميل)");
        var limitLine = Array.IndexOf(lines, "- الفوترة الإلكترونية والربط بمنصة إيجار غير مدمجَين — يتولاهما صاحب المتجر بأدواته.");
        Assert.True(limits > 0 && limitLine > limits, "سَطرُ المَحدودِيَّةِ لَيسَ تَحتَ «المحدوديات».");
    }
}
