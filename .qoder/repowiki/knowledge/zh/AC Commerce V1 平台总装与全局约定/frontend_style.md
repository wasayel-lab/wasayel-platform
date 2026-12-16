## 概述

仓库是一个 .NET (Blazor) 多租户电商/Studio 平台，前端 UI 采用 **纯 CSS + Razor 组件** 方案，没有 Tailwind、Styled-components、emotion 等第三方样式库。样式分层清晰、由脚本严格校验，并通过运行时主题（Theme Kit）实现租户级视觉定制。

---

## 使用的框架与工具

- **Blazor Web Components**：UI 主体以 `.razor` 文件构成，位于 `libs/widgets/ACommerce.Widgets/`（约 50+ 个 Ac* 原子组件）和 `libs/templates/ACommerce.Templates.Customer.Marketplace/Components/**`（页面与布局）。
- **纯 CSS**：无 SCSS、PostCSS、Tailwind。所有样式均为普通 `.css`，在 `wwwroot/css/` 下按用途拆片。
- **自定义构建产物**：`scripts/verify-css.sh` 作为 CI 中的「Layer 2」校验，把 razor 中使用的 class 名与 `.css` 中定义的规则做 diff，并检测 malformed declaration。
- **外观基线（Pixel / Class Baseline）**：`tests/characterization/appearance/baseline/` 与 `i18n-baseline/` 下缓存了各页面的 snapshot；`scripts/capture-appearance.sh` 与 `compare-computed.sh` 用于回归检测。

---

## 关键文件

| 文件 | 职责 |
| --- | --- |
| `libs/templates/ACommerce.Templates.Customer.Marketplace/wwwroot/css/app.css` | 全局设计令牌 root：`--ac-*` 系列颜色、圆角、行高、字体家族、暗色模式覆盖 |
| `libs/templates/ACommerce.Templates.Customer.Marketplace/wwwroot/css/site.css` | 页面层修饰（登录卡片、filters、chips 等），注释写明「 atop app.css」 |
| `libs/templates/ACommerce.Templates.Customer.Marketplace/wwwroot/css/premium.css` | 「RUKIYYE」（精致）层，最后加载，叠加阴影/字阶/tint 渐变 |
| `libs/templates/ACommerce.Templates.Customer.Marketplace/wwwroot/css/studio.css` | Studio 管理面板专用样式 |
| `libs/templates/ACommerce.Templates.Customer.Marketplace/wwwroot/css/widgets.css` | 引用 widgets 库产出（_content/ACommerce.Widgets 下的样式） |
| `libs/templates/ACommerce.Templates.Customer.Marketplace/wwwroot/css/templates-marketplace.css`、`templates-shared.css` | 模板聚合入口与共享样式 |
| `apps/V1.App/wwwroot/branding/{ashare,ejar}.css` | 租户品牌底色（Ashare Royal Blue、Ejar） |
| `libs/kits/Maps/ACommerce.Kit.Maps.Web/wwwroot/maps.css` | OSM 地图内嵌覆盖层 |
| `libraries/widgets/ACommerce.Widgets/*/*.razor` | 原子组件自身携带的 inline style 与类名 |
| `scripts/verify-css.sh` | CSS class 存在性 + malformed declaration 校验脚本 |
| `docs/heritage/KIT-PATTERN.md` | 组件拆分约定（供参考） |

---

## 架构与约定

### 设计令牌（Design Tokens）体系

所有令牌集中定义在 `app.css` 的 `:root` 块，采用 `--ac-*` 前缀（ACommerce），分四组：

- 品牌色：`--ac-primary` / `-dark` / `-light` / `-hover`、`--ac-secondary` / `-hover`
- 中性色板：`--ac-bg`、`--ac-bg-alt`、`--ac-surface`、`--ac-surface-alt`、`--ac-border`、`--ac-border-strong`、`--ac-text`、`--ac-text-muted`、`--ac-muted`
- 状态色：`--ac-success`、`--ac-error`、`--ac-danger`、`--ac-warning`
- 派生色：`--ac-danger-ink`（`color-mix` 从 danger 推导）、`--ac-rating`（独立星评金色，不复用 warning）
- 几何与排版：`--ac-radius-sm/md/lg/xl`、`--acm-mobile-nav-h` / `--acm-bottom-nav-h`、`--ac-font-family`、`--ac-line-height-base`（实际字号 14px 硬编码于 `html,body`）

`premium.css` 在这些之上再注入一套「tint 系」衍生值（`--ac-tint-04/08/12/16`、`--ac-on-tint`），并覆盖 `--ac-bg/bg-alt/surface/surface-2/border/text/text-muted/text-soft` 为从 `--wsl-color-*` 解析的值。**重要约束**：`premium.css` 不得触碰 `--ac-primary`，只能消费它。

