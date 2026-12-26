using System.Net;
using System.Text;

namespace ACommerce.Kit.Auth;

/// <summary>
/// قَوائِبُ البَريدِ المُشتَرَكَة — هُوِيَّةُ وَسايِل البَصَرِيَّةُ في صُندوقِ البَريد:
/// تَخطيطٌ جَدوَلِيٌّ يَعمَلُ في كُلِّ عَميلِ بَريد، عَرَبِيٌّ RTL، مُتَجاوِبٌ عَلى الجَوّال،
/// ومُتَوافِقٌ مَعَ الوَضعِ اللَيلِيّ. كُلُّ نَصٍّ ديناميكيٍّ يُرمَّزُ قَبلَ إدخالِه.
/// </summary>
public static class EmailLayout
{
    public const string BrandName = "وسايل";
    private const string Green = "#198754";
    private const string GreenDark = "#0F5132";
    private const string GreenInk = "#0a3522";
    private const string GreenSoft = "#ecfdf3";
    private const string GreenLine = "#d1fae5";
    private const string Accent = "#E8833A";
    private const string Ink = "#14231b";
    private const string Muted = "#5f6f65";
    private const string Page = "#eef3ef";
    private const string Border = "#dbe6df";

    public static string OtpHtml(string code)
    {
        var safeCode = Html(code);
        var body = $$"""
            <p style="margin:0 0 8px;font-size:13px;font-weight:700;color:{{Green}};letter-spacing:.02em;">رمز تحقق لمرة واحدة</p>
            <h1 style="margin:0 0 14px;font-size:24px;line-height:1.35;font-weight:800;color:{{GreenDark}};">رَمز التَّحَقُّق الخاصّ بِك</h1>
            <p style="margin:0 0 22px;font-size:15px;line-height:1.8;color:{{Ink}};">استخدم الرمز التالي لإكمال تسجيل الدخول إلى حسابك في وَسايِل. لا تشارك هذا الرمز مع أي شخص.</p>
            <table role="presentation" width="100%" cellpadding="0" cellspacing="0" border="0" style="margin:0 0 22px;">
              <tr>
                <td align="center" style="background:{{GreenSoft}};border:1px solid {{GreenLine}};border-radius:16px;padding:22px 14px;">
                  <div style="font-size:12px;color:{{Muted}};margin:0 0 8px;">الرمز</div>
                  <div style="font-family:'Courier New',Consolas,monospace;font-size:36px;line-height:1.2;font-weight:800;letter-spacing:.28em;direction:ltr;color:{{GreenDark}};mso-line-height-rule:exactly;">{{safeCode}}</div>
                  <div style="font-size:12px;color:{{Muted}};margin:10px 0 0;">صالِح لِعَشر دَقائِق فقط</div>
                </td>
              </tr>
            </table>
            <table role="presentation" width="100%" cellpadding="0" cellspacing="0" border="0" style="margin:0;">
              <tr>
                <td style="background:#fff8f1;border-right:4px solid {{Accent}};border-radius:12px;padding:14px 16px;font-size:13px;line-height:1.75;color:#6b4a2f;">
                  إن لَم تَطلُب هذا الرمز فَتَجاهَل هذِه الرِّسالَة؛ حسابك آمن ولن يتغير شيء.
                </td>
              </tr>
            </table>
            """;
        return Wrap("رَمز التَّحَقُّق — وَسايِل", "رَمز التَّحَقُّق الخاصّ بِك — صالِح لِعَشر دَقائِق", body);
    }

    public static string NoticeHtml(string subject, string text)
    {
        var content = new StringBuilder();
        content.Append("<p style=\"margin:0 0 8px;font-size:13px;font-weight:700;color:")
            .Append(Green)
            .Append(";letter-spacing:.02em;\">إشعار من وَسايِل</p>");
        content.Append("<h1 style=\"margin:0 0 18px;font-size:22px;line-height:1.5;font-weight:800;color:")
            .Append(GreenDark)
            .Append(";\">")
            .Append(Html(subject))
            .Append("</h1>");

        var lines = (text ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var paragraph = new List<string>();

        void FlushParagraph()
        {
            if (paragraph.Count == 0) return;
            content.Append("<p style=\"margin:0 0 16px;font-size:15px;line-height:1.9;color:")
                .Append(Ink)
                .Append(";\">")
                .Append(string.Join("<br />", paragraph.Select(Html)))
                .Append("</p>");
            paragraph.Clear();
        }

        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line.Length == 0)
            {
                FlushParagraph();
                continue;
            }

            if (IsHttpUrl(line, out var uri))
            {
                FlushParagraph();
                var href = Html(uri.AbsoluteUri);
                content.Append("<table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" border=\"0\" style=\"margin:6px 0 20px;\"><tr><td style=\"border-radius:12px;background:")
                    .Append(Green)
                    .Append(";\"><a href=\"")
                    .Append(href)
                    .Append("\" target=\"_blank\" style=\"display:inline-block;padding:12px 26px;font-size:15px;font-weight:700;color:#ffffff;text-decoration:none;border-radius:12px;\">فتح الرابط</a></td></tr></table>");
                content.Append("<p style=\"margin:0 0 16px;font-size:12px;line-height:1.7;color:")
                    .Append(Muted)
                    .Append(";word-break:break-all;\">أو انسخ الرابط التالي في المتصفح:<br /><a href=\"")
                    .Append(href)
                    .Append("\" target=\"_blank\" style=\"color:")
                    .Append(Green)
                    .Append(";text-decoration:underline;\">")
                    .Append(href)
                    .Append("</a></p>");
                continue;
            }

            paragraph.Add(line);
        }
        FlushParagraph();

