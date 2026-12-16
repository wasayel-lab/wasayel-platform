## 系统概览

本仓库是一个基于 ASP.NET Core + Blazor WebAssembly 的多租户电商平台（.NET 多项目 .slnx）。错误处理由「三层」构成：HTTP 管道级的统一页面、API 层的封闭错误码目录、以及领域 Gate/异常在调用点被翻译为 HTTP Result。

## 1) HTTP 层：单一静态错误页

`libs/core/ACommerce.Platform.Hosting/ErrorPages.cs` 提供 `ErrorPages.UsePlatformErrorPages(informationalVersion)`，它只在非 Development 环境注册两个中间件：

- `app.UseExceptionHandler(...)` —— 捕获所有未处理的异常；
- `app.UseStatusCodePages(...)` —— 捕获没有响应体的 4xx/5xx 状态。

关键约定（通过源码注释和测试显式约束）：

- **不使用 Razor**：页面对象只调用纯函数 `ErrorPages.Render(status, commit, lang)`，不访问 `_theme`、`TenantThemeService` 等运行时服务；注释中明确说明改用 `UseStatusCodePagesWithReExecute` 会因为 `App.razor` 依赖 `Themes.EffectiveAsync(Tenant.Slug)` 而再次产生 500。
- **HTML 检测**：`WantsHtml` 要求请求 `Accept` 头中包含 `text/html`。`fetch()`（`*/*`）、`curl`、监控客户端不会得到 HTML，而是保持「状态码 + 无体」原样。
- **语言**：仅当请求语言的每个键都能在 `LocaleCatalog`（`ar.json`）中找到时才使用该语言，否则退回阿拉伯语——这是为了规避「方向跟随文本」的 bug（文档中的第 12 条规则）。
- **构建标识透传**：页面 footer 显示 `status` + `commit`（取自 `BuildIdentity.CommitFrom`），与 `/health` 端点使用同一个来源。
- **禁止泄露**：`Render` 不接收 `HttpContext`、异常对象或外部服务；测试用反射断言该方法签名只有 `(int status, string commit, string lang)`。
- **枚举归类**：`KindFor(status)` 把 404 → NotFound，≥500 → Server，其余 4xx → Request，因此像 405/401 不会被误称为「未找到」。键列表 `Keys` 在测试中被强制要求全部存在于 `ar.json`。

调用点在 `apps/V1.App/Program.cs` 中于 `app.UsePlatformHost()` **之前**执行，从而包裹整个管道（租户解析、Marten/Wolverine、Razor 等）。

对应测试：`tests/ACommerce.Platform.Tests/PlatformErrorPagesTests.cs`，其中包含一个自启动 `ErrorHost` 微型 HTTP 主机，以「真实 HTTP」方式验证：开发模式下跳过、404 无体、500 含 HTML、健康检查返回 200，并在源字符串上断言 `UseExceptionHandler` 与 `UseStatusCodePages` 存在且 `apps/` 与 `libs/` 中不存在其他调用（grep 断言）。

## 2) API 层：封闭的错误码目录

`libs/templates/ACommerce.Templates.Customer.Marketplace/Api/ApiErrors.cs`

- 定义统一 JSON 结构：`ApiErrorBody { error: { code, message_ar, details } }`（`message_ar` 固定字段名，阿拉伯语文案唯一输出）。
- `ApiErrorCode` 把 code、HTTP 状态码、阿拉伯语文文案绑定为一个不可变元组。
- `ApiErrorCatalog.All` 是**完整清单**（当前 16 个），涵盖 401 (`auth_missing`, `auth_invalid`)、403 (`scope_missing`, `entitlement_denied`, `actor_not_allowed`)、404 (`not_found`)、409 (`deal_not_active`, `deal_final_stage`, `deal_changed_meanwhile`, `deal_awaits_carrier`, `deal_awaits_payment`, `deal_payment_missing`, `deal_invoice_shared`, `idempotency_in_progress`)、422 (`idempotency_key_required`, `validation_failed`)。
- `ApiErrorCatalog.Require(code)` 在构建期抛 `ArgumentException` —— **没有产物的代码不能注册新错误码**，未知 code 直接导致应用启动失败而非静默错误。
- `Contains` / `Find` / `Codes` 暴露给契约测试进行白名单扫描。

