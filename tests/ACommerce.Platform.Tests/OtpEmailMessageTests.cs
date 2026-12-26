using ACommerce.Kit.Auth;
using ACommerce.Platform.I18n;
using Xunit;

namespace ACommerce.Platform.Tests;

// ═══ نَصُّ رِسالَةِ الرَمز — تَثبيتٌ بايتِيّ قَبلَ أَن يَنسَخَه نَقلٌ ثانٍ ══
//
// القاعِدَة ٣: قَبلَ نَقلِ سُلوكٍ مِن مَوضِعٍ إلى آخَر، يُثَبَّت السُلوكُ
// القائِمُ ويُخضَرّ ثُمَّ يُبَدَّل — والاختِبارُ يَبقى أَخضَرَ بِلا تَعديلِ
// حَرف. والقيَمُ أَدناه **مَنقولَةٌ حَرفِيّاً مِن `HEAD` قَبلَ الاستِخراج**
// (‏`git show HEAD:…/SmtpEmailChannel.cs`)، لا مُعادَ كِتابَتُها.
//
// **ولِماذا بايتِيّاً لا «يَبدو نَفسَه»**: النَصُّ عَرَبيٌّ **مُشَكَّل**،
// والتَشكيلُ يَسقُط صامِتاً في النَسخِ واللَصق — ولا يُرى في الـdiff ولا
// بِالعَين، ويُرى في صُندوقِ بَريدِ المُستَخدِمِ وَحدَه. (‏نَفسُ عِلَّةِ
// «كُلُّ دَفعَةِ تَرحيلٍ تُبرهَن بِمُقارَنَةٍ بايتِيَّة» في القاعِدَة ١١.)

public class OtpEmailMessageTests
{
    [Fact]
    public void TextBody_IsByteIdenticalToWhatSmtpSentBefore()
    {
        var code = "123456";
        var expected =
            $"رَمز التَّحَقُّق: {code}\nصالِح لِعَشر دَقائِق. إن لَم تَطلُبه فَتَجاهَل هذِه الرِّسالَة.";
        Assert.Equal(expected, OtpEmailMessage.Text("123456"));
    }

    [Fact]
    public void HtmlBody_IsTheBrandedRtlLayoutWithTheCodeAndNoRawInjection()
    {
        var html = OtpEmailMessage.Html("123456");
        Assert.Contains("dir=\"rtl\"", html);
        Assert.Contains("lang=\"ar\"", html);
        Assert.Contains("وسايل", html);
        Assert.Contains("123456", html);
        Assert.Contains("#198754", html);
        Assert.Contains("#0F5132", html);
        Assert.Contains("width=\"600\"", html);
        Assert.Contains("max-width:600px", html);
        Assert.Contains("direction:ltr", html);
        Assert.DoesNotContain("<script", html, StringComparison.OrdinalIgnoreCase);

        var hostile = OtpEmailMessage.Html("<b>90</b>");
        Assert.DoesNotContain("<b>90</b>", hostile);
        Assert.Contains("&lt;b&gt;90&lt;/b&gt;", hostile);
    }

    [Fact]
    public void NoticeHtml_EscapesEverything_AndTurnsBareLinksIntoButtons()
    {
        var html = EmailLayout.NoticeHtml("عنوان <خطر>", "سطر أول\n\nhttps://wasayel.com/studio?x=1&y=2\n<b>نص</b>");
        Assert.Contains("عنوان &lt;خطر&gt;", html);
        Assert.Contains("&lt;b&gt;نص&lt;/b&gt;", html);
        Assert.DoesNotContain("<b>نص</b>", html);
        Assert.Contains("href=\"https://wasayel.com/studio?x=1&amp;y=2\"", html);
        Assert.Contains("فتح الرابط", html);
        Assert.Contains("dir=\"rtl\"", html);
        Assert.Contains("وسايل", html);
    }

    /// <summary>والرَمزُ يَظهَر في الجِسمَين — وإلّا كانَت الرِسالَةُ
    /// سَليمَةَ الصيغَةِ وفارِغَةً مِن سَبَبِها.</summary>
    [Fact]
    public void BothBodies_CarryTheCode()
    {
        Assert.Contains("904517", OtpEmailMessage.Text("904517"));
        Assert.Contains("904517", OtpEmailMessage.Html("904517"));
    }

    /// <summary>مِفتاحُ العُنوانِ مَوجودٌ في القامُوسِ فِعلاً. مِفتاحٌ
    /// غائِبٌ يُرسِل رِسالَةً بِعُنوانٍ فارِغٍ أَو بِالمِفتاحِ نَفسِه —
    /// ويُقرَأ في صُندوقِ بَريدِ المُستَخدِمِ لا في اللوغ.</summary>
    [Fact]
    public void SubjectKey_ResolvesInTheArabicCatalogue()
    {
        Assert.Equal("auth.email.otp_subject", OtpEmailMessage.SubjectKey);
        var subject = LocaleCatalog.Text(LocaleCatalog.Arabic, OtpEmailMessage.SubjectKey);
        Assert.False(string.IsNullOrWhiteSpace(subject));
        Assert.NotEqual(OtpEmailMessage.SubjectKey, subject);
    }
}
