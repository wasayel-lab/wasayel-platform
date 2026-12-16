## 系统/方法

本仓库是 .NET（Blazor + ASP.NET Core + Marten/Wolverine）多项目解决方案，采用 .NET 的 **中央包版本管理（Central Package Management）** 机制：通过根级 `Directory.Packages.props` 与 `.csproj` 中的 `<ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally>` 将第三方库版本集中在一个文件声明。同时启用 `NuGetAudit` 进行依赖漏洞扫描。

没有使用任何前端包管理器（无 `package.json` / `yarn.lock`），也没有 Node 侧的私有源；所有依赖均为 NuGet。没有 `nuget.config` / `global.json` 形式的 NuGet 私服配置（SDK 版本通过 `Dockerfile` 与 `ci.yml` 配合 `scripts/ci-sdk.sh` 固定到 MCR 镜像标签）。

## 关键文件

- `Directory.Packages.props` — 全仓统一 `PackageVersion` 清单（Marten、WolverineFx、Npgsql、Serilog、MailKit、AWSSDK.S3、ClosedXML、JsonSchema.Net、xunit、Microsoft.AspNetCore.* 等）。
- `Directory.Build.props` — `TargetFramework=net10.0`、`Nullable=enable`、`GenerateDocumentationFile`，并强制 `NuGetAudit=true`、`NuGetAuditMode=all`、`NuGetAuditLevel=low`，同时把 `NU1903`（高危）和 `NU1904`（严重）提升为构建错误。
- `PlatformV1.slnx` — MSBuild 解决方案扩展，显式列出 apps/libs/tests 全部工程路径，替代传统 `.sln`。
- `Dockerfile` — 基于 `mcr.microsoft.com/dotnet/sdk:10.0.403` 精确标签构建，内联 `dotnet restore`（按应用与计量器两个 csproj 分别还原）。
- `.github/workflows/ci.yml` — CI 通过 `setup-dotnet@v4` + `global-json-file` 锁定 SDK，然后执行 `dotnet build` / `dotnet test`。
- `scripts/ci-sdk.sh` — 从 Dockerfile 提取 SDK 号生成 `global.json` 并校验 CI 使用的 SDK 一致。

## 架构与约定

- **版本集中声明**：所有跨项目的 NuGet 包版本在 `Directory.Packages.props` 中以 `Include="..." Version="..."` 声明，各 `*.csproj` 仅写 `<ProjectReference ... />` 与少量直接引用，不再包含版本号。
- **运行时版隔离**：Marten 与独立命令行程序 `apps/V1.Meter` 之间共享 Postgres 驱动版本号（注释指出 `Npgsql` 9.0.4 由 Marten 以传递依赖方式注入），避免两份不同版本的 Postgres 驱动读取同一表。
- **漏洞审计门槛**：`Directory.Build.props` 中 `NuGetAuditMode=all` 会检查整个依赖图（含传递依赖），`low` 级别以下直接导致 `dotnet build`/`dotnet restore` 失败；高危害/危急缺陷必须升级包或显式用 `<NuGetAuditSuppress Include="..." />` 加理由（禁止从全局移除该规则）。
- **SDK 版本双重固定**：CI 不接 `10.0.x` 通道，而是由 `scripts/ci-sdk.sh write` 根据 `Dockerfile` 里的 `sdk:10.0.403` 写出 `global.json`，再由 `verify` 步骤断言 `dotnet --version` 与之相同；`DockerImagePinTests` 保证 Docker 镜像与 CI SDK 同版本。
- **无锁文件或 vendored 目录**：未提交 `packages.lock.json` 与 vendor 目录，构建产物（`project.assets.json`）不在仓库中；可重现性来自 SDK 与运行时的镜像标签 + Central Package Version 约束。
- **弃用依赖清理有据**：`Directory.Packages.props` 中 `StackExchange.Redis` / `Microsoft.AspNetCore.SignalR.StackExchangeRedis` 保留但带有说明注释，记录 ADR-018 已删除其使用者工程后该包不再被加载。

## 约定与约束

- **包版本必须在 `Directory.Packages.props` 集中声明**，`.csproj` 不得单独指定版本（由 `ManagePackageVersionsCentrally` 与 NU15xx/NU1503 类警告/错误保证）。
- **高危（NU1903）/危急（NU1904）依赖漏洞视为构建失败**：`WarningsAsErrors` 中包含这两个代码，且在 CI 的 `dotnet build` 与 `dotnet publish` 均生效，因此带漏洞依赖无法合入 main。
- **SDK 必须与生产镜像严格对齐**：`Dockerfile` 的 `dotnet/sdk:10.0.403`、`ci.yml` 生成的 `global.json`、`scripts/ci-sdk.sh verify` 三者共同约束，任一方偏离即报错；`DockerImagePinTests` 提供自动化断言。
- **新增依赖需考虑运行时代价并附注释理由**：`Directory.Packages.props` 内的中文/阿拉伯语注释记录了每个包为何存在及审计决策（例如 `System.Security.Cryptography.Pkcs` 仅因 `MimeKit` 间接引入而显式 pin，并标注解除条件为 `MimeKit` 自身升级到 10.0.13+）。
- **禁用 Redis 缓存已被验证移除**：对应注释明确说明 `StackExchange.Redis` 与 SignalR StackExchangeRedis 已随工程删除而从树中脱落（ADR-018）。
- **发布工件通过 `-p:SourceRevisionId=` 注入版本印记**：`Dockerfile` 与 `ci.yml` 都要求该属性有效，否则产出的二进制 `/health` 端点返回 `unknown`，该行为由测试保障。

总体而言：这是一个完全围绕 **NuGet + Central Packages + NuGetAudit + 镜像 SDK 固定** 的依赖管理体系，未见 npm/yarn/pip 等其他语言栈的依赖管理逻辑。