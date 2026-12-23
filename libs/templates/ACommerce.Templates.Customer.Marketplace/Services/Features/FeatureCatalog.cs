using ACommerce.Platform.Providers;

namespace ACommerce.Templates.Customer.Marketplace.Services.Features;

public enum FeatureCardinality
{
    Single,
    PerOperation,
    Fanout
}

public sealed record FeatureProviderDefinition
{
    public string Slug { get; init; } = "";
    public string FeatureKey { get; init; } = "";
    public IReadOnlyDictionary<string, string?> Label { get; init; } = ProviderText.Empty;
    public IReadOnlyDictionary<string, string?> Description { get; init; } = ProviderText.Empty;
    public IReadOnlyList<ProviderFieldDefinition> Fields { get; init; } = [];
}

public sealed record FeatureDefinition
{
    public string Key { get; init; } = "";
    public IReadOnlyDictionary<string, string?> Label { get; init; } = ProviderText.Empty;
    public IReadOnlyDictionary<string, string?> Description { get; init; } = ProviderText.Empty;
    public FeatureCardinality Cardinality { get; init; }
    public bool ManagedCanonically { get; init; }
    public IReadOnlyList<FeatureProviderDefinition> Providers { get; init; } = [];
}

public static class FeatureKeys
{
    public const string Payments = "payments";
    public const string Shipping = "shipping";
    public const string Sms = "sms";
    public const string Email = "email";
    public const string Notifications = "notifications";
}

public static class FeatureProviderSlugs
{
    public const string ShippingStandard = "shipping_standard";
    public const string ShippingExpress = "shipping_express";
    public const string ShippingFreight = "shipping_freight";
    public const string SmsTwilioPrimary = "sms_twilio_primary";
    public const string SmsTwilioSecondary = "sms_twilio_secondary";
    public const string EmailBrevo = "email_brevo";
    public const string EmailSmtp = "email_smtp";
    public const string NotificationsEmail = "notifications_email";
    public const string NotificationsSms = "notifications_sms";
}

public static class FeatureCatalog
{
    private static IReadOnlyDictionary<string, string?> Ar(string value) =>
        new Dictionary<string, string?> { ["ar"] = value, ["en"] = null };

    private static IReadOnlyDictionary<string, string?> Both(string ar, string en) =>
        new Dictionary<string, string?> { ["ar"] = ar, ["en"] = en };

    private static ProviderFieldDefinition Field(
        string code, string labelAr, string labelEn, bool required = false,
        string kind = CredentialKinds.None, string? pattern = null) => new()
    {
        Code = code,
        Kind = kind,
        Label = Both(labelAr, labelEn),
        IsRequired = required,
        Pattern = pattern
    };

    private static readonly FeatureProviderDefinition[] ShippingProviders =
    [
        new()
        {
            Slug = FeatureProviderSlugs.ShippingStandard,
            FeatureKey = FeatureKeys.Shipping,
            Label = Both("شحن قياسي", "Standard shipping"),
            Description = Both("شركة شحن قياسية تُختار لكل عملية على حدة.", "A standard carrier selected per shipment."),
            Fields =
            [
                Field("carrier_name", "اسم شركة الشحن", "Carrier name", required: true),
                Field("account_number", "رقم الحساب لدى الشركة", "Carrier account number"),
                Field("support_phone", "هاتف الدعم للشحن", "Carrier support phone"),
            ]
        },
        new()
        {
            Slug = FeatureProviderSlugs.ShippingExpress,
            FeatureKey = FeatureKeys.Shipping,
            Label = Both("شحن سريع", "Express shipping"),
            Description = Both("شركة شحن سريعة تُختار لكل عملية على حدة.", "An express carrier selected per shipment."),
            Fields =
            [
                Field("carrier_name", "اسم شركة الشحن", "Carrier name", required: true),
                Field("account_number", "رقم الحساب لدى الشركة", "Carrier account number"),
                Field("support_phone", "هاتف الدعم للشحن", "Carrier support phone"),
            ]
        },
        new()
        {
            Slug = FeatureProviderSlugs.ShippingFreight,
            FeatureKey = FeatureKeys.Shipping,
            Label = Both("شحن ثقيل", "Freight shipping"),
            Description = Both("شركة شحن للشحنات الثقيلة تُختار لكل عملية على حدة.", "A freight carrier selected per shipment."),
            Fields =
            [
                Field("carrier_name", "اسم شركة الشحن", "Carrier name", required: true),
                Field("account_number", "رقم الحساب لدى الشركة", "Carrier account number"),
                Field("support_phone", "هاتف الدعم للشحن", "Carrier support phone"),
            ]
        }
    ];