`ApiOutcome.Error(code, details).ToResult()` 是唯一被业务层使用的出口，`ApiError.Of(...)` 也是同一入口的薄包装。`ApiJson.Options` 使用 `UnsafeRelaxedJsonEscaping`，确保阿拉伯语文按原字符输出。

## 3) Gate / 领域异常：抛出 → 调用点转换

`libs/templates/ACommerce.Templates.Customer.Marketplace/Gates/GatePipeline.cs` 中的 `GateDeniedException` 携带 `GateName`（auth / tenant / terms / permission）。`CheckGatesAsync` 按顺序校验 auth → tenant → terms → permission，任何一关拒绝即 throw；`GatePipeline` 的 XML 注释声明 caller 负责把它转换为 HTTP redirect 或 UI 消息。

`api/v1` 下则完全避免 `Results.Forbid()` —— `ApiErrors.cs` 注释说明原因：平台未注册 `AddAuthentication`，`Forbid()` 会抛出 `InvalidOperationException` 导致 500（见 `tests/ACommerce.Platform.Tests/ForbidResultTests.cs`）。修复方式统一使用 `Results.StatusCode(403)`。

`ApiWrite.OnceAsync` 封装幂等性写入，对 `IdempotencyKeyRequired`、`IdempotencyInProgress`、`EndpointMismatch` 等场景返回对应的 `ApiOutcome.Error`。

## 4) 架构约定与约束

- 单一运行宿主原则：错误页逻辑放在 `libs/core/ACommerce.Platform.Hosting` 而非 `Program.cs`，原因是测试工程引用该库但不引用 `V1.App`，必须以真实 HTTP 基线验证（源码注释写明“使用者只有一个 `apps/V1.App`，不得前置移动到打包前的库”）。
- Development 全放行：`UsePlatformErrorPages` 开头判断 `IsDevelopment()` 后立即返回，让 ASP.NET Core 默认开发者页面继续工作。
- 状态码与语义分离：409 用于冲突型业务语义（变更中途、等待承运人/支付、共享发票等），403 用于权限不足，422 用于输入校验，避免把业务状态伪装成权限问题。
- 密钥拒绝泛化：匿名用户、伪造、过期、已撤销统一返回 `auth_invalid`，细节只落日志（`ApiKeyRejection`），不把真实原因暴露给调用者。
- 无 body 请求不变：`WriteAsync` 对不含 `text/html` 的请求直接 `Task.CompletedTask`，保证 API 客户端、抓取器不受影响。
- 构建信息一致性：错误页与 `/health` 共用 `BuildIdentity.CommitFrom`，防止二者暴露不同的构建版本。

## 关键文件

- `libs/core/ACommerce.Platform.Hosting/ErrorPages.cs` —— 统一 HTML 错误页与 `UsePlatformErrorPages` 中间件装配
- `apps/V1.App/Program.cs` —— 调用 `UsePlatformErrorPages(buildVersion)` 的位置
- `libs/templates/ACommerce.Templates.Customer.Marketplace/Api/ApiErrors.cs` —— 封闭 API 错误码目录与统一 JSON 载荷
- `libs/templates/ACommerce.Templates.Customer.Marketplace/Api/ApiOutcome.cs` —— `ApiOutcome` / `ApiWrite` 写入门面
- `libs/templates/ACommerce.Templates.Customer.Marketplace/Gates/GatePipeline.cs` —— Gate 失败抛出 `GateDeniedException`
- `tests/ACommerce.Platform.Tests/PlatformErrorPagesTests.cs` —— HTTP 级错误页契约测试
- `tests/ACommerce.Platform.Tests/ForbidResultTests.cs` —— 验证不能使用 `Results.Forbid()`（缺少 Authentication 时抛 500）

## 适用范围

该模式覆盖了平台的核心 ASP.NET Core 管道（`libs/core/ACommerce.Platform.Hosting`）、模板项目的 API 子域（`libs/templates/ACommerce.Templates.Customer.Marketplace/Api`）以及与 Wolverine/Marten 集成的网关。独立工具（如 `tools/ACommerce.Importer`）与控制面脚本不在该管道之下，但面向外部的 Blazor 应用同样通过宿主装配 `UsePlatformErrorPages`。