# تطبيق وسايل لنظام أندرويد

تطبيق أندرويد أصلي (Java) لواجهة وكيل الذكاء الاصطناعي: الدخول عبر Google أو رمز التحقق، الموافقة على الشروط، محادثة الوكيل مع تطبيق/رفض الأدوات، معاينة صفحات المتجر داخل التطبيق، الإعدادات السريعة للهوية، والباقات والاشتراك عبر Google Play Billing.

- الحزمة: `com.wasayel.app`
- أقل إصدار مدعوم: Android 7.0 (API 24) — الهدف API 35
- الخادم الافتراضي: `https://wasayel.com` (قابل للتغيير عند البناء بـ `-PwasayelApiBase=...`)
- التطبيق لا يخزّن أي مفاتيح سرية؛ يتحقق الخادم من رمز Google Play ومن رمز هوية Google.

## البناء محلياً

```bash
export JAVA_HOME="$HOME/.wasayel/tools/jdk17/Contents/Home"
export ANDROID_HOME="$HOME/Library/Android/sdk"
cd android
./gradlew assembleDebug --no-daemon
```

الناتج: `android/app/build/outputs/apk/debug/app-debug.apk`

للبناء للإنتاج (AAB) مع مفتاح توقيعك (المتغيرات لا تُرفع للمستودع):

```bash
export WASAYEL_KEYSTORE_PATH=/path/to/upload-keystore.jks
export WASAYEL_KEYSTORE_PASSWORD=...
export WASAYEL_KEY_ALIAS=...
export WASAYEL_KEY_PASSWORD=...
./gradlew bundleRelease --no-daemon
```

الناتج: `android/app/build/outputs/bundle/release/app-release.aab`

## تفعيل الدخول عبر Google

1. في Google Cloud Console أنشئ OAuth 2.0 Client ID من نوع **Android**:
   - Package name: `com.wasayel.app`
   - SHA-1: بصمة مفتاح التوقيع (مفتاح التصحيح للتجربة، ومفتاح رفع Play للإنتاج). أضف أيضاً بصمة **Play App Signing** بعد رفع أول AAB إلى Play Console (App integrity → App signing key certificate).
2. أنشئ OAuth 2.0 Client ID من نوع **Web application** (أو استخدم الموجود لويب الاستوديو).
3. اضبط بيئة الخادم:
   - `Auth__Google__ClientId` = معرّف عميل الويب (يُستخدم كـ Server Client ID في التطبيق وكـ audience للتحقق).
   - `Auth__Google__ClientSecret` = سره لتدفق ويب الاستوديو.
4. التطبيق يقرأ `client_id` العام من `GET /api/mobile/auth/google/config` ثم يفتح منتقي الحساب عبر Credential Manager، ويرسل `id_token` إلى `POST /api/mobile/auth/google`. الخادم يتحقق منه عبر Google ويعيد رمز جلسة Bearer مع الاسم والصورة.

## تفعيل Google Play Billing

1. في Play Console أنشئ الاشتراكات (Subscriptions) بالمعرّفات التالية، مع عرض شهري أساسي:
   - `wasayel_lite_monthly` → باقة lite
   - `wasayel_growth_monthly` → باقة growth
   - `wasayel_scale_monthly` → باقة scale
2. أنشئ Service Account في Google Cloud مع Play Developer API، وامنحه صلاحيات مالية/إدارة الطلبات في Play Console، ثم ضع ملف JSON في بيئة الخادم:
   - `GooglePlay__ServiceAccountJsonPath=/path/to/service-account.json` أو `GooglePlay__ServiceAccountJson=<json>`
   - `GooglePlay__PackageName=com.wasayel.app`
3. التطبيق يفتح نافذة Google Play للاشتراك باستخدام `obfuscatedAccountId = play_account_id` القادم من `/api/mobile/me`، ثم يرسل `purchase_token` و`product_id` إلى `POST /api/mobile/billing/play/verify`. الخادم يتحقق من الاشتراك وحالته وتاريخ انتهائه وربطه بالحساب ثم يفعّل الباقة ويسجل التدقيق. لا يمنح التطبيق أي استحقاق من تلقاء نفسه.

## واجهات الجوال

كل المسارات تحت `/api/mobile`:

- `POST /api/mobile/auth/send` و`POST /api/mobile/auth/verify` (رمز تحقق)
- `GET /api/mobile/auth/google/config` و`POST /api/mobile/auth/google` (دخول Google)
- `POST /api/mobile/consent/accept`
- `GET /api/mobile/me` و`GET /api/mobile/plans`
- `GET /api/mobile/stores` و`GET /api/mobile/stores/{slug}` و`POST /api/mobile/stores/{slug}/settings`
- `GET /api/mobile/agent/session` و`POST /api/mobile/agent/send|apply|reject|reset`
- `POST /api/mobile/billing/play/verify`

ما عدا مسارات الدخول العامة، كل مسار يتطلب `Authorization: Bearer <token>` ويعيد التحقق من صلاحية جلسة الاستوديو.