    private static readonly FeatureProviderDefinition[] SmsProviders =
    [
        new()
        {
            Slug = FeatureProviderSlugs.SmsTwilioPrimary,
            FeatureKey = FeatureKeys.Sms,
            Label = Both("بوابة رسائل الجوال الأولى", "Primary SMS gateway"),
            Description = Both("إرسال رسائل SMS عبر Twilio، ويُشغَّل مع بقية المزودين في الوقت نفسه.", "Sends SMS through Twilio alongside every other active SMS provider."),
            Fields =
            [
                Field("account_sid", "Account SID", "Account SID", required: true),
                Field("auth_token", "Auth Token", "Auth Token", required: true, kind: CredentialKinds.SecretKey),
                Field("from_number", "رقم الإرسال", "From number", required: true),
            ]
        },
        new()
        {
            Slug = FeatureProviderSlugs.SmsTwilioSecondary,
            FeatureKey = FeatureKeys.Sms,
            Label = Both("بوابة رسائل الجوال الاحتياطية", "Secondary SMS gateway"),
            Description = Both("حساب Twilio ثانٍ يُرسل مع الأول في الوقت نفسه.", "A second Twilio account that sends alongside the primary."),
            Fields =
            [
                Field("account_sid", "Account SID", "Account SID", required: true),
                Field("auth_token", "Auth Token", "Auth Token", required: true, kind: CredentialKinds.SecretKey),
                Field("from_number", "رقم الإرسال", "From number", required: true),
            ]
        }
    ];

    private static readonly FeatureProviderDefinition[] EmailProviders =
    [
        new()
        {
            Slug = FeatureProviderSlugs.EmailBrevo,
            FeatureKey = FeatureKeys.Email,
            Label = Both("بريد عبر Brevo", "Email via Brevo"),
            Description = Both("إرسال البريد عبر واجهة Brevo HTTPS، ويُشغَّل مع بقية مزودي البريد.", "Sends email through Brevo HTTPS alongside other email providers."),
            Fields =
            [
                Field("api_key", "مفتاح API", "API key", required: true, kind: CredentialKinds.SecretKey),
                Field("from_email", "بريد المُرسِل", "From email", required: true),
                Field("from_name", "اسم المُرسِل", "From name"),
            ]
        },
        new()
        {
            Slug = FeatureProviderSlugs.EmailSmtp,
            FeatureKey = FeatureKeys.Email,
            Label = Both("بريد عبر SMTP", "Email via SMTP"),
            Description = Both("إرسال البريد عبر خادم SMTP قياسي، ويُشغَّل مع بقية مزودي البريد.", "Sends email through a standard SMTP server alongside other email providers."),
            Fields =
            [
                Field("host", "مضيف SMTP", "SMTP host", required: true),
                Field("port", "منفذ SMTP", "SMTP port", pattern: "^[0-9]{2,5}$"),
                Field("username", "اسم المستخدم", "Username"),
                Field("password", "كلمة مرور SMTP", "SMTP password", kind: CredentialKinds.SecretKey),
                Field("from_email", "بريد المُرسِل", "From email", required: true),
                Field("from_name", "اسم المُرسِل", "From name"),
            ]
        }
    ];

