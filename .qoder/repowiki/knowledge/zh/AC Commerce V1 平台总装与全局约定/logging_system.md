## 1. 使用的框架与工具

- **框架**: `Serilog` (由 ASP.NET Core 宿主通过 `builder.Host.UseSerilog(...)` 装配)，sink 仅写向控制台。
- **依赖注入的日志抽象**: 所有业务代码使用 Microsoft.Extensions.Logging 的 `ILogger<T>`，而不是直接调用 Serilog；在 Wolverine HTTP 端点里通过方法参数或 DI 获取，在纯类中通过构造函数注入。
- **测试/脚本中的兜底**: 在无 DI 场景（如 `scripts/withdraw-erased-owner-listings.cs`）使用 `NullLogger.Instance`。

## 2. 关键文件与包

| 文件 | 职责 |
| --- | --- |
| `libs/core/ACommerce.Platform.Hosting/ACommerce.Platform.Hosting.csproj` | 引用 Serilog、Microsoft.Extensions.Logging.Abstractions。 |
| `libs/core/ACommerce.Platform.Hosting/HostingExtensions.cs` | `PlatformHostBuilder` / `HostingExtensions` 集中装配 Serilog sink + 全局级别控制 (`PlatformLogLevels`)，并串联 Marten + Wolverine + MultiTenancy。 |
| `libs/core/ACommerce.Platform.Hosting/HostHeaderGuard.cs` | 在 DI 不可用处降级为 `NullLogger.Instance`，并以结构化字段记录 Host/X-Forwarded-* 验证结果（含安全注释说明不输出原始值）。 |
| `libs/templates/ACommerce.Templates.Customer.Marketplace/Billing/PayPalEndpoints.cs` | 定义本类的 `Log` 空类型作为 `ILogger<Log>` 的 category token，并在 PayPal Webhook 端点中以 `[PayPal] {Action} — {Slug} ...` 形式写入带租户 slug 的结构化日志。 |
| `tests/ACommerce.Platform.Tests/ForwardedFrontLogTests.cs` | 断言日志级别设置是否生效（被 `HostingExtensions.PlatformLogLevels` 的 XML 文档引用为“被保护”的测试）。 |
| `Directory.Packages.props` | 锁定 Serilog 等依赖版本。 |

## 3. 架构与约定

**集中装配**: 日志配置的唯一入口是 `HostingExtensions.AddPlatformHost` → `UseSerilog((ctx, lc) => PlatformLogLevels(lc).WriteTo.Console())`。新增 sink（如文件、Docker 目标）应当在此处扩展，而不是在每个 Kit 工程中重复初始化。

**日志级别策略** (`PlatformLogLevels`):
- 全局 `MinimumLevel.Information()`。
- 对 `Microsoft.AspNetCore.Hosting` 覆盖为 `Warning`，以抑制默认每请求两个信息行（`Request starting ...?{QueryString}` / `Request finished ...`）带来的敏感数据泄露。
- 官方说明中明确保留 `UseSerilogRequestLogging` 的 `HTTP {Method} {Path} responded {Status}` 于 `Information`，且**只记路径**——因此不包含查询串。
- 该方法被标记为「可通过删除 `Override` 行破坏」，并由 `ForwardedFrontLogTests` 保障契约。

**Category Token 约定**:
- 需要稳定类别名的端点定义内嵌一个空的 `public sealed class Log { }`（见 `PayPalEndpoints.cs`），作为 `ILogger<Log>` 的分类，避免把宿主命名空间暴露到日志中。
- 跨端点的业务日志使用自定义字符串前缀标注来源（如 `[PayPal]`、`[readiness]`、`[provider calls]` 等），便于按来源过滤。

**结构化字段约定**:
- 优先使用 Serilog 属性模板 `{Name}` 传入业务键，如 `log.LogInformation("[PayPal] {Action} — {Slug}  حتى {Expires:yyyy-MM-dd}: {Reason}", d.Action, e.TenantSlug, d.NewExpiresAt, d.ReasonAr)`。这使得租户 slug、过期时间、原因都成为可查询字段，而不只是拼接文本。
- 拒绝/异常消息尽量携带稳定的结构化码（`CrossOriginRefusal.Code`、`PayPalBillingPolicy.GateCode(gate)`），而非自由文本。

**安全约束**:
- `HostHeaderGuard.cs` 的 XML 注释明确：被检查的 header 原始值（`values=`、`shape=` 对应的映射内容）**不写入**日志，因为由调用者提供，属于敏感输入。
- `UseSerilogRequestLogging` 只记录 URL Path，**不带查询串**——这正是 `PlatformLogLevels` 对 `Microsoft.AspNetCore.Hosting` 提升级别的原因（参考历史泄漏：`/realtime?token=...` 的长令牌曾随请求开始日志输出）。
- `Readiness.cs` 中连失败只记录 `ex.GetType().Name` 与 `ex.Message`，避免将异常细节原样透传给探针/负载。

**Wolverine/中间件风格**: 中间件类与 Wolverine HTTP Handler 方法均可通过构造函数或方法参数拿 `ILogger`；`Readiness.cs` 则显式从 `IServiceProvider` 取 `ILoggerFactory` 创建 logger，以便在非控制器生命周期内也能获得日志（并同样遵循 `NullLogger` 降级模式）。

## 4. 观察到的约定与规则

- **Sink 固定**: 当前仅有 `Console` sink，没有文件/远程 sink 注册点（`HostingExtensions.AddPlatformHost` 是唯一位置）。
- **类别统一走 ILoggable 分类 + 字符串来源标签双标识**：`ILogger<Log>` 分类用于类级别，`"[PayPal]"`、`"[readiness]"` 前缀用于子域/事件级区分。
- **级别策略受测试守护**：`PlatformLogLevels` 的 XML 注释写明其契约由 `ForwardedFrontLogTests` 守护，删除 `Override` 会破坏测试契约。
- **敏感数据白名单原则**：仅在确定安全的上下文书写关键字段（Path、tenant slug、枚举动作名）；header 原始值、query string、连接串、凭证一律不入日志。
- **无额外 log level 层**：未看到自定义 LogLevel（如 `Business`, `Audit`），全部使用 framework 标准级别（Info/Warning/Error）。审计类写入另走 `Services.Audit.AuditWriter`（非日志子系统）。
