# MiaoNet 开发上手指南

MiaoNet 是 Celeste 的 C/S 联机项目。客户端由 .NET Startup Hook 加载，服务端基于 .NET Generic Host，双方复用同一套协议和序列化源码。

## 原版 1.5.0.0 独立启动（Windows）

需要 x64 .NET 10 SDK 和原版 Celeste 1.5.0.0（非 XNA）。先登录 Steam，在仓库根目录执行：

```powershell
$env:CELESTE_ROOT_PATH = 'C:\Program Files (x86)\Steam\steamapps\common\Celeste'
dotnet run -c Debug --project .\source\MiaoNet.Launcher
```

将环境变量改为实际游戏目录，构建和启动使用同一份安装。建议使用不含 Everest 残留文件的原版目录，以免游戏目录中的同名程序集优先加载。启动器用 .NET 10 共享运行时执行原版托管入口，不替换游戏文件。游戏进程名为 `dotnet.exe`，窗口使用本机原版图标和 Per-Monitor V2 DPI 感知。Debug 客户端在首次进入主菜单时自动连接本机 Debug 服务端，未设置本地昵称时使用 `Miao` 加进程编号。两种认证模式共用游戏存档目录下的 `modsettings-MiaoNet.celeste`（YAML）。如果存在 `MiaoNet-Emotes.txt`，其内容优先于 YAML 中的表情列表。

## 前置要求

- .NET 10 SDK。MockClient 和工具以 `net8.0` 为目标，启动器、客户端、服务端和测试以 `net10.0` 为目标。
- 构建独立客户端需要原版 Celeste 1.5.0.0。
- Git。
- 支持 .NET 的 IDE，例如 Visual Studio、Rider 或 VS Code。

仓库使用 `global.json`，允许 SDK 从 8.0 滚动到更新的主版本。可用以下命令确认环境：

```bash
dotnet --version
dotnet sln MiaoNet.slnx list
```

`MiaoNet.Shared`、`MiaoNet.ClientShared` 和 `ChatInputBox` 是 `Microsoft.Build.NoTargets` 源码项目，实际代码通过 `Compile Include` 链接进消费者。若 IDE 对这些项目的分析异常，可暂时卸载对应的 NoTargets 项目；这不影响消费者项目的构建。

## 设置 Celeste 路径

客户端也可以通过 MSBuild 属性 `CelesteRootPath` 指定编译引用路径。Debug 启动器接受游戏目录作为第一个参数，其余参数传给游戏。Release 启动器只从自身所在文件夹的上一级加载游戏，所有参数直接传给游戏。

### Windows x64 客户端打包

在仓库根目录用 PowerShell 7 运行 `.\source\MiaoNet.Client\publishToZip.ps1`，生成 `source\artifacts\MiaoNet-WE.zip`。压缩包包含顶层 `MiaoNet-WE` 文件夹，使用 Release 配置和 CeleMiao 认证，不包含游戏文件、共享运行时或本地开发证书。发布前请确认所有嵌入资源的再分发授权。

### 本地嵌入资源

在有授权的本地构建中，将 ChineseFontPack 的 `Dialog/Fonts/chinese.fnt` 和对应的 `chinese_*.png` 放入 `source/MiaoNet.Client/LocalAssets/Fonts/`，将齿轮贴图放入 `source/MiaoNet.Client/LocalAssets/cogwheel.png`。构建时会将这些文件嵌入客户端，无需在运行时安装字体包。字库仅补充原版简体中文缺失的字符。该目录不参与 Git 跟踪，分发含这些资源的程序集前需确认授权范围。

## 项目概览

| 项目 | 目标框架 | 用途 |
|---|---|---|
| `MiaoNet.Launcher` | `net10.0` | 独立启动器 |
| `MiaoNet.Client` | `net10.0` | 原版游戏联机客户端 |
| `MiaoNet.Server` | `net10.0` | 独立服务端 |
| `MiaoNet.Shared` | `net8.0` NoTargets | 协议与共享数据源码 |
| `MiaoNet.ClientShared` | `net8.0` NoTargets | 客户端连接源码 |
| `MiaoNet.MockClient` | `net8.0` | 模拟连接与基础压测 |
| `ChatInputBox` | `net8.0` NoTargets | 聊天 UI 源码组件 |
| `ChatInputBoxExample` | `net8.0` | ChatInputBox Everest 示例 |
| `MiaoNet.UnitTest` | `net10.0` | MSTest 测试 |
| `PacketDumpInspector` | `net8.0` | 数据包转储检查工具 |