    private static readonly FeatureProviderDefinition[] NotificationProviders =
    [
        new()
        {
            Slug = FeatureProviderSlugs.NotificationsEmail,
            FeatureKey = FeatureKeys.Notifications,
            Label = Both("قناة البريد للإشعارات", "Email notification channel"),
            Description = Both("يوجّه الإشعارات إلى كل مزودي البريد المفعّلين.", "Routes notifications to every active email provider."),
            Fields = []
        },
        new()
        {
            Slug = FeatureProviderSlugs.NotificationsSms,
            FeatureKey = FeatureKeys.Notifications,
            Label = Both("قناة الجوال للإشعارات", "SMS notification channel"),
            Description = Both("يوجّه الإشعارات إلى كل مزودي رسائل الجوال المفعّلين.", "Routes notifications to every active SMS provider."),
            Fields = []
        }
    ];

    public static readonly IReadOnlyList<FeatureDefinition> All =
    [
        new()
        {
            Key = FeatureKeys.Payments,
            Label = Both("بوابة الدفع", "Payment gateway"),
            Description = Both("مزود دفع واحد فقط فعال لكل متجر.", "Exactly one active payment provider per store."),
            Cardinality = FeatureCardinality.Single,
            ManagedCanonically = true,
            Providers = []
        },
        new()
        {
            Key = FeatureKeys.Shipping,
            Label = Both("الشحن والتوصيل", "Shipping and delivery"),
            Description = Both("يمكن ربط عدة شركات شحن، وكل عملية شحن تختار شركة واحدة.", "Multiple carriers can be configured; each shipment uses one carrier."),
            Cardinality = FeatureCardinality.PerOperation,
            Providers = ShippingProviders
        },
        new()
        {
            Key = FeatureKeys.Sms,
            Label = Both("رسائل الجوال", "SMS"),
            Description = Both("يمكن تشغيل عدة مزودي SMS معاً لكل رسالة.", "Multiple SMS providers can run together for each message."),
            Cardinality = FeatureCardinality.Fanout,
            Providers = SmsProviders
        },
        new()
        {
            Key = FeatureKeys.Email,
            Label = Both("رسائل البريد", "Email"),
            Description = Both("يمكن تشغيل عدة مزودي بريد معاً لكل رسالة.", "Multiple email providers can run together for each message."),
            Cardinality = FeatureCardinality.Fanout,
            Providers = EmailProviders
        },
        new()
        {
            Key = FeatureKeys.Notifications,
            Label = Both("الإشعارات", "Notifications"),
            Description = Both("يمكن تشغيل عدة قنوات إشعارات معاً.", "Multiple notification channels can run together."),
            Cardinality = FeatureCardinality.Fanout,
            Providers = NotificationProviders
        }
    ];

    public static readonly IReadOnlyList<string> AllKeys = All.Select(f => f.Key).ToArray();

    public static readonly IReadOnlyList<string> ConfigurableKeys =
        All.Where(f => !f.ManagedCanonically).Select(f => f.Key).ToArray();

    public static readonly IReadOnlyList<string> AllProviderSlugs =
        All.SelectMany(f => f.Providers).Select(p => p.Slug).Distinct(StringComparer.Ordinal).ToArray();

    public static FeatureDefinition? Find(string? key)
        => string.IsNullOrWhiteSpace(key) ? null
         : All.FirstOrDefault(f => string.Equals(f.Key, key, StringComparison.Ordinal));

    public static FeatureProviderDefinition? FindProvider(string? featureKey, string? providerSlug)
    {
        var f = Find(featureKey);
        if (f is null || string.IsNullOrWhiteSpace(providerSlug)) return null;
        return f.Providers.FirstOrDefault(p => string.Equals(p.Slug, providerSlug, StringComparison.Ordinal));
    }

    public static IReadOnlyList<FeatureProviderDefinition> ProvidersFor(string featureKey)
        => Find(featureKey)?.Providers ?? [];
}
