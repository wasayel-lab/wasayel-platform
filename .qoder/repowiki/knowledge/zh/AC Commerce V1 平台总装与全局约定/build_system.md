## 概述

本仓库以 **MSBuild / .NET SDK 10** 为统一构建系统，通过 `Directory.Build.props` + `Directory.Packages.props`（中心化的包版本）+ `PlatformV1.slnx`（显式项目列表）三件套治理全部 `libs/`、`apps/`、`tools/`、`tests/` 下的 C# 工程。CI 由 GitHub Actions (`.github/workflows/ci.yml`) 驱动，产物以 **Docker 镜像**（Hugging Face Spaces，端口 7860）形式发布，并由本地脚本 (`scripts/*.sh`, `scripts/*.cs`) 承担静态验证层。

## 关键文件与职责

| 文件 | 作用 |
|---|---|
| `PlatformV1.slnx` | MSBuild Solution 12 规范；显式列出 `apps/V1.App`、`apps/V1.Meter`、`libs/core/*`、`libs/kits/*/…`、`libs/templates/*`、`libs/widgets/*`、`tests/ACommerce.Platform.Tests` |
| `Directory.Build.props` | 全局编译开关：`TargetFramework=net10.0`、`Nullable=enable`、`ImplicitUsings=enable`、`ManagePackageVersionsCentrally=true`；集中开启 XML 文档生成、NuGet Audit 并注入 `WarningsAsErrors` |
| `Directory.Packages.props` | 单一 `PackageVersion` 清单（Marten 9.22.5、WolverineFx 6.25.1、Npgsql 9.0.4、ASP.NET Core 10.x 系列、Serilog、JsonSchema.Net …） |
| `Dockerfile` | 两段式构建：`mcr.microsoft.com/dotnet/sdk:10.0.403 AS build` → `mcr.microsoft.com/dotnet/aspnet:10.0.14 AS runtime` |
| `.github/workflows/ci.yml` | push/pull_request 到 `main` 触发：restore → build → test → live-proof → production-build-and-stamp |
| `scripts/ci-sdk.sh` | 从 `Dockerfile` 的 `FROM … AS build` 行解析 SDK 版本，写 `global.json` 或校验之 |
| `docker-compose.yml` | 开发期 Postgres (`postgres:16-alpine`)，凭据同 `appsettings.json` |
| `scripts/deploy-manifest.sh` | 生成部署清单（读 `ROOT_PROJECTS` 常量） |
| `scripts/run.sh` / `run.ps1` | 本地一键恢复、构建、启动服务 |

## 架构与约定

### 三层解决方案

1. **应用入口**：`apps/V1.App` 是 Blazor Server + WASM 宿主（`V1.App.csproj` 直接引用 ~41 个 `..\..\libs\*` 项目），单独可被 `dotnet restore` 解析图。
2. **独立计量进程**：`apps/V1.Meter` 是一个与主程序完全解耦、仅读取 Marten 计数表的命令行工具；其 `Npgsql` 依赖在 `Directory.Packages.props` 中注释说明是“给这个独立的聚合器单独配的”，并与 Marten 使用的版本保持一致（见 `project.assets.json`）。
3. **库域分层**：`libs/core/*` 提供跨 Kit 基础设施（Hosting、Flows、Providers、I18n、MultiTenancy、Shared），`libs/kits/*/Core` + `Server` + `Providers.*` 遵循「Core 接口 + Server Wolverine/Marten 实现 + Provider 插件」三段式。

### NuGet 包治理与安全门

- `ManagePackageVersionsCentrally` 强制所有 `*.csproj` 不得自写 `<PackageReference Version="...">`。
- `Directory.Build.props` 启用 `NuGetAudit=true`、`NuGetAuditMode=all`、`NuGetAuditLevel=low`，并把高危 `NU1903` 与严重 `NU1904` 写入 `WarningsAsErrors`。
- 相关安全升级记录在 `Directory.Packages.props` 内（如 SignalR.Client 从 10.0.10 升至 10.0.13、Pkcs 升至 10.0.13），注释标注 GHSA 编号。

### Docker 固定链