## 构建与测试

构建启动器和客户端：

```powershell
dotnet build -c Debug .\source\MiaoNet.Launcher
```

启动器输出在 `source/artifacts/bin/MiaoNet.Launcher/debug/`。客户端内嵌贴图、对话、音频和着色器，不需要将 `ModFolder` 安装到游戏目录。

构建服务端并运行测试：

```bash
dotnet build source/MiaoNet.Server/MiaoNet.Server.csproj
dotnet test source/MiaoNet.UnitTest/MiaoNet.UnitTest.csproj
```

整个解决方案还包含依赖 Everest 的 ChatInputBox 示例，独立客户端开发请优先构建启动器：

```bash
dotnet build MiaoNet.slnx -p:CelesteRootPath=/path/to/Celeste
```

## 本地联调

### 编译属性

属性定义在 `source/Directory.Build.props`，并转换为同名的大写条件编译符号：

| MSBuild 属性 | 默认值 | 行为 |
|---|---|---|
| `UseLocalhostPfx` | Debug 为 `true`，其他配置为 `false` | 内嵌 `source/localhost.pfx`；客户端连接 `127.0.0.1:21473` 并接受本地证书 |
| `UseCeleMiaoAuth` | Release 为 `true`，其他配置为 `false` | 为 `true` 时使用 CeleMiao OAuth 认证，否则使用 `CustomAuthenticator` |

客户端 Debug 构建还会定义 `PACKET_TRACING`，用于输出数据包追踪日志。

### 启动服务端

```bash
dotnet run --project source/MiaoNet.Server/MiaoNet.Server.csproj
```

Debug 服务端默认读取：

- `source/MiaoNet.Server/appsettings.json`
- `source/MiaoNet.Server/appsettings.Development.json`
- `source/MiaoNet.Server/content.json`
- 前缀为 `MIAONET:` 的环境变量

默认游戏连接监听 `0.0.0.0:21473`，内部 HTTP 管理接口监听 `http://localhost:21474/`。命令行工作目录必须能找到上述 JSON 文件；`dotnet run --project` 会使用项目目录。HTTP 端点见[服务端 API 文档](../source/MiaoNet.Server/Http/doc.md)。

### 启动 MockClient

服务端运行后执行：

```bash
dotnet run --project source/MiaoNet.MockClient/MiaoNet.MockClient.csproj
```

输入实例数量后，每个实例会以随机名称连接 `127.0.0.1:21473`，进入 `Celeste/LostLevels`，发送帧更新，并响应 Ping 与传送请求。MockClient 使用本地开发证书配置，适合验证连接、广播和基础压力，不替代真实游戏客户端测试。

### 推荐流程

1. 启动 Debug 服务端。
2. 可选启动一个或多个 MockClient。
3. 通过 Debug 启动器启动 Celeste。
4. 验证登录、频道/地图切换、聊天标签页、Ghost 同步与断线清理。

## 生产配置

Release 构建默认关闭本地证书模式。服务端需在 `MiaoServer` 配置节提供真实证书路径：

```json
{
  "MiaoServer": {
    "Certificate": {
      "CertificatePath": "/path/to/cert.pem",
      "CertificateKeyPath": "/path/to/key.pem"
    }
  }
}
```

服务端会监听证书文件变化并重新加载。认证、网络、超时和 HTTP 前缀的完整默认值见 `source/MiaoNet.Server/appsettings.json`；公告文本来自 `content.json`。生产环境还会将日志写入 `logs/yyyy-MM-dd.log`。

## 开发约定

- 主开发分支是 `wip`，从它创建功能分支并向它提交 PR。
- 遵循[编码规范](coding-style.md)。
- 修改协议前先阅读[包系统](../source/MiaoNet.Shared/docs/packet-system.md)。包注册 ID 取决于 `AssemblyInfo.cs` 中的顺序，已有类型不能重排。
- 修改共享源码时，至少构建一个实际消费者；NoTargets 项目本身不生成运行程序集。
- 架构入口见[客户端文档](../source/MiaoNet.Client/docs/client-arch.md)、[服务端文档](../source/MiaoNet.Server/docs/server-arch.md)和[共享接口说明](../source/MiaoNet.Shared/docs/shared-interface.md)。

适合初次参与的任务包括补充共享序列化测试、完善 MockClient 协议覆盖、修正文档以及处理范围较小的 Issue。
