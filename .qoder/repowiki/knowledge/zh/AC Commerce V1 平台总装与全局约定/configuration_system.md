## 概览

ACCommerce V1 是一个基于 ASP.NET Core + Blazor Server 的多租户电商平台，其运行时配置体系建立在 .NET 标准 `IConfiguration` 之上，辅以自制的提供者（Provider）选择开关、多租户解析中间件和集中式宿主装配入口。核心文件集中在 `apps/V1.App/Program.cs` 以及 `libs/core/ACommerce.Platform.Hosting/HostingExtensions.cs`。

## 关键文件与包

- `apps/V1.App/Program.cs` — 应用唯一入口，构造 `WebApplicationBuilder`、注入各 Kit 程序集、注册服务与中间件。
- `apps/V1.App/appsettings.json` — 共享配置基线（连接串、`MultiTenancy.BaseDomain`、`Agent.*`、`Auth.Email.*`、`Logging`、`AllowedHosts`）。
- `apps/V1.App/appsettings.Development.json` — 开发环境覆盖层（日志级别、`Urls`）。
- `libs/core/ACommerce.Platform.Hosting/HostingExtensions.cs` — `PlatformHostBuilder` 与 `AddPlatformHost`，统一挂载 Serilog、Marten (PostgreSQL)、Wolverine、多租户中间件；通过 `builder.Configuration.GetConnectionString("Postgres")` 强制读取连接串，缺失即抛出 `InvalidOperationException`。
- `libs/core/ACommerce.Platform.MultiTenancy/TenantResolverMiddleware.cs` —— 按请求头/主机名解析 `ITenantContext`，配合 `MultiTenancy.BaseDomain` 做租户识别。
- `libs/core/ACommerce.Platform.Hosting/ForwardedHeadersPolicy.cs` — `ForwardedHeadersPolicy.FromConfiguration(builder.Configuration)` 决定 `X-Forwarded-*` 信任策略。
- `tools/ACommerce.Importer/appsettings.json` — 独立命令行工具的本地数据源/目标数据库连接串配置示例。
- `Directory.Packages.props` / `Directory.Build.props` — 顶层包版本与通用构建选项，避免在子工程重复声明。

## 架构与约定

### 1) 配置加载链路（标准 .NET 叠加）

- 默认顺序为 `appsettings.json` → 环境特定的 `appsettings.{EnvironmentName}.json` → 环境变量 → 命令行参数（ASP.NET Core 内置）。`launchSettings.json` 提供 `launchProfile` 的额外键（如端口），但不含敏感信息（密码在 gitignored 文件中说明）。
- 连接字符串一律通过 `GetConnectionString(name)` 访问；`HostingExtensions` 中若不存在 `Postgres` 名称则直接抛异常，这是**失败的快速失败**策略。

### 2) 结构体绑定 (`Options`) 模式

各 Kit 通过强类型 Options 类接收配置段，例如：

- `AddOtoShipping(builder.Configuration)` 读取 OTO 配送相关字段。
- `AddTwilioSmsChannel(opts => Configuration["Auth:Twilio"].Bind(opts))`、`AddSmtpEmailChannel(...)`、`AddBrevoEmailChannel(...)`、`AddNafathChannel(...)` 均先由 `Configuration` 读出一个 JSON 段再 `.Bind` 到对应 options 对象。
- `S3StorageSettings` 在 Program.cs 内通过逐字段 `builder.Configuration[...]` 传入端点、Bucket、AccessKeyId、SecretAccessKey、PublicBaseUrl。

### 3) “提供者选择表”驱动的动态装配

代码大量使用一个“配置决定 Provider 种类”的开关函数模式，而非硬编码分支：

- `AuthChannelSelection.Decide(kind, providerKey, isDev)` → 返回 `AuthChannelProvider`，再由 switch 调用 `AddTwilioSmsChannel` / `AddMockSmsChannel` / `AddSmtpEmailChannel` / `AddBrevoEmailChannel` / `AddMockEmailChannel` / `AddNafathChannel` / `AddMockNafathChannel`。
- `PaymentProviderSelection.ProviderKey` + `isDev` → `AddPaymentProvider(isDev, providerKey)`，同时支持显式的模拟计费 (`Payments__Provider=simulation`) 作为 ADR-025 规定的实验模式。
- `FileStorageSelection.EndpointKey/BucketKey/...` → `AddLocalFileStorage` 或 `AddS3FileStorage`（见注释中的 `FileStorageSelection.Decide` 命名）。

这些 key 常量位于各自 Kit 的 `*Selection` 类型中（如 `AuthChannelSelection.SmsProviderKey`、`PaymentProviderSelection.ProviderKey`、`FileStorageSelection.EndpointKey`），供 `Program.cs` 以安全的方式从 `builder.Configuration[...]` 读取。**约定：配置键值不写字符串字面量散落在各处。**

### 4) 失败关闭（Fail-Closed）生产约束