这些令牌来源是 `--wsl-color-*` 系列变量，由 ACommerce 主题引擎（`ACommerce.Kit.Theme.Core`）通过运行时注入 `<style id="wsl-theme">` 注入到 `<head>`，并在 `Components/App.razor` 中显式输出。主题的 `Default`、`TenantThemeDefinition`、`EffectiveTheme` 类型位于 `libs/kits/Theme/`。

暗色模式通过一个顶层选择器 `.ac-dark` 覆盖同名的 `:root` 变量，开关由 C# 侧切换 body class。

### 组件样式命名约定

- 全局样式使用 **BEM 风格命名**：`.ac-*`（组件/基础）、`.acm-*`（应用模块，Marketplace）、`.acs-*`（壳层/页面壳）、`.st-*`（Studio 专用）。类名全部小写、短横分隔。
- Razor 组件用内联 `@style="..."` 传参 + 组合 `class` 字符串（如 `AcThemeToggle.razor` 中的 `ac-btn ac-btn-ghost ac-theme-toggle @(Class ?? "")`）。
- `_Imports.razor` 只做 using 引入，样式引入通过 `wwwroot/css` 聚合文件完成，而非 @import 分散引用。

### 响应式策略

采用 **mobile-first + `@media (min-width: 768px)`** 断点的传统媒体查询方式：

- `app.css` 默认按移动端布局：`main { max-width: 480px; }`、底部导航显示、顶部导航隐藏（`.acm-v2-topnav-wrap { display: none; }`）。
- ≥768px 时切换到桌面顶栏布局。
- 组件内部（如 `AcViewToggle.razor`、`AcViewportSwitch.razor`）通过 C# 暴露可见性参数，再由 Razor 条件渲染不同结构，而非仅靠 media query。

### 主题/多租户视觉定制机制

- `App.razor` 中以 `<style id="wsl-theme">@Theme.Css</style>` 输出运行时计算出的 CSS。
- `MainLayout.razor` 读取 `ACommerce.Kit.Theme.EffectiveTheme`，通过 `theme.VariantClassSuffix(...)` 给容器追加变体 class（如 header bar 风格、portal role cards 的 `compact`），变体白名单受 `ThemeVariantCatalog` 保护。
- 租户品牌主色 `Tenant.BrandColor` 被写入 `<meta name="theme-color">` 与 `--acs-page` 上，而 `app.css` 中 `--ac-primary` 只读自 `--wsl-color-primary`，不被 branding 覆盖——这是刻意保留的历史行为。

### 质量门禁

`scripts/verify-css.sh` 在 CI 中执行 Layer 2 校验：
1. 抽取 razor 里所有 `class="a b c"` 及表达式分支中的类名。
2. 抽取 `.css` 里所有 `[a-z][a-z0-9_-]*` 类定义。
3. 求差集得到 **undefined** 与 **unused** 列表。
4. 内置忽略表（`active/dark/light/error/warning/true/false` 等状态类）。
5. awk 扫描 malformed CSS 声明（缺属性名的 value），失败即阻断 CI。

另有 `verify-design-tokens.sh` / `verify-design-quality.sh` / `verify-static.sh` 等配合脚本对令牌和设计规范做进一步检查。

---

## 约束（已验证或显式声明）

- 禁止使用 Tailwind 或任何 PostCSS/Tailwind 相关包——仓库不存在 `tailwind.config.*`，也未有任何 tailwind 引用。
- 样式必须使用普通 `.css`，不允许 SCSS 扩展（搜索未找到 `.scss`）。
- 设计令牌统一走 `--ac-*` 前缀；`--wsl-color-*` 是运行时主题引擎注入的来源层，业务代码不应直接假设其存在。
- `premium.css` 明确声明不得修改 `--ac-primary`，只能通过 `var(--ac-primary)` 消费。
- 新增 Razor class 必须在某处有对应的 CSS rule，否则 `verify-css.sh` 会报 undefined；废弃 class 会被报告为 unused。
- malformed declaration（值无属性名）会导致 CI 失败。
- 暗色模式通过 body class `.ac-dark` 控制，对应类需在主题侧同步维护。

---

## 总结

ACommerce V1 的前端样式系统是 **Blazor + 纯 CSS + 原子 Razor 组件** 的组合：全局 `--ac-*` 设计令牌在 `app.css` 中集中定义，`premium.css` 在之上叠加精致层级，租户品牌色与运行时变体由 `ACommerce.Kit.Theme.Core` 注入，所有类名一致性由 `scripts/verify-css.sh` 强制校验，外观像素级变化则由 `tests/characterization/appearance/` 基线守护。