- `Dockerfile` 使用精确版本 `sdk:10.0.403` 与 `aspnet:10.0.14`，而非 `10.0.x` 通道。
- `ci.yml` 中不直接用 `setup-dotnet@v4` 的版本号，而是调用 `scripts/ci-sdk.sh write` 解析 `Dockerfile` 中的 SDK 版本、生成带 `rollForward: disable` 的 `global.json`，再由 `setup-dotnet` 指定它；随后用 `ci-sdk.sh verify` 断言 `dotnet --version` 与之相等。
- `.source-revision` 必须在仓库根存在且为 40 位十六进制 SHA；构建时通过 `-p:SourceRevisionId=$rev` 注入为 `AssemblyInformationalVersionAttribute("1.0.0+$rev")`；构建步骤再用 `grep -aoE '1\.0\.0\+[0-9a-f]{40}' V1.App.dll` 二次核对二进制内容——若失败直接退出且不产出镜像。
- 两个项目分别输出到 `/publish`（V1.App）与 `/publish/V1.Meter`；运行时镜像 `COPY --from=build /publish ./` 后 EXPOSE 7860，ENTRYPOINT 仅为 `dotnet V1.App.dll`，Meter 通过覆盖 ENTRYPOINT 单独运行。
- 镜像不裁剪（无 trimming），因为部分 Kit 在 SSR 中使用反射。

### CI 流水线阶段

1. `build-and-test`：`ubuntu-latest` + `postgres:16.13` service。
2. SDK 对齐（`ci-sdk.sh` write → setup-dotnet 以 `global-json-file` 安装 → `verify`）。
3. `dotnet build PlatformV1.slnx -c Release`。
4. `dotnet test … -c Release --no-build`。
5. **Live Proof**：在同一 step 里用 `--filter "FullyQualifiedName~ACommerce.Platform.Tests.Live&…"` + `ConnectionStrings__Postgres=Host=localhost…` 运行真实数据库冒烟测试，并通过过滤器排除 `LiveTenantExportProofTests`。
6. **基线守卫**：`./scripts/live-proof-floor.sh live-results/live.trx 466` ——要求达到 466 个“有效到达 DB”的生命证明（注释记录了该数字随新增测试不断调高的历史）。
7. **二进制品校验**：临时 `dotnet publish … -p:SourceRevisionId=…` 再 `grep` DLL，确认 `1.0.0+<sha>` 字样确实落盘。

### 静态验证层

`scripts/` 下大量 `verify-*.sh` / `prove-*.sh` 构成第 1–5 层及第 7 层（详见 `docs/VERIFICATION-LAYERS.md`）：架构一致性、CSS 基线、设计令牌、i18n 债务、页面结构、API 契约、Widget 契约、生产环境启动等。它们只读源码/产物，不与构建串联但可在 CI 外独立运行。

## 约定与约束（含强制执行点）

- **目标框架锁定**：`Directory.Build.props` 全局设 `net10.0`，任何 `csproj` 覆写仍会被继承项累积。
- **包版本中心化**：`ManagePackageVersionsCentrally=true` + `Directory.Packages.props`；对它的破坏会被 `NuGetAuditGateTests` 捕获。
- **安全扫描即失败条件**：`NuGetAuditLevel=low` + `NU1903;NU1904` 作为 `WarningsAsErrors` 生效于 `dotnet restore` 与 `Dockerfile` 内的 `restore`，因此出现高/严重漏洞即导致构建失败（依据 `Directory.Build.props` 与 `Dockerfile RUN` 块）。
- **唯一 SDK 来源**：`scripts/ci-sdk.sh` 只接受 `Dockerfile` 中**恰好一行** `FROM mcr.microsoft.com/dotnet/sdk:X.ABC AS build`（三位数补丁号），否则报错退出（脚本 exit 码逻辑位于 `scripts/ci-sdk.sh`）。
- **CI 与 Docker 使用同一 SDK**：`ci.yml` 的 `global.json` 由同一 `Dockerfile` 行生成，并由 `ci-sdk.sh verify` 和 `DockerImagePinTests` 双重检查。
- **`ApplicationInformationalVersion` 不可为未知**：`.source-revision` 缺失或长度不为 40 时 `Dockerfile` 立即 `exit 1`；即使绕过此门，构建末尾的 `grep` 对 `V1.App.dll` 与 `V1.Meter.dll` 的检查也会拒绝产物（`Dockerfile` 尾部两重 `if "$got" != "1.0.0+$rev"`）。
- **包名不变量**：镜像里只能有 `V1.App.dll` 及其邻居和 `V1.Meter/V1.Meter.dll`；`MeterDeployReadsTests` 守护这一出口集合。
- **容器端口与环境**：镜像对外 `EXPOSE 7860`，`ENV ASPNETCORE_URLS=http://+:7860` 且 `ASPNETCORE_ENVIRONMENT=Production`（`Dockerfile` 末尾）。
- **Live 证明基线门槛**：`ci.yml` 中以 `live-proof-floor.sh … 466` 固化最低成功数；新加 `Live…ProofTests` 时须同步提升（见 `CiLiveProofFloorTests` 与注释）。