- 缺少密钥（如 `Payments__PayPal__ClientId` 等）时 Provider 不会注册，`PayPalGateway.IsConfigured` / `PaddleGateway.CanSell` 返回假，UI 隐藏按钮并给出拒绝响应。
- 非法的环境变量值（如 Paddle 的 `Environment` 非 `sandbox|live`）在此处抛出错误，**拒绝启动**。代码注释明确指出：拼写错误不应静默地导致按钮消失。
- 文档与代码双向校验：`docs/DEPLOY.md` 中登记了所有必填项；测试（如 `OtoDeployDocTests`）在 CI 中被要求与源码保持一致。

### 5) 安全敏感信息的来源约定

- **连接字符串**走 `ConnectionStrings`（来自 appsettings/环境变量/环境变量前缀）。
- **密钥/令牌**（`Auth:Email:Password`、`Auth:Nafath:*`、`Auth:Twilio:*`、`Agent:ApiKey`、`Payments:*` 系列）均以 JSON 键形式暴露给 `Configuration`，并通过 `Bind` 或逐字段取值进入选项对象。代码注释反复强调“no secret in code”——真实值应放在 `appsettings.Local.json`（已加 `.gitignore`）或由环境变量覆盖。
- `tools/ACommerce.Importer/appsettings.json` 顶部包含 `_comment` 提示，明确说明“将数据库连接串放这里（或放入 `appsettings.Local.json`，被 git 忽略）”，并且当前文件里还保留了占位的 SQL Server 实例地址与密码，说明此类文件属于模板性质而非生产机密载体。

### 6) 日志配置

- 默认 `Logging.LogLevel` 在 `appsettings.json` 中设为 `Information`，`Microsoft.AspNetCore` 为 `Warning`；`HostingExtensions.PlatformLogLevels` 再通过 Serilog 做 `MinimumLevel.Override("Microsoft.AspNetCore.Hosting", Warning)`，以降低无用的 `Request starting ... ?{querystring}` 输出。测试 `RealtimeSessionTokenTests` 依赖这一行为契约。

### 7) 多租户上下文对配置的影响

- `MultiTenancy.BaseDomain`（`appsettings.json` 中为空字符串）与 `TenantResolverMiddleware` 共同完成租户解析。Marten 通过 `AllDocumentsAreMultiTenanted()` 把 `tenant_id` 加入全部文档查询条件，仅 `SingleTenanted<T>()` 的几类文档（Tenant、TenantPlan、PlatformSettings、Subscription 记录等）豁免——因为它们必须在“尚未知道租户”的管道阶段可读写。

## 约束（来自实现的可验证规则）

1. **必须提供 `Postgres` 连接串**，否则 `AddPlatformHost` 抛 `InvalidOperationException`（`HostingExtensions.cs` 第 65 行左右）。
2. **所有外部通道（短信、邮件、Nafath、支付、文件存储）必须经由 `*Selection.Decide` 路由**；`Program.cs` 中直接注册硬编码通道的做法已被注释标记为已删除，且 ADR-018 要求“死代码删除”。
3. **认证通道在非开发环境禁止落空**：未声明任何通道等于“没有可用的 OTP 发送方式”，用户将无法重置密码——这是通过 `AuthChannelSelection.Decide(isDev)` 与字典文案组合实现的（见 `Program.cs` 中对 SMS/Email/Nafath 三个 switch 的统一处理）。
4. **`Environment` 类型的配置值必须枚举白名单内**（例如 Paddle 的 `Environment` 只能是 `sandbox` | `live`），非法值会在启动期抛错（见 `Program.cs` 中 Paddle 注册的注释）。
5. **配置文件组织遵循“共享基线 + 环境覆盖”**：`appsettings.json` 只放默认/共享值，`appsettings.Development.json` 覆盖差异；生产/凭据通过环境变量覆盖（`builder.Configuration[...]` 天然支持 `__` 分隔层级转环境变量）。
6. **新增配置项需同时更新 `docs/DEPLOY.md` 对应章节**——该约定由 `OtoDeployDocTests` 与 `verify-production-boot.sh` 之类的脚本在 CI 层面保障（代码注释中明确提及此断言）。
7. **包版本与公共构建选项集中在 `Directory.Packages.props` / `Directory.Build.props`**，子工程不得重复声明全局包版本，形成统一的 dependency 管理面（与配置管理同级的“集中定义”约定）。

## 小结

该仓库采用“ASP.NET Core 标准 `IConfiguration` + 强类型 Options + 静态开关表 + fail-closed 装配”的组合方案。配置数据本身没有引入额外的框架（没有 YAML/TOML，没有专用 config SDK），但通过一系列精心设计的抽象（`*Selection`、`AuthChannelKind`、`PaymentProviderSelection`）把“哪里用什么 Provider”这一决策从 if/switch 提升到可测、可审计的配置层面，并用文档与测试形成闭环。