        return Wrap(subject, subject, content.ToString());
    }

    private static string Wrap(string title, string preheader, string bodyHtml)
    {
        var safeTitle = Html(title);
        var safePreheader = Html(preheader);
        return $$"""
            <!DOCTYPE html>
            <html lang="ar" dir="rtl" xmlns="http://www.w3.org/1999/xhtml">
            <head>
              <meta charset="utf-8" />
              <meta name="viewport" content="width=device-width, initial-scale=1" />
              <meta name="x-apple-disable-message-reformatting" />
              <meta name="color-scheme" content="light" />
              <title>{{safeTitle}}</title>
              <style>
                @media (max-width: 620px) {
                  .ws-page { padding: 14px 8px !important; }
                  .ws-card-body { padding: 24px 20px !important; }
                  .ws-brand { font-size: 22px !important; }
                  .ws-code { font-size: 30px !important; letter-spacing: .2em !important; }
                }
              </style>
            </head>
            <body style="margin:0;padding:0;background:{{Page}};color:{{Ink}};font-family:'Cairo','Segoe UI',Tahoma,Arial,sans-serif;direction:rtl;text-align:right;-webkit-text-size-adjust:100%;">
              <div style="display:none;font-size:1px;line-height:1px;max-height:0;max-width:0;opacity:0;overflow:hidden;mso-hide:all;">{{safePreheader}}</div>
              <table role="presentation" width="100%" cellpadding="0" cellspacing="0" border="0" style="background:{{Page}};">
                <tr>
                  <td align="center" class="ws-page" style="padding:28px 16px;">
                    <table role="presentation" width="600" cellpadding="0" cellspacing="0" border="0" style="width:100%;max-width:600px;">
                      <tr>
                        <td style="padding:0 4px 18px;">
                          <table role="presentation" width="100%" cellpadding="0" cellspacing="0" border="0">
                            <tr>
                              <td align="right" valign="middle">
                                <div class="ws-brand" style="font-size:26px;line-height:1.2;font-weight:800;color:{{GreenDark}};">{{BrandName}}</div>
                                <div style="font-size:12px;line-height:1.5;color:{{Muted}};margin-top:2px;">منصة إنشاء وتشغيل المتاجر الذكية</div>
                              </td>
                              <td align="left" valign="middle">
                                <span style="display:inline-block;padding:6px 12px;border-radius:999px;background:{{GreenSoft}};border:1px solid {{GreenLine}};color:{{GreenDark}};font-size:11px;font-weight:700;">بريد رسمي</span>
                              </td>
                            </tr>
                          </table>
                        </td>
                      </tr>
                      <tr>
                        <td style="background:#ffffff;border:1px solid {{Border}};border-radius:20px;overflow:hidden;">
                          <table role="presentation" width="100%" cellpadding="0" cellspacing="0" border="0">
                            <tr>
                              <td style="height:5px;line-height:5px;font-size:0;background:{{Green}};">&nbsp;</td>
                            </tr>
                          </table>
                          <div class="ws-card-body" style="padding:32px 30px 30px;">
                            {{bodyHtml}}
                          </div>
                        </td>
                      </tr>
                      <tr>
                        <td style="padding:18px 8px 0;text-align:center;">
                          <p style="margin:0 0 6px;font-size:12px;line-height:1.7;color:{{Muted}};">هذه رسالة آلية من منصة {{BrandName}} — يرجى عدم الرد عليها.</p>
                          <p style="margin:0;font-size:12px;line-height:1.7;color:{{Muted}};">
                            <a href="https://wasayel.com" target="_blank" style="color:{{GreenDark}};font-weight:700;text-decoration:none;">wasayel.com</a>
                          </p>
                        </td>
                      </tr>
                    </table>
                  </td>
                </tr>
              </table>
            </body>
            </html>
            """;
    }

    private static bool IsHttpUrl(string value, out Uri uri)
    {
        if (Uri.TryCreate(value, UriKind.Absolute, out var parsed)
            && (parsed.Scheme == Uri.UriSchemeHttps || parsed.Scheme == Uri.UriSchemeHttp)
            && !string.IsNullOrWhiteSpace(parsed.Host))
        {
            uri = parsed;
            return true;
        }
        uri = null!;
        return false;
    }

    private static string Html(string? value) => WebUtility.HtmlEncode(value ?? "");
